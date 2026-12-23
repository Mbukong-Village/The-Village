using Api.Data.Entities;

namespace Api.Videos;

// The only code that talks to the video provider. The browser uploads straight to the provider with
// what CreateUploadAsync returns, so files never pass through our API; GetVideoAsync says how far the
// provider has got; CreateSignedPlayback signs addresses that expire. Implementations:
// BunnyStreamProvider (production) and FakeVideoProvider (development and tests).
public interface IVideoProvider
{
    // Creates the video on the provider and a short-lived, signed upload authorization for the browser.
    // The creator id never leaves our API: providers get our video id only.
    Task<ProviderUpload> CreateUploadAsync(UploadRequest request, CancellationToken ct = default);

    // The provider's view of a video. A video it doesn't have is State NotFound, not an error.
    Task<ProviderVideo> GetVideoAsync(string providerVideoId, CancellationToken ct = default);

    // Signed playback (and thumbnail) addresses, made here without calling the provider. They expire
    // after the lifetime given, 1 hour unless said otherwise.
    SignedPlayback CreateSignedPlayback(string providerVideoId, string? thumbnailFileName = null, TimeSpan? lifetime = null);

    // Removes the video from the provider. Removing one that isn't there is not an error.
    Task DeleteAsync(string providerVideoId, CancellationToken ct = default);

    // Checks an encoding callback's signature and reads it: header looks up a request header by name,
    // body is the raw bytes exactly as received. Never throws for a bad or unreadable call.
    CallbackRead ReadCallback(Func<string, string?> header, byte[] body);
}

public record UploadRequest(Guid VideoId, Guid CreatorId, long MaxSizeBytes, DateTimeOffset ExpiresAt);

// What the browser needs: where to send the file, how (Protocol "tus": a resumable upload), the headers
// to send with every request, and when the authorization stops working. Holds no provider secret.
public record ProviderUpload(
    string ProviderVideoId, Uri UploadUrl, string Protocol, IReadOnlyDictionary<string, string> Headers, DateTimeOffset ExpiresAt);

public enum ProviderState { NotFound, AwaitingUpload, Uploaded, Processing, Ready, Failed }

// Length and size are known once the provider has the file; the failure only when State is Failed.
public record ProviderVideo(
    string ProviderVideoId, ProviderState State, double? DurationSeconds = null, long? SizeBytes = null,
    string? ThumbnailFileName = null, VideoFailure? Failure = null);

// What a callback says happened to a video. Only Finished and Failed move a video; the rest are ignored.
public enum CallbackEvent { Finished, Failed, Other }

public record ProviderCallback(string ProviderVideoId, CallbackEvent Event, string? EventId, DateTimeOffset At);

// Unsigned and BadSignature are refused (401); Unreadable and TooOld are signed but unusable and are
// ignored (200, so the provider stops sending them). Callback is set only when Check is Valid.
public enum CallbackCheck { Valid, Unsigned, BadSignature, Unreadable, TooOld }

public record CallbackRead(CallbackCheck Check, ProviderCallback? Callback = null);

public record SignedPlayback(Uri PlaylistUrl, Uri? ThumbnailUrl, DateTimeOffset ExpiresAt);

// The provider couldn't be reached or refused the request: the endpoints answer 502 VideoServiceUnavailable.
public class VideoProviderUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
