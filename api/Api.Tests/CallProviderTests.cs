using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Api.Calls;
using Api.Tests.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Api.Tests;

// The Azure Communication Services provider against a fake HTTP handler (no test calls Azure), and the
// fake provider the rest of the tests use. The signature test uses a value worked out separately
// (Python's hmac) from ACS's HMAC authentication rules.
public class CallProviderTests
{
    private const string Endpoint = "https://village-test.communication.azure.com/";
    private const string KeyBase64 = "c2VjcmV0LWtleQ==";                 // "secret-key" gitleaks:allow
    private const string Connection = $"endpoint={Endpoint};accesskey={KeyBase64}";
    private const string UserId = "8:acs:1a2b3c4d-0000-4000-8000-000000000001_00000027-aaaa-bbbb-cccc-000000000001";
    private const string RoomId = "99123";
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1765800000);   // 2025-12-15 12:00 UTC

    private readonly FakeHandler _handler = new();
    private readonly ListLogger _log = new();

    private AcsCallProvider Provider(string connection = Connection, int tokenMinutes = 60) =>
        new(Options.Create(new CallSettings { TokenMinutes = tokenMinutes, Acs = new AcsCallSettings { ConnectionString = connection } }),
            new FakeFactory(_handler), new FakeClock(Now), _log);

    // ---- Settings ----

    [Theory]
    [InlineData("", "Calls__Acs__ConnectionString")]
    [InlineData("accesskey=" + KeyBase64, "endpoint=https")]
    [InlineData("endpoint=http://insecure.example/;accesskey=" + KeyBase64, "endpoint=https")]
    [InlineData("endpoint=" + Endpoint, "accesskey=")]
    [InlineData("endpoint=" + Endpoint + ";accesskey=not base64!", "accesskey=")]
    public void MissingOrWrongConnectionString_StopsTheProvider_WithoutShowingTheKey(string connection, string message)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Provider(connection));
        Assert.Contains(message, e.Message);
        Assert.DoesNotContain(KeyBase64, e.Message);
    }

    [Theory]
    [InlineData(59)]
    [InlineData(1440)]
    public void TokenMinutes_OutsideTheServiceLimits_StopTheProvider(int minutes) =>
        Assert.Throws<InvalidOperationException>(() => Provider(tokenMinutes: minutes));

    // ---- Signing ----

    [Fact]
    public async Task Requests_AreSignedWithTheAccessKey_AsWorkedOutSeparately()
    {
        _handler.Reply(HttpStatusCode.NoContent, "");
        await Provider().DeleteRoomAsync(RoomId);

        var sent = Assert.Single(_handler.Sent);
        Assert.Equal("https://village-test.communication.azure.com/rooms/99123?api-version=2024-04-15", sent.Url);
        Assert.Equal("Mon, 15 Dec 2025 12:00:00 GMT", sent.Headers["x-ms-date"]);
        Assert.Equal("47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=", sent.Headers["x-ms-content-sha256"]);
        Assert.Equal("HMAC-SHA256 SignedHeaders=x-ms-date;host;x-ms-content-sha256&Signature=U3z4yDRopleC3Brrub0LtExw32dWSB/DutqV7RHSMAk=",
            sent.Headers["Authorization"]);
        Assert.DoesNotContain(sent.Headers.Values, v => v.Contains(KeyBase64));
    }

    // ---- Rooms ----

    [Fact]
    public async Task CreateRoom_SendsItsTimes_WithNoDialOut_AndReturnsTheId()
    {
        _handler.Reply(HttpStatusCode.Created, JsonSerializer.Serialize(new { id = RoomId, validFrom = "x", validUntil = "y" }));
        var id = await Provider().CreateRoomAsync(Now.AddMinutes(-15), Now.AddHours(1));

        Assert.Equal(RoomId, id);
        var sent = Assert.Single(_handler.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal(Endpoint + "rooms?api-version=2024-04-15", sent.Url);
        var body = JsonNode.Parse(sent.Body!)!;
        Assert.Equal("2025-12-15T11:45:00Z", body["validFrom"]!.GetValue<string>());
        Assert.Equal("2025-12-15T13:00:00Z", body["validUntil"]!.GetValue<string>());
        Assert.False(body["pstnDialOutEnabled"]!.GetValue<bool>());
        Assert.Null(body["participants"]);   // nobody is in a new room
    }

    [Fact]
    public async Task RoomTimes_MustBeInOrder_AndWithin180Days_BeforeAnythingIsSent()
    {
        var provider = Provider();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => provider.CreateRoomAsync(Now, Now));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => provider.CreateRoomAsync(Now, Now.AddDays(181)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => provider.UpdateRoomAsync(RoomId, Now.AddHours(1), Now));
        Assert.Empty(_handler.Sent);
    }

    [Fact]
    public async Task UpdateRoom_PatchesOnlyItsTimes()
    {
        _handler.Reply(HttpStatusCode.OK, "{}");
        await Provider().UpdateRoomAsync(RoomId, Now, Now.AddHours(2));

        var sent = Assert.Single(_handler.Sent);
        Assert.Equal(HttpMethod.Patch, sent.Method);
        Assert.Equal("application/merge-patch+json", sent.ContentType);
        Assert.Equal("""{"validFrom":"2025-12-15T12:00:00Z","validUntil":"2025-12-15T14:00:00Z"}""", sent.Body);
    }

    [Fact]
    public async Task DeleteRoom_ThatIsAlreadyGone_IsNotAnError()
    {
        _handler.Reply(HttpStatusCode.NotFound, "");
        await Provider().DeleteRoomAsync(RoomId);
    }

    [Theory]
    [InlineData(CallRole.Presenter, """{"participants":{"UID":{"role":"Presenter"}}}""")]
    [InlineData(CallRole.Attendee, """{"participants":{"UID":{"role":"Attendee"}}}""")]
    [InlineData(CallRole.Consumer, """{"participants":{"UID":{"role":"Consumer"}}}""")]
    public async Task SetParticipant_MergePatchesTheirRole(CallRole role, string expected)
    {
        _handler.Reply(HttpStatusCode.OK, "{}");
        await Provider().SetParticipantAsync(RoomId, UserId, role);

        var sent = Assert.Single(_handler.Sent);
        Assert.Equal(HttpMethod.Patch, sent.Method);
        Assert.Equal(Endpoint + "rooms/99123/participants?api-version=2024-04-15", sent.Url);
        Assert.Equal("application/merge-patch+json", sent.ContentType);
        Assert.Equal(expected.Replace("UID", UserId), sent.Body);
    }

    [Fact]
    public async Task RemoveParticipant_SetsThemToNull()
    {
        _handler.Reply(HttpStatusCode.OK, "{}");
        await Provider().RemoveParticipantAsync(RoomId, UserId);
        Assert.Equal("""{"participants":{"UID":null}}""".Replace("UID", UserId), Assert.Single(_handler.Sent).Body);
    }

    [Theory]
    [InlineData("../identities", UserId)]
    [InlineData("99123?x=1", UserId)]
    [InlineData(RoomId, "8:acs:abc/../../rooms")]
    [InlineData(RoomId, "4:+15551234567")]
    public async Task BadIds_AreRefused_BeforeAnythingIsSent(string roomId, string userId)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Provider().SetParticipantAsync(roomId, userId, CallRole.Attendee));
        Assert.Empty(_handler.Sent);
    }

    // ---- Identities and tokens ----

    [Fact]
    public async Task CreateUser_ReturnsTheNewIdentity()
    {
        _handler.Reply(HttpStatusCode.Created, JsonSerializer.Serialize(new { identity = new { id = UserId } }));
        Assert.Equal(UserId, await Provider().CreateUserAsync());
        var sent = Assert.Single(_handler.Sent);
        Assert.Equal(Endpoint + "identities?api-version=2023-10-01", sent.Url);
        Assert.Equal("{}", sent.Body);   // no token is made with the identity
    }

    [Fact]
    public async Task IssueToken_AsksForCallsOnly_ForTheLifetimeGiven()
    {
        _handler.Reply(HttpStatusCode.OK, JsonSerializer.Serialize(new { token = "eyJ.token", expiresOn = "2025-12-15T13:00:00Z" }));
        var token = await Provider().IssueTokenAsync(UserId, TimeSpan.FromMinutes(60));

        Assert.Equal("eyJ.token", token.Token);
        Assert.Equal(Now.AddHours(1), token.ExpiresAt);
        var sent = Assert.Single(_handler.Sent);
        Assert.Equal(Endpoint + "identities/8%3Aacs%3A1a2b3c4d-0000-4000-8000-000000000001_00000027-aaaa-bbbb-cccc-000000000001/:issueAccessToken?api-version=2023-10-01", sent.Url);
        Assert.Equal("""{"scopes":["voip"],"expiresInMinutes":60}""", sent.Body);   // never chat
        Assert.Empty(_log.Lines);
    }

    [Theory]
    [InlineData(59)]
    [InlineData(1440)]
    [InlineData(60.5)]
    public async Task IssueToken_OutsideTheServiceLimits_IsRefused(double minutes)
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Provider().IssueTokenAsync(UserId, TimeSpan.FromMinutes(minutes)));
        Assert.Empty(_handler.Sent);
    }

    [Fact]
    public async Task RevokeTokens_PostsToTheIdentity()
    {
        _handler.Reply(HttpStatusCode.NoContent, "");
        await Provider().RevokeTokensAsync(UserId);
        var sent = Assert.Single(_handler.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.EndsWith("/:revokeAccessTokens?api-version=2023-10-01", sent.Url);
    }

    // ---- Failures ----

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ServiceErrors_AreUnavailable_AndLogNoIdsOrTokens(HttpStatusCode status)
    {
        _handler.Reply(status, """{"error":{"message":"details"}}""");
        await Assert.ThrowsAsync<CallProviderUnavailableException>(() => Provider().IssueTokenAsync(UserId, TimeSpan.FromHours(1)));
        var line = Assert.Single(_log.Lines);
        Assert.Contains($"HTTP {(int)status}", line);
        Assert.DoesNotContain("8:acs", line);
        Assert.DoesNotContain("1a2b3c4d", line);
    }

    [Fact]
    public async Task Unreachable_OrUnexpectedReplies_AreUnavailable()
    {
        _handler.Throw(new HttpRequestException("no route"));
        await Assert.ThrowsAsync<CallProviderUnavailableException>(() => Provider().CreateUserAsync());
        _handler.Reply(HttpStatusCode.OK, "not json");
        await Assert.ThrowsAsync<CallProviderUnavailableException>(() => Provider().CreateUserAsync());
        _handler.Reply(HttpStatusCode.Created, """{"id":"../bad"}""");
        await Assert.ThrowsAsync<CallProviderUnavailableException>(() => Provider().CreateRoomAsync(Now, Now.AddHours(1)));
        _handler.Reply(HttpStatusCode.OK, """{"token":"t"}""");
        await Assert.ThrowsAsync<CallProviderUnavailableException>(() => Provider().IssueTokenAsync(UserId, TimeSpan.FromHours(1)));
    }

    [Fact]
    public void ThereIsNoWayToRecord()
    {
        var names = typeof(ICallProvider).GetMethods().Select(m => m.Name);
        Assert.DoesNotContain(names, n => n.Contains("Record", StringComparison.OrdinalIgnoreCase));
    }

    // ---- The fake ----

    [Fact]
    public async Task Fake_KeepsRoomsRolesAndTokens_LikeTheService()
    {
        var clock = new FakeClock(Now);
        var fake = new FakeCallProvider(clock);
        var room = await fake.CreateRoomAsync(Now, Now.AddHours(1));
        var user = await fake.CreateUserAsync();

        await fake.SetParticipantAsync(room, user, CallRole.Attendee);
        Assert.Equal(CallRole.Attendee, fake.RoleIn(room, user));
        await fake.SetParticipantAsync(room, user, CallRole.Consumer);
        Assert.Equal(CallRole.Consumer, fake.RoleIn(room, user));

        var token = await fake.IssueTokenAsync(user, TimeSpan.FromHours(1));
        Assert.True(fake.IsValidToken(token.Token));
        clock.Advance(TimeSpan.FromMinutes(61));
        Assert.False(fake.IsValidToken(token.Token));   // expired

        var second = await fake.IssueTokenAsync(user, TimeSpan.FromHours(1));
        await fake.RevokeTokensAsync(user);
        Assert.False(fake.IsValidToken(second.Token));  // revoked

        await fake.RemoveParticipantAsync(room, user);
        Assert.Null(fake.RoleIn(room, user));
        await fake.DeleteRoomAsync(room);
        await fake.DeleteRoomAsync(room);               // gone already: fine
        Assert.False(fake.RoomExists(room));
    }

    [Fact]
    public async Task Fake_FailNext_FailsOneCall()
    {
        var fake = new FakeCallProvider(new FakeClock(Now));
        fake.FailNext();
        await Assert.ThrowsAsync<CallProviderUnavailableException>(() => fake.CreateUserAsync());
        Assert.NotNull(await fake.CreateUserAsync());
    }

    // ---- Fakes ----

    private record SentRequest(HttpMethod Method, string Url, Dictionary<string, string> Headers, string? ContentType, string? Body);

    private sealed class FakeHandler : HttpMessageHandler
    {
        private Func<HttpResponseMessage> _next = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        public List<SentRequest> Sent { get; } = [];

        public void Reply(HttpStatusCode status, string body) => _next = () => new HttpResponseMessage(status) { Content = new StringContent(body) };
        public void Throw(Exception e) => _next = () => throw e;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent.Add(new SentRequest(request.Method, request.RequestUri!.AbsoluteUri,
                request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value)),
                request.Content?.Headers.ContentType?.MediaType,
                request.Content is null ? null : await request.Content.ReadAsStringAsync(ct)));
            return _next();
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ListLogger : ILogger<AcsCallProvider>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception) + (exception is null ? "" : " " + exception));
    }
}
