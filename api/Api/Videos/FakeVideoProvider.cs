using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Api.Data.Entities;
using Microsoft.Extensions.Options;

namespace Api.Videos;

/*
 * The development and test stand-in for Bunny Stream: no network, nothing stored on disk. Videos live
 * in memory (lost when the API restarts) and move only when told: tests call MarkUploaded, MarkReady
 * and MarkFailed. Upload authorizations and playback addresses are signed with a random key for this
 * run, in the same shape as Bunny's, so the code that hands them out is exercised as in production.
 * Callbacks use Bunny's own format and signature (BunnyWebhook), with a key made for this run.
 */
public class FakeVideoProvider(TimeProvider time) : IVideoProvider
{
    public const string Host = "fake-video.invalid";
    private readonly ConcurrentDictionary<string, ProviderVideo> _videos = new();
    public const string LibraryId = "0";
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly string _webhookKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    // When set (Video:FakeSampleStreamUrl, development only), every playback address is this public test
    // stream instead of a signed fake one, so the web player has something to play.
    public Uri? SampleStream { get; init; }

    // When set (Video:FakeUploadUrl, development only), uploads go to the API's own tus stand-in
    // (FakeTusEndpoints) instead of an address that doesn't exist, so a real browser can upload.
    public Uri? UploadEndpoint { get; init; }

    // Makes the next call fail as if the provider couldn't be reached (once).
    public bool FailNextCall { get; set; }

    public Task<ProviderUpload> CreateUploadAsync(UploadRequest request, CancellationToken ct = default)
    {
        ThrowIfFailing();
        var id = Guid.NewGuid().ToString();
        _videos[id] = new ProviderVideo(id, ProviderState.AwaitingUpload);
        var expires = request.ExpiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return Task.FromResult(new ProviderUpload(id, UploadEndpoint ?? new Uri($"https://{Host}/tusupload"), "tus", new Dictionary<string, string>
        {
            ["AuthorizationSignature"] = Sign($"upload.{id}.{expires}"),
            ["AuthorizationExpire"] = expires,
            ["VideoId"] = id,
            ["LibraryId"] = LibraryId,
        }, request.ExpiresAt));
    }

    public Task<ProviderVideo> GetVideoAsync(string providerVideoId, CancellationToken ct = default)
    {
        ThrowIfFailing();
        return Task.FromResult(_videos.TryGetValue(providerVideoId, out var v) ? v : new ProviderVideo(providerVideoId, ProviderState.NotFound));
    }

    public SignedPlayback CreateSignedPlayback(string providerVideoId, string? thumbnailFileName = null, TimeSpan? lifetime = null)
    {
        var expiresAt = time.GetUtcNow().Add(lifetime ?? TimeSpan.FromHours(1));
        var expires = expiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var id = Uri.EscapeDataString(providerVideoId);
        var prefix = $"https://{Host}/{id}/";
        var query = $"?expires={expires}&token={Sign($"play.{providerVideoId}.{expires}")}";
        return new SignedPlayback(SampleStream ?? new Uri(prefix + "playlist.m3u8" + query),
            thumbnailFileName is null ? null : new Uri(prefix + Uri.EscapeDataString(thumbnailFileName) + query), expiresAt);
    }

    // True when upload headers were signed by this provider for this video and haven't expired.
    public bool IsValidUpload(string? videoId, string? expires, string? signature)
    {
        if (videoId is null || expires is null || signature is null
            || !long.TryParse(expires, NumberStyles.None, CultureInfo.InvariantCulture, out var exp)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(signature), Encoding.ASCII.GetBytes(Sign($"upload.{videoId}.{expires}")))
            && time.GetUtcNow().ToUnixTimeSeconds() <= exp;
    }

    // The provider's own state for a video, without the "fail next call" switch.
    public ProviderState StateOf(string id) => _videos.TryGetValue(id, out var v) ? v.State : ProviderState.NotFound;

    // True when a playback address was signed by this provider and hasn't expired.
    public bool IsValidPlayback(Uri url)
    {
        var q = System.Web.HttpUtility.ParseQueryString(url.Query);
        var segments = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (url.Host != Host || segments.Length != 2 || q["expires"] is not { } expires || q["token"] is not { } token
            || !long.TryParse(expires, NumberStyles.None, CultureInfo.InvariantCulture, out var exp)) return false;
        var expected = Sign($"play.{Uri.UnescapeDataString(segments[0])}.{expires}");
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(token), Encoding.ASCII.GetBytes(expected))
            && time.GetUtcNow().ToUnixTimeSeconds() <= exp;
    }

    public Task DeleteAsync(string providerVideoId, CancellationToken ct = default)
    {
        ThrowIfFailing();
        _videos.TryRemove(providerVideoId, out _);
        return Task.CompletedTask;
    }

    // Callbacks in Bunny's format, signed with this run's key, so tests can send them.
    public CallbackRead ReadCallback(Func<string, string?> header, byte[] body) =>
        BunnyWebhook.Read(_webhookKey, LibraryId, header, body, time.GetUtcNow());

    // The body and headers of a callback as Bunny sends it: Status 3 finished, 5 failed.
    public (byte[] Body, IReadOnlyDictionary<string, string> Headers) SignedCallback(
        string providerVideoId, int status, DateTimeOffset? at = null, string? eventId = null)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            IsLiveStreamWebhook = false, VideoLibraryId = 0, VideoGuid = providerVideoId, Status = status,
            EventId = eventId ?? Guid.NewGuid().ToString(), Timestamp = (at ?? time.GetUtcNow()).UtcDateTime.ToString("o", CultureInfo.InvariantCulture),
        });
        return (body, SignatureHeaders(body));
    }

    // Bunny's three signature headers for any body.
    public IReadOnlyDictionary<string, string> SignatureHeaders(byte[] body) => new Dictionary<string, string>
    {
        [BunnyWebhook.SignatureHeader] = BunnyWebhook.Sign(_webhookKey, body),
        [BunnyWebhook.VersionHeader] = "v1",
        [BunnyWebhook.AlgorithmHeader] = "hmac-sha256",
    };

    // ---- Moving a video along, as Bunny would ----

    public void MarkUploaded(string id) => Set(id, new ProviderVideo(id, ProviderState.Processing));

    public void MarkReady(string id, double durationSeconds = 30, long sizeBytes = 1000) =>
        Set(id, new ProviderVideo(id, ProviderState.Ready, durationSeconds, sizeBytes, "thumbnail.jpg"));

    public void MarkFailed(string id, VideoFailure failure = VideoFailure.ProcessingFailed) =>
        Set(id, new ProviderVideo(id, ProviderState.Failed, Failure: failure));

    public bool Has(string id) => _videos.ContainsKey(id);

    private void Set(string id, ProviderVideo video)
    {
        if (!_videos.ContainsKey(id)) throw new InvalidOperationException("The fake video provider has no such video.");
        _videos[id] = video;
    }

    private void ThrowIfFailing()
    {
        if (!FailNextCall) return;
        FailNextCall = false;
        throw new VideoProviderUnavailableException("Fake video provider: told to fail.");
    }

    private string Sign(string text) => Convert.ToHexStringLower(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(text)));
}
