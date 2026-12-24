using System.Text;
using SkiaSharp;

namespace Api.Tests.Infrastructure;

// Pictures made in the test: plain colors so tests can tell which way up they came out.
public static class TestImages
{
    /** Left half red, right half blue. */
    public static byte[] Halves(int width, int height, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg, int alpha = 255)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                bitmap.SetPixel(x, y, x < width / 2 ? new SKColor(255, 0, 0, (byte)alpha) : new SKColor(0, 0, 255, (byte)alpha));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 95);
        return data.ToArray();
    }

    /**
     * A JPEG with a camera block (EXIF) saying "turn 90° clockwise to view" (orientation 6), a description
     * holding `secret`, and a GPS block (latitude 51° N) also tagged with `secret`.
     */
    public static byte[] JpegWithExif(int width, int height, string secret)
    {
        var jpeg = Halves(width, height);
        var tiff = new List<byte>();
        void U16(int v) { tiff.Add((byte)(v >> 8)); tiff.Add((byte)v); }
        void U32(int v) { U16(v >> 16); U16(v & 0xFFFF); }
        var text = Encoding.ASCII.GetBytes(secret + "\0");

        // Header (big-endian), IFD0 at 8 with 3 entries: 2 + 3*12 + 4 = 42 bytes → data from 50.
        tiff.AddRange("MM"u8.ToArray()); U16(42); U32(8);
        var descOffset = 50;
        var gpsOffset = descOffset + text.Length;
        U16(3);
        U16(0x010E); U16(2); U32(text.Length); U32(descOffset);  // ImageDescription
        U16(0x0112); U16(3); U32(1); U16(6); U16(0);              // Orientation = 6
        U16(0x8825); U16(4); U32(1); U32(gpsOffset);              // GPS IFD pointer
        U32(0);
        tiff.AddRange(text);
        // GPS IFD: 2 entries → 2 + 24 + 4 = 30 bytes, then the rational and the text.
        var gpsData = gpsOffset + 30;
        U16(2);
        U16(0x0001); U16(2); U32(2); tiff.AddRange("N\0"u8.ToArray()); U16(0); // GPSLatitudeRef "N"
        U16(0x001B); U16(7); U32(text.Length); U32(gpsData + 0);              // GPSProcessingMethod = secret
        U32(0);
        tiff.AddRange(text);

        var payload = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
        var length = payload.Length + 2;
        var app1 = new byte[] { 0xFF, 0xE1, (byte)(length >> 8), (byte)length }.Concat(payload);
        // After the SOI marker (FF D8).
        return jpeg.Take(2).Concat(app1).Concat(jpeg.Skip(2)).ToArray();
    }

    /** The smallest GIF: 1×1, one color. */
    public static readonly byte[] Gif = Convert.FromBase64String("R0lGODlhAQABAIAAAP///wAAACH5BAEAAAAALAAAAAABAAEAAAICRAEAOw==");

    public static bool Contains(byte[] haystack, string text) =>
        haystack.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    public static SKColor PixelAt(byte[] encoded, int x, int y)
    {
        using var bitmap = SKBitmap.Decode(encoded);
        return bitmap.GetPixel(x, y);
    }

    public static (int Width, int Height, SKEncodedImageFormat Format) Info(byte[] encoded)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(encoded));
        return (codec.Info.Width, codec.Info.Height, codec.EncodedFormat);
    }
}
