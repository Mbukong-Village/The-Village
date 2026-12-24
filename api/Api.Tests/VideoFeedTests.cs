using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Api.Videos;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// GET /feed/videos, "not interested" and blocking a video's creator (SPEC.md Sprint 5, "The video feed").
[Collection("api")]
public class VideoFeedTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private sealed record Viewer(Guid Id, string Email, HttpClient Client);

    private async Task<Viewer> ParentAsync(params Guid[] communities)
    {
        var (id, email) = await t.WriterAccountAsync(Role.Parent);
        foreach (var c in communities) await t.JoinAsync(id, c);
        return new Viewer(id, email, await factory.CookieClientAsync(email));
    }

    // A published video, written straight to the database: upload and review are tested elsewhere.
    private Task<Guid> VideoAsync(Guid community, Guid uploader, DateTimeOffset publishedAt, string title = "Nap tips",
        VideoStatus status = VideoStatus.Published) => t.Db(async db =>
    {
        var v = new Video
        {
            Id = Guid.NewGuid(), UploaderId = uploader, CommunityId = community, ProviderVideoId = Guid.NewGuid().ToString("N"),
            Title = title, Status = status, ContentType = "video/mp4", DeclaredSizeBytes = 1000, CreatedAt = publishedAt,
            UploadExpiresAt = publishedAt, PublishedAt = publishedAt, SubmittedAt = publishedAt, DurationSeconds = 42,
        };
        db.Videos.Add(v);
        await db.SaveChangesAsync();
        return v.Id;
    });

    private static async Task<JsonElement> FeedAsync(HttpClient client, string? cursor = null)
    {
        var res = await client.GetAsync("/api/v1/feed/videos" + (cursor is null ? "" : $"?cursor={Uri.EscapeDataString(cursor)}"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("no-store", res.Headers.CacheControl?.ToString());
        return await res.JsonAsync();
    }

    private static List<Guid> Ids(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("videoId").GetGuid()).ToList();

    [Fact]
    public async Task NothingJoined_SaysSo()
    {
        var p = await ParentAsync();
        var page = await FeedAsync(p.Client);
        Assert.True(page.GetProperty("joinedNothing").GetBoolean());
        Assert.True(page.GetProperty("allCaughtUp").GetBoolean());
        Assert.Empty(Ids(page));
    }

    [Fact]
    public async Task OnlyParents_GetAFeed()
    {
        var (_, email) = await t.WriterAccountAsync(Role.Mentor);
        var mentor = await factory.CookieClientAsync(email);
        Assert.Equal(HttpStatusCode.Forbidden, (await mentor.GetAsync("/api/v1/feed/videos")).StatusCode);
    }

    [Fact]
    public async Task ShowsPublishedVideosFromJoinedCommunities_NewestFirst_WithWhatTheCardNeeds()
    {
        var joined = await t.TopicAsync();
        var other = await t.TopicAsync();
        var creator = await t.WriterAsync(Role.Mentor, displayName: "Coach Sam");
        var p = await ParentAsync(joined);
        var now = DateTimeOffset.UtcNow;
        var older = await VideoAsync(joined, creator, now.AddMinutes(-10));
        var newer = await VideoAsync(joined, creator, now.AddMinutes(-5), title: "Bath time");
        await VideoAsync(other, creator, now.AddMinutes(-1));                                       // not joined
        await VideoAsync(joined, creator, now.AddMinutes(-2), status: VideoStatus.PendingReview);  // not published
        await VideoAsync(joined, p.Id, now.AddMinutes(-3));                                         // my own

        var page = await FeedAsync(p.Client);

        Assert.Equal([newer, older], Ids(page));
        var item = page.GetProperty("items")[0];
        Assert.Equal("Bath time", item.GetProperty("title").GetString());
        Assert.Equal("Coach Sam", item.GetProperty("creatorDisplayName").GetString());
        Assert.False(item.GetProperty("isLiked").GetBoolean());
        Assert.False(string.IsNullOrEmpty(item.GetProperty("playback").GetProperty("url").GetString()));
        Assert.True(page.GetProperty("allCaughtUp").GetBoolean());
        Assert.False(page.GetProperty("joinedNothing").GetBoolean());
        Assert.DoesNotContain("email", page.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PagesOf10_WithoutRepeats_EvenWhenNewVideosArriveBetweenPages()
    {
        var communities = new[] { await t.TopicAsync(), await t.TopicAsync(), await t.TopicAsync(), await t.TopicAsync() };
        var creator = await t.WriterAsync(Role.Mentor);
        var p = await ParentAsync(communities);
        var start = DateTimeOffset.UtcNow.AddHours(-1);
        var all = new List<Guid>();
        for (var i = 0; i < 25; i++) all.Add(await VideoAsync(communities[i % 4], creator, start.AddMinutes(i)));

        var first = await FeedAsync(p.Client);
        await VideoAsync(communities[0], creator, DateTimeOffset.UtcNow);   // arrives after the feed opened
        var second = await FeedAsync(p.Client, first.GetProperty("nextCursor").GetString());
        var third = await FeedAsync(p.Client, second.GetProperty("nextCursor").GetString());

        var seen = Ids(first).Concat(Ids(second)).Concat(Ids(third)).ToList();
        Assert.Equal(10, Ids(first).Count);
        Assert.Equal(5, Ids(third).Count);
        Assert.Equal(all.OrderBy(x => x), seen.OrderBy(x => x));
        Assert.True(third.GetProperty("allCaughtUp").GetBoolean());
        Assert.Equal(JsonValueKind.Null, third.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task NoCommunityHasMoreThan3OfAny10()
    {
        var busy = await t.TopicAsync();
        var quiet = await t.TopicAsync();
        var quieter = await t.TopicAsync();
        var quietest = await t.TopicAsync();
        var creator = await t.WriterAsync(Role.Mentor);
        var p = await ParentAsync(busy, quiet, quieter, quietest);
        var start = DateTimeOffset.UtcNow.AddHours(-2);
        for (var i = 0; i < 10; i++) await VideoAsync(busy, creator, start.AddMinutes(60 + i));
        foreach (var c in new[] { quiet, quieter, quietest })
            for (var i = 0; i < 3; i++) await VideoAsync(c, creator, start.AddMinutes(i));

        var page = await FeedAsync(p.Client);
        var inBusy = await t.Db(db => db.Videos.Where(v => v.CommunityId == busy).Select(v => v.Id).ToListAsync());
        Assert.Equal(3, Ids(page).Count(inBusy.Contains));
    }

    [Fact]
    public async Task LeavesOutSeen_Blocked_ChildSafetyReported_NotInterested_AndArchived()
    {
        var c = await t.TopicAsync();
        var archived = await t.TopicAsync();
        var creator = await t.WriterAsync(Role.Mentor);
        var blockedCreator = await t.WriterAsync(Role.Mentor);
        var p = await ParentAsync(c, archived);
        var now = DateTimeOffset.UtcNow.AddMinutes(-30);
        var keep = await VideoAsync(c, creator, now);
        var seen = await VideoAsync(c, creator, now.AddMinutes(1));
        var blocked = await VideoAsync(c, blockedCreator, now.AddMinutes(2));
        var reported = await VideoAsync(c, creator, now.AddMinutes(3));
        var spamReported = await VideoAsync(c, creator, now.AddMinutes(4));
        var hidden = await VideoAsync(c, creator, now.AddMinutes(5));
        var inArchived = await VideoAsync(archived, creator, now.AddMinutes(6));
        await t.Db(async db =>
        {
            db.VideoViews.Add(new VideoViewRecord { VideoId = seen, UserId = p.Id, ViewedAt = now });
            db.UserBlocks.Add(new UserBlock { BlockerId = blockedCreator, BlockedId = p.Id, CreatedAt = now });
            db.ContentReports.Add(new ContentReport { Id = Guid.NewGuid(), TargetType = ReportTarget.Video, TargetId = reported, Reason = "child_safety", Status = ReportStatus.Open, CreatedAt = now });
            db.ContentReports.Add(new ContentReport { Id = Guid.NewGuid(), TargetType = ReportTarget.Video, TargetId = spamReported, Reason = "spam", Status = ReportStatus.Open, CreatedAt = now });
            await db.SaveChangesAsync();
            await db.Communities.Where(x => x.Id == archived).ExecuteUpdateAsync(u => u.SetProperty(x => x.ArchivedAt, DateTimeOffset.UtcNow));
        });
        Assert.Equal(HttpStatusCode.NoContent, (await p.Client.PostAsync($"/api/v1/videos/{hidden}/not-interested", null)).StatusCode);

        Assert.Equal([spamReported, keep], Ids(await FeedAsync(p.Client)));
    }

    [Fact]
    public async Task NotInterested_CanBeUndone()
    {
        var c = await t.TopicAsync();
        var video = await VideoAsync(c, await t.WriterAsync(Role.Mentor), DateTimeOffset.UtcNow.AddMinutes(-1));
        var p = await ParentAsync(c);

        Assert.Equal(HttpStatusCode.NoContent, (await p.Client.PostAsync($"/api/v1/videos/{video}/not-interested", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await p.Client.PostAsync($"/api/v1/videos/{video}/not-interested", null)).StatusCode);
        Assert.Empty(Ids(await FeedAsync(p.Client)));
        Assert.Equal(HttpStatusCode.NoContent, (await p.Client.DeleteAsync($"/api/v1/videos/{video}/not-interested")).StatusCode);
        Assert.Equal([video], Ids(await FeedAsync(p.Client)));
    }

    [Fact]
    public async Task NotInterested_OnAVideoICantSee_Is404_OrJoinFirst()
    {
        var c = await t.TopicAsync();
        var video = await VideoAsync(c, await t.WriterAsync(Role.Mentor), DateTimeOffset.UtcNow);
        var p = await ParentAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await p.Client.PostAsync($"/api/v1/videos/{Guid.NewGuid()}/not-interested", null)).StatusCode);
        var res = await p.Client.PostAsync($"/api/v1/videos/{video}/not-interested", null);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("NotAMember", (await res.JsonAsync()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task BlockCreator_RemovesTheirVideos_AndCantBlockSelf()
    {
        var c = await t.TopicAsync();
        var (creatorId, creatorEmail) = await t.WriterAccountAsync(Role.Mentor);
        await t.JoinAsync(creatorId, c);
        var a = await VideoAsync(c, creatorId, DateTimeOffset.UtcNow.AddMinutes(-2));
        var b = await VideoAsync(c, creatorId, DateTimeOffset.UtcNow.AddMinutes(-1));
        var p = await ParentAsync(c);
        Assert.Equal(2, Ids(await FeedAsync(p.Client)).Count);

        var res = await p.Client.PostAsync($"/api/v1/videos/{a}/block-creator", null);
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Empty(Ids(await FeedAsync(p.Client)));
        Assert.Equal(HttpStatusCode.NotFound, (await p.Client.GetAsync($"/api/v1/videos/{b}")).StatusCode);

        var creator = await factory.CookieClientAsync(creatorEmail);
        var self = await creator.PostAsync($"/api/v1/videos/{a}/block-creator", null);
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        Assert.Equal("CannotBlockSelf", (await self.JsonAsync()).GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("not-a-cursor")]
    [InlineData("djEuMTIzLjEw")]   // v1.123.10: opened in 1970, far older than 24 hours
    public async Task ABrokenOrOldCursor_Is400(string cursor)
    {
        var p = await ParentAsync(await t.TopicAsync());
        var res = await p.Client.GetAsync($"/api/v1/feed/videos?cursor={cursor}");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("CursorInvalid", (await res.JsonAsync()).GetProperty("title").GetString());
    }

    [Fact]
    public void Cursor_RoundTrips()
    {
        var opened = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Assert.Equal((opened, 20), VideoFeedService.ReadCursor(VideoFeedService.WriteCursor(opened, 20)));
        Assert.Null(VideoFeedService.ReadCursor(VideoFeedService.WriteCursor(opened, 7)));
    }
}
