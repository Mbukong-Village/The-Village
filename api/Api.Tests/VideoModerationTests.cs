using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Audit;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Api.Videos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

// Video moderation and publishing (SPEC.md Sprint 5): the review queue, decisions with their review rows,
// audit entries and notifications, kid-safe, removing and restoring, reports, and the stale-queue alert.
[Collection("api")]
public class VideoModerationTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);
    private FakeVideoProvider Provider => factory.Services.GetRequiredService<FakeVideoProvider>();

    // ---- Helpers ----

    private record Uploader(HttpClient Client, Guid Id, Guid Community);

    // A Mentor who has joined a Topic community of their own.
    private async Task<Uploader> UploaderAsync()
    {
        var (id, email) = await t.WriterAccountAsync(Role.Mentor);
        var community = await t.TopicAsync();
        await t.JoinAsync(id, community);
        return new Uploader(await factory.CookieClientAsync(email), id, community);
    }

    // A Parent who has joined the community: someone who would see its published videos.
    private async Task<(HttpClient Client, Guid Id)> MemberAsync(Guid community)
    {
        var (id, email) = await t.WriterAccountAsync();
        await t.JoinAsync(id, community);
        return (await factory.CookieClientAsync(email), id);
    }

    private async Task<HttpClient> ModeratorAsync()
    {
        var email = await factory.CreateUserAsync(Role.Parent);
        var admin = await AdminAsync();
        (await admin.PutAsJsonAsync($"/api/v1/users/{await t.IdOfAsync(email)}/roles", new[] { Role.Moderator })).EnsureSuccessStatusCode();
        return await factory.CookieClientAsync(email);
    }

    private async Task<HttpClient> AdminAsync() => await factory.CookieClientAsync(await factory.AdminEmailAsync());

    // Starts an upload and, unless told to stop early, lets the provider finish it: it then waits for review.
    private async Task<Guid> VideoAsync(Uploader u, bool process = true, string title = "Settling a baby at night")
    {
        var res = await u.Client.PostAsJsonAsync("/api/v1/videos/uploads", new
        {
            communityId = u.Community, title, fileName = "clip.mp4", contentType = "video/mp4", sizeBytes = 1000, confirmedRights = true,
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var json = await res.JsonAsync();
        var id = json.GetProperty("video").GetProperty("id").GetGuid();
        var providerId = json.GetProperty("uploadHeaders").GetProperty("VideoId").GetString()!;
        Provider.MarkUploaded(providerId);
        Assert.Equal(HttpStatusCode.OK, (await u.Client.PostAsync($"/api/v1/videos/{id}/uploaded", null)).StatusCode);
        if (!process) return id;
        Provider.MarkReady(providerId);
        Assert.Equal("pendingReview", (await (await u.Client.GetAsync($"/api/v1/videos/{id}")).JsonAsync()).GetProperty("status").GetString());
        return id;
    }

    // Every item of a paged moderation list, following the cursor.
    private static async Task<List<JsonElement>> AllAsync(HttpClient client, string path)
    {
        var items = new List<JsonElement>();
        var url = path;
        while (true)
        {
            var res = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var json = await res.JsonAsync();
            items.AddRange(json.GetProperty("items").EnumerateArray().Select(e => e.Clone()));
            if (json.GetProperty("nextCursor").GetString() is not { } cursor) return items;
            url = $"{path}{(path.Contains('?') ? '&' : '?')}cursor={Uri.EscapeDataString(cursor)}";
        }
    }

    private static async Task<JsonElement> QueueItemAsync(HttpClient reviewer, Guid id) =>
        (await AllAsync(reviewer, "/api/v1/moderation/videos")).Single(i => i.GetProperty("id").GetGuid() == id);

    private static async Task<DateTimeOffset> SeenAsync(HttpClient reviewer, Guid id) =>
        (await QueueItemAsync(reviewer, id)).GetProperty("submittedAt").GetDateTimeOffset();

    private static async Task<HttpResponseMessage> ApproveAsync(HttpClient reviewer, Guid id, bool kidSafe = false) =>
        await reviewer.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/approve", new { submittedAt = await SeenAsync(reviewer, id), kidSafe });

    private static async Task<HttpResponseMessage> RejectAsync(HttpClient reviewer, Guid id, string? reason, string? note = null) =>
        await reviewer.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/reject", new { submittedAt = await SeenAsync(reviewer, id), reason, note });

    private async Task<Guid> PublishedAsync(Uploader u)
    {
        var id = await VideoAsync(u);
        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(await AdminAsync(), id)).StatusCode);
        return id;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage res) => (await res.JsonAsync()).GetProperty("title").GetString();

    private static async Task<List<Guid>> CommunityVideoIdsAsync(HttpClient client, Guid community)
    {
        var res = await client.GetAsync($"/api/v1/communities/{community}/videos");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.JsonAsync()).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
    }

    private static async Task<List<Guid>> MineAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/videos/mine")).JsonAsync()).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();

    // Every way another member could come across a video: by id, its playback link, the community's list,
    // their own list, and reporting it. Each must say "no such video" or leave it out.
    private async Task AssertInvisibleAsync(HttpClient other, Guid community, Guid id)
    {
        var get = await other.GetAsync($"/api/v1/videos/{id}");
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal("VideoNotFound", await CodeAsync(get));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);
        Assert.DoesNotContain(id, await CommunityVideoIdsAsync(other, community));
        Assert.DoesNotContain(id, await MineAsync(other));
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/v1/videos/{id}/report", new { reason = "spam" })).StatusCode);
    }

    private async Task AssertVisibleAsync(HttpClient other, Guid community, Guid id)
    {
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync($"/api/v1/videos/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync($"/api/v1/videos/{id}/playback")).StatusCode);
        Assert.Contains(id, await CommunityVideoIdsAsync(other, community));
    }

    private Task<List<Notification>> NotificationsAsync(Guid userId, Guid videoId) =>
        t.Db(db => db.Notifications.Where(n => n.UserId == userId && n.VideoId == videoId).OrderBy(n => n.CreatedAt).ToListAsync());

    // ---- Visibility ----

    [Fact]
    public async Task AnUnapprovedVideo_IsNeverReturned_ByAnyEndpoint_ToAnotherUser()
    {
        var u = await UploaderAsync();
        var (member, _) = await MemberAsync(u.Community);
        var processing = await VideoAsync(u, process: false);
        var waiting = await VideoAsync(u);
        var rejected = await VideoAsync(u);
        Assert.Equal(HttpStatusCode.OK, (await RejectAsync(await AdminAsync(), rejected, "off_topic")).StatusCode);
        var failed = await VideoAsync(u, process: false);
        Provider.MarkFailed(await t.Db(db => db.Videos.Where(v => v.Id == failed).Select(v => v.ProviderVideoId).SingleAsync()), VideoFailure.ProcessingFailed);
        Assert.Equal("rejected", (await (await u.Client.GetAsync($"/api/v1/videos/{failed}")).JsonAsync()).GetProperty("status").GetString());

        foreach (var id in new[] { processing, waiting, rejected, failed })
        {
            await AssertInvisibleAsync(member, u.Community, id);
            // Even a reviewer's community list shows only published videos.
            Assert.DoesNotContain(id, await CommunityVideoIdsAsync(await AdminAsync(), u.Community));
            // The uploader still sees their own.
            Assert.Contains(id, await MineAsync(u.Client));
        }

        // Once approved, it appears for the member.
        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(await AdminAsync(), waiting)).StatusCode);
        await AssertVisibleAsync(member, u.Community, waiting);
    }

    [Fact]
    public async Task CommunityVideos_AreForMembers_NewestPublishedFirst()
    {
        var u = await UploaderAsync();
        var first = await PublishedAsync(u);
        var second = await PublishedAsync(u);
        var (member, _) = await MemberAsync(u.Community);
        Assert.Equal([second, first], await CommunityVideoIdsAsync(member, u.Community));

        var (outsiderId, outsiderEmail) = await t.WriterAccountAsync();
        var outsider = await factory.CookieClientAsync(outsiderEmail);
        var refused = await outsider.GetAsync($"/api/v1/communities/{u.Community}/videos");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("NotAMember", await CodeAsync(refused));
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"/api/v1/communities/{Guid.NewGuid()}/videos")).StatusCode);
    }

    // ---- The queue ----

    [Fact]
    public async Task TheQueue_IsOldestFirst_WithTheUploadersRoles_AndWhetherItIsTheirFirstVideo()
    {
        var u = await UploaderAsync();
        var a = await VideoAsync(u);
        var b = await VideoAsync(u);
        var moderator = await ModeratorAsync();

        var queue = await AllAsync(moderator, "/api/v1/moderation/videos");
        var ids = queue.Select(i => i.GetProperty("id").GetGuid()).ToList();
        Assert.True(ids.IndexOf(a) < ids.IndexOf(b));
        var item = queue.Single(i => i.GetProperty("id").GetGuid() == a);
        Assert.Equal([Role.Mentor], item.GetProperty("uploaderRoles").EnumerateArray().Select(r => r.GetString()).ToArray());
        Assert.True(item.GetProperty("isFirstVideo").GetBoolean());
        Assert.Equal(u.Community, item.GetProperty("communityId").GetGuid());
        Assert.NotNull(item.GetProperty("declaredAt").GetString());
        var submitted = queue.Select(i => i.GetProperty("submittedAt").GetDateTimeOffset()).ToList();
        Assert.Equal(submitted.Order(), submitted);

        // Once one of theirs is published, the next is no longer their first.
        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(moderator, a)).StatusCode);
        Assert.False((await QueueItemAsync(moderator, b)).GetProperty("isFirstVideo").GetBoolean());

        // Members can't see the queue.
        Assert.Equal(HttpStatusCode.Forbidden, (await u.Client.GetAsync("/api/v1/moderation/videos")).StatusCode);
    }

    [Fact]
    public async Task AReviewer_GetsA15MinutePlaybackLink_ThatIsNeverCached()
    {
        var u = await UploaderAsync();
        var id = await VideoAsync(u);
        var moderator = await ModeratorAsync();

        var res = await moderator.GetAsync($"/api/v1/moderation/videos/{id}/playback");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True(res.Headers.CacheControl?.NoStore);
        var json = await res.JsonAsync();
        Assert.InRange(json.GetProperty("expiresAt").GetDateTimeOffset() - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(16));
        Assert.True(Provider.IsValidPlayback(new Uri(json.GetProperty("url").GetString()!)));

        Assert.Equal(HttpStatusCode.Forbidden, (await u.Client.GetAsync($"/api/v1/moderation/videos/{id}/playback")).StatusCode);
        var unprocessed = await VideoAsync(u, process: false);
        Assert.Equal(HttpStatusCode.NotFound, (await moderator.GetAsync($"/api/v1/moderation/videos/{unprocessed}/playback")).StatusCode);
    }

    // ---- Decisions ----

    [Fact]
    public async Task EveryDecision_WritesAReview_AnAuditEntry_AndANotification()
    {
        var u = await UploaderAsync();
        var approved = await VideoAsync(u);
        var rejected = await VideoAsync(u);
        var moderator = await ModeratorAsync();

        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(moderator, approved)).StatusCode);
        var res = await RejectAsync(moderator, rejected, "other", "  The sound cuts out halfway.  ");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("rejected", (await res.JsonAsync()).GetProperty("status").GetString());

        var reviews = await t.Db(db => db.VideoReviews.Where(r => r.VideoId == approved || r.VideoId == rejected).ToListAsync());
        Assert.Equal(VideoReviewDecision.Approved, reviews.Single(r => r.VideoId == approved).Decision);
        var rejection = reviews.Single(r => r.VideoId == rejected);
        Assert.Equal((VideoReviewDecision.Rejected, VideoRejectReason.Other, "The sound cuts out halfway."), (rejection.Decision, rejection.Reason, rejection.Note));
        Assert.Equal(1, await t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == approved && a.Action == AuditActions.VideoApproved)));
        var entry = await t.Db(db => db.AuditLog.SingleAsync(a => a.TargetId == rejected && a.Action == AuditActions.VideoRejected));
        Assert.DoesNotContain("sound", entry.Details);   // the note is in the review row, not the audit log
        Assert.Equal([NotificationKind.VideoApproved], (await NotificationsAsync(u.Id, approved)).Select(n => n.Kind));
        Assert.Equal([NotificationKind.VideoRejected], (await NotificationsAsync(u.Id, rejected)).Select(n => n.Kind));

        // The uploader sees why, and their notifications.
        var video = await (await u.Client.GetAsync($"/api/v1/videos/{rejected}")).JsonAsync();
        Assert.Equal("other", video.GetProperty("rejectionCode").GetString());
        Assert.Equal("The sound cuts out halfway.", video.GetProperty("rejectionReason").GetString());
        var mine = await (await u.Client.GetAsync("/api/v1/notifications")).JsonAsync();
        Assert.Equal(2, mine.GetProperty("unread").GetInt32());
        var kinds = mine.GetProperty("items").EnumerateArray().Select(n => n.GetProperty("kind").GetString()).ToList();
        Assert.Equal(["videoRejected", "videoApproved"], kinds);
        var first = mine.GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await u.Client.PostAsync($"/api/v1/notifications/{first}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await u.Client.PostAsync($"/api/v1/notifications/{first}/read", null)).StatusCode);
        Assert.Equal(1, (await (await u.Client.GetAsync("/api/v1/notifications")).JsonAsync()).GetProperty("unread").GetInt32());
        // Someone else's notification is "not found".
        Assert.Equal(HttpStatusCode.NotFound, (await moderator.PostAsync($"/api/v1/notifications/{first}/read", null)).StatusCode);
    }

    [Theory]
    [InlineData(null, null, "ReasonRequired")]
    [InlineData("rude", null, "ReasonInvalid")]
    [InlineData("3", null, "ReasonInvalid")]
    [InlineData("other", null, "NoteRequired")]
    public async Task Rejecting_NeedsAReasonFromTheList(string? reason, string? note, string code)
    {
        var u = await UploaderAsync();
        var id = await VideoAsync(u);
        var moderator = await ModeratorAsync();

        var res = await RejectAsync(moderator, id, reason, note);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(code, await CodeAsync(res));
        Assert.Equal(VideoStatus.PendingReview, await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.Status).SingleAsync()));
        Assert.False(await t.Db(db => db.VideoReviews.AnyAsync(r => r.VideoId == id)));
    }

    [Theory]
    [InlineData("unsafe", "unsafe")]
    [InlineData("privacy", "privacy")]
    [InlineData("child_identifiable", "childIdentifiable")]
    [InlineData("poor_quality", "poorQuality")]
    [InlineData("off_topic", "offTopic")]
    [InlineData("rights", "rights")]
    public async Task EveryReasonInTheList_CanBeUsed(string reason, string shown)
    {
        var u = await UploaderAsync();
        var id = await VideoAsync(u);
        Assert.Equal(HttpStatusCode.OK, (await RejectAsync(await ModeratorAsync(), id, reason)).StatusCode);
        Assert.Equal(shown, (await (await u.Client.GetAsync($"/api/v1/videos/{id}")).JsonAsync()).GetProperty("rejectionCode").GetString());
    }

    [Fact]
    public async Task AModerator_CannotSetKidSafe_ButAnAdminCan()
    {
        var u = await UploaderAsync();
        var a = await VideoAsync(u);
        var b = await VideoAsync(u);
        var moderator = await ModeratorAsync();

        var refused = await ApproveAsync(moderator, a, kidSafe: true);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("KidSafeAdminOnly", await CodeAsync(refused));
        Assert.Equal(VideoStatus.PendingReview, await t.Db(db => db.Videos.Where(v => v.Id == a).Select(v => v.Status).SingleAsync()));
        Assert.False(await t.Db(db => db.VideoReviews.AnyAsync(r => r.VideoId == a)));

        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(moderator, a)).StatusCode);
        Assert.False(await t.Db(db => db.Videos.Where(v => v.Id == a).Select(v => v.IsKidSafe).SingleAsync()));

        var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(admin, b, kidSafe: true)).StatusCode);
        Assert.True(await t.Db(db => db.VideoReviews.Where(r => r.VideoId == b).Select(r => r.KidSafe).SingleAsync()));
        Assert.True((await (await admin.GetAsync($"/api/v1/videos/{b}")).JsonAsync()).GetProperty("isKidSafe").GetBoolean());
        // Only Admins see the flag.
        var (member, _) = await MemberAsync(u.Community);
        Assert.Equal(JsonValueKind.Null, (await (await member.GetAsync($"/api/v1/videos/{b}")).JsonAsync()).GetProperty("isKidSafe").ValueKind);
    }

    // ---- Removing and restoring ----

    [Fact]
    public async Task ARemovedVideo_DisappearsFromEveryList_AtOnce_AndAnAdminCanRestoreIt()
    {
        var u = await UploaderAsync();
        var id = await PublishedAsync(u);
        var (member, memberId) = await MemberAsync(u.Community);
        await AssertVisibleAsync(member, u.Community, id);
        Assert.Equal(HttpStatusCode.NoContent, (await member.PostAsJsonAsync($"/api/v1/videos/{id}/report", new { reason = "harmful" })).StatusCode);

        var moderator = await ModeratorAsync();
        var bad = await moderator.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/remove", new { reason = "other" });
        Assert.Equal("NoteRequired", await CodeAsync(bad));
        var removed = await moderator.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/remove", new { reason = "unsafe", note = "Shows an unsafe sleep position." });
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal("removed", (await removed.JsonAsync()).GetProperty("status").GetString());

        // Gone for the member, everywhere, with no wait.
        await AssertInvisibleAsync(member, u.Community, id);
        // The uploader sees it was removed; the evidence, audit entry and notification are kept.
        Assert.Equal("removed", (await (await u.Client.GetAsync($"/api/v1/videos/{id}")).JsonAsync()).GetProperty("status").GetString());
        var evidence = await t.Db(db => db.VideoRemovals.SingleAsync(r => r.VideoId == id));
        Assert.Equal((VideoRejectReason.Unsafe, u.Id, "Settling a baby at night", (DateTimeOffset?)null),
            (evidence.Reason, evidence.UploaderId, evidence.Title, evidence.RestoredAt));
        Assert.Equal(1, await t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == id && a.Action == AuditActions.VideoRemoved)));
        Assert.Contains(NotificationKind.VideoRemoved, (await NotificationsAsync(u.Id, id)).Select(n => n.Kind));
        Assert.Equal(ReportStatus.Actioned,
            await t.Db(db => db.ContentReports.Where(r => r.TargetId == id && r.ReporterId == memberId).Select(r => r.Status).SingleAsync()));
        Assert.True(Provider.Has(await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.ProviderVideoId).SingleAsync())));

        // Removing again, or a video that isn't published, is a conflict.
        var again = await moderator.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/remove", new { reason = "unsafe" });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("NotPublished", await CodeAsync(again));

        // Only an Admin restores it; then it's back for the member.
        Assert.Equal(HttpStatusCode.Forbidden, (await moderator.PostAsync($"/api/v1/moderation/videos/{id}/restore", null)).StatusCode);
        var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/v1/moderation/videos/{id}/restore", null)).StatusCode);
        await AssertVisibleAsync(member, u.Community, id);
        Assert.NotNull(await t.Db(db => db.VideoRemovals.Where(r => r.VideoId == id).Select(r => r.RestoredAt).SingleAsync()));
        Assert.Equal(1, await t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == id && a.Action == AuditActions.VideoRestored)));
        Assert.Contains(NotificationKind.VideoRestored, (await NotificationsAsync(u.Id, id)).Select(n => n.Kind));
        var notRemoved = await admin.PostAsync($"/api/v1/moderation/videos/{id}/restore", null);
        Assert.Equal(HttpStatusCode.Conflict, notRemoved.StatusCode);
        Assert.Equal("NotRemoved", await CodeAsync(notRemoved));
    }

    // ---- Reports ----

    [Fact]
    public async Task Reports_AreOncePerPerson_ListedForModerators_AndCanBeDismissed()
    {
        var u = await UploaderAsync();
        var id = await PublishedAsync(u);
        var (member, memberId) = await MemberAsync(u.Community);

        Assert.Equal(HttpStatusCode.NoContent, (await member.PostAsJsonAsync($"/api/v1/videos/{id}/report", new { reason = "spam", note = "Advert" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await member.PostAsJsonAsync($"/api/v1/videos/{id}/report", new { reason = "harmful" })).StatusCode);
        Assert.Equal(1, await t.Db(db => db.ContentReports.CountAsync(r => r.TargetType == ReportTarget.Video && r.TargetId == id)));
        var bad = await member.PostAsJsonAsync($"/api/v1/videos/{id}/report", new { reason = "boring" });
        Assert.Equal("ReasonInvalid", await CodeAsync(bad));
        var own = await u.Client.PostAsJsonAsync($"/api/v1/videos/{id}/report", new { reason = "spam" });
        Assert.Equal(HttpStatusCode.BadRequest, own.StatusCode);
        Assert.Equal("CannotReportOwn", await CodeAsync(own));

        var moderator = await ModeratorAsync();
        var report = (await AllAsync(moderator, "/api/v1/moderation/reports?type=video")).Single(r => r.GetProperty("videoId").GetGuid() == id);
        Assert.Equal(("spam", "Advert", "published"),
            (report.GetProperty("reason").GetString(), report.GetProperty("note").GetString(), report.GetProperty("videoStatus").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await moderator.GetAsync("/api/v1/moderation/reports?type=post")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/v1/moderation/reports?type=video")).StatusCode);

        var reportId = report.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await moderator.PostAsync($"/api/v1/moderation/reports/{reportId}/dismiss", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await moderator.PostAsync($"/api/v1/moderation/reports/{reportId}/dismiss", null)).StatusCode);
        Assert.DoesNotContain(await AllAsync(moderator, "/api/v1/moderation/reports?type=video"), r => r.GetProperty("id").GetGuid() == reportId);
        Assert.Equal(1, await t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == reportId && a.Action == AuditActions.VideoReportDismissed)));
        Assert.Equal(ReportStatus.Dismissed, await t.Db(db => db.ContentReports.Where(r => r.Id == reportId).Select(r => r.Status).SingleAsync()));
        // A dismissed report still counts as their one report.
        Assert.Equal(HttpStatusCode.NoContent, (await member.PostAsJsonAsync($"/api/v1/videos/{id}/report", new { reason = "spam" })).StatusCode);
        Assert.Equal(1, await t.Db(db => db.ContentReports.CountAsync(r => r.TargetId == id && r.ReporterId == memberId)));
    }

    [Fact]
    public async Task ChildSafety_IsAReportReason_KeptAndListedForModerators()
    {
        var u = await UploaderAsync();
        var id = await PublishedAsync(u);
        var (member, memberId) = await MemberAsync(u.Community);

        Assert.Equal(HttpStatusCode.NoContent, (await member.PostAsJsonAsync($"/api/v1/videos/{id}/report", new { reason = "child_safety" })).StatusCode);
        Assert.Equal("child_safety", await t.Db(db => db.ContentReports.Where(r => r.TargetId == id && r.ReporterId == memberId).Select(r => r.Reason).SingleAsync()));
        var report = (await AllAsync(await ModeratorAsync(), "/api/v1/moderation/reports?type=video")).Single(r => r.GetProperty("videoId").GetGuid() == id);
        Assert.Equal("child_safety", report.GetProperty("reason").GetString());
    }

    // ---- The stale-queue alert ----

    [Fact]
    public async Task TheAdmins_AreAlerted_WhenTheOldestVideoHasWaitedOver24Hours_AtMostOnceADay()
    {
        var u = await UploaderAsync();
        await VideoAsync(u);
        // A clock far enough ahead that every waiting video is stale, and past any earlier alert.
        var clock = new FakeClock(DateTimeOffset.UtcNow.AddDays(400));
        using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(clock);
        }));
        var job = app.Services.GetRequiredService<IReviewQueueAlertJob>();

        var first = await job.RunAsync();
        Assert.True(first.Alerted);
        Assert.True(first.AdminsNotified >= 1);
        Assert.True(first.OldestWait > TimeSpan.FromHours(24));
        Assert.False((await job.RunAsync()).Alerted);
        clock.Advance(TimeSpan.FromHours(23));
        Assert.False((await job.RunAsync()).Alerted);
        clock.Advance(TimeSpan.FromHours(1));
        Assert.True((await job.RunAsync()).Alerted);

        var adminId = await t.IdOfAsync(await factory.AdminEmailAsync());
        Assert.True(await t.Db(db => db.Notifications.CountAsync(n => n.UserId == adminId && n.Kind == NotificationKind.ReviewQueueStale)) >= 2);
        Assert.True(await t.Db(db => db.AuditLog.CountAsync(a => a.Action == AuditActions.ReviewQueueStale)) >= 2);
    }

    [Fact]
    public async Task NoAlert_WhileTheOldestVideoIsUnder24Hours()
    {
        var u = await UploaderAsync();
        await VideoAsync(u);
        var oldest = await t.Db(db => db.Videos.Where(v => v.Status == VideoStatus.PendingReview && v.DeletedAt == null).MinAsync(v => v.SubmittedAt));
        var clock = new FakeClock(oldest!.Value.AddHours(23));
        using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(clock);
        }));
        var result = await app.Services.GetRequiredService<IReviewQueueAlertJob>().RunAsync();
        Assert.False(result.Alerted);
        Assert.Equal(0, result.AdminsNotified);
    }
}
