using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Api.Videos;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// Views, comments and likes on videos, and "someone commented on your video" (SPEC.md Sprint 5,
// "Viewing, editing and deleting; views, comments and likes", and "Web pages on the API", the bell).
[Collection("api")]
public class VideoEngagementTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);
    private FakeVideoProvider Provider => factory.Services.GetRequiredService<FakeVideoProvider>();

    private sealed record Setup(Guid Video, Guid Community, Guid UploaderId, HttpClient Uploader);

    // A published video by a Mentor in a Topic community of its own.
    private async Task<Setup> PublishedAsync(WebApplicationFactory<Program>? app = null)
    {
        var (uploaderId, email) = await t.WriterAccountAsync(Role.Mentor);
        var community = await t.TopicAsync();
        await t.JoinAsync(uploaderId, community);
        var uploader = await ClientAsync(email, app);
        var res = await uploader.PostAsJsonAsync("/api/v1/videos/uploads", new
        {
            communityId = community, title = "Bath time tips", fileName = "clip.mp4", contentType = "video/mp4", sizeBytes = 1000, confirmedRights = true,
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var video = (await res.JsonAsync()).GetProperty("video").GetProperty("id").GetGuid();
        await PublishAsync(video);
        return new Setup(video, community, uploaderId, uploader);
    }

    // Published straight in the database: review is tested elsewhere.
    private Task PublishAsync(Guid video) => t.Db(db => db.Videos.Where(v => v.Id == video).ExecuteUpdateAsync(u => u
        .SetProperty(v => v.Status, VideoStatus.Published).SetProperty(v => v.PublishedAt, DateTimeOffset.UtcNow)
        .SetProperty(v => v.SubmittedAt, DateTimeOffset.UtcNow)));

    private async Task<HttpClient> ClientAsync(string email, WebApplicationFactory<Program>? app = null)
    {
        if (app is null) return await factory.CookieClientAsync(email);
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        (await client.LoginAsync(email, cookies: true)).EnsureSuccessStatusCode();
        return client;
    }

    // Someone who has joined the community and may write there.
    private async Task<(Guid Id, HttpClient Client)> MemberAsync(Guid community, WebApplicationFactory<Program>? app = null)
    {
        var (id, email) = await t.WriterAccountAsync();
        await t.JoinAsync(id, community);
        return (id, await ClientAsync(email, app));
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage res) => (await res.JsonAsync()).GetProperty("title").GetString();

    private static async Task<JsonElement> CommentAsync(HttpClient client, Guid video, string body = "Lovely, thank you", bool confirmed = false)
    {
        var res = await client.PostAsJsonAsync($"/api/v1/videos/{video}/comments", new { body, confirmed });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return await res.JsonAsync();
    }

    private static async Task<JsonElement> VideoAsync(HttpClient client, Guid video) => await (await client.GetAsync($"/api/v1/videos/{video}")).JsonAsync();

    private Task<List<Notification>> CommentedNoticesAsync(Guid userId, Guid video) =>
        t.Db(db => db.Notifications.Where(n => n.UserId == userId && n.VideoId == video && n.Kind == NotificationKind.VideoCommented).ToListAsync());

    // ---- Comments ----

    [Fact]
    public async Task AMember_Comments_AndTheCommentIsListedAndCounted()
    {
        var s = await PublishedAsync();
        var (_, member) = await MemberAsync(s.Community);

        var comment = await CommentAsync(member, s.Video, "Thank you, this helped");
        Assert.Equal("Thank you, this helped", comment.GetProperty("body").GetString());
        Assert.True(comment.GetProperty("isMine").GetBoolean());
        Assert.False(comment.GetProperty("isPending").GetBoolean());

        var page = await (await s.Uploader.GetAsync($"/api/v1/videos/{s.Video}/comments")).JsonAsync();
        var item = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(comment.GetProperty("id").GetGuid(), item.GetProperty("id").GetGuid());
        Assert.False(item.GetProperty("isMine").GetBoolean());
        Assert.Equal(1, (await VideoAsync(s.Uploader, s.Video)).GetProperty("commentCount").GetInt32());
    }

    [Fact]
    public async Task Comments_AreOldestFirst_FiftyAPage()
    {
        var s = await PublishedAsync();
        var (memberId, _) = await MemberAsync(s.Community);
        var start = DateTimeOffset.UtcNow.AddHours(-2);
        await t.Db(async db =>
        {
            for (var i = 0; i < 55; i++)
                db.VideoComments.Add(new VideoComment
                {
                    Id = Guid.NewGuid(), VideoId = s.Video, AuthorId = memberId, Body = $"Comment {i}", Status = ContentStatus.Published, CreatedAt = start.AddMinutes(i),
                });
            await db.SaveChangesAsync();
        });

        var first = await (await s.Uploader.GetAsync($"/api/v1/videos/{s.Video}/comments")).JsonAsync();
        var items = first.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("body").GetString()).ToList();
        Assert.Equal(50, items.Count);
        Assert.Equal("Comment 0", items[0]);
        var cursor = first.GetProperty("nextCursor").GetString();
        var second = await (await s.Uploader.GetAsync($"/api/v1/videos/{s.Video}/comments?cursor={cursor}")).JsonAsync();
        Assert.Equal(["Comment 50", "Comment 51", "Comment 52", "Comment 53", "Comment 54"],
            second.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("body").GetString()).ToArray());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task ANonMember_IsAskedToJoin_ToReadOrWriteComments()
    {
        var s = await PublishedAsync();
        var outsider = await factory.CookieClientAsync((await t.WriterAccountAsync()).Email);
        var name = await t.Db(db => db.Communities.Where(c => c.Id == s.Community).Select(c => c.Name).SingleAsync());

        foreach (var res in new[]
        {
            await outsider.GetAsync($"/api/v1/videos/{s.Video}/comments"),
            await outsider.PostAsJsonAsync($"/api/v1/videos/{s.Video}/comments", new { body = "Hello" }),
            await outsider.PutAsync($"/api/v1/videos/{s.Video}/like", null),
            await outsider.PostAsync($"/api/v1/videos/{s.Video}/view", null),
        })
        {
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            var json = await res.JsonAsync();
            Assert.Equal("NotAMember", json.GetProperty("title").GetString());
            Assert.Equal(name, json.GetProperty("communityName").GetString());
        }
        Assert.Equal(0, await t.Db(db => db.VideoComments.CountAsync(c => c.VideoId == s.Video)));
    }

    [Fact]
    public async Task Screening_RefusesBlockedWords_AsksAboutPersonalDetails_AndHoldsFlaggedComments()
    {
        var s = await PublishedAsync();
        var (_, member) = await MemberAsync(s.Community);

        var blocked = await member.PostAsJsonAsync($"/api/v1/videos/{s.Video}/comments", new { body = "buy followers here" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.StatusCode);
        Assert.Equal("ContentBlocked", await CodeAsync(blocked));

        var personal = await member.PostAsJsonAsync($"/api/v1/videos/{s.Video}/comments", new { body = "Call me on 07700 900123" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, personal.StatusCode);
        var personalJson = await personal.JsonAsync();
        Assert.Equal("PersonalDetailsWarning", personalJson.GetProperty("title").GetString());
        Assert.Contains("PhoneNumber", personalJson.GetProperty("personalDetails").EnumerateArray().Select(d => d.GetString()));
        await CommentAsync(member, s.Video, "Call me on 07700 900123", confirmed: true);

        var held = await CommentAsync(member, s.Video, "Some days I want to hurt myself");
        Assert.True(held.GetProperty("isPending").GetBoolean());
        // Held: only its writer sees it; it isn't counted and the uploader isn't told about it.
        var uploaderSees = (await (await s.Uploader.GetAsync($"/api/v1/videos/{s.Video}/comments")).JsonAsync()).GetProperty("items").GetArrayLength();
        Assert.Equal(1, uploaderSees);
        Assert.Equal(1, (await VideoAsync(s.Uploader, s.Video)).GetProperty("commentCount").GetInt32());

        var empty = await member.PostAsJsonAsync($"/api/v1/videos/{s.Video}/comments", new { body = "   " });
        Assert.Equal("BodyEmpty", await CodeAsync(empty));
        var tooLong = await member.PostAsJsonAsync($"/api/v1/videos/{s.Video}/comments", new { body = new string('a', 1001) });
        Assert.Equal("BodyTooLong", await CodeAsync(tooLong));
    }

    [Fact]
    public async Task OnlyTheWriter_EditsOrDeletesAComment_AndTheCountFollows()
    {
        var s = await PublishedAsync();
        var (_, writer) = await MemberAsync(s.Community);
        var (_, other) = await MemberAsync(s.Community);
        var id = (await CommentAsync(writer, s.Video, "First thought")).GetProperty("id").GetGuid();

        var edited = await writer.PutAsJsonAsync($"/api/v1/video-comments/{id}", new { body = "Second thought" });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        var json = await edited.JsonAsync();
        Assert.Equal("Second thought", json.GetProperty("body").GetString());
        Assert.NotEqual(JsonValueKind.Null, json.GetProperty("editedAt").ValueKind);

        Assert.Equal("NotAuthor", await CodeAsync(await other.PutAsJsonAsync($"/api/v1/video-comments/{id}", new { body = "Mine now" })));
        // The uploader can't delete others' comments either.
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Uploader.DeleteAsync($"/api/v1/video-comments/{id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await writer.DeleteAsync($"/api/v1/video-comments/{id}")).StatusCode);
        Assert.Equal(0, (await VideoAsync(s.Uploader, s.Video)).GetProperty("commentCount").GetInt32());
        Assert.Equal(0, (await (await s.Uploader.GetAsync($"/api/v1/videos/{s.Video}/comments")).JsonAsync()).GetProperty("items").GetArrayLength());
        Assert.Equal("CommentNotFound", await CodeAsync(await writer.DeleteAsync($"/api/v1/video-comments/{id}")));
    }

    [Fact]
    public async Task ABlockedPersonsComments_AreHidden()
    {
        var s = await PublishedAsync();
        var (writerId, writer) = await MemberAsync(s.Community);
        var (readerId, reader) = await MemberAsync(s.Community);
        var id = (await CommentAsync(writer, s.Video)).GetProperty("id").GetGuid();

        await t.Db(async db => { db.UserBlocks.Add(new UserBlock { BlockerId = readerId, BlockedId = writerId, CreatedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync(); });

        Assert.Equal(0, (await (await reader.GetAsync($"/api/v1/videos/{s.Video}/comments")).JsonAsync()).GetProperty("items").GetArrayLength());
        Assert.Equal("CommentNotFound", await CodeAsync(await reader.PutAsync($"/api/v1/video-comments/{id}/like", null)));
    }

    [Fact]
    public async Task Writing_FollowsTheWriterRules()
    {
        var s = await PublishedAsync();
        var (suspendedId, suspended) = await MemberAsync(s.Community);
        await t.Db(db => db.Users.Where(u => u.Id == suspendedId).ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, UserStatus.Suspended)));
        Assert.Equal("AccountSuspended", await CodeAsync(await suspended.PostAsJsonAsync($"/api/v1/videos/{s.Video}/comments", new { body = "Hi" })));
        // Reading still works.
        Assert.Equal(HttpStatusCode.OK, (await suspended.GetAsync($"/api/v1/videos/{s.Video}/comments")).StatusCode);

        var (unverifiedId, unverified) = await MemberAsync(s.Community);
        await t.Db(db => db.Users.Where(u => u.Id == unverifiedId).ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailConfirmed, false)));
        Assert.Equal("EmailUnverified", await CodeAsync(await unverified.PutAsync($"/api/v1/videos/{s.Video}/like", null)));

        // Only a published video takes comments: the uploader's own video waiting for review doesn't.
        await t.Db(db => db.Videos.Where(v => v.Id == s.Video).ExecuteUpdateAsync(u => u.SetProperty(v => v.Status, VideoStatus.PendingReview)));
        var notPublished = await s.Uploader.PostAsJsonAsync($"/api/v1/videos/{s.Video}/comments", new { body = "Hi" });
        Assert.Equal(HttpStatusCode.Conflict, notPublished.StatusCode);
        Assert.Equal("NotPublished", await CodeAsync(notPublished));
    }

    [Fact]
    public async Task TheCommentLimit_IsSharedWithPostComments()
    {
        await using var app = factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:CommentsPerHour", "2"));
        var s = await PublishedAsync(app);
        var (memberId, member) = await MemberAsync(s.Community, app);
        // One comment on a post in the last hour already counts.
        await t.Db(async db =>
        {
            var post = new Post { Id = Guid.NewGuid(), CommunityId = s.Community, AuthorId = memberId, Body = "A post", Status = ContentStatus.Published, CreatedAt = DateTimeOffset.UtcNow };
            db.Posts.Add(post);
            db.PostComments.Add(new PostComment { Id = Guid.NewGuid(), PostId = post.Id, AuthorId = memberId, Body = "A reply", Status = ContentStatus.Published, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });

        await CommentAsync(member, s.Video, "One");
        var limited = await member.PostAsJsonAsync($"/api/v1/videos/{s.Video}/comments", new { body = "Two" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var limitedJson = await limited.JsonAsync();
        Assert.Equal("RateLimited", limitedJson.GetProperty("title").GetString());
        Assert.True(limitedJson.GetProperty("retryAfterSeconds").GetInt32() > 0);
        Assert.NotNull(limited.Headers.RetryAfter);
    }

    // ---- The bell ----

    [Fact]
    public async Task TheUploaderIsTold_OncePerVideo_UntilTheyReadIt()
    {
        var s = await PublishedAsync();
        var (_, first) = await MemberAsync(s.Community);
        var (_, second) = await MemberAsync(s.Community);

        await CommentAsync(first, s.Video);
        await CommentAsync(second, s.Video);
        var notice = Assert.Single(await CommentedNoticesAsync(s.UploaderId, s.Video));

        var bell = await (await s.Uploader.GetAsync("/api/v1/notifications")).JsonAsync();
        Assert.Contains(bell.GetProperty("items").EnumerateArray(), n => n.GetProperty("kind").GetString() == "videoCommented"
            && n.GetProperty("videoId").GetGuid() == s.Video);

        Assert.True((await s.Uploader.PostAsync($"/api/v1/notifications/{notice.Id}/read", null)).IsSuccessStatusCode);
        await CommentAsync(first, s.Video, "One more thing");
        Assert.Equal(2, (await CommentedNoticesAsync(s.UploaderId, s.Video)).Count);
    }

    [Fact]
    public async Task TheUploadersOwnComments_AndHeldComments_TellNobody()
    {
        var s = await PublishedAsync();
        var (_, member) = await MemberAsync(s.Community);
        await CommentAsync(s.Uploader, s.Video, "Thanks for watching");
        await CommentAsync(member, s.Video, "Some days I want to hurt myself");
        Assert.Empty(await CommentedNoticesAsync(s.UploaderId, s.Video));
    }

    [Fact]
    public async Task ManyCommentsAtOnce_StillMakeOneUnreadNotice()
    {
        var s = await PublishedAsync();
        var members = new List<HttpClient>();
        for (var i = 0; i < 6; i++) members.Add((await MemberAsync(s.Community)).Client);

        var results = await Task.WhenAll(members.Select(m => m.PostAsJsonAsync($"/api/v1/videos/{s.Video}/comments", new { body = "Same moment" })));

        Assert.All(results, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Single(await CommentedNoticesAsync(s.UploaderId, s.Video));
        Assert.Equal(6, (await VideoAsync(s.Uploader, s.Video)).GetProperty("commentCount").GetInt32());
    }

    // ---- Likes ----

    [Fact]
    public async Task LikingTwice_CountsOnce_AndUnlikingTwice_IsHarmless()
    {
        var s = await PublishedAsync();
        var (_, member) = await MemberAsync(s.Community);

        await member.PutAsync($"/api/v1/videos/{s.Video}/like", null);
        var twice = await (await member.PutAsync($"/api/v1/videos/{s.Video}/like", null)).JsonAsync();
        Assert.Equal(1, twice.GetProperty("likeCount").GetInt32());
        Assert.True(twice.GetProperty("isLiked").GetBoolean());
        Assert.True((await VideoAsync(member, s.Video)).GetProperty("isLiked").GetBoolean());

        await member.DeleteAsync($"/api/v1/videos/{s.Video}/like");
        var unliked = await (await member.DeleteAsync($"/api/v1/videos/{s.Video}/like")).JsonAsync();
        Assert.Equal(0, unliked.GetProperty("likeCount").GetInt32());
        Assert.False(unliked.GetProperty("isLiked").GetBoolean());
    }

    [Fact]
    public async Task TenLikesAtOnce_FromOnePerson_CountOnce_AndFromFivePeople_CountFive()
    {
        var s = await PublishedAsync();
        var (_, member) = await MemberAsync(s.Community);
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => member.PutAsync($"/api/v1/videos/{s.Video}/like", null)));
        Assert.Equal(1, (await VideoAsync(member, s.Video)).GetProperty("likeCount").GetInt32());

        var others = new List<HttpClient>();
        for (var i = 0; i < 4; i++) others.Add((await MemberAsync(s.Community)).Client);
        await Task.WhenAll(others.Select(o => o.PutAsync($"/api/v1/videos/{s.Video}/like", null)));
        Assert.Equal(5, (await VideoAsync(member, s.Video)).GetProperty("likeCount").GetInt32());
        Assert.Equal(5, await t.Db(db => db.VideoLikes.CountAsync(l => l.VideoId == s.Video)));
    }

    [Fact]
    public async Task CommentLikes_CountOnce_AndHeldCommentsCantBeLiked()
    {
        var s = await PublishedAsync();
        var (_, writer) = await MemberAsync(s.Community);
        var (_, member) = await MemberAsync(s.Community);
        var id = (await CommentAsync(writer, s.Video)).GetProperty("id").GetGuid();

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => member.PutAsync($"/api/v1/video-comments/{id}/like", null)));
        var liked = await (await member.PutAsync($"/api/v1/video-comments/{id}/like", null)).JsonAsync();
        Assert.Equal(1, liked.GetProperty("likeCount").GetInt32());
        var listed = (await (await member.GetAsync($"/api/v1/videos/{s.Video}/comments")).JsonAsync()).GetProperty("items")[0];
        Assert.True(listed.GetProperty("isLiked").GetBoolean());
        Assert.Equal(0, (await (await member.DeleteAsync($"/api/v1/video-comments/{id}/like")).JsonAsync()).GetProperty("likeCount").GetInt32());

        var held = (await CommentAsync(writer, s.Video, "Some days I want to hurt myself")).GetProperty("id").GetGuid();
        Assert.Equal("CommentNotFound", await CodeAsync(await writer.PutAsync($"/api/v1/video-comments/{held}/like", null)));
    }

    // ---- Views ----

    [Fact]
    public async Task AViewCountsOncePerPerson_AndNotForTheUploader()
    {
        var s = await PublishedAsync();
        var (_, member) = await MemberAsync(s.Community);

        Assert.Equal(0, (await (await s.Uploader.PostAsync($"/api/v1/videos/{s.Video}/view", null)).JsonAsync()).GetProperty("viewCount").GetInt32());
        await member.PostAsync($"/api/v1/videos/{s.Video}/view", null);
        var again = await (await member.PostAsync($"/api/v1/videos/{s.Video}/view", null)).JsonAsync();
        Assert.Equal(1, again.GetProperty("viewCount").GetInt32());

        var others = new List<HttpClient>();
        for (var i = 0; i < 4; i++) others.Add((await MemberAsync(s.Community)).Client);
        await Task.WhenAll(others.SelectMany(o => new[] { o.PostAsync($"/api/v1/videos/{s.Video}/view", null), o.PostAsync($"/api/v1/videos/{s.Video}/view", null) }));
        Assert.Equal(5, (await VideoAsync(member, s.Video)).GetProperty("viewCount").GetInt32());
    }

    [Fact]
    public async Task AnUnknownVideo_OrComment_IsNotFound()
    {
        var s = await PublishedAsync();
        var (_, member) = await MemberAsync(s.Community);
        Assert.Equal("VideoNotFound", await CodeAsync(await member.GetAsync($"/api/v1/videos/{Guid.NewGuid()}/comments")));
        Assert.Equal("VideoNotFound", await CodeAsync(await member.PostAsync($"/api/v1/videos/{Guid.NewGuid()}/view", null)));
        Assert.Equal("CommentNotFound", await CodeAsync(await member.PutAsync($"/api/v1/video-comments/{Guid.NewGuid()}/like", null)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateApiClient().GetAsync($"/api/v1/videos/{s.Video}/comments")).StatusCode);
    }
}
