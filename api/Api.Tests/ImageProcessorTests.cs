using Api.Images;
using Api.Tests.Infrastructure;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace Api.Tests;

public class ImageProcessorTests
{
    private static ImageProcessor Processor(Action<ImageSettings>? change = null)
    {
        var settings = new ImageSettings();
        change?.Invoke(settings);
        return new ImageProcessor(Options.Create(settings));
    }

    private static bool Reddish(SKColor c) => c.Red > 180 && c.Blue < 80;
    private static bool Bluish(SKColor c) => c.Blue > 180 && c.Red < 80;

    [Fact]
    public void CameraDetailsAndLocation_AreRemoved_AndThePictureIsTurnedUpright()
    {
        var original = TestImages.JpegWithExif(40, 20, "SECRET-PLACE-51N");
        Assert.True(TestImages.Contains(original, "SECRET-PLACE-51N"));
        Assert.True(TestImages.Contains(original, "Exif"));

        var (image, error) = Processor().Process(original);

        Assert.Null(error);
        foreach (var copy in new[] { image!.Full, image.Thumbnail })
        {
            Assert.False(TestImages.Contains(copy, "SECRET-PLACE-51N"));
            Assert.False(TestImages.Contains(copy, "Exif"));
            Assert.Equal(SKEncodedImageFormat.Jpeg, TestImages.Info(copy).Format);
        }
        // Orientation 6: turned a quarter clockwise, so the red left half is now on top.
        Assert.Equal((20, 40), (image.Width, image.Height));
        Assert.Equal((20, 40, SKEncodedImageFormat.Jpeg), TestImages.Info(image.Full));
        Assert.True(Reddish(TestImages.PixelAt(image.Full, 10, 5)));
        Assert.True(Bluish(TestImages.PixelAt(image.Full, 10, 35)));
    }

    [Fact]
    public void BigPictures_AreMadeSmaller_WithAThumbnail_KeepingTheirShape()
    {
        var (image, error) = Processor().Process(TestImages.Halves(3000, 1500, SKEncodedImageFormat.Png));

        Assert.Null(error);
        Assert.Equal((2048, 1024), (image!.Width, image.Height));
        Assert.Equal((400, 200), (image.ThumbnailWidth, image.ThumbnailHeight));
        Assert.Equal((2048, 1024, SKEncodedImageFormat.Jpeg), TestImages.Info(image.Full));
        Assert.Equal((400, 200, SKEncodedImageFormat.Jpeg), TestImages.Info(image.Thumbnail));
    }

    [Fact]
    public void SmallPictures_KeepTheirSize()
    {
        var (image, _) = Processor().Process(TestImages.Halves(300, 200, SKEncodedImageFormat.Webp));
        Assert.Equal((300, 200, 300, 200), (image!.Width, image.Height, image.ThumbnailWidth, image.ThumbnailHeight));
    }

    [Fact]
    public void SeeThroughParts_BecomeWhite()
    {
        var (image, _) = Processor().Process(TestImages.Halves(40, 40, SKEncodedImageFormat.Png, alpha: 0));
        var pixel = TestImages.PixelAt(image!.Full, 5, 20);
        Assert.True(pixel.Red > 240 && pixel.Green > 240 && pixel.Blue > 240, pixel.ToString());
    }

    [Fact]
    public void Gifs_AreNotTaken_WhateverTheyClaimToBe() =>
        Assert.Equal(ImageError.TypeNotAllowed, Processor().Process(TestImages.Gif).Error);

    [Fact]
    public void AnythingElse_IsNotAPicture() =>
        Assert.Equal(ImageError.NotAnImage, Processor().Process("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray()).Error);

    [Fact]
    public void TooManyPixels_IsRefusedBeforeDecoding() =>
        Assert.Equal(ImageError.TooManyPixels, Processor(s => s.MaxPixels = 100 * 100).Process(TestImages.Halves(101, 100)).Error);

    [Fact]
    public void TooManyBytes_OrNone_AreRefused()
    {
        Assert.Equal(ImageError.ImageTooLarge, Processor(s => s.MaxBytes = 100).Process(TestImages.Halves(50, 50)).Error);
        Assert.Equal(ImageError.ImageEmpty, Processor().Process([]).Error);
    }
}
