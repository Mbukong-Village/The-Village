using Api.Images;

namespace Api.Tests;

public class ImageRulesTests
{
    [Theory]
    [InlineData("image/jpeg", 50, null)]
    [InlineData("IMAGE/PNG", 50, null)]
    [InlineData("image/webp", 10, null)]
    [InlineData("image/gif", 1000, ImageError.TypeNotAllowed)]
    [InlineData("image/heic", 1000, ImageError.TypeNotAllowed)]
    [InlineData(null, 1000, ImageError.TypeNotAllowed)]
    [InlineData("image/jpeg", 0, ImageError.ImageEmpty)]
    [InlineData("image/jpeg", 101, ImageError.ImageTooLarge)]
    [InlineData("image/jpeg", 100, null)]
    public void CheckUpload(string? type, long length, ImageError? expected) =>
        Assert.Equal(expected, ImageRules.CheckUpload(type, length, maxBytes: 100));

    [Theory]
    [InlineData(800, 600, 2048, 800, 600)]     // never enlarged
    [InlineData(4000, 3000, 2048, 2048, 1536)]
    [InlineData(3000, 4000, 400, 300, 400)]
    [InlineData(10000, 1, 400, 400, 1)]        // never 0 pixels
    public void Fit(int w, int h, int side, int ew, int eh) =>
        Assert.Equal((ew, eh), ImageRules.Fit(w, h, side));

    [Fact]
    public void Keys_AreTheIdAndItsThumbnail_AndNothingElseIsAKey()
    {
        var id = Guid.NewGuid();
        Assert.True(ImageRules.IsKey(ImageRules.FullKey(id)));
        Assert.True(ImageRules.IsKey(ImageRules.ThumbnailKey(id)));
        Assert.False(ImageRules.IsKey("../" + ImageRules.FullKey(id)));
        Assert.False(ImageRules.IsKey(ImageRules.FullKey(id).ToUpperInvariant()));
        Assert.False(ImageRules.IsKey(ImageRules.FullKey(id) + "\n"));
        Assert.False(ImageRules.IsKey(ImageRules.FullKey(id) + "-big"));
        Assert.False(ImageRules.IsKey(""));
    }
}
