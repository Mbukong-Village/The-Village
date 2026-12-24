namespace Api.Images;

// The one place pictures are written, deleted and linked to. Links are short-lived and signed: pictures
// are never public. Keys come only from ImageRules (FullKey, ThumbnailKey).
public interface IImageStore
{
    Task PutAsync(string key, byte[] data, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
    Task<Uri> LinkAsync(string key, TimeSpan lifetime, CancellationToken ct = default);
}

public class ImageStoreUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
