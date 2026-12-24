using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Data.Entities;
using Api.Images;
using Api.Posting;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// Pictures in posts and comments (SPEC.md "Pictures in posts and comments"): upload, attach with the
// declaration, review by a Moderator, reports, and removal when deleted or never used.
[Collection("api")]
public class PostPictureTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);
    private FakeImageStore Store => factory.Services.GetRequiredService<FakeImageStore>();

    private record Member(Guid Id, HttpClient Client);

    private async Task<Member> MemberAsync(Guid community)
    {
        var (id, email) = await t.WriterAccountAsync();
        await t.JoinAsync(id, community);
        return new Member(id, await factory.CookieClientAsync(email));
    }

    private async Task<HttpClient> ModeratorAsync()
    {
        var email = await factory.CreateUserAsync(Role.Parent);
        var id = await t.IdOfAsync(email);
        var admin = await factory.CookieClientAsync(await factory.AdminEmailAsync());
        (await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { "Moderator" })).EnsureSuccessStatusCode();
        return await factory.CookieClientAsync(email);
    }

    private static Task<HttpResponseMessage> SendImage(HttpClient c, byte[] data, string type = "image/jpeg")
    {
        var content = new ByteArrayContent(data);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return c.PostAsync("/api/v1/images", content);
    }

    private static async Task<Guid> UploadAsync(HttpClient c, byte[]? data = null)
    {
        var res = await SendImage(c, data ?? TestImages.Halves(60, 40));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> PostWith(HttpClient c, Guid community, string body, Guid[] images, bool declared = true) =>
        c.PostAsJsonAsync($"/api/v1/communities/{community}/posts", new { body, imageIds = images, childDeclaration = declared });

    private static async Task<JsonElement> Problem(HttpResponseMessage res, HttpStatusCode status, string code)
    {
        Assert.Equal(status, res.StatusCode);
        var problem = await res.JsonAsync();
        Assert.Equal(code, problem.GetProperty("title").GetString());
        return problem;
    }

    private static async Task<List<Guid>> FeedIdsAsync(HttpClient c, Guid community) =>
        [.. (await (await c.GetAsync($"/api/v1/communities/{community}/posts")).JsonAsync())
            .GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetGuid())];

    private Uri Link(JsonElement image, string name = "url") => new(image.GetProperty(name).GetString()!);

    // ---- Uploading ----

    [Fact]
    public async Task AnUploadedPicture_IsCleaned_AndComesBackWithShortLivedLinks()
    {
        var alice = await MemberAsync(await t.TopicAsync());

        var res = await SendImage(alice.Client, TestImages.JpegWithExif(40, 20, "OUR-STREET-12"));

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var image = await res.JsonAsync();
        Assert.Equal(["id", "width", "height", "url", "thumbnailUrl", "expiresAt"], image.EnumerateObject().Select(p => p.Name));
        var id = image.GetProperty("id").GetGuid();
        Assert.Equal((20, 40), (image.GetProperty("width").GetInt32(), image.GetProperty("height").GetInt32()));
        Assert.True(Store.IsValidLink(Link(image)));
        Assert.True(Store.IsValidLink(Link(image, "thumbnailUrl")));
        Assert.False(TestImages.Contains(Store.Read(ImageRules.FullKey(id))!, "OUR-STREET-12"));
        var row = await t.Db(db => db.ContentImages.SingleAsync(i => i.Id == id));
        Assert.Equal(alice.Id, row.UploaderId);
        Assert.Null(row.PostId);
    }

    [Fact]
    public async Task Uploads_ThatArentUsablePictures_AreRefused()
    {
        var alice = await MemberAsync(await t.TopicAsync());

        await Problem(await SendImage(alice.Client, TestImages.Gif, "image/gif"), HttpStatusCode.UnsupportedMediaType, "TypeNotAllowed");
        // A GIF claiming to be a JPEG: the content decides.
        await Problem(await SendImage(alice.Client, TestImages.Gif), HttpStatusCode.UnsupportedMediaType, "TypeNotAllowed");
        await Problem(await SendImage(alice.Client, "<svg/>"u8.ToArray(), "image/png"), HttpStatusCode.BadRequest, "NotAnImage");
        await Problem(await SendImage(alice.Client, []), HttpStatusCode.BadRequest, "ImageEmpty");
        await Problem(await SendImage(alice.Client, new byte[10 * 1024 * 1024 + 1]), HttpStatusCode.RequestEntityTooLarge, "ImageTooLarge");
        // A form post (what another site could send without asking) isn't an upload.
        var form = await alice.Client.PostAsync("/api/v1/images", new MultipartFormDataContent { { new ByteArrayContent(TestImages.Halves(10, 10)), "file", "a.jpg" } });
        await Problem(form, HttpStatusCode.UnsupportedMediaType, "TypeNotAllowed");
    }

    [Fact]
    public async Task OnlyPeopleWhoCouldPost_CanUpload()
    {
        var anonymous = factory.CreateApiClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendImage(anonymous, TestImages.Halves(10, 10))).StatusCode);

        var noRole = await factory.CookieClientAsync(await factory.CreateUserAsync(Role.Mentor));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendImage(noRole, TestImages.Halves(10, 10))).StatusCode);

        // A Parent who hasn't accepted the house rules yet.
        var fresh = await factory.CookieClientAsync(await factory.CreateUserAsync(Role.Parent));
        await Problem(await SendImage(fresh, TestImages.Halves(10, 10)), HttpStatusCode.Forbidden, "HouseRulesNotAccepted");
    }

    [Fact]
    public async Task Uploads_AreLimitedPerHour()
    {
        var app = factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:ImageUploadsPerHour", "2"));
        var (_, email) = await t.WriterAccountAsync();
        var client = app.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        (await client.PostAsJsonAsync("/api/v1/auth/login?useCookies=true", new { email, password = TestApi.Password })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Created, (await SendImage(client, TestImages.Halves(10, 10))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await SendImage(client, TestImages.Halves(10, 10))).StatusCode);
        var limited = await SendImage(client, TestImages.Halves(10, 10));
        await Problem(limited, HttpStatusCode.TooManyRequests, "RateLimited");
        Assert.NotNull(limited.Headers.RetryAfter);
    }

    // ---- Posts ----

    [Fact]
    public async Task APostWithPictures_NeedsTheDeclaration_AndAtMostFour()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var one = await UploadAsync(alice.Client);

        await Problem(await PostWith(alice.Client, community, "Our walk", [one], declared: false), HttpStatusCode.BadRequest, "ImagesNotDeclared");
        var five = new[] { one, await UploadAsync(alice.Client), await UploadAsync(alice.Client), await UploadAsync(alice.Client), await UploadAsync(alice.Client) };
        await Problem(await PostWith(alice.Client, community, "Our walk", five), HttpStatusCode.BadRequest, "TooManyImages");
        Assert.False(await t.Db(db => db.Posts.AnyAsync(p => p.AuthorId == alice.Id)));
    }

    [Fact]
    public async Task APostWithPictures_WaitsForAModerator_ThenEveryoneSeesThem_InOrder()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);
        var first = await UploadAsync(alice.Client, TestImages.Halves(80, 40));
        var second = await UploadAsync(alice.Client, TestImages.Halves(30, 60));

        // Pictures alone, no text, is fine.
        var res = await PostWith(alice.Client, community, "  ", [second, first]);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var post = await res.JsonAsync();
        var postId = post.GetProperty("id").GetGuid();
        Assert.True(post.GetProperty("isPending").GetBoolean());
        Assert.Equal("", post.GetProperty("body").GetString());
        Assert.Equal([second, first], post.GetProperty("images").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()));
        Assert.DoesNotContain(postId, await FeedIdsAsync(bob.Client, community));
        var declared = await t.Db(db => db.ContentImages.Where(i => i.PostId == postId).Select(i => i.DeclaredAt).ToListAsync());
        Assert.All(declared, d => Assert.NotNull(d));

        var mod = await ModeratorAsync();
        var queue = await (await mod.GetAsync("/api/v1/moderation/posts")).JsonAsync();
        var item = queue.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == postId);
        var shown = item.GetProperty("images").EnumerateArray().ToList();
        Assert.Equal(2, shown.Count);
        Assert.True(Store.IsValidLink(Link(shown[0])));
        (await mod.PostAsJsonAsync($"/api/v1/moderation/posts/{postId}/approve", new { submittedAt = item.GetProperty("submittedAt").GetString() })).EnsureSuccessStatusCode();

        Assert.Contains(postId, await FeedIdsAsync(bob.Client, community));
        var seen = await (await bob.Client.GetAsync($"/api/v1/posts/{postId}")).JsonAsync();
        var images = seen.GetProperty("images").EnumerateArray().ToList();
        Assert.Equal((30, 60), (images[0].GetProperty("width").GetInt32(), images[0].GetProperty("height").GetInt32()));
        Assert.All(images, i => Assert.True(Store.IsValidLink(Link(i, "thumbnailUrl"))));
    }

    [Fact]
    public async Task OnlyYourOwnUnusedPictures_CanBeAttached()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);
        var bobs = await UploadAsync(bob.Client);
        var alices = await UploadAsync(alice.Client);

        await Problem(await PostWith(alice.Client, community, "Look", [bobs]), HttpStatusCode.BadRequest, "ImageNotAvailable");
        await Problem(await PostWith(alice.Client, community, "Look", [alices, alices]), HttpStatusCode.BadRequest, "ImageNotAvailable");
        await Problem(await PostWith(alice.Client, community, "Look", [alices, Guid.NewGuid()]), HttpStatusCode.BadRequest, "ImageNotAvailable");
        // Nothing was saved by the refused attempts, so the picture is still free.
        Assert.False(await t.Db(db => db.Posts.AnyAsync(p => p.AuthorId == alice.Id)));
        Assert.Equal(HttpStatusCode.Created, (await PostWith(alice.Client, community, "Look", [alices])).StatusCode);
        await Problem(await PostWith(alice.Client, community, "Again", [alices]), HttpStatusCode.BadRequest, "ImageNotAvailable");
    }

    [Fact]
    public async Task EditingAPostWithPictures_ChangesTheTextOnly()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var picture = await UploadAsync(alice.Client);
        var postId = (await (await PostWith(alice.Client, community, "Before", [picture])).JsonAsync()).GetProperty("id").GetGuid();

        var res = await alice.Client.PutAsJsonAsync($"/api/v1/posts/{postId}", new { body = "", imageIds = Array.Empty<Guid>() });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var edited = await res.JsonAsync();
        Assert.Equal("", edited.GetProperty("body").GetString());
        Assert.Equal(picture, edited.GetProperty("images").EnumerateArray().Single().GetProperty("id").GetGuid());
    }

    // ---- Comments ----

    [Fact]
    public async Task ACommentWithAPicture_WaitsForAModerator_AndCountsOnlyOnceApproved()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);
        var post = await t.PostAsync(alice.Id, community);
        var picture = await UploadAsync(bob.Client);

        await Problem(await bob.Client.PostAsJsonAsync($"/api/v1/posts/{post.Id}/comments",
            new { body = "Ours too", imageIds = new[] { picture, await UploadAsync(bob.Client) }, childDeclaration = true }), HttpStatusCode.BadRequest, "TooManyImages");
        var res = await bob.Client.PostAsJsonAsync($"/api/v1/posts/{post.Id}/comments", new { imageIds = new[] { picture }, childDeclaration = true });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var comment = await res.JsonAsync();
        var commentId = comment.GetProperty("id").GetGuid();
        Assert.True(comment.GetProperty("isPending").GetBoolean());
        Assert.Single(comment.GetProperty("images").EnumerateArray());

        async Task<List<Guid>> ThreadAsync(HttpClient c) =>
            [.. (await (await c.GetAsync($"/api/v1/posts/{post.Id}/comments")).JsonAsync()).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid())];
        Assert.DoesNotContain(commentId, await ThreadAsync(alice.Client));
        Assert.Equal(0, (await (await alice.Client.GetAsync($"/api/v1/posts/{post.Id}")).JsonAsync()).GetProperty("commentCount").GetInt32());

        var mod = await ModeratorAsync();
        var item = (await (await mod.GetAsync("/api/v1/moderation/comments")).JsonAsync()).GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("id").GetGuid() == commentId);
        Assert.Equal(post.Body, item.GetProperty("postBody").GetString());
        Assert.True(Store.IsValidLink(Link(item.GetProperty("images")[0])));
        var approve = await mod.PostAsJsonAsync($"/api/v1/moderation/comments/{commentId}/approve", new { submittedAt = item.GetProperty("submittedAt").GetString() });
        Assert.Equal("published", (await approve.JsonAsync()).GetProperty("status").GetString());
        await Problem(await mod.PostAsJsonAsync($"/api/v1/moderation/comments/{commentId}/approve", new { submittedAt = item.GetProperty("submittedAt").GetString() }),
            HttpStatusCode.Conflict, "NotAwaitingReview");

        Assert.Contains(commentId, await ThreadAsync(alice.Client));
        Assert.Equal(1, (await (await alice.Client.GetAsync($"/api/v1/posts/{post.Id}")).JsonAsync()).GetProperty("commentCount").GetInt32());
    }

    [Fact]
    public async Task ARejectedComment_IsShownOnlyToItsWriter_WithTheReason()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);
        var post = await t.PostAsync(alice.Id, community);
        var res = await bob.Client.PostAsJsonAsync($"/api/v1/posts/{post.Id}/comments",
            new { body = "Look", imageIds = new[] { await UploadAsync(bob.Client) }, childDeclaration = true });
        var commentId = (await res.JsonAsync()).GetProperty("id").GetGuid();
        var submittedAt = await t.Db(db => db.PostComments.Where(c => c.Id == commentId).Select(c => c.SubmittedAt).SingleAsync());

        var mod = await ModeratorAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.Client.PostAsJsonAsync($"/api/v1/moderation/comments/{commentId}/reject", new { submittedAt })).StatusCode);
        (await mod.PostAsJsonAsync($"/api/v1/moderation/comments/{commentId}/reject", new { submittedAt, reason = "Shows a school badge" })).EnsureSuccessStatusCode();

        var own = (await (await bob.Client.GetAsync($"/api/v1/posts/{post.Id}/comments")).JsonAsync()).GetProperty("items").EnumerateArray()
            .Single(c => c.GetProperty("id").GetGuid() == commentId);
        Assert.True(own.GetProperty("isRejected").GetBoolean());
        Assert.Equal("Shows a school badge", own.GetProperty("rejectionReason").GetString());
        var others = (await (await alice.Client.GetAsync($"/api/v1/posts/{post.Id}/comments")).JsonAsync()).GetProperty("items").EnumerateArray();
        Assert.DoesNotContain(others, c => c.GetProperty("id").GetGuid() == commentId);
    }

    [Fact]
    public async Task ACommentScreeningFlagged_NowReachesTheQueueToo()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var post = await t.PostAsync(alice.Id, community);
        var flagged = factory.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["Screening:FlaggedTerms:0"]!;
        var comment = await t.CommentAsync(alice.Id, post.Id, $"Has {flagged} in it");
        Assert.True(comment.IsPending);

        var mod = await ModeratorAsync();
        var items = (await (await mod.GetAsync("/api/v1/moderation/comments")).JsonAsync()).GetProperty("items").EnumerateArray();
        var item = items.Single(i => i.GetProperty("id").GetGuid() == comment.Id);
        Assert.True(item.GetProperty("flaggedByScreening").GetBoolean());
        Assert.Empty(item.GetProperty("images").EnumerateArray());
    }

    // ---- Deleting and clean-up ----

    [Fact]
    public async Task DeletingAPost_RemovesItsPictures_AndItsCommentsPictures_AtOnce()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);
        var picture = await UploadAsync(alice.Client);
        var postId = (await (await PostWith(alice.Client, community, "Walk", [picture])).JsonAsync()).GetProperty("id").GetGuid();
        await t.Db(db => db.Posts.Where(p => p.Id == postId).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ContentStatus.Published)));
        var reply = await UploadAsync(bob.Client);
        (await bob.Client.PostAsJsonAsync($"/api/v1/posts/{postId}/comments", new { imageIds = new[] { reply }, childDeclaration = true })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, (await alice.Client.DeleteAsync($"/api/v1/posts/{postId}")).StatusCode);

        foreach (var id in new[] { picture, reply })
        {
            Assert.Null(Store.Read(ImageRules.FullKey(id)));
            Assert.Null(Store.Read(ImageRules.ThumbnailKey(id)));
            Assert.NotNull(await t.Db(db => db.ContentImages.Where(i => i.Id == id).Select(i => i.RemovedAt).SingleAsync()));
        }
    }

    [Fact]
    public async Task APictureUnderAnOpenReport_IsKeptForTheModerators_UntilThePurge()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);
        var post = await t.PostAsync(alice.Id, community);
        var picture = await UploadAsync(bob.Client);
        var commentId = (await (await bob.Client.PostAsJsonAsync($"/api/v1/posts/{post.Id}/comments",
            new { body = "Ours", imageIds = new[] { picture }, childDeclaration = true })).JsonAsync()).GetProperty("id").GetGuid();
        await t.Db(db => db.PostComments.Where(c => c.Id == commentId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, ContentStatus.Published)));

        Assert.Equal(HttpStatusCode.NoContent, (await alice.Client.PostAsJsonAsync($"/api/v1/comments/{commentId}/report", new { reason = "child_safety" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await bob.Client.DeleteAsync($"/api/v1/comments/{commentId}")).StatusCode);
        Assert.NotNull(Store.Read(ImageRules.FullKey(picture)));

        // The report is closed and the comment is past the 30 days: the purge removes it and the picture.
        await t.Db(db => db.ContentReports.Where(r => r.TargetId == commentId).ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, ReportStatus.Actioned)));
        await t.Db(db => db.PostComments.Where(c => c.Id == commentId).ExecuteUpdateAsync(s => s.SetProperty(c => c.DeletedAt, DateTimeOffset.UtcNow.AddDays(-31))));
        await factory.Services.GetRequiredService<IContentPurgeJob>().RunAsync();

        Assert.Null(Store.Read(ImageRules.FullKey(picture)));
        Assert.False(await t.Db(db => db.PostComments.AnyAsync(c => c.Id == commentId)));
        Assert.False(await t.Db(db => db.ContentImages.AnyAsync(i => i.Id == picture)));
    }

    [Fact]
    public async Task PicturesNeverUsed_AreRemovedAfterADay()
    {
        var alice = await MemberAsync(await t.TopicAsync());
        var old = await UploadAsync(alice.Client);
        var recent = await UploadAsync(alice.Client);
        await t.Db(db => db.ContentImages.Where(i => i.Id == old).ExecuteUpdateAsync(s => s.SetProperty(i => i.CreatedAt, DateTimeOffset.UtcNow.AddHours(-25))));

        await factory.Services.GetRequiredService<IContentPurgeJob>().RunAsync();

        Assert.Null(Store.Read(ImageRules.FullKey(old)));
        Assert.False(await t.Db(db => db.ContentImages.AnyAsync(i => i.Id == old)));
        Assert.NotNull(Store.Read(ImageRules.FullKey(recent)));
    }

    // ---- Reports ----

    [Fact]
    public async Task Reports_NeedAReason_AreOncePerPerson_AndNotForYourOwn()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);
        var post = await t.PostAsync(alice.Id, community);
        var url = $"/api/v1/posts/{post.Id}/report";

        await Problem(await bob.Client.PostAsJsonAsync(url, new { reason = "rude" }), HttpStatusCode.BadRequest, "ReportReasonInvalid");
        await Problem(await bob.Client.PostAsJsonAsync(url, new { reason = "spam", note = new string('x', 501) }), HttpStatusCode.BadRequest, "NoteTooLong");
        await Problem(await alice.Client.PostAsJsonAsync(url, new { reason = "spam" }), HttpStatusCode.Forbidden, "CannotReportOwn");
        Assert.Equal(HttpStatusCode.NoContent, (await bob.Client.PostAsJsonAsync(url, new { reason = "Child_Safety", note = " Shows a face " })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await bob.Client.PostAsJsonAsync(url, new { reason = "spam" })).StatusCode);

        var report = await t.Db(db => db.ContentReports.SingleAsync(r => r.TargetType == ReportTarget.Post && r.TargetId == post.Id));
        Assert.Equal(("child_safety", "Shows a face", bob.Id, ReportStatus.Open), (report.Reason, report.Note, report.ReporterId!.Value, report.Status));

        var outsider = await MemberAsync(await t.TopicAsync());
        var refused = await Problem(await outsider.Client.PostAsJsonAsync(url, new { reason = "spam" }), HttpStatusCode.Forbidden, "NotAMember");
        Assert.Equal(community, refused.GetProperty("communityId").GetGuid());
        await Problem(await bob.Client.PostAsJsonAsync($"/api/v1/comments/{Guid.NewGuid()}/report", new { reason = "spam" }), HttpStatusCode.NotFound, "CommentNotFound");
    }
}
