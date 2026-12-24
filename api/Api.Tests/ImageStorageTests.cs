using System.Net;
using Api.Images;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

[Collection("api")]
public class ImageStorageTests(ApiFactory factory)
{
    private static async Task<T> InScope<T>(IServiceProvider services, Func<ImageService, Task<T>> act)
    {
        using var scope = services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<ImageService>());
    }

    [Fact]
    public async Task APicture_IsKeptAsTwoCleanCopies_UnderItsId()
    {
        var store = factory.Services.GetRequiredService<FakeImageStore>();

        var (image, error) = await InScope(factory.Services, s => s.StoreAsync(TestImages.JpegWithExif(40, 20, "HOME-ADDRESS")));

        Assert.Null(error);
        var full = store.Read(ImageRules.FullKey(image!.Id))!;
        var thumb = store.Read(ImageRules.ThumbnailKey(image.Id))!;
        Assert.False(TestImages.Contains(full, "HOME-ADDRESS"));
        Assert.False(TestImages.Contains(thumb, "HOME-ADDRESS"));
        Assert.Equal((20, 40), (image.Width, image.Height));

        var links = await InScope(factory.Services, s => s.LinksAsync(image.Id));
        Assert.True(store.IsValidLink(links.Full));
        Assert.True(store.IsValidLink(links.Thumbnail));

        Assert.True(await InScope(factory.Services, s => s.DeleteAsync(image.Id)));
        Assert.Null(store.Read(ImageRules.FullKey(image.Id)));
        Assert.Null(store.Read(ImageRules.ThumbnailKey(image.Id)));
        Assert.False(store.IsValidLink(links.Full));
    }

    [Fact]
    public async Task ABrokenPicture_IsNotKept()
    {
        var store = factory.Services.GetRequiredService<FakeImageStore>();
        var before = store.Keys.Count;

        var (image, error) = await InScope(factory.Services, s => s.StoreAsync(TestImages.Gif));

        Assert.Null(image);
        Assert.Equal(ImageError.TypeNotAllowed, error);
        Assert.Equal(before, store.Keys.Count);
    }

    [Fact]
    public async Task WhenStorageIsDown_TheUploadFailsCleanly()
    {
        var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<FakeImageStore>();
            s.AddSingleton(sp => new FakeImageStore(sp.GetRequiredService<TimeProvider>()) { Unavailable = true });
        }));

        var (image, error) = await InScope(app.Services, s => s.StoreAsync(TestImages.Halves(20, 20)));

        Assert.Null(image);
        Assert.Equal(ImageError.StoreUnavailable, error);
    }

    // The Local store (development): files in a folder, served to signed, expiring links.
    private (WebApplicationFactory<Program> App, FakeClock Clock, string Folder) LocalStore()
    {
        var folder = Path.Combine(Path.GetTempPath(), "village-images-" + Guid.NewGuid().ToString("N"));
        var clock = new FakeClock(DateTimeOffset.UtcNow);
        var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Images:Store", "Local");
            b.UseSetting("Images:LocalPath", folder);
            b.UseSetting("Images:PublicBaseUrl", "");
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<TimeProvider>();
                s.AddSingleton<TimeProvider>(clock);
            });
        });
        return (app, clock, folder);
    }

    private static HttpClient Anonymous(WebApplicationFactory<Program> app) =>
        app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    [Fact]
    public async Task LocalLinks_ShowThePicture_WithoutSigningIn_UntilTheyExpire()
    {
        var (app, clock, folder) = LocalStore();
        try
        {
            var (image, _) = await InScope(app.Services, s => s.StoreAsync(TestImages.Halves(60, 30)));
            Assert.True(File.Exists(Path.Combine(folder, ImageRules.FullKey(image!.Id))));
            var links = await InScope(app.Services, s => s.LinksAsync(image.Id));
            Assert.StartsWith("/api/v1/image-files/", links.Full.OriginalString);
            Assert.DoesNotContain(image.Id.ToString("N"), links.Full.OriginalString);
            var client = Anonymous(app);

            var res = await client.GetAsync(links.Thumbnail.OriginalString);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal("image/jpeg", res.Content.Headers.ContentType!.MediaType);
            Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.True(res.Headers.CacheControl!.Private);
            Assert.InRange(res.Headers.CacheControl.MaxAge!.Value.TotalMinutes, 14, 15);
            var served = TestImages.Info(await res.Content.ReadAsByteArrayAsync());
            Assert.Equal((60, 30), (served.Width, served.Height));

            clock.Advance(TimeSpan.FromMinutes(15));
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(links.Full.OriginalString)).StatusCode);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task LocalLinks_ThatAreChangedOrMadeUp_OrForDeletedPictures_ShowNothing()
    {
        var (app, _, folder) = LocalStore();
        try
        {
            var (image, _) = await InScope(app.Services, s => s.StoreAsync(TestImages.Halves(20, 20)));
            var link = (await InScope(app.Services, s => s.LinksAsync(image!.Id))).Full.OriginalString;
            var client = Anonymous(app);
            var token = link[(link.LastIndexOf('/') + 1)..];
            var changed = link[..^token.Length] + (token[5] == 'A' ? token.Remove(5, 1).Insert(5, "B") : token.Remove(5, 1).Insert(5, "A"));

            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(changed)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/image-files/" + image!.Id.ToString("N"))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/image-files/..%2Fappsettings.json")).StatusCode);

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(link)).StatusCode);
            await InScope(app.Services, s => s.DeleteAsync(image.Id));
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(link)).StatusCode);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task TheFileAddress_ShowsNothing_WhenPicturesAreNotKeptLocally()
    {
        // Tests use the Fake store, so even a well-formed token goes nowhere.
        var res = await factory.CreateApiClient().GetAsync("/api/v1/image-files/CfDJ8abc");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}
