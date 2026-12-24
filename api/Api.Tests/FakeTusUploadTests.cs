using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Api.Videos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// The development stand-in for Bunny's tus upload (FakeTusEndpoints): a real file can be uploaded on a
// laptop, only with the headers the API signed, and the video then goes on to wait for review.
[Collection("api")]
public class FakeTusUploadTests(ApiFactory factory)
{
    private const string UploadUrl = "https://localhost/api/v1/dev/tusupload";
    private readonly TestPosting t = new(factory);

    private WebApplicationFactory<Program> WithUploads() => factory.WithWebHostBuilder(b => b
        .UseSetting("Video:FakeUploadUrl", UploadUrl)
        .UseSetting("Video:FakeProcessingSeconds", "0"));

    // An uploader in a Topic community, signed in on the given app; starts an upload and returns its answer.
    private async Task<(HttpClient Client, Guid VideoId, JsonElement Start)> StartAsync(WebApplicationFactory<Program> app, long size = 10)
    {
        var (userId, email) = await t.WriterAccountAsync(Role.Mentor);
        var community = await t.TopicAsync();
        await t.JoinAsync(userId, community);
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true, AllowAutoRedirect = false });
        (await client.LoginAsync(email, cookies: true)).EnsureSuccessStatusCode();
        var res = await client.PostAsJsonAsync("/api/v1/videos/uploads", new
        {
            communityId = community, title = "Bath time", fileName = "clip.mp4", contentType = "video/mp4", sizeBytes = size, confirmedRights = true,
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var json = await res.JsonAsync();
        return (client, json.GetProperty("video").GetProperty("id").GetGuid(), json);
    }

    // A tus request carrying the signed upload headers (as tus-js-client sends them on every request).
    private static HttpRequestMessage Tus(HttpMethod method, string url, JsonElement start, Action<HttpRequestMessage>? more = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("Tus-Resumable", "1.0.0");
        foreach (var h in start.GetProperty("uploadHeaders").EnumerateObject()) req.Headers.Add(h.Name, h.Value.GetString());
        more?.Invoke(req);
        return req;
    }

    private static HttpRequestMessage Patch(string url, JsonElement start, long offset, byte[] bytes) =>
        Tus(HttpMethod.Patch, url, start, r =>
        {
            r.Headers.Add("Upload-Offset", offset.ToString());
            r.Content = new ByteArrayContent(bytes);
            r.Content.Headers.ContentType = new("application/offset+octet-stream");
        });

    private static async Task<string> CreateAsync(HttpClient client, JsonElement start, long length)
    {
        var res = await client.SendAsync(Tus(HttpMethod.Post, UploadUrl, start, r => r.Headers.Add("Upload-Length", length.ToString())));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return res.Headers.Location!.ToString();
    }

    [Fact]
    public async Task UploadsGoToTheStandIn_ThenTheVideoWaitsForReview()
    {
        await using var app = WithUploads();
        var (client, videoId, start) = await StartAsync(app);
        Assert.Equal(UploadUrl, start.GetProperty("uploadUrl").GetString());
        Assert.Equal("tus", start.GetProperty("protocol").GetString());

        var file = await CreateAsync(client, start, 10);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(Patch(file, start, 0, new byte[4]))).StatusCode);

        // A dropped connection: HEAD says how much arrived, and the rest follows from there.
        var head = await client.SendAsync(Tus(HttpMethod.Head, file, start));
        Assert.Equal("4", head.Headers.GetValues("Upload-Offset").Single());
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(Patch(file, start, 0, new byte[6]))).StatusCode);
        var last = await client.SendAsync(Patch(file, start, 4, new byte[6]));
        Assert.Equal("10", last.Headers.GetValues("Upload-Offset").Single());

        // "Finished" from the page: processing, then ready (no wait here) and waiting for a moderator.
        var status = "";
        for (var i = 0; i < 50 && status != "pendingReview"; i++)
        {
            var res = await client.PostAsync($"/api/v1/videos/{videoId}/uploaded", null);
            status = (await res.JsonAsync()).GetProperty("status").GetString()!;
            if (status != "pendingReview") await Task.Delay(50);
        }
        Assert.Equal("pendingReview", status);
    }

    [Fact]
    public async Task WithoutTheSignedHeaders_NothingIsAccepted()
    {
        await using var app = WithUploads();
        var (client, _, start) = await StartAsync(app);
        var providerId = start.GetProperty("uploadHeaders").GetProperty("VideoId").GetString()!;

        var forged = Tus(HttpMethod.Post, UploadUrl, start, r =>
        {
            r.Headers.Remove("AuthorizationSignature");
            r.Headers.Add("AuthorizationSignature", new string('0', 64));
            r.Headers.Add("Upload-Length", "10");
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(forged)).StatusCode);

        // The signature is for one video only: another video's id with it is refused too.
        var other = Tus(HttpMethod.Post, UploadUrl, start, r =>
        {
            r.Headers.Remove("VideoId");
            r.Headers.Add("VideoId", Guid.NewGuid().ToString());
            r.Headers.Add("Upload-Length", "10");
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(other)).StatusCode);

        var file = await CreateAsync(client, start, 10);
        var unsigned = new HttpRequestMessage(HttpMethod.Patch, file) { Content = new ByteArrayContent(new byte[10]) };
        unsigned.Content.Headers.ContentType = new("application/offset+octet-stream");
        unsigned.Headers.Add("Upload-Offset", "0");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(unsigned)).StatusCode);
        Assert.Equal(ProviderState.AwaitingUpload, app.Services.GetRequiredService<FakeVideoProvider>().StateOf(providerId));
    }

    [Fact]
    public async Task MoreThanDeclared_OrOverTheLimit_IsRefused()
    {
        await using var app = WithUploads();
        var (client, _, start) = await StartAsync(app);
        var tooBig = Tus(HttpMethod.Post, UploadUrl, start, r => r.Headers.Add("Upload-Length", (2L * 1024 * 1024 * 1024).ToString()));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.SendAsync(tooBig)).StatusCode);

        var file = await CreateAsync(client, start, 4);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.SendAsync(Patch(file, start, 0, new byte[5]))).StatusCode);
    }

    [Fact]
    public async Task TheWebAppMayReadTheTusAnswers()
    {
        await using var app = WithUploads();
        var (client, _, start) = await StartAsync(app);
        var res = await client.SendAsync(Tus(HttpMethod.Post, UploadUrl, start, r =>
        {
            r.Headers.Add("Upload-Length", "10");
            r.Headers.Add("Origin", ApiFactory.WebOrigin);
        }));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        Assert.Equal(ApiFactory.WebOrigin, res.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("Location", res.Headers.GetValues("Access-Control-Expose-Headers").Single());
        Assert.False(res.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Fact]
    public async Task WithoutTheSetting_ThereIsNoStandIn()
    {
        var (client, _, start) = await StartAsync(factory);
        Assert.Equal($"https://{FakeVideoProvider.Host}/tusupload", start.GetProperty("uploadUrl").GetString());
        var res = await client.SendAsync(Tus(HttpMethod.Post, UploadUrl, start, r => r.Headers.Add("Upload-Length", "10")));
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}
