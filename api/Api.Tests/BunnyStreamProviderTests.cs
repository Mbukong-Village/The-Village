using System.Net;
using System.Text.Json;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Api.Videos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Api.Tests;

// The Bunny Stream provider against a fake HTTP handler: no test calls Bunny. The signature tests use
// values worked out separately (Python's hashlib/hmac) from the formulas in Bunny's docs and token sample.
public class BunnyStreamProviderTests
{
    private const string Library = "12345";
    private const string ApiKey = "api-key";
    private const string TokenKey = "token-key";
    private const string Cdn = "vz-test.b-cdn.net";
    private const string WebhookKey = "webhook-key";
    private const string BunnyId = "0c4b7a3e-1d2f-4c5b-9a8e-7f6e5d4c3b2a";
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1765800000);

    private readonly FakeHandler _handler = new();
    private readonly ListLogger _log = new();

    private BunnyStreamProvider Provider() => new(Options.Create(new VideoSettings
    {
        Bunny = new BunnyVideoSettings { LibraryId = Library, ApiKey = ApiKey, TokenKey = TokenKey, CdnHostname = Cdn, WebhookKey = WebhookKey },
    }), new FakeFactory(_handler), new FakeClock(Now), _log);

    private static UploadRequest Request(Guid? videoId = null) => new(videoId ?? Guid.NewGuid(), Guid.NewGuid(), 1L << 30, Now.AddHours(2));

    // ---- Settings ----

    [Theory]
    [InlineData("", ApiKey, TokenKey, Cdn, "Video:Bunny:LibraryId")]
    [InlineData(Library, "", TokenKey, Cdn, "Video:Bunny:ApiKey")]
    [InlineData(Library, ApiKey, "", Cdn, "Video:Bunny:TokenKey")]
    [InlineData(Library, ApiKey, TokenKey, "", "Video:Bunny:CdnHostname")]
    [InlineData("abc", ApiKey, TokenKey, Cdn, "LibraryId must be")]
    [InlineData(Library, ApiKey, TokenKey, "https://vz-test.b-cdn.net/", "CdnHostname must be")]
    public void MissingOrWrongSettings_StopTheProvider_WithoutShowingSecrets(string library, string apiKey, string tokenKey, string cdn, string message)
    {
        var e = Assert.Throws<InvalidOperationException>(() => new BunnyStreamProvider(Options.Create(new VideoSettings
        {
            Bunny = new BunnyVideoSettings { LibraryId = library, ApiKey = apiKey, TokenKey = tokenKey, CdnHostname = cdn, WebhookKey = WebhookKey },
        }), new FakeFactory(_handler), new FakeClock(Now), _log));
        Assert.Contains(message, e.Message);
        Assert.DoesNotContain(ApiKey, e.Message);
        Assert.DoesNotContain(TokenKey, e.Message);
    }

    // ---- Uploads ----

    [Fact]
    public async Task CreateUpload_CreatesTheVideo_TitledWithOurIdOnly_AndSignsATusAuthorization()
    {
        var videoId = Guid.NewGuid();
        _handler.Reply(HttpStatusCode.OK, JsonSerializer.Serialize(new { guid = BunnyId, videoLibraryId = 12345 }));

        var upload = await Provider().CreateUploadAsync(Request(videoId));

        var sent = Assert.Single(_handler.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("https://video.bunnycdn.com/library/12345/videos", sent.Url);
        Assert.Equal(ApiKey, sent.AccessKey);
        Assert.Equal(JsonSerializer.Serialize(new { title = videoId.ToString() }), sent.Body);

        Assert.Equal(BunnyId, upload.ProviderVideoId);
        Assert.Equal("https://video.bunnycdn.com/tusupload", upload.UploadUrl.ToString());
        Assert.Equal("tus", upload.Protocol);
        Assert.Equal(Now.AddHours(2), upload.ExpiresAt);
        Assert.Equal(new Dictionary<string, string>
        {
            ["AuthorizationSignature"] = Provider().UploadSignature(BunnyId, Now.AddHours(2).ToUnixTimeSeconds().ToString()),
            ["AuthorizationExpire"] = "1765807200",
            ["VideoId"] = BunnyId,
            ["LibraryId"] = Library,
        }, upload.Headers);
        Assert.DoesNotContain(upload.Headers.Values, v => v.Contains(ApiKey) || v.Contains(TokenKey));
    }

    [Fact]
    public void UploadSignature_IsSha256OfLibraryKeyExpiryAndVideo() =>
        Assert.Equal("7a3ec0fc971a782a1adc521849c10c7cca1c1fc6c2c8c22949ca16e55d0b9918", Provider().UploadSignature(BunnyId, "1765800000"));

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.Unauthorized, "{}")]
    [InlineData(HttpStatusCode.OK, "{\"guid\":\"../../etc\"}")]
    [InlineData(HttpStatusCode.OK, "not json")]
    public async Task CreateUpload_Failures_AreUnavailable_AndNeverLogTheKey(HttpStatusCode status, string body)
    {
        _handler.Reply(status, body);
        var e = await Assert.ThrowsAsync<VideoProviderUnavailableException>(() => Provider().CreateUploadAsync(Request()));
        Assert.DoesNotContain(ApiKey, e.ToString());
        Assert.DoesNotContain(_log.Lines, l => l.Contains(ApiKey));
    }

    [Fact]
    public async Task CreateUpload_WhenBunnyCantBeReached_IsUnavailable()
    {
        _handler.Throw(new HttpRequestException("connection refused"));
        await Assert.ThrowsAsync<VideoProviderUnavailableException>(() => Provider().CreateUploadAsync(Request()));
    }

    // ---- Reading a video ----

    [Theory]
    [InlineData(0, ProviderState.AwaitingUpload)]
    [InlineData(1, ProviderState.Uploaded)]
    [InlineData(2, ProviderState.Processing)]
    [InlineData(3, ProviderState.Processing)]
    [InlineData(4, ProviderState.Ready)]
    [InlineData(5, ProviderState.Failed)]
    [InlineData(6, ProviderState.Failed)]
    [InlineData(7, ProviderState.Processing)]
    [InlineData(8, ProviderState.Processing)]
    [InlineData(99, ProviderState.Processing)]
    public void BunnyStatuses_MapToOurs(int status, ProviderState expected) => Assert.Equal(expected, BunnyStreamProvider.StateFor(status));

    [Fact]
    public async Task GetVideo_ReadsStateLengthSizeAndThumbnail()
    {
        _handler.Reply(HttpStatusCode.OK, JsonSerializer.Serialize(new { guid = BunnyId, status = 4, length = 42, storageSize = 123456L, thumbnailFileName = "thumbnail.jpg" }));
        var v = await Provider().GetVideoAsync(BunnyId);
        Assert.Equal(new ProviderVideo(BunnyId, ProviderState.Ready, 42, 123456, "thumbnail.jpg"), v);
        Assert.Equal($"https://video.bunnycdn.com/library/12345/videos/{BunnyId}", Assert.Single(_handler.Sent).Url);
    }

    [Fact]
    public async Task GetVideo_Failed_IsProcessingFailed_AndUnknownLengthIsNull()
    {
        _handler.Reply(HttpStatusCode.OK, JsonSerializer.Serialize(new { guid = BunnyId, status = 5, length = 0, storageSize = 0, thumbnailFileName = "../x" }));
        Assert.Equal(new ProviderVideo(BunnyId, ProviderState.Failed, Failure: VideoFailure.ProcessingFailed), await Provider().GetVideoAsync(BunnyId));
    }

    [Fact]
    public async Task GetVideo_Missing_IsNotFound_AndBadIdsNeverReachBunny()
    {
        _handler.Reply(HttpStatusCode.NotFound, "");
        Assert.Equal(ProviderState.NotFound, (await Provider().GetVideoAsync(BunnyId)).State);
        Assert.Equal(ProviderState.NotFound, (await Provider().GetVideoAsync("../library")).State);
        Assert.Single(_handler.Sent);
    }

    // ---- Playback ----

    [Fact]
    public void Playback_IsAPathTokenForTheVideosFolder_ExpiringInAnHour()
    {
        var p = Provider().CreateSignedPlayback(BunnyId, "thumbnail.jpg");
        const string prefix = $"https://{Cdn}/bcdn_token=HS256-8VEBFQFiKyGgU15rJYldzQHT7nwIBxXG3UMFtU3Skgk"   // gitleaks:allow (worked out from the test key)
            + $"&token_path=%2F{BunnyId}%2F&expires=1765803600/{BunnyId}/";
        Assert.Equal(prefix + "playlist.m3u8", p.PlaylistUrl.OriginalString);
        Assert.Equal(prefix + "thumbnail.jpg", p.ThumbnailUrl!.OriginalString);
        Assert.Equal(Now.AddHours(1), p.ExpiresAt);
        Assert.Empty(_handler.Sent);
    }

    [Fact]
    public void Playback_LastsAsLongAsAsked_AndTakesOnlySafeNames()
    {
        var p = Provider().CreateSignedPlayback(BunnyId, "../secret", TimeSpan.FromMinutes(5));
        Assert.Equal(Now.AddMinutes(5), p.ExpiresAt);
        Assert.Contains($"&expires={Now.AddMinutes(5).ToUnixTimeSeconds()}/", p.PlaylistUrl.OriginalString);
        Assert.Null(p.ThumbnailUrl);
        Assert.DoesNotContain(TokenKey, p.PlaylistUrl.OriginalString);
        Assert.Throws<ArgumentException>(() => Provider().CreateSignedPlayback("../x"));
    }

    // ---- Deleting ----

    [Fact]
    public async Task Delete_SendsDelete_AndAMissingVideoIsFine()
    {
        _handler.Reply(HttpStatusCode.NotFound, "");
        await Provider().DeleteAsync(BunnyId);
        var sent = Assert.Single(_handler.Sent);
        Assert.Equal(HttpMethod.Delete, sent.Method);
        Assert.Equal($"https://video.bunnycdn.com/library/12345/videos/{BunnyId}", sent.Url);

        await Provider().DeleteAsync("not-a-guid");
        Assert.Single(_handler.Sent);
    }

    [Fact]
    public async Task Delete_Failure_IsUnavailable_AndTheLogHasNoVideoId()
    {
        _handler.Reply(HttpStatusCode.InternalServerError, "");
        await Assert.ThrowsAsync<VideoProviderUnavailableException>(() => Provider().DeleteAsync(BunnyId));
        Assert.Contains(_log.Lines, l => l.Contains("videos/{id}") && l.Contains("500"));
        Assert.DoesNotContain(_log.Lines, l => l.Contains(BunnyId));
    }

    [Fact]
    public void AMissingWebhookKey_StopsTheProvider()
    {
        var e = Assert.Throws<InvalidOperationException>(() => new BunnyStreamProvider(Options.Create(new VideoSettings
        {
            Bunny = new BunnyVideoSettings { LibraryId = Library, ApiKey = ApiKey, TokenKey = TokenKey, CdnHostname = Cdn },
        }), new FakeFactory(_handler), new FakeClock(Now), _log));
        Assert.Contains("Video:Bunny:WebhookKey", e.Message);
    }

    // ---- The encoding callback ----

    // Signed with Python's hmac module from the same body and key, so a mistake in our HMAC shows up here.
    private const string KnownBody =
        "{\"VideoLibraryId\":12345,\"VideoGuid\":\"0c4b7a3e-1d2f-4c5b-9a8e-7f6e5d4c3b2a\",\"Status\":3,\"EventId\":\"evt-1\",\"Timestamp\":\"2025-12-15T11:59:00Z\"}";
    private const string KnownSignature = "6f37e8123875c07a106a3b3188bb1f5b76b5321150f53af75a810e67c4506075";

    private static Func<string, string?> Headers(string? signature, string? version = "v1", string? algorithm = "hmac-sha256") =>
        name => name switch
        {
            BunnyWebhook.SignatureHeader => signature,
            BunnyWebhook.VersionHeader => version,
            BunnyWebhook.AlgorithmHeader => algorithm,
            _ => null,
        };

    private static byte[] Body(int status = 3, string? timestamp = null, long library = 12345, bool live = false, string guid = BunnyId) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            IsLiveStreamWebhook = live, VideoLibraryId = library, VideoGuid = guid, Status = status, EventId = "evt-2",
            Timestamp = timestamp ?? "2025-12-15T11:59:00Z",
        });

    private CallbackRead Read(byte[] body) => Provider().ReadCallback(Headers(BunnyWebhook.Sign(WebhookKey, body)), body);

    [Fact]
    public void Callback_SignedByBunny_IsRead()
    {
        var read = Provider().ReadCallback(Headers(KnownSignature), System.Text.Encoding.UTF8.GetBytes(KnownBody));
        Assert.Equal(CallbackCheck.Valid, read.Check);
        Assert.Equal(new ProviderCallback(BunnyId, CallbackEvent.Finished, "evt-1", Now.AddMinutes(-1)), read.Callback);
    }

    [Theory]
    [InlineData(3, false, CallbackEvent.Finished)]
    [InlineData(5, false, CallbackEvent.Failed)]
    [InlineData(4, false, CallbackEvent.Other)]   // resolution finished: playable, but not done
    [InlineData(0, false, CallbackEvent.Other)]
    [InlineData(32, false, CallbackEvent.Other)]  // deleted
    [InlineData(3, true, CallbackEvent.Other)]    // a live stream, not ours
    public void Callback_Statuses(int status, bool live, CallbackEvent expected) =>
        Assert.Equal(expected, Read(Body(status, live: live)).Callback!.Event);

    [Fact]
    public void Callback_Unsigned_IsRefused()
    {
        var body = Body();
        Assert.Equal(CallbackCheck.Unsigned, Provider().ReadCallback(Headers(null), body).Check);
        Assert.Equal(CallbackCheck.Unsigned, Provider().ReadCallback(Headers(""), body).Check);
    }

    [Fact]
    public void Callback_WithAWrongSignature_IsRefused()
    {
        var body = Body();
        var good = BunnyWebhook.Sign(WebhookKey, body);
        Assert.Equal(CallbackCheck.BadSignature, Provider().ReadCallback(Headers(BunnyWebhook.Sign("another-key", body)), body).Check);
        Assert.Equal(CallbackCheck.BadSignature, Provider().ReadCallback(Headers(good), Body(status: 5)).Check);     // body changed
        Assert.Equal(CallbackCheck.BadSignature, Provider().ReadCallback(Headers(good.ToUpperInvariant()), body).Check);
        Assert.Equal(CallbackCheck.BadSignature, Provider().ReadCallback(Headers(good[..^2]), body).Check);
        Assert.Equal(CallbackCheck.BadSignature, Provider().ReadCallback(Headers(good, version: "v2"), body).Check);
        Assert.Equal(CallbackCheck.BadSignature, Provider().ReadCallback(Headers(good, algorithm: null), body).Check);
        Assert.Equal(CallbackCheck.Valid, Provider().ReadCallback(Headers(good), body).Check);
    }

    [Fact]
    public void Callback_SignedButNotUsable_IsUnreadable()
    {
        Assert.Equal(CallbackCheck.Unreadable, Read(Body(library: 999)).Check);   // another library
        Assert.Equal(CallbackCheck.Unreadable, Read(Body(guid: "")).Check);
        Assert.Equal(CallbackCheck.Unreadable, Read(System.Text.Encoding.UTF8.GetBytes("not json")).Check);
        Assert.Equal(CallbackCheck.Unreadable, Read(System.Text.Encoding.UTF8.GetBytes("{\"VideoLibraryId\":12345,\"VideoGuid\":\"x\",\"Status\":3}")).Check);
    }

    [Fact]
    public void Callback_FromLongAgoOrTheFuture_IsTooOld()
    {
        Assert.Equal(CallbackCheck.Valid, Read(Body(timestamp: "2025-12-15T06:30:00Z")).Check);     // 5.5 hours: a late retry
        Assert.Equal(CallbackCheck.TooOld, Read(Body(timestamp: "2025-12-15T05:00:00Z")).Check);     // 7 hours: a replay
        Assert.Equal(CallbackCheck.TooOld, Read(Body(timestamp: "2025-12-15T12:10:00Z")).Check);     // 10 minutes ahead
    }

    // ---- Fakes ----

    private record SentRequest(HttpMethod Method, string Url, string? AccessKey, string? Body);

    private sealed class FakeHandler : HttpMessageHandler
    {
        private Func<HttpResponseMessage> _next = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        public List<SentRequest> Sent { get; } = [];

        public void Reply(HttpStatusCode status, string body) => _next = () => new HttpResponseMessage(status) { Content = new StringContent(body) };
        public void Throw(Exception e) => _next = () => throw e;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent.Add(new SentRequest(request.Method, request.RequestUri!.ToString(),
                request.Headers.TryGetValues("AccessKey", out var k) ? k.Single() : null,
                request.Content is null ? null : await request.Content.ReadAsStringAsync(ct)));
            return _next();
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ListLogger : ILogger<BunnyStreamProvider>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception) + (exception is null ? "" : " " + exception));
    }
}
