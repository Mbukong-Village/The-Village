using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Api.Audit;
using Api.Data.Entities;
using Api.Endpoints;
using Api.Tests.Infrastructure;
using Api.Videos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// The video endpoints with the fake provider (SPEC.md Sprint 5): upload, "finished", checking with the
// provider (repeats, concurrent and late checks), visibility, review, playback and deleting.
[Collection("api")]
public class VideoEndpointTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);
    private FakeVideoProvider Provider => factory.Services.GetRequiredService<FakeVideoProvider>();

    // The community the latest uploader joined (CreatorAsync); uploads go there unless a test says otherwise.
    private Guid _community;

    private object UploadBody(
        string title = "Settling a baby at night", string fileName = "clip.mp4", string contentType = "video/mp4",
        long size = 1000, bool rights = true, string? description = null, Guid? communityId = null) =>
        new { communityId = communityId ?? _community, title, description, fileName, contentType, sizeBytes = size, confirmedRights = rights };

    // An uploader who has joined a Topic community of their own.
    private async Task<HttpClient> CreatorAsync(string role = Role.Mentor)
    {
        var (id, email) = await t.WriterAccountAsync(role);
        _community = await t.TopicAsync();
        await t.JoinAsync(id, _community);
        return await factory.CookieClientAsync(email);
    }

    // Someone else who has joined the latest uploader's community, so they can watch its published videos.
    private async Task<(Guid Id, HttpClient Client)> MemberAsync()
    {
        var (id, email) = await t.WriterAccountAsync();
        await t.JoinAsync(id, _community);
        return (id, await factory.CookieClientAsync(email));
    }

    private async Task<HttpClient> AdminAsync() => await factory.CookieClientAsync(await factory.AdminEmailAsync());

    // Starts an upload; returns the video id and the provider's id for it.
    private async Task<(Guid Id, string ProviderId)> StartAsync(HttpClient client, object? body = null)
    {
        var res = await client.PostAsJsonAsync("/api/v1/videos/uploads", body ?? UploadBody());
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var json = await res.JsonAsync();
        Assert.Equal("draft", json.GetProperty("video").GetProperty("status").GetString());
        return (json.GetProperty("video").GetProperty("id").GetGuid(), json.GetProperty("uploadHeaders").GetProperty("VideoId").GetString()!);
    }

    private Task<string> ProviderIdAsync(Guid videoId) => t.Db(db => db.Videos.Where(v => v.Id == videoId).Select(v => v.ProviderVideoId).SingleAsync());

    // The provider finishes with a video (as Bunny would), then the uploader's page checks.
    private async Task FinishAsync(Guid videoId, bool ready = true, VideoFailure? failure = null, double duration = 30, long size = 1000)
    {
        var providerId = await ProviderIdAsync(videoId);
        if (ready) Provider.MarkReady(providerId, duration, size);
        else Provider.MarkFailed(providerId, failure ?? VideoFailure.ProcessingFailed);
        await CheckAsync(videoId);
    }

    // What the uploader's "finished" does: asks the provider and applies what it says.
    private async Task<VideoResult<VideoView>> CheckAsync(Guid videoId)
    {
        var uploader = await t.Db(db => db.Videos.Where(v => v.Id == videoId).Select(v => v.UploaderId).SingleAsync());
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<VideoService>().ConfirmUploadAsync(uploader, videoId);
    }

    private static async Task<JsonElement> GetAsync(HttpClient client, Guid id)
    {
        var res = await client.GetAsync($"/api/v1/videos/{id}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.JsonAsync();
    }

    private static async Task<string?> StatusAsync(HttpClient client, Guid id) => (await GetAsync(client, id)).GetProperty("status").GetString();

    private Task<int> ProcessedEntriesAsync(Guid id) =>
        t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == id && a.Action == AuditActions.VideoProcessed));

    private static async Task<string?> CodeAsync(HttpResponseMessage res) => (await res.JsonAsync()).GetProperty("title").GetString();

    // A video that's been uploaded and processed, waiting for review.
    private async Task<(HttpClient Creator, Guid Id)> PendingVideoAsync()
    {
        var creator = await CreatorAsync();
        var (id, providerId) = await StartAsync(creator);
        Provider.MarkUploaded(providerId);
        await FinishAsync(id);
        Assert.Equal("pendingReview", await StatusAsync(creator, id));
        return (creator, id);
    }

    private static async Task<DateTimeOffset> SubmittedAtAsync(HttpClient moderator, Guid id)
    {
        var queue = await (await moderator.GetAsync("/api/v1/moderation/videos")).JsonAsync();
        var cursor = (string?)null;
        while (true)
        {
            foreach (var item in queue.GetProperty("items").EnumerateArray())
                if (item.GetProperty("id").GetGuid() == id) return item.GetProperty("submittedAt").GetDateTimeOffset();
            cursor = queue.GetProperty("nextCursor").GetString();
            Assert.NotNull(cursor);
            queue = await (await moderator.GetAsync($"/api/v1/moderation/videos?cursor={cursor}")).JsonAsync();
        }
    }

    // ---- The whole journey ----

    [Fact]
    public async Task Upload_Finish_Process_ThenItWaitsForReview()
    {
        var creator = await CreatorAsync();
        var (id, providerId) = await StartAsync(creator);
        Provider.MarkUploaded(providerId);

        var finished = await creator.PostAsync($"/api/v1/videos/{id}/uploaded", null);
        Assert.Equal(HttpStatusCode.OK, finished.StatusCode);
        Assert.Equal("processing", (await finished.JsonAsync()).GetProperty("status").GetString());
        // Saying "finished" again changes nothing.
        Assert.Equal("processing", (await (await creator.PostAsync($"/api/v1/videos/{id}/uploaded", null)).JsonAsync()).GetProperty("status").GetString());

        // The uploader's page keeps checking; once the provider is done, it waits for review.
        Provider.MarkReady(providerId, durationSeconds: 42.5);
        var video = await GetAsync(creator, id);
        Assert.Equal("pendingReview", video.GetProperty("status").GetString());
        Assert.Equal(42.5, video.GetProperty("durationSeconds").GetDouble());
        var thumbnail = new Uri(video.GetProperty("thumbnailUrl").GetString()!);
        Assert.EndsWith($"/{providerId}/thumbnail.jpg", thumbnail.AbsolutePath);
        Assert.True(Provider.IsValidPlayback(thumbnail));
        Assert.True(video.GetProperty("isMine").GetBoolean());
        Assert.False(video.TryGetProperty("providerVideoId", out _));
        // The community's name, for the video page's link.
        var communityName = await t.Db(db => db.Communities.Where(c => c.Id == _community).Select(c => c.Name).SingleAsync());
        Assert.Equal(communityName, video.GetProperty("communityName").GetString());
    }

    [Fact]
    public async Task StartingAnUpload_GivesTheBrowserWhatItNeeds_AndNoSecrets()
    {
        var creator = await CreatorAsync();
        var res = await creator.PostAsJsonAsync("/api/v1/videos/uploads", UploadBody());
        var json = await res.JsonAsync();
        Assert.Equal(["video", "uploadUrl", "protocol", "uploadHeaders", "uploadExpiresAt"], json.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("tus", json.GetProperty("protocol").GetString());
        Assert.Equal(["AuthorizationSignature", "AuthorizationExpire", "VideoId", "LibraryId"],
            json.GetProperty("uploadHeaders").EnumerateObject().Select(p => p.Name).ToArray());
        var fields = json.GetProperty("video").EnumerateObject().Select(p => p.Name).ToHashSet();
        Assert.Equal(["id", "title", "description", "status", "failureCode", "thumbnailUrl", "durationSeconds", "createdAt", "isMine", "rejectionReason", "rejectionCode", "communityId", "publishedAt", "isKidSafe", "author", "likeCount", "commentCount", "viewCount", "isLiked", "editedAt", "reviewedAt", "removalReason", "communityName"], fields);
    }

    // ---- Checking with the provider: repeats, order and races ----

    [Fact]
    public async Task CheckingTwice_ChangesNothingTheSecondTime()
    {
        var (creator, id) = await PendingVideoAsync();
        var before = await t.Db(db => db.Videos.AsNoTracking().SingleAsync(v => v.Id == id));

        Provider.MarkReady(await ProviderIdAsync(id), durationSeconds: 99);
        await CheckAsync(id);
        await GetAsync(creator, id);

        var after = await t.Db(db => db.Videos.AsNoTracking().SingleAsync(v => v.Id == id));
        Assert.Equal(VideoStatus.PendingReview, after.Status);
        Assert.Equal(before.SubmittedAt, after.SubmittedAt);
        Assert.Equal(before.DurationSeconds, after.DurationSeconds);
        Assert.Equal(before.ProcessedAt, after.ProcessedAt);
        Assert.Equal(1, await ProcessedEntriesAsync(id));
    }

    [Fact]
    public async Task ChecksAtTheSameTime_OnlyOneActs()
    {
        var creator = await CreatorAsync();
        var (id, providerId) = await StartAsync(creator);
        Provider.MarkReady(providerId);

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => creator.PostAsync($"/api/v1/videos/{id}/uploaded", null)));

        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal("pendingReview", await StatusAsync(creator, id));
        Assert.Equal(1, await ProcessedEntriesAsync(id));
    }

    [Fact]
    public async Task ALateFailure_AfterReady_ChangesNothing()
    {
        var (creator, id) = await PendingVideoAsync();
        Provider.MarkFailed(await ProviderIdAsync(id), VideoFailure.NotAVideo);
        await CheckAsync(id);
        var video = await GetAsync(creator, id);
        Assert.Equal("pendingReview", video.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, video.GetProperty("failureCode").ValueKind);
    }

    [Fact]
    public async Task AFailure_ShowsTheUploaderWhy()
    {
        var creator = await CreatorAsync();
        var (id, providerId) = await StartAsync(creator);
        Provider.MarkUploaded(providerId);
        await FinishAsync(id, ready: false, failure: VideoFailure.NotAVideo);

        var video = await GetAsync(creator, id);
        Assert.Equal("rejected", video.GetProperty("status").GetString());
        Assert.Equal("NotAVideo", video.GetProperty("failureCode").GetString());
        Assert.False(Provider.Has(providerId));
        // Checking again, with the provider's copy gone, doesn't bring it back.
        await CheckAsync(id);
        Assert.Equal("rejected", await StatusAsync(creator, id));
    }

    [Theory]
    [InlineData(361, 1000, "VideoTooLong")]
    [InlineData(30, 1073741825, "VideoTooLarge")]
    public async Task OverTheLimits_IsRejectedWithTheReason_RemovedFromTheProvider_AndTheUploaderIsTold(double seconds, long size, string code)
    {
        var creator = await CreatorAsync();
        var (id, providerId) = await StartAsync(creator);
        await FinishAsync(id, duration: seconds, size: size);

        var video = await GetAsync(creator, id);
        Assert.Equal("rejected", video.GetProperty("status").GetString());
        Assert.Equal(code, video.GetProperty("failureCode").GetString());
        Assert.Equal(JsonValueKind.Null, video.GetProperty("thumbnailUrl").ValueKind);
        Assert.False(Provider.Has(providerId));
        // Nothing to play, for the uploader or a reviewer; it never reaches the queue.
        Assert.Equal(HttpStatusCode.NotFound, (await creator.GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await AdminAsync()).GetAsync($"/api/v1/moderation/videos/{id}/playback")).StatusCode);
        Assert.Null(await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.SubmittedAt).SingleAsync()));
        // The uploader is told once, even if the provider is asked again.
        await CheckAsync(id);
        var uploader = await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.UploaderId).SingleAsync());
        Assert.Equal([NotificationKind.VideoRejected],
            await t.Db(db => db.Notifications.Where(n => n.UserId == uploader && n.VideoId == id).Select(n => n.Kind).ToListAsync()));
    }

    [Fact]
    public async Task AProviderThatCantBeReached_Is502_AndChangesNothing()
    {
        var creator = await CreatorAsync();
        var (id, providerId) = await StartAsync(creator);
        Provider.MarkReady(providerId);
        Provider.FailNextCall = true;
        var res = await creator.PostAsync($"/api/v1/videos/{id}/uploaded", null);
        Assert.Equal(HttpStatusCode.BadGateway, res.StatusCode);
        Assert.Equal("VideoServiceUnavailable", await CodeAsync(res));
        Assert.Equal(VideoStatus.Draft, await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.Status).SingleAsync()));
    }

    // ---- Uploads that are refused ----

    [Fact]
    public async Task Parents_CanUpload_AndTheirVideoWaitsForReviewLikeAnyOther()
    {
        var (parentId, email) = await t.WriterAccountAsync(Role.Parent);
        _community = await t.TopicAsync();
        await t.JoinAsync(parentId, _community);
        var parent = await factory.CookieClientAsync(email);

        var (id, providerId) = await StartAsync(parent);
        Provider.MarkUploaded(providerId);
        await parent.PostAsync($"/api/v1/videos/{id}/uploaded", null);
        Provider.MarkReady(providerId, durationSeconds: 20);

        Assert.Equal("pendingReview", await StatusAsync(parent, id));
        var (_, member) = await MemberAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"/api/v1/videos/{id}")).StatusCode);
    }

    [Fact]
    public async Task SomeoneWithoutACommunityRole_CantUpload()
    {
        // A Mentor applicant has no role until approved.
        var applicant = await factory.CookieClientAsync(await factory.CreateUserAsync(Role.Mentor));
        var res = await applicant.PostAsJsonAsync("/api/v1/videos/uploads", UploadBody());
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Theory]
    [InlineData("clip.avi", "video/x-msvideo", 1000, true, "A title", "VideoTypeNotAllowed")]
    [InlineData("clip.mp4", "video/mp4", 1073741825, true, "A title", "VideoTooLarge")]
    [InlineData("clip.mp4", "video/mp4", 0, true, "A title", "VideoEmpty")]
    [InlineData("clip.mp4", "video/mp4", 1000, false, "A title", "RightsNotConfirmed")]
    [InlineData("clip.mp4", "video/mp4", 1000, true, "   ", "TitleEmpty")]
    public async Task BadUploads_AreRefused_WithAPlainCode(string name, string type, long size, bool rights, string title, string code)
    {
        var creator = await CreatorAsync(Role.Specialist);
        var res = await creator.PostAsJsonAsync("/api/v1/videos/uploads", UploadBody(title, name, type, size, rights));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(code, await CodeAsync(res));
        Assert.Equal(0, await t.Db(db => db.Videos.CountAsync(v => v.Title == title && v.CreatedAt > DateTimeOffset.UtcNow.AddMinutes(-1) && v.ContentType == type && v.DeclaredSizeBytes == size)));
    }

    [Fact]
    public async Task BlockedWords_AreRefused_AndNeverLogged()
    {
        var creator = await CreatorAsync();
        var title = $"crypto giveaway {Guid.NewGuid():N}";
        var res = await creator.PostAsJsonAsync("/api/v1/videos/uploads", UploadBody(title));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal("ContentBlocked", await CodeAsync(res));
        Assert.DoesNotContain(factory.Logs.Lines, l => l.Contains(title));
    }

    [Fact]
    public async Task FlaggedWords_AreMarkedForTheReviewer()
    {
        var creator = await CreatorAsync();
        var (id, _) = await StartAsync(creator, UploadBody(description: "When I want to end it all"));
        await FinishAsync(id);
        Assert.True(await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.FlaggedByScreening).SingleAsync()));
    }

    [Fact]
    public async Task TheDailyLimit_Is429_WithRetryAfter()
    {
        await using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:VideoUploadsPerDay", "1"));
        var (userId, email) = await t.WriterAccountAsync(Role.Mentor);
        _community = await t.TopicAsync();
        await t.JoinAsync(userId, _community);
        var client = limited.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true, AllowAutoRedirect = false });
        (await client.PostAsJsonAsync("/api/v1/auth/login?useCookies=true", new { email, password = TestApi.Password })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/videos/uploads", UploadBody())).StatusCode);
        var res = await client.PostAsJsonAsync("/api/v1/videos/uploads", UploadBody());
        Assert.Equal(HttpStatusCode.TooManyRequests, res.StatusCode);
        Assert.Equal("RateLimited", await CodeAsync(res));
        Assert.True(res.Headers.RetryAfter?.Delta > TimeSpan.FromHours(23));
    }

    [Fact]
    public async Task FinishedBeforeTheFileArrived_IsUploadNotReceived()
    {
        var creator = await CreatorAsync();
        var (id, _) = await StartAsync(creator);
        var res = await creator.PostAsync($"/api/v1/videos/{id}/uploaded", null);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("UploadNotReceived", await CodeAsync(res));
    }

    // ---- The community and the declaration ----

    [Fact]
    public async Task AVideo_GoesToACommunityTheUploaderHasJoined()
    {
        var creator = await CreatorAsync();
        var (id, _) = await StartAsync(creator);
        Assert.Equal(_community, await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.CommunityId).SingleAsync()));

        var notJoined = await t.TopicAsync();
        var res = await creator.PostAsJsonAsync("/api/v1/videos/uploads", UploadBody(communityId: notJoined));
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("NotAMember", await CodeAsync(res));

        var missing = await creator.PostAsJsonAsync("/api/v1/videos/uploads", UploadBody(communityId: Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("CommunityNotFound", await CodeAsync(missing));
    }

    [Fact]
    public async Task LeavingOrArchivedCommunities_CantBeUploadedTo()
    {
        var creator = await CreatorAsync();
        var userId = await t.Db(db => db.CommunityMemberships.Where(m => m.CommunityId == _community).Select(m => m.UserId).SingleAsync());
        await t.Db(db => db.CommunityMemberships.Where(m => m.CommunityId == _community).ExecuteUpdateAsync(s => s.SetProperty(m => m.LeftAt, DateTimeOffset.UtcNow)));
        Assert.Equal("NotAMember", await CodeAsync(await creator.PostAsJsonAsync("/api/v1/videos/uploads", UploadBody())));

        var archived = await t.TopicAsync();
        await t.JoinAsync(userId, archived);
        await t.Db(db => db.Communities.Where(c => c.Id == archived).ExecuteUpdateAsync(s => s.SetProperty(c => c.ArchivedAt, DateTimeOffset.UtcNow)));
        Assert.Equal("CommunityNotFound", await CodeAsync(await creator.PostAsJsonAsync("/api/v1/videos/uploads", UploadBody(communityId: archived))));
    }

    [Fact]
    public async Task TheRightsDeclaration_IsSavedWithTheVideo()
    {
        var creator = await CreatorAsync();
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        var (id, _) = await StartAsync(creator);
        var declaration = await t.Db(db => db.RightsDeclarations.SingleAsync(d => d.VideoId == id));
        var uploader = await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.UploaderId).SingleAsync());
        Assert.Equal(uploader, declaration.UserId);
        Assert.Equal(RightsDeclaration.CurrentVersion, declaration.DeclarationVersion);
        Assert.InRange(declaration.AcceptedAt, before, DateTimeOffset.UtcNow.AddSeconds(1));

        // Refused uploads save nothing.
        Assert.Equal(HttpStatusCode.BadRequest, (await creator.PostAsJsonAsync("/api/v1/videos/uploads", UploadBody(rights: false))).StatusCode);
        Assert.Equal(1, await t.Db(db => db.RightsDeclarations.CountAsync(d => d.UserId == uploader)));
    }

    // ---- Who sees what ----

    [Fact]
    public async Task OthersSeeAVideo_OnlyOnceItIsPublished()
    {
        var (creator, id) = await PendingVideoAsync();
        var (_, other) = await MemberAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/videos/{id}")).StatusCode);

        var admin = await AdminAsync();
        var seen = await SubmittedAtAsync(admin, id);
        var approved = await admin.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/approve", new { submittedAt = seen });
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal("published", (await approved.JsonAsync()).GetProperty("status").GetString());

        var video = await GetAsync(other, id);
        Assert.Equal("published", video.GetProperty("status").GetString());
        Assert.False(video.GetProperty("isMine").GetBoolean());
    }

    [Fact]
    public async Task MyVideos_ListsMine_NewestFirst()
    {
        var creator = await CreatorAsync();
        var (first, _) = await StartAsync(creator);
        var (second, _) = await StartAsync(creator);
        var items = (await (await creator.GetAsync("/api/v1/videos/mine")).JsonAsync()).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([second, first], items);
    }

    [Fact]
    public async Task Deleting_HidesItAtOnce_AndRemovesItFromTheProvider()
    {
        var creator = await CreatorAsync();
        var (id, providerId) = await StartAsync(creator);
        Provider.MarkUploaded(providerId);

        Assert.Equal(HttpStatusCode.NoContent, (await creator.DeleteAsync($"/api/v1/videos/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await creator.GetAsync($"/api/v1/videos/{id}")).StatusCode);
        Assert.False(Provider.Has(providerId));
        Assert.Equal(VideoError.VideoNotFound, (await CheckAsync(id)).Error);
        Assert.Equal(HttpStatusCode.NotFound, (await creator.DeleteAsync($"/api/v1/videos/{id}")).StatusCode);
    }

    [Fact]
    public async Task SomeoneElsesVideo_CantBeDeleted()
    {
        var (_, id) = await PendingVideoAsync();
        var other = await CreatorAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/v1/videos/{id}")).StatusCode);
    }

    // ---- Review ----

    [Fact]
    public async Task Review_NeedsTheVersionSeen_AndHappensOnce()
    {
        var (creator, id) = await PendingVideoAsync();
        var admin = await AdminAsync();
        var seen = await SubmittedAtAsync(admin, id);

        var stale = await admin.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/approve", new { submittedAt = seen.AddSeconds(-5) });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("ChangedDuringReview", await CodeAsync(stale));

        var rejected = await admin.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/reject", new { submittedAt = seen, reason = "other", note = "Please trim the start." });
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        var again = await admin.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/approve", new { submittedAt = seen });
        Assert.Equal("NotAwaitingReview", await CodeAsync(again));

        var video = await GetAsync(creator, id);
        Assert.Equal("rejected", video.GetProperty("status").GetString());
        Assert.Equal("Please trim the start.", video.GetProperty("rejectionReason").GetString());
        Assert.Equal("other", video.GetProperty("rejectionCode").GetString());
        Assert.Equal(1, await t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == id && a.Action == AuditActions.VideoRejected)));
    }

    [Fact]
    public async Task Review_IsForModerators_AndNeverOfYourOwnVideo()
    {
        var (creator, id) = await PendingVideoAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await creator.GetAsync("/api/v1/moderation/videos")).StatusCode);

        var admin = await AdminAsync();
        var adminId = await t.IdOfAsync(await factory.AdminEmailAsync());
        await t.Db(db => db.Videos.Where(v => v.Id == id).ExecuteUpdateAsync(s => s.SetProperty(v => v.UploaderId, adminId)));
        var seen = await SubmittedAtAsync(admin, id);
        var own = await admin.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/approve", new { submittedAt = seen });
        Assert.Equal(HttpStatusCode.Forbidden, own.StatusCode);
        Assert.Equal("CannotReviewOwn", await CodeAsync(own));
    }

    // ---- Playback ----

    private async Task ApproveAsync(Guid id)
    {
        var admin = await AdminAsync();
        var res = await admin.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/approve", new { submittedAt = await SubmittedAtAsync(admin, id) });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Playback_OfAPublishedVideo_IsASignedAddressThatExpires_AndIsNeverCached()
    {
        var (_, id) = await PendingVideoAsync();
        await ApproveAsync(id);
        var (_, viewer) = await MemberAsync();

        var res = await viewer.GetAsync($"/api/v1/videos/{id}/playback");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True(res.Headers.CacheControl?.NoStore);
        var json = await res.JsonAsync();
        Assert.Equal(["url", "expiresAt", "captions"], json.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(0, json.GetProperty("captions").GetArrayLength());
        var expires = json.GetProperty("expiresAt").GetDateTimeOffset();
        Assert.InRange(expires - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(61));
        var url = new Uri(json.GetProperty("url").GetString()!);
        Assert.EndsWith("/playlist.m3u8", url.AbsolutePath);
        Assert.True(Provider.IsValidPlayback(url));
        Assert.False(Provider.IsValidPlayback(new Uri(url.ToString().Replace("token=", "token=0"))));
    }

    [Fact]
    public async Task Playback_FollowsWhoCanWatch()
    {
        var creator = await CreatorAsync();
        var (id, providerId) = await StartAsync(creator);
        Provider.MarkUploaded(providerId);
        var notReady = await creator.GetAsync($"/api/v1/videos/{id}/playback");
        Assert.Equal(HttpStatusCode.Conflict, notReady.StatusCode);
        Assert.Equal("VideoNotReady", await CodeAsync(notReady));

        await FinishAsync(id);
        var other = await factory.CookieClientAsync((await t.WriterAccountAsync()).Email);
        Assert.Equal(HttpStatusCode.OK, (await creator.GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);
        var hidden = await other.GetAsync($"/api/v1/videos/{id}/playback");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal("VideoNotFound", await CodeAsync(hidden));
        Assert.Equal(HttpStatusCode.OK, (await (await AdminAsync()).GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/videos/{Guid.NewGuid()}/playback")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateApiClient().GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);
    }

    [Fact]
    public async Task Playback_IsRefused_AcrossABlock_AndAfterDeleting()
    {
        var (creator, id) = await PendingVideoAsync();
        await ApproveAsync(id);
        var (otherId, other) = await MemberAsync();
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);

        var creatorId = await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.UploaderId).SingleAsync());
        await t.Db(async db => { db.UserBlocks.Add(new UserBlock { BlockerId = otherId, BlockedId = creatorId, CreatedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await creator.DeleteAsync($"/api/v1/videos/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await creator.GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);
    }

    // ---- Non-members (SPEC.md Sprint 5, "Who can see a video", step 3) ----

    // A published video in a community the reader hasn't joined: 403 NotAMember naming only the community.
    private async Task<(HttpClient Creator, Guid Id, Guid Community, HttpClient Outsider)> PublishedWithOutsiderAsync(string title = "Settling a baby at night")
    {
        var creator = await CreatorAsync();
        var (id, providerId) = await StartAsync(creator, UploadBody(title: title));
        Provider.MarkUploaded(providerId);
        await FinishAsync(id);
        await ApproveAsync(id);
        var outsider = await factory.CookieClientAsync((await t.WriterAccountAsync()).Email);
        return (creator, id, _community, outsider);
    }

    private static readonly string[] ProblemFields = ["type", "title", "status", "detail", "instance", "traceId", "communityId", "communityName"];

    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/playback")]
    [InlineData("POST", "/report")]
    public async Task ANonMember_IsAskedToJoin_AndToldNothingAboutTheVideo(string method, string path)
    {
        var title = "Zq" + Guid.NewGuid().ToString("N")[..10];
        var (_, id, community, outsider) = await PublishedWithOutsiderAsync(title);
        var name = await t.Db(db => db.Communities.Where(c => c.Id == community).Select(c => c.Name).SingleAsync());
        var uploaderName = "Uploader " + Guid.NewGuid().ToString("N")[..8];
        var providerId = await t.Db(async db =>
        {
            var v = await db.Videos.SingleAsync(x => x.Id == id);
            await db.Profiles.Where(p => p.UserId == v.UploaderId).ExecuteUpdateAsync(u => u.SetProperty(p => p.DisplayName, uploaderName));
            return v.ProviderVideoId;
        });

        var res = method == "GET"
            ? await outsider.GetAsync($"/api/v1/videos/{id}{path}")
            : await outsider.PostAsJsonAsync($"/api/v1/videos/{id}{path}", new { reason = "spam" });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        var json = await res.JsonAsync();
        Assert.Equal("NotAMember", json.GetProperty("title").GetString());
        Assert.Equal(community, json.GetProperty("communityId").GetGuid());
        Assert.Equal(name, json.GetProperty("communityName").GetString());
        Assert.All(json.EnumerateObject(), p => Assert.Contains(p.Name, ProblemFields));
        Assert.DoesNotContain(title, body);
        Assert.DoesNotContain(uploaderName, body);
        Assert.DoesNotContain(providerId, body);
        Assert.DoesNotContain(id.ToString(), body.Replace($"/api/v1/videos/{id}", ""));
    }

    [Fact]
    public async Task AfterJoining_TheVideoAndItsPlaybackOpen()
    {
        var (_, id, community, outsider) = await PublishedWithOutsiderAsync();
        var joined = await outsider.PostAsync($"/api/v1/communities/{community}/join", null);
        Assert.Equal(HttpStatusCode.OK, joined.StatusCode);

        Assert.Equal("published", await StatusAsync(outsider, id));
        Assert.Equal(HttpStatusCode.OK, (await outsider.GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);
    }

    [Fact]
    public async Task AnArchivedCommunity_IsNotFound_ForNonMembers_ButStillOpenForMembers()
    {
        var (_, id, community, outsider) = await PublishedWithOutsiderAsync();
        var (_, member) = await MemberAsync();
        await t.Db(db => db.Communities.Where(c => c.Id == community).ExecuteUpdateAsync(u => u.SetProperty(c => c.ArchivedAt, DateTimeOffset.UtcNow)));

        var res = await outsider.GetAsync($"/api/v1/videos/{id}");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Equal("VideoNotFound", await CodeAsync(res));
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync($"/api/v1/videos/{id}")).StatusCode);
    }

    [Fact]
    public async Task TheUploaderAfterLeaving_AndReviewers_StillSeeTheVideo()
    {
        var (creator, id, community, _) = await PublishedWithOutsiderAsync();
        Assert.Equal(HttpStatusCode.OK, (await creator.PostAsync($"/api/v1/communities/{community}/leave", null)).StatusCode);

        Assert.Equal("published", await StatusAsync(creator, id));
        Assert.Equal(HttpStatusCode.OK, (await creator.GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);
        var admin = await AdminAsync();
        Assert.Equal("published", await StatusAsync(admin, id));
    }

    [Fact]
    public async Task ANonMember_StillGetsNotFound_ForAnUnpublishedOrBlockedVideo()
    {
        var (creator, pending) = await PendingVideoAsync();
        var (outsiderId, outsiderEmail) = await t.WriterAccountAsync();
        var outsider = await factory.CookieClientAsync(outsiderEmail);
        Assert.Equal("VideoNotFound", await CodeAsync(await outsider.GetAsync($"/api/v1/videos/{pending}")));

        await ApproveAsync(pending);
        var uploader = await t.Db(db => db.Videos.Where(v => v.Id == pending).Select(v => v.UploaderId).SingleAsync());
        await t.Db(async db => { db.UserBlocks.Add(new UserBlock { BlockerId = uploader, BlockedId = outsiderId, CreatedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync(); });
        var blocked = await outsider.GetAsync($"/api/v1/videos/{pending}");
        Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);
        Assert.DoesNotContain("communityId", await blocked.Content.ReadAsStringAsync());
    }
}
