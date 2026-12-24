using System.Text.RegularExpressions;

namespace Api.Images;

public enum ImageError { TypeNotAllowed, ImageEmpty, ImageTooLarge, NotAnImage, TooManyPixels, StoreUnavailable }

// The picture rules (pure, SPEC.md "Pictures in posts and comments"): what is taken and how big the
// stored copies are. The file's real content decides its type, not its name or the type the browser sent.
public static partial class ImageRules
{
    public static readonly IReadOnlyDictionary<string, string> ContentTypes = new Dictionary<string, string>
    {
        ["image/jpeg"] = "JPEG", ["image/png"] = "PNG", ["image/webp"] = "WebP",
    };

    /** Checks what the browser says before reading the file. */
    public static ImageError? CheckUpload(string? contentType, long length, long maxBytes)
    {
        if (contentType is null || !ContentTypes.ContainsKey(contentType.Trim().ToLowerInvariant())) return ImageError.TypeNotAllowed;
        if (length <= 0) return ImageError.ImageEmpty;
        return length > maxBytes ? ImageError.ImageTooLarge : null;
    }

    /** The size that fits within `side` × `side`, keeping the shape; never enlarged. */
    public static (int Width, int Height) Fit(int width, int height, int side)
    {
        if (width <= side && height <= side) return (width, height);
        var scale = (double)side / Math.Max(width, height);
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    /** Storage keys: 32 hex characters, "-thumb" for the thumbnail. Anything else is refused. */
    public static bool IsKey(string key) => KeyPattern().IsMatch(key);

    public static string FullKey(Guid id) => id.ToString("N");
    public static string ThumbnailKey(Guid id) => id.ToString("N") + "-thumb";

    [GeneratedRegex("^[0-9a-f]{32}(-thumb)?\\z")]
    private static partial Regex KeyPattern();
}
