using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Api.Calls;

/*
 * Azure Communication Services over its REST API (no SDK, so tests can use a fake HTTP handler and no
 * test calls Azure). Identity: POST /identities (create), /identities/{id}/:issueAccessToken (scope voip
 * only), /identities/{id}/:revokeAccessTokens. Rooms: POST /rooms, PATCH /rooms/{id}, DELETE /rooms/{id},
 * PATCH /rooms/{id}/participants (merge-patch: a role adds or changes, null removes).
 * Every request is signed with the resource's access key (HMAC-SHA256 over the method, path and query,
 * date, host and body hash). Never logs the access key, tokens, call user ids or room ids.
 */
public partial class AcsCallProvider : ICallProvider
{
    public const string HttpClientName = "acs-calls";

    private readonly AcsCallSettings _settings;
    private readonly Uri _endpoint;
    private readonly byte[] _key;
    private readonly IHttpClientFactory _http;
    private readonly TimeProvider _time;
    private readonly ILogger<AcsCallProvider> _log;

    public AcsCallProvider(IOptions<CallSettings> options, IHttpClientFactory http, TimeProvider time, ILogger<AcsCallProvider> log)
    {
        _settings = options.Value.Acs;
        (_endpoint, _key) = ParseConnectionString(_settings.ConnectionString);
        var minutes = options.Value.TokenMinutes;
        if (minutes < CallTokenLifetime.Min.TotalMinutes || minutes > CallTokenLifetime.Max.TotalMinutes)
            throw new InvalidOperationException("Calls:TokenMinutes must be from 60 to 1439.");
        _http = http;
        _time = time;
        _log = log;
    }

    // "endpoint=https://x.communication.azure.com/;accesskey=<base64>". The message never repeats the value.
    public static (Uri Endpoint, byte[] Key) ParseConnectionString(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Calls:Provider is Acs but Calls:Acs:ConnectionString is missing (set Calls__Acs__ConnectionString).");
        var parts = connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .ToDictionary(p => p[0].ToLowerInvariant(), p => p[1]);
        if (!parts.TryGetValue("endpoint", out var e) || !Uri.TryCreate(e, UriKind.Absolute, out var endpoint) || endpoint.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Calls:Acs:ConnectionString needs endpoint=https://….");
        byte[] key;
        try { key = parts.TryGetValue("accesskey", out var k) ? Convert.FromBase64String(k) : []; }
        catch (FormatException) { key = []; }
        if (key.Length == 0) throw new InvalidOperationException("Calls:Acs:ConnectionString needs accesskey=<the resource's base64 key>.");
        return (endpoint, key);
    }

    // ---- Rooms ----

    public async Task<string> CreateRoomAsync(DateTimeOffset validFrom, DateTimeOffset validUntil, CancellationToken ct = default)
    {
        CallTokenLifetime.CheckRoomTimes(validFrom, validUntil);
        var body = new JsonObject
        {
            ["validFrom"] = Iso(validFrom),
            ["validUntil"] = Iso(validUntil),
            ["pstnDialOutEnabled"] = false,
        };
        var room = await SendAsync(HttpMethod.Post, "rooms", _settings.RoomsApiVersion, body, ct);
        var id = room?["id"]?.GetValue<string>();
        if (id is null || !RoomIdPattern().IsMatch(id)) throw Unavailable("creating a room returned an unexpected result");
        return id;
    }

    public async Task UpdateRoomAsync(string roomId, DateTimeOffset validFrom, DateTimeOffset validUntil, CancellationToken ct = default)
    {
        CallTokenLifetime.CheckRoomTimes(validFrom, validUntil);
        await SendAsync(HttpMethod.Patch, $"rooms/{Room(roomId)}", _settings.RoomsApiVersion,
            new JsonObject { ["validFrom"] = Iso(validFrom), ["validUntil"] = Iso(validUntil) }, ct, mergePatch: true);
    }

    public Task DeleteRoomAsync(string roomId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"rooms/{Room(roomId)}", _settings.RoomsApiVersion, null, ct, notFoundIsNull: true);

    public Task SetParticipantAsync(string roomId, string callUserId, CallRole role, CancellationToken ct = default) =>
        Participants(roomId, callUserId, JsonValue.Create(role.ToString()), ct);

    public Task RemoveParticipantAsync(string roomId, string callUserId, CancellationToken ct = default) =>
        Participants(roomId, callUserId, null, ct);

    // A role adds or changes the person; null takes them out (missing people are ignored by the service).
    private Task Participants(string roomId, string callUserId, JsonNode? role, CancellationToken ct) =>
        SendAsync(HttpMethod.Patch, $"rooms/{Room(roomId)}/participants", _settings.RoomsApiVersion, new JsonObject
        {
            ["participants"] = new JsonObject { [User(callUserId)] = role is null ? null : new JsonObject { ["role"] = role } },
        }, ct, mergePatch: true);

    // ---- Identities and tokens ----

    public async Task<string> CreateUserAsync(CancellationToken ct = default)
    {
        var created = await SendAsync(HttpMethod.Post, "identities", _settings.IdentityApiVersion, new JsonObject(), ct);
        var id = created?["identity"]?["id"]?.GetValue<string>();
        if (id is null || !UserIdPattern().IsMatch(id)) throw Unavailable("creating an identity returned an unexpected result");
        return id;
    }

    public async Task<CallToken> IssueTokenAsync(string callUserId, TimeSpan lifetime, CancellationToken ct = default)
    {
        var minutes = CallTokenLifetime.Minutes(lifetime);
        var issued = await SendAsync(HttpMethod.Post, $"identities/{Uri.EscapeDataString(User(callUserId))}/:issueAccessToken",
            _settings.IdentityApiVersion, new JsonObject { ["scopes"] = new JsonArray("voip"), ["expiresInMinutes"] = minutes }, ct);
        var token = issued?["token"]?.GetValue<string>();
        var expires = issued?["expiresOn"]?.GetValue<string>();
        if (string.IsNullOrEmpty(token) || !DateTimeOffset.TryParse(expires, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiresAt))
            throw Unavailable("issuing a token returned an unexpected result");
        return new CallToken(token, expiresAt);
    }

    public Task RevokeTokensAsync(string callUserId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"identities/{Uri.EscapeDataString(User(callUserId))}/:revokeAccessTokens", _settings.IdentityApiVersion, null, ct);

    // ---- Requests ----

    private async Task<JsonNode?> SendAsync(HttpMethod method, string path, string apiVersion, JsonObject? body, CancellationToken ct,
        bool notFoundIsNull = false, bool mergePatch = false)
    {
        var uri = new Uri(_endpoint, $"{path}?api-version={Uri.EscapeDataString(apiVersion)}");
        var bytes = body is null ? [] : Encoding.UTF8.GetBytes(body.ToJsonString());
        using var request = new HttpRequestMessage(method, uri);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(bytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(mergePatch ? "application/merge-patch+json" : "application/json");
        }
        foreach (var (name, value) in SignedHeaders(method, uri, bytes, _time.GetUtcNow(), _key))
            request.Headers.TryAddWithoutValidation(name, value);

        var route = Route(path);
        var client = _http.CreateClient(HttpClientName);
        HttpResponseMessage response;
        try { response = await client.SendAsync(request, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw Unavailable($"{method} {route} could not reach the call service", e);
        }

        using (response)
        {
            if (notFoundIsNull && response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode)
            {
                _log.LogWarning("Call service {Method} {Route} failed: HTTP {Status}", method, route, (int)response.StatusCode);
                throw Unavailable($"{method} {route} failed with HTTP {(int)response.StatusCode}");
            }
            try
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                return text.Length > 0 ? JsonNode.Parse(text) : null;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                throw Unavailable($"{method} {route} returned something that isn't JSON", e);
            }
        }
    }

    // ACS's HMAC authentication: sign "METHOD\npath?query\ndate;host;contentHash" with the access key.
    public static IReadOnlyList<(string Name, string Value)> SignedHeaders(HttpMethod method, Uri uri, byte[] body, DateTimeOffset now, byte[] key)
    {
        var date = now.UtcDateTime.ToString("R", CultureInfo.InvariantCulture);
        var contentHash = Convert.ToBase64String(SHA256.HashData(body));
        var toSign = $"{method.Method}\n{uri.PathAndQuery}\n{date};{uri.Authority};{contentHash}";
        var signature = Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(toSign)));
        return
        [
            ("x-ms-date", date),
            ("x-ms-content-sha256", contentHash),
            ("Authorization", $"HMAC-SHA256 SignedHeaders=x-ms-date;host;x-ms-content-sha256&Signature={signature}"),
        ];
    }

    private static string Iso(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    // Ids are checked before they go into a path, so a bad one can't change the request.
    private static string Room(string roomId) =>
        RoomIdPattern().IsMatch(roomId) ? roomId : throw new ArgumentException("Not a room id.", nameof(roomId));

    private static string User(string callUserId) =>
        UserIdPattern().IsMatch(callUserId) ? callUserId : throw new ArgumentException("Not a call user id.", nameof(callUserId));

    // The route without ids, for logs and errors.
    private static string Route(string path) => path.Split('/')[0];

    private CallProviderUnavailableException Unavailable(string message, Exception? inner = null) => new(message, inner);

    [GeneratedRegex("^[0-9A-Za-z-]{1,100}$")] private static partial Regex RoomIdPattern();
    [GeneratedRegex("^8:acs:[0-9A-Za-z_-]{1,200}$")] private static partial Regex UserIdPattern();
}
