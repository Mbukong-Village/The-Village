using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Api.Data.Entities;
using Microsoft.Extensions.Options;

namespace Api.Videos;

/*
 * Bunny Stream (DECISIONS.md 7). Uploads: the API creates the video (POST /library/{id}/videos, titled
 * with our own video id, never the person's title) and signs a tus authorization,
 * SHA256(libraryId + apiKey + expires + videoId), so the browser uploads straight to Bunny without the
 * API key. Playback: Bunny's CDN token authentication (HMAC-SHA256, path style, one token for the
 * video's folder so the playlist, its segments and the thumbnail are all covered), signed here without
 * calling Bunny. Callbacks: BunnyWebhook. Bunny has no per-upload size or length limit, so VideoService checks both once Bunny
 * reports them. Never logs keys, tokens or anything a person wrote.
 */
public partial class BunnyStreamProvider : IVideoProvider
{
    public const string HttpClientName = "bunny-stream";
    public static readonly TimeSpan DefaultPlaybackLifetime = TimeSpan.FromHours(1);

    private readonly BunnyVideoSettings _settings;
    private readonly IHttpClientFactory _http;
    private readonly TimeProvider _time;
    private readonly ILogger<BunnyStreamProvider> _log;

    public BunnyStreamProvider(IOptions<VideoSettings> options, IHttpClientFactory http, TimeProvider time, ILogger<BunnyStreamProvider> log)
    {
        _settings = options.Value.Bunny;
        var missing = new (string Name, string Value)[]
        {
            ("LibraryId", _settings.LibraryId), ("ApiKey", _settings.ApiKey), ("TokenKey", _settings.TokenKey), ("CdnHostname", _settings.CdnHostname),
            ("WebhookKey", _settings.WebhookKey),
        }.Where(s => string.IsNullOrWhiteSpace(s.Value)).Select(s => $"Video:Bunny:{s.Name}").ToList();
        if (missing.Count > 0) throw new InvalidOperationException($"Video:Provider is Bunny but these settings are missing: {string.Join(", ", missing)}.");
        if (!LibraryIdPattern().IsMatch(_settings.LibraryId)) throw new InvalidOperationException("Video:Bunny:LibraryId must be the library's number.");
        if (!HostnamePattern().IsMatch(_settings.CdnHostname)) throw new InvalidOperationException("Video:Bunny:CdnHostname must be a hostname only, e.g. vz-12345678-abc.b-cdn.net.");
        _http = http;
        _time = time;
        _log = log;
    }

    public async Task<ProviderUpload> CreateUploadAsync(UploadRequest request, CancellationToken ct = default)
    {
        var created = await SendAsync(HttpMethod.Post, "videos", new JsonObject { ["title"] = request.VideoId.ToString() }, ct);
        var guid = created?["guid"]?.GetValue<string>();
        if (guid is null || !VideoIdPattern().IsMatch(guid)) throw Unavailable("creating a video returned an unexpected result");

        var expires = request.ExpiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return new ProviderUpload(guid, new Uri(_settings.TusUploadUrl), "tus", new Dictionary<string, string>
        {
            ["AuthorizationSignature"] = UploadSignature(guid, expires),
            ["AuthorizationExpire"] = expires,
            ["VideoId"] = guid,
            ["LibraryId"] = _settings.LibraryId,
        }, request.ExpiresAt);
    }

    // Bunny's tus authorization: lowercase hex SHA-256 of libraryId + apiKey + expires + videoId.
    public string UploadSignature(string videoId, string expires) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{_settings.LibraryId}{_settings.ApiKey}{expires}{videoId}")));

    public async Task<ProviderVideo> GetVideoAsync(string providerVideoId, CancellationToken ct = default)
    {
        if (!VideoIdPattern().IsMatch(providerVideoId)) return new ProviderVideo(providerVideoId, ProviderState.NotFound);
        var v = await SendAsync(HttpMethod.Get, $"videos/{providerVideoId}", null, ct, notFoundIsNull: true);
        if (v is null) return new ProviderVideo(providerVideoId, ProviderState.NotFound);

        var state = StateFor(v["status"]?.GetValue<int>());
        double? length = v["length"]?.GetValue<int>() is int s and > 0 ? s : null;
        long? size = v["storageSize"]?.GetValue<long>() is long b and > 0 ? b : null;
        var thumbnail = v["thumbnailFileName"]?.GetValue<string>() is { } name && ThumbnailNamePattern().IsMatch(name) ? name : null;
        return new ProviderVideo(providerVideoId, state, length, size, thumbnail, state == ProviderState.Failed ? VideoFailure.ProcessingFailed : null);
    }

    // Bunny's Get Video status: 0 Created, 1 Uploaded, 2 Processing, 3 Transcoding, 4 Finished, 5 Error,
    // 6 UploadFailed, 7 JitSegmenting, 8 JitPlaylistsCreated. Only Finished counts as ready.
    public static ProviderState StateFor(int? status) => status switch
    {
        0 => ProviderState.AwaitingUpload,
        1 => ProviderState.Uploaded,
        2 or 3 or 7 or 8 => ProviderState.Processing,
        4 => ProviderState.Ready,
        5 or 6 => ProviderState.Failed,
        _ => ProviderState.Processing,
    };

    // https://{cdn}/bcdn_token={token}&token_path=%2F{id}%2F&expires={exp}/{id}/playlist.m3u8, as in Bunny's
    // own token sample: token = "HS256-" + base64url(HMAC-SHA256(tokenKey, "/{id}/" + exp + "token_path=/{id}/")).
    public SignedPlayback CreateSignedPlayback(string providerVideoId, string? thumbnailFileName = null, TimeSpan? lifetime = null)
    {
        if (!VideoIdPattern().IsMatch(providerVideoId)) throw new ArgumentException("Not a Bunny video id.", nameof(providerVideoId));
        var expiresAt = _time.GetUtcNow().Add(lifetime ?? DefaultPlaybackLifetime);
        var expires = expiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var folder = $"/{providerVideoId}/";
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(_settings.TokenKey), Encoding.UTF8.GetBytes($"{folder}{expires}token_path={folder}"));
        var prefix = $"https://{_settings.CdnHostname}/bcdn_token=HS256-{Base64Url(mac)}&token_path={Uri.EscapeDataString(folder)}&expires={expires}{folder}";
        var thumbnail = thumbnailFileName is not null && ThumbnailNamePattern().IsMatch(thumbnailFileName) ? new Uri(prefix + thumbnailFileName) : null;
        return new SignedPlayback(new Uri(prefix + "playlist.m3u8"), thumbnail, expiresAt);
    }

    public async Task DeleteAsync(string providerVideoId, CancellationToken ct = default)
    {
        if (!VideoIdPattern().IsMatch(providerVideoId)) return;
        await SendAsync(HttpMethod.Delete, $"videos/{providerVideoId}", null, ct, notFoundIsNull: true);
    }

    // The encoding callback, signed with the library's read-only API key (see BunnyWebhook).
    public CallbackRead ReadCallback(Func<string, string?> header, byte[] body) =>
        BunnyWebhook.Read(_settings.WebhookKey, _settings.LibraryId, header, body, _time.GetUtcNow());

    // Calls the Stream API (header AccessKey) and returns the JSON body. Any failure is a
    // VideoProviderUnavailableException; only the method, route and HTTP status are logged.
    private async Task<JsonNode?> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken ct, bool notFoundIsNull = false)
    {
        var client = _http.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(method, $"{_settings.ApiBaseUrl.TrimEnd('/')}/library/{_settings.LibraryId}/{path}");
        request.Headers.Add("AccessKey", _settings.ApiKey);
        if (body is not null) request.Content = JsonContent.Create(body);

        HttpResponseMessage response;
        try { response = await client.SendAsync(request, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw Unavailable($"{method} {Route(path)} could not reach Bunny", e);
        }

        using (response)
        {
            if (notFoundIsNull && response.StatusCode == HttpStatusCode.NotFound) return null;
            if (!response.IsSuccessStatusCode)
            {
                _log.LogWarning("Bunny Stream {Method} {Route} failed: HTTP {Status}", method, Route(path), (int)response.StatusCode);
                throw Unavailable($"{method} {Route(path)} failed with HTTP {(int)response.StatusCode}");
            }
            try
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                return text.Length > 0 ? JsonNode.Parse(text) : null;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                throw Unavailable($"{method} {Route(path)} returned something that isn't JSON", e);
            }
        }
    }

    // The path with the video id taken out, for logs and errors.
    private static string Route(string path) => VideoIdInPath().Replace(path, "{id}");

    private static VideoProviderUnavailableException Unavailable(string message, Exception? inner = null) => new($"Bunny Stream: {message}.", inner);

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // Bunny video ids are GUIDs; anything else never reaches a URL.
    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex VideoIdPattern();

    [GeneratedRegex("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}")]
    private static partial Regex VideoIdInPath();

    [GeneratedRegex("^[0-9]+$")]
    private static partial Regex LibraryIdPattern();

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$")]
    private static partial Regex HostnamePattern();

    [GeneratedRegex("^[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}$")]
    private static partial Regex ThumbnailNamePattern();
}
