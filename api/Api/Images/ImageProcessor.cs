using SkiaSharp;

namespace Api.Images;

public record ProcessedImage(byte[] Full, int Width, int Height, byte[] Thumbnail, int ThumbnailWidth, int ThumbnailHeight);

/*
 * Makes the stored copies of a picture (SPEC.md "Pictures in posts and comments"):
 * - the real format must be JPEG, PNG or WebP, and at most MaxPixels, checked from the header before decoding;
 * - turned upright from the camera's orientation tag, then re-encoded as JPEG, which drops every hidden
 *   detail (location, camera, date, comments); transparency is laid on white;
 * - a copy at most MaxSide on its longer side and a thumbnail at most ThumbnailSide.
 */
public class ImageProcessor(Microsoft.Extensions.Options.IOptions<ImageSettings> options)
{
    private static readonly HashSet<SKEncodedImageFormat> Allowed = [SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Png, SKEncodedImageFormat.Webp];

    public (ProcessedImage? Image, ImageError? Error) Process(byte[] data)
    {
        var settings = options.Value;
        if (data.Length == 0) return (null, ImageError.ImageEmpty);
        if (data.Length > settings.MaxBytes) return (null, ImageError.ImageTooLarge);

        using var stream = new SKMemoryStream(data);
        using var codec = SKCodec.Create(stream);
        if (codec is null) return (null, ImageError.NotAnImage);
        if (!Allowed.Contains(codec.EncodedFormat)) return (null, ImageError.TypeNotAllowed);
        if ((long)codec.Info.Width * codec.Info.Height > settings.MaxPixels) return (null, ImageError.TooManyPixels);

        using var decoded = SKBitmap.Decode(codec, codec.Info.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Premul));
        if (decoded is null) return (null, ImageError.NotAnImage);
        using var upright = Upright(decoded, codec.EncodedOrigin);

        var (w, h) = ImageRules.Fit(upright.Width, upright.Height, settings.MaxSide);
        var (tw, th) = ImageRules.Fit(upright.Width, upright.Height, settings.ThumbnailSide);
        var full = Jpeg(upright, w, h, settings.JpegQuality);
        var thumb = Jpeg(upright, tw, th, settings.JpegQuality);
        return (new ProcessedImage(full, w, h, thumb, tw, th), null);
    }

    // Draws the picture the way the camera meant it to be seen.
    private static SKBitmap Upright(SKBitmap source, SKEncodedOrigin origin)
    {
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(result);
        float w = source.Width, h = source.Height;
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Scale(-1, 1); canvas.Translate(-w, 0); break;
            case SKEncodedOrigin.BottomRight: canvas.RotateDegrees(180); canvas.Translate(-w, -h); break;
            case SKEncodedOrigin.BottomLeft: canvas.Scale(1, -1); canvas.Translate(0, -h); break;
            case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(h, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(h, w); canvas.RotateDegrees(90); canvas.Scale(-1, 1); canvas.Translate(-w, 0); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, w); canvas.RotateDegrees(-90); break;
        }
        using (var image = SKImage.FromBitmap(source)) canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default);
        return result;
    }

    private static byte[] Jpeg(SKBitmap source, int width, int height, int quality)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, new SKRect(0, 0, width, height), new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, quality);
        return encoded.ToArray();
    }
}
