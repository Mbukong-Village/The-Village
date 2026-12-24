using System.Net;
using System.Net.Http.Json;
using Api.Audit;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Api.Videos;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

// The provider's signed "encoding finished" callback, POST /webhooks/video (SPEC.md Sprint 5).
[Collection("api")]
public class VideoCallbackTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);
    private FakeVideoProvider Provider => factory.Services.GetRequiredService<FakeVideoProvider>();

    // A video whose file has reached the provider; the browser never said "finished" (still Draft).
    private async Task<(Guid Id, string ProviderId)> DraftAsync()
    {
        var (userId, email) = await t.WriterAccountAsync(Role.Mentor);
        var community = await t.TopicAsync();
        await t.JoinAsync(userId, community);
        var client = await factory.CookieClientAsync(email);
        var res = await client.PostAsJsonAsync("/api/v1/videos/uploads", new
        {
            communityId = community, title = "Bath time", fileName = "clip.mp4", contentType = "video/mp4", sizeBytes = 1000, confirmedRights = true,
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var json = await res.JsonAsync();
        var providerId = json.GetProperty("uploadHeaders").GetProperty("VideoId").GetString()!;
        Provider.MarkUploaded(providerId);
        return (json.GetProperty("video").GetProperty("id").GetGuid(), providerId);
    }

    // ---- The daily cleanup ----

    // Runs the cleanup at a later time, against the same fake provider as the rest of the tests. Other
    // tests' unfinished videos are swept too; it runs until this video is handled (oldest first, 200 a run).
    private async Task<VideoCleanupResult> CleanupLaterAsync(TimeSpan later, Guid id)
    {
        var clock = new FakeClock(DateTimeOffset.UtcNow + later);
        var provider = Provider;
        using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(clock);
            s.RemoveAll<FakeVideoProvider>();
            s.AddSingleton(provider);
        }));
        var job = app.Services.GetRequiredService<IVideoCleanupJob>();
        VideoCleanupResult result;
        var runs = 0;
        do result = await job.RunAsync();
        while (++runs < 10 && await t.Db(db => db.Videos.AnyAsync(v => v.Id == id
            && (v.Status == VideoStatus.Draft || v.Status == VideoStatus.Uploaded || v.Status == VideoStatus.Processing || ((v.FailureCode != null || v.DeletedAt != null) && v.ProviderDeletedAt == null)))));
        return result;
    }

    private Task<Video> RowAsync(Guid id) => t.Db(db => db.Videos.AsNoTracking().SingleAsync(v => v.Id == id));

    [Fact]
    public async Task AStuckUpload_IsMarkedFailed_RemovedFromTheProvider_AndTheUploaderIsTold_Once()
    {
        var (id, providerId) = await DraftAsync();   // the file arrived; the provider never finishes

        await CleanupLaterAsync(TimeSpan.FromMinutes(110), id);
        Assert.Equal(VideoStatus.Draft, await StatusAsync(id));                  // not yet: under 2 hours

        await CleanupLaterAsync(TimeSpan.FromHours(3), id);
        var row = await RowAsync(id);
        Assert.Equal((VideoStatus.Failed, VideoFailure.UploadExpired), (row.Status, row.FailureCode));
        Assert.NotNull(row.ProviderDeletedAt);
        Assert.False(Provider.Has(providerId));
        Assert.Equal([NotificationKind.VideoFailed],
            await t.Db(db => db.Notifications.Where(n => n.VideoId == id).Select(n => n.Kind).ToListAsync()));

        await CleanupLaterAsync(TimeSpan.FromHours(30), id);
        Assert.Equal(1, await t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == id && a.Action == AuditActions.VideoTimedOut)));
        Assert.Equal(1, await t.Db(db => db.Notifications.CountAsync(n => n.VideoId == id)));
    }

    [Fact]
    public async Task StuckInProcessing_IsProcessingTimedOut()
    {
        var (id, _) = await DraftAsync();
        await t.Db(db => db.Videos.Where(v => v.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(v => v.Status, VideoStatus.Processing).SetProperty(v => v.UploadedAt, DateTimeOffset.UtcNow)));
        await CleanupLaterAsync(TimeSpan.FromHours(3), id);
        Assert.Equal((VideoStatus.Failed, VideoFailure.ProcessingTimedOut), ((await RowAsync(id)).Status, (await RowAsync(id)).FailureCode));
    }

    [Fact]
    public async Task AMissedCallback_IsCaughtUp_NotFailed()
    {
        var (id, providerId) = await DraftAsync();
        Provider.MarkReady(providerId);
        await CleanupLaterAsync(TimeSpan.FromHours(3), id);
        Assert.Equal(VideoStatus.PendingReview, await StatusAsync(id));
        Assert.True(Provider.Has(providerId));
    }

    [Fact]
    public async Task AProviderRemovalThatFailed_IsRetried()
    {
        var (id, providerId) = await DraftAsync();
        var uploader = await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.UploaderId).SingleAsync());
        var client = await factory.CookieClientAsync((await t.Db(db => db.Users.Where(u => u.Id == uploader).Select(u => u.Email).SingleAsync()))!);

        Provider.FailNextCall = true;
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/videos/{id}")).StatusCode);
        Assert.True(Provider.Has(providerId));
        Assert.Null((await RowAsync(id)).ProviderDeletedAt);

        await CleanupLaterAsync(TimeSpan.FromMinutes(1), id);
        Assert.False(Provider.Has(providerId));
        Assert.NotNull((await RowAsync(id)).ProviderDeletedAt);
    }

    private Task<HttpResponseMessage> SendAsync(byte[] body, IReadOnlyDictionary<string, string> headers)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new("application/json");
        foreach (var (name, value) in headers) content.Headers.TryAddWithoutValidation(name, value);
        return factory.CreateApiClient().PostAsync("/api/v1/webhooks/video", content);
    }

    private Task<VideoStatus> StatusAsync(Guid id) => t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.Status).SingleAsync());

    [Fact]
    public async Task ASignedFinishedCallback_SendsTheVideoToReview_Once()
    {
        var (id, providerId) = await DraftAsync();
        Provider.MarkReady(providerId);
        var (body, headers) = Provider.SignedCallback(providerId, status: 3);

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(body, headers)).StatusCode);
        Assert.Equal(VideoStatus.PendingReview, await StatusAsync(id));
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(body, headers)).StatusCode);
        Assert.Equal(1, await t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == id && a.Action == AuditActions.VideoProcessed)));
    }

    [Fact]
    public async Task AnUnsignedOrWronglySignedCallback_Is401_AndChangesNothing()
    {
        var (id, providerId) = await DraftAsync();
        Provider.MarkReady(providerId);
        var (body, headers) = Provider.SignedCallback(providerId, status: 3);

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(body, new Dictionary<string, string>())).StatusCode);
        var tampered = headers.ToDictionary(h => h.Key, h => h.Value);
        tampered[BunnyWebhook.SignatureHeader] = new string('0', 64);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(body, tampered)).StatusCode);
        Assert.Equal(VideoStatus.Draft, await StatusAsync(id));
    }
}
