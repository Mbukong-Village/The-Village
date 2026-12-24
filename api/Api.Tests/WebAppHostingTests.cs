using System.Net;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Api.Tests;

// The API serves the built web app (Web/WebAppHosting.cs, DECISIONS.md 8), from a temporary web root here.
[Collection("api")]
public sealed class WebAppHostingTests : IDisposable
{
    private const string IndexHtml = "<!doctype html><html><body><div id=\"root\"></div><script type=\"module\" src=\"/assets/index-abc123.js\"></script></body></html>";
    private readonly string _root = Directory.CreateTempSubdirectory("village-web-").FullName;
    private readonly WebApplicationFactory<Program> _app;

    public WebAppHostingTests(ApiFactory factory)
    {
        File.WriteAllText(Path.Combine(_root, "index.html"), IndexHtml);
        File.WriteAllText(Path.Combine(_root, "favicon.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        Directory.CreateDirectory(Path.Combine(_root, "assets"));
        File.WriteAllText(Path.Combine(_root, "assets", "index-abc123.js"), "console.log(1)");
        _app = factory.WithWebHostBuilder(b => b.UseSetting(WebHostDefaults.WebRootKey, _root));
    }

    public void Dispose()
    {
        _app.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private HttpClient Client() => _app.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static async Task AssertIsIndexAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/html", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal(IndexHtml, await res.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", res.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/"), InlineData("/home"), InlineData("/communities/7e57c0de-0000-4000-8000-000000000001"), InlineData("/videos/upload")]
    public async Task ClientRoutes_GetTheWebApp_NeverCached(string path) => await AssertIsIndexAsync(await Client().GetAsync(path));

    [Fact]
    public async Task HashedAssets_AreCachedForAYear_OtherFilesRevalidated()
    {
        var asset = await Client().GetAsync("/assets/index-abc123.js");
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", asset.Headers.CacheControl?.ToString());
        Assert.Equal("console.log(1)", await asset.Content.ReadAsStringAsync());

        var icon = await Client().GetAsync("/favicon.svg");
        Assert.Equal(HttpStatusCode.OK, icon.StatusCode);
        Assert.Equal("no-cache", icon.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/api/v1/no-such-thing"), InlineData("/api/v2/users/me"), InlineData("/api")]
    public async Task UnknownApiPaths_AreAJson404_NotTheWebApp(string path)
    {
        var res = await Client().GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("<html", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheApiAndHealth_StillAnswer()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client().GetAsync("/api/v1/users/me")).StatusCode);
        var health = await Client().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task MissingFiles_AreA404_NotTheWebApp()
    {
        var res = await Client().GetAsync("/assets/missing-999.js");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/robots.txt")).StatusCode);
    }

    [Fact]
    public async Task OnlyGetAndHead_GetTheWebApp()
    {
        var head = await Client().SendAsync(new HttpRequestMessage(HttpMethod.Head, "/communities"));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        var post = await Client().PostAsync("/communities", new StringContent(""));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, post.StatusCode);
        Assert.DoesNotContain("<html", await post.Content.ReadAsStringAsync());
    }
}

// Without a web root (development with the Vite dev server, and the other tests) nothing extra is served.
[Collection("api")]
public class WebAppHostingWithoutWebRootTests(ApiFactory factory)
{
    [Fact]
    public async Task ClientRoutes_Are404()
    {
        var res = await factory.CreateApiClient().GetAsync("/communities");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}
