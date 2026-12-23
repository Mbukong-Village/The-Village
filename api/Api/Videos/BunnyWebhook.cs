using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Api.Videos;

/*
 * Bunny Stream's webhook (signature v1): X-BunnyStream-Signature is the lowercase hex HMAC-SHA256 of the
 * raw body, keyed with the library's read-only API key, with X-BunnyStream-Signature-Version "v1" and
 * X-BunnyStream-Signature-Algorithm "hmac-sha256". The signature covers the body only, not a time, so a
 * callback whose own Timestamp is more than MaxAge old (Bunny stops retrying after about 4 hours) or
 * more than MaxSkew in the future is refused as TooOld. Body fields: VideoLibraryId, VideoGuid, Status
 * (3 Finished, 5 Failed; others ignored), EventId (the same on every retry), Timestamp, and
 * IsLiveStreamWebhook. Used by BunnyStreamProvider, and by FakeVideoProvider with its own key.
 */
public static class BunnyWebhook
{
    public const string SignatureHeader = "X-BunnyStream-Signature";
    public const string VersionHeader = "X-BunnyStream-Signature-Version";
    public const string AlgorithmHeader = "X-BunnyStream-Signature-Algorithm";
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(6);
    public static readonly TimeSpan MaxSkew = TimeSpan.FromMinutes(5);

    public static string Sign(string key, byte[] body) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), body));

    public static CallbackRead Read(string key, string libraryId, Func<string, string?> header, byte[] body, DateTimeOffset now)
    {
        var signature = header(SignatureHeader);
        if (string.IsNullOrEmpty(signature)) return new(CallbackCheck.Unsigned);
        if (header(VersionHeader) != "v1" || header(AlgorithmHeader) != "hmac-sha256" || signature.Length != 64
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(signature), Encoding.ASCII.GetBytes(Sign(key, body))))
            return new(CallbackCheck.BadSignature);

        Payload? p;
        try { p = JsonSerializer.Deserialize<Payload>(body); }
        catch (JsonException) { return new(CallbackCheck.Unreadable); }
        if (p is null || p.VideoGuid is not { Length: > 0 and <= 64 } || p.Status is null || p.Timestamp is null
            || p.VideoLibraryId?.ToString(CultureInfo.InvariantCulture) != libraryId
            || !DateTimeOffset.TryParse(p.Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at))
            return new(CallbackCheck.Unreadable);
        if (at < now - MaxAge || at > now + MaxSkew) return new(CallbackCheck.TooOld);

        var e = p.IsLiveStreamWebhook == true ? CallbackEvent.Other : p.Status switch
        {
            3 => CallbackEvent.Finished,
            5 => CallbackEvent.Failed,
            _ => CallbackEvent.Other,
        };
        return new(CallbackCheck.Valid, new ProviderCallback(p.VideoGuid, e, p.EventId, at));
    }

    private record Payload(bool? IsLiveStreamWebhook, long? VideoLibraryId, string? VideoGuid, int? Status, string? EventId, string? Timestamp);
}
