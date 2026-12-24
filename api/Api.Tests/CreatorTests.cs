using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Audit;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// Creators (SPEC.md Sprint 5, "Creator profiles and My videos" and "Editing"): GET /creators/{id},
// PUT /me/creator-profile, GET /me/videos and PUT /videos/{id}.
[Collection("api")]
public class CreatorTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private sealed record Creator(Guid Id, string Email, HttpClient Client, Guid Community);

    private async Task<Creator> CreatorAsync()
    {
        var (id, email) = await t.WriterAccountAsync(Role.Mentor, "Creator " + Guid.NewGuid().ToString("N")[..6]);
        var community = await t.TopicAsync();
        await t.JoinAsync(id, community);
        return new Creator(id, email, await factory.CookieClientAsync(email), community);
    }

    private async Task<(Guid Id, HttpClient Client)> ViewerAsync(params Guid[] communities)
    {
        var (id, email) = await t.WriterAccountAsync();
        foreach (var c in communities) await t.JoinAsync(id, c);
        return (id, await factory.CookieClientAsync(email));
    }

    // A video in the given status, straight in the database (uploading and review are tested elsewhere).
    private Task<Guid> VideoAsync(Guid uploader, Guid community, VideoStatus status, string title = "Bath time tips", DateTimeOffset? at = null) => t.Db(async db =>
    {
        var when = at ?? DateTimeOffset.UtcNow;
        var v = new Video
        {
            Id = Guid.NewGuid(), UploaderId = uploader, CommunityId = community, Title = title, Status = status, ContentType = "video/mp4",
            DeclaredSizeBytes = 1000, ProviderVideoId = Guid.NewGuid().ToString(), CreatedAt = when, UploadExpiresAt = when.AddHours(2),
            SubmittedAt = status >= VideoStatus.PendingReview ? when : null,
            PublishedAt = status is VideoStatus.Published or VideoStatus.Removed ? when : null,
        };
        db.Videos.Add(v);
        await db.SaveChangesAsync();
        return v.Id;
    });

    private static async Task<JsonElement> JsonOkAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.JsonAsync();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage res) => (await res.JsonAsync()).GetProperty("title").GetString();

    // ---- GET /creators/{id} ----

    [Fact]
    public async Task AProfile_ShowsOnlyTheNameBioAndVideosInMyCommunities()
    {
        var c = await CreatorAsync();
        var other = await t.TopicAsync();
        await t.JoinAsync(c.Id, other);
        Assert.Equal(HttpStatusCode.OK, (await c.Client.PutAsJsonAsync("/api/v1/me/creator-profile", new { bio = "Sleep tips from a tired dad" })).StatusCode);
        var shared = await VideoAsync(c.Id, c.Community, VideoStatus.Published);
        await VideoAsync(c.Id, other, VideoStatus.Published);
        await VideoAsync(c.Id, c.Community, VideoStatus.PendingReview);
        var (_, viewer) = await ViewerAsync(c.Community);

        var res = await viewer.GetAsync($"/api/v1/creators/{c.Id}");
        var body = await res.Content.ReadAsStringAsync();
        var json = await JsonOkAsync(res);

        Assert.Equal(["userId", "displayName", "bio", "bioStatus", "createdAt", "isMine", "videos"], json.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.StartsWith("Creator ", json.GetProperty("displayName").GetString());
        Assert.Equal("Sleep tips from a tired dad", json.GetProperty("bio").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("bioStatus").ValueKind);
        Assert.False(json.GetProperty("isMine").GetBoolean());
        Assert.Equal([shared], json.GetProperty("videos").GetProperty("items").EnumerateArray().Select(v => v.GetProperty("id").GetGuid()).ToArray());
        Assert.DoesNotContain(c.Email, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(other.ToString(), body);
    }

    [Fact]
    public async Task Videos_AreNewestFirst_TwentyAPage()
    {
        var c = await CreatorAsync();
        var start = DateTimeOffset.UtcNow.AddDays(-1);
        var ids = new List<Guid>();
        for (var i = 0; i < 23; i++) ids.Add(await VideoAsync(c.Id, c.Community, VideoStatus.Published, at: start.AddMinutes(i)));
        var (_, viewer) = await ViewerAsync(c.Community);

        var first = (await JsonOkAsync(await viewer.GetAsync($"/api/v1/creators/{c.Id}"))).GetProperty("videos");
        var page1 = first.GetProperty("items").EnumerateArray().Select(v => v.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(20, page1.Count);
        Assert.Equal(ids[22], page1[0]);
        var cursor = first.GetProperty("nextCursor").GetString();
        var second = (await JsonOkAsync(await viewer.GetAsync($"/api/v1/creators/{c.Id}?cursor={cursor}"))).GetProperty("videos");
        Assert.Equal([ids[2], ids[1], ids[0]], second.GetProperty("items").EnumerateArray().Select(v => v.GetProperty("id").GetGuid()).ToArray());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task ABlockEitherWay_OrSomeoneWhoIsntACreator_IsNotFound()
    {
        var c = await CreatorAsync();
        await VideoAsync(c.Id, c.Community, VideoStatus.Published);
        var (viewerId, viewer) = await ViewerAsync(c.Community);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/v1/creators/{c.Id}")).StatusCode);

        await t.Db(async db => { db.UserBlocks.Add(new UserBlock { BlockerId = c.Id, BlockedId = viewerId, CreatedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync(); });
        var blocked = await viewer.GetAsync($"/api/v1/creators/{c.Id}");
        Assert.Equal(HttpStatusCode.NotFound, blocked.StatusCode);
        Assert.Equal("ProfileNotFound", await CodeAsync(blocked));

        var (parentId, _) = await ViewerAsync();
        Assert.Equal("ProfileNotFound", await CodeAsync(await viewer.GetAsync($"/api/v1/creators/{parentId}")));
        Assert.Equal("ProfileNotFound", await CodeAsync(await viewer.GetAsync($"/api/v1/creators/{Guid.NewGuid()}")));
    }

    // ---- PUT /me/creator-profile ----

    [Fact]
    public async Task AFlaggedBio_IsShownOnlyToTheCreator_AsPending()
    {
        var c = await CreatorAsync();
        await VideoAsync(c.Id, c.Community, VideoStatus.Published);
        var own = await JsonOkAsync(await c.Client.PutAsJsonAsync("/api/v1/me/creator-profile", new { bio = "Some days I want to hurt myself" }));
        Assert.Equal("pending", own.GetProperty("bioStatus").GetString());
        Assert.Equal("Some days I want to hurt myself", own.GetProperty("bio").GetString());
        Assert.True(own.GetProperty("isMine").GetBoolean());

        var (_, viewer) = await ViewerAsync(c.Community);
        Assert.Equal(JsonValueKind.Null, (await JsonOkAsync(await viewer.GetAsync($"/api/v1/creators/{c.Id}"))).GetProperty("bio").ValueKind);

        var fixedBio = await JsonOkAsync(await c.Client.PutAsJsonAsync("/api/v1/me/creator-profile", new { bio = "Sleep and feeding tips" }));
        Assert.Equal("published", fixedBio.GetProperty("bioStatus").GetString());
        Assert.Equal("Sleep and feeding tips", (await JsonOkAsync(await viewer.GetAsync($"/api/v1/creators/{c.Id}"))).GetProperty("bio").GetString());
    }

    [Fact]
    public async Task TheBio_IsScreened_LimitedAndClearedWhenEmpty()
    {
        var c = await CreatorAsync();
        Assert.Equal("ContentBlocked", await CodeAsync(await c.Client.PutAsJsonAsync("/api/v1/me/creator-profile", new { bio = "buy followers now" })));
        var personal = await c.Client.PutAsJsonAsync("/api/v1/me/creator-profile", new { bio = "Email me at dad@example.com" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, personal.StatusCode);
        Assert.Equal("PersonalDetailsWarning", await CodeAsync(personal));
        Assert.Equal(HttpStatusCode.OK, (await c.Client.PutAsJsonAsync("/api/v1/me/creator-profile", new { bio = "Email me at dad@example.com", confirmed = true })).StatusCode);

        var tooLong = await c.Client.PutAsJsonAsync("/api/v1/me/creator-profile", new { bio = new string('a', 201) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal("BioTooLong", await CodeAsync(tooLong));

        var cleared = await JsonOkAsync(await c.Client.PutAsJsonAsync("/api/v1/me/creator-profile", new { bio = "  " }));
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("bio").ValueKind);
        Assert.Null(await t.Db(db => db.CreatorProfiles.Where(p => p.UserId == c.Id).Select(p => p.Bio).SingleAsync()));
    }

    [Fact]
    public async Task OnlyUploaders_WriteABio_AndSavesAtOnceKeepOneRow()
    {
        // Every community role uploads now; someone without one (a Mentor applicant) can't write a bio.
        var applicant = await factory.CookieClientAsync(await factory.CreateUserAsync(Role.Mentor));
        var refused = await applicant.PutAsJsonAsync("/api/v1/me/creator-profile", new { bio = "Hello" });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        var c = await CreatorAsync();
        // A creator with no profile and no videos yet still sees their own (empty) profile.
        Assert.Equal(0, (await JsonOkAsync(await c.Client.GetAsync($"/api/v1/creators/{c.Id}"))).GetProperty("videos").GetProperty("items").GetArrayLength());
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => c.Client.PutAsJsonAsync("/api/v1/me/creator-profile", new { bio = $"Version {i}" })));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, await t.Db(db => db.CreatorProfiles.CountAsync(p => p.UserId == c.Id)));
    }

    // ---- GET /me/videos ----

    [Fact]
    public async Task MyVideos_ListsEveryStatus_WithReviewAndRemovalResults()
    {
        var c = await CreatorAsync();
        var pending = await VideoAsync(c.Id, c.Community, VideoStatus.PendingReview);
        var rejected = await VideoAsync(c.Id, c.Community, VideoStatus.Rejected);
        var removed = await VideoAsync(c.Id, c.Community, VideoStatus.Removed);
        var deleted = await VideoAsync(c.Id, c.Community, VideoStatus.Published);
        var reviewedAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        await t.Db(async db =>
        {
            await db.Videos.Where(v => v.Id == rejected).ExecuteUpdateAsync(u => u.SetProperty(v => v.ReviewedAt, reviewedAt)
                .SetProperty(v => v.RejectionCode, VideoRejectReason.ChildIdentifiable).SetProperty(v => v.RejectionReason, "A child's face is visible"));
            await db.Videos.Where(v => v.Id == deleted).ExecuteUpdateAsync(u => u.SetProperty(v => v.DeletedAt, DateTimeOffset.UtcNow));
            db.VideoRemovals.Add(new VideoRemoval
            {
                Id = Guid.NewGuid(), VideoId = removed, Reason = VideoRejectReason.Unsafe, RemovedAt = DateTimeOffset.UtcNow, UploaderId = c.Id,
                CommunityId = c.Community, Title = "Bath time tips",
            });
            await db.SaveChangesAsync();
        });

        var items = (await JsonOkAsync(await c.Client.GetAsync("/api/v1/me/videos"))).GetProperty("items").EnumerateArray()
            .ToDictionary(v => v.GetProperty("id").GetGuid());
        Assert.Equal([removed, rejected, pending], items.Keys.Where(k => k != deleted).OrderByDescending(k => k == removed).ThenByDescending(k => k == rejected).ToArray());
        Assert.DoesNotContain(deleted, items.Keys);
        Assert.Equal("pendingReview", items[pending].GetProperty("status").GetString());
        Assert.Equal("childIdentifiable", items[rejected].GetProperty("rejectionCode").GetString());
        Assert.Equal("A child's face is visible", items[rejected].GetProperty("rejectionReason").GetString());
        Assert.NotEqual(JsonValueKind.Null, items[rejected].GetProperty("reviewedAt").ValueKind);
        Assert.Equal("unsafe", items[removed].GetProperty("removalReason").GetString());

        // The old name gives the same list.
        Assert.Equal(3, (await JsonOkAsync(await c.Client.GetAsync("/api/v1/videos/mine"))).GetProperty("items").GetArrayLength());
    }

    // ---- PUT /videos/{id} ----

    [Fact]
    public async Task EditingCleanText_KeepsItPublished_AndMarksItEdited()
    {
        var c = await CreatorAsync();
        var id = await VideoAsync(c.Id, c.Community, VideoStatus.Published);

        var edited = await JsonOkAsync(await c.Client.PutAsJsonAsync($"/api/v1/videos/{id}", new { title = "Bath time, take two", description = "Warm water and a song" }));

        Assert.Equal("Bath time, take two", edited.GetProperty("title").GetString());
        Assert.Equal("Warm water and a song", edited.GetProperty("description").GetString());
        Assert.Equal("published", edited.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, edited.GetProperty("editedAt").ValueKind);
        var entry = await t.Db(db => db.AuditLog.SingleAsync(a => a.TargetId == id && a.Action == AuditActions.VideoEdited));
        Assert.DoesNotContain("Bath time", entry.Details);
        Assert.False(JsonDocument.Parse(entry.Details).RootElement.GetProperty("backToReview").GetBoolean());
    }

    [Fact]
    public async Task EditingInFlaggedText_SendsAPublishedVideoBackToReview()
    {
        var c = await CreatorAsync();
        var id = await VideoAsync(c.Id, c.Community, VideoStatus.Published);
        var (_, member) = await ViewerAsync(c.Community);
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync($"/api/v1/videos/{id}")).StatusCode);

        var edited = await JsonOkAsync(await c.Client.PutAsJsonAsync($"/api/v1/videos/{id}", new { title = "Some days I want to hurt myself" }));

        Assert.Equal("pendingReview", edited.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"/api/v1/videos/{id}")).StatusCode);
        Assert.True(await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.FlaggedByScreening).SingleAsync()));
    }

    [Fact]
    public async Task EditingAVideoWaitingForReview_MakesAnOpenReviewStale()
    {
        var c = await CreatorAsync();
        var id = await VideoAsync(c.Id, c.Community, VideoStatus.PendingReview, at: DateTimeOffset.UtcNow.AddMinutes(-10));
        var seen = await t.Db(db => db.Videos.Where(v => v.Id == id).Select(v => v.SubmittedAt!.Value).SingleAsync());

        await JsonOkAsync(await c.Client.PutAsJsonAsync($"/api/v1/videos/{id}", new { title = "A better title" }));

        var admin = await factory.CookieClientAsync(await factory.AdminEmailAsync());
        var stale = await admin.PostAsJsonAsync($"/api/v1/moderation/videos/{id}/approve", new { submittedAt = seen });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("ChangedDuringReview", await CodeAsync(stale));
    }

    [Fact]
    public async Task Editing_IsForTheUploaderOnly_NotWhileRemoved_AndScreened()
    {
        var c = await CreatorAsync();
        var id = await VideoAsync(c.Id, c.Community, VideoStatus.Published);
        var (_, member) = await ViewerAsync(c.Community);

        var someoneElse = await member.PutAsJsonAsync($"/api/v1/videos/{id}", new { title = "Mine now" });
        Assert.Equal(HttpStatusCode.NotFound, someoneElse.StatusCode);
        Assert.Equal("VideoNotFound", await CodeAsync(someoneElse));

        Assert.Equal("TitleEmpty", await CodeAsync(await c.Client.PutAsJsonAsync($"/api/v1/videos/{id}", new { title = " " })));
        Assert.Equal("TitleTooLong", await CodeAsync(await c.Client.PutAsJsonAsync($"/api/v1/videos/{id}", new { title = new string('a', 81) })));
        Assert.Equal("ContentBlocked", await CodeAsync(await c.Client.PutAsJsonAsync($"/api/v1/videos/{id}", new { title = "crypto giveaway" })));
        Assert.Equal("PersonalDetailsWarning", await CodeAsync(await c.Client.PutAsJsonAsync($"/api/v1/videos/{id}", new { title = "Call 07700 900123" })));
        Assert.Equal(HttpStatusCode.OK, (await c.Client.PutAsJsonAsync($"/api/v1/videos/{id}", new { title = "Call 07700 900123", confirmed = true })).StatusCode);

        await t.Db(db => db.Videos.Where(v => v.Id == id).ExecuteUpdateAsync(u => u.SetProperty(v => v.Status, VideoStatus.Removed)));
        var removed = await c.Client.PutAsJsonAsync($"/api/v1/videos/{id}", new { title = "Please put it back" });
        Assert.Equal(HttpStatusCode.Conflict, removed.StatusCode);
        Assert.Equal("VideoRemoved", await CodeAsync(removed));
    }
}
