using Microsoft.Extensions.Options;

namespace Api.Images;

public record StoredImage(Guid Id, int Width, int Height, int ThumbnailWidth, int ThumbnailHeight, long Bytes);
public record ImageLinks(Uri Full, Uri Thumbnail, DateTimeOffset ExpiresAt);

// Cleans a picture (ImageProcessor) and keeps the two copies under its id (ImageRules keys). Callers
// (posts and comments, step 3) keep the id and the sizes; links are made fresh each time they're shown.
public class ImageService(ImageProcessor processor, IImageStore store, IOptions<ImageSettings> options, TimeProvider clock, ILogger<ImageService> log)
{
    public async Task<(StoredImage? Image, ImageError? Error)> StoreAsync(byte[] data, CancellationToken ct = default)
    {
        var (processed, error) = processor.Process(data);
        if (processed is null) return (null, error);

        var id = Guid.NewGuid();
        try
        {
            await store.PutAsync(ImageRules.FullKey(id), processed.Full, ct);
            await store.PutAsync(ImageRules.ThumbnailKey(id), processed.Thumbnail, ct);
        }
        catch (ImageStoreUnavailableException e)
        {
            log.LogWarning(e, "Image store unavailable while saving image {ImageId}", id);
            await DeleteAsync(id, CancellationToken.None);
            return (null, ImageError.StoreUnavailable);
        }
        return (new StoredImage(id, processed.Width, processed.Height, processed.ThumbnailWidth, processed.ThumbnailHeight,
            processed.Full.Length + processed.Thumbnail.Length), null);
    }

    public async Task<ImageLinks> LinksAsync(Guid id, CancellationToken ct = default)
    {
        var lifetime = TimeSpan.FromMinutes(options.Value.LinkMinutes);
        var expires = clock.GetUtcNow().Add(lifetime);
        return new ImageLinks(
            await store.LinkAsync(ImageRules.FullKey(id), lifetime, ct),
            await store.LinkAsync(ImageRules.ThumbnailKey(id), lifetime, ct),
            expires);
    }

    /** Removes both copies; a failure is logged, not thrown, so a later clean-up can try again. */
    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        try
        {
            await store.DeleteAsync(ImageRules.FullKey(id), ct);
            await store.DeleteAsync(ImageRules.ThumbnailKey(id), ct);
            return true;
        }
        catch (ImageStoreUnavailableException e)
        {
            log.LogWarning(e, "Image store unavailable while deleting image {ImageId}", id);
            return false;
        }
    }
}
