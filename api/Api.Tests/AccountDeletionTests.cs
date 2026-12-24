using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Api.Accounts;
using Api.Audit;
using Api.Data.Entities;
using Api.Images;
using Api.Tests.Infrastructure;
using Api.Videos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// DELETE /users/me (SPEC.md "Account deletion and data export"): the password, at once; published words
// stay as "Former member"; everything else of theirs goes, from the database, the picture store and the
// video service; counts on other people's things go down; hosted sessions are cancelled with notice.
[Collection("api")]
public class AccountDeletionTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);
    private FakeImageStore Store => factory.Services.GetRequiredService<FakeImageStore>();
    private FakeVideoProvider Videos => factory.Services.GetRequiredService<FakeVideoProvider>();

    private record Member(Guid Id, string Email, HttpClient Client);

    private async Task<Member> MemberAsync(Guid community, string role = Role.Parent, string name = "Member")
    {
        var (id, email) = await t.WriterAccountAsync(role, name);
        await t.JoinAsync(id, community);
        return new Member(id, email, await factory.CookieClientAsync(email));
    }

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient c, string? password = TestApi.Password) =>
        c.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/v1/users/me") { Content = JsonContent.Create(new { password }) });

    private static async Task<string?> CodeAsync(HttpResponseMessage res) => (await res.JsonAsync()).GetProperty("title").GetString();

    private static async Task<Guid> UploadAsync(HttpClient c)
    {
        var content = new ByteArrayContent(TestImages.Halves(60, 40));
        content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var res = await c.PostAsync("/api/v1/images", content);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.JsonAsync()).GetProperty("id").GetGuid();
    }

    private async Task<Guid> PostAsync(HttpClient c, Guid community, string body, params Guid[] images)
    {
        var res = await c.PostAsJsonAsync($"/api/v1/communities/{community}/posts", new { body, imageIds = images, childDeclaration = images.Length > 0 });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var id = (await res.JsonAsync()).GetProperty("id").GetGuid();
        // Pictures wait for review: publish it here, as a Moderator would.
        await t.Db(db => db.Posts.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ContentStatus.Published)));
        return id;
    }

    private async Task<Guid> CommentAsync(HttpClient c, Guid post, string body, params Guid[] images)
    {
        var res = await c.PostAsJsonAsync($"/api/v1/posts/{post}/comments", new { body, imageIds = images, childDeclaration = images.Length > 0 });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var id = (await res.JsonAsync()).GetProperty("id").GetGuid();
        if (images.Length > 0)
        {
            await t.Db(db => db.PostComments.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, ContentStatus.Published)));
            await t.Db(db => db.Posts.Where(p => p.Id == post).ExecuteUpdateAsync(s => s.SetProperty(p => p.CommentCount, p => p.CommentCount + 1)));
        }
        return id;
    }

    private Task<Guid> VideoAsync(Guid uploader, Guid community) => t.Db(async db =>
    {
        var now = DateTimeOffset.UtcNow;
        var v = new Video
        {
            Id = Guid.NewGuid(), UploaderId = uploader, CommunityId = community, Title = "Bath time", Status = VideoStatus.Published,
            ContentType = "video/mp4", DeclaredSizeBytes = 1000, ProviderVideoId = Guid.NewGuid().ToString(), CreatedAt = now,
            UploadExpiresAt = now.AddHours(2), SubmittedAt = now, PublishedAt = now,
        };
        db.Videos.Add(v);
        await db.SaveChangesAsync();
        return v.Id;
    });

    private static bool Stored(FakeImageStore store, Guid image) => store.Keys.Contains(ImageRules.FullKey(image));

    [Fact]
    public async Task TheAccountGoes_AndEverySignInEnds()
    {
        var community = await t.TopicAsync();
        var leaver = await MemberAsync(community);
        await t.Db(async db => { db.Families.Add(new Family { Id = Guid.NewGuid(), OwnerUserId = leaver.Id, CreatedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync(); });

        var res = await DeleteAsync(leaver.Client);

        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await leaver.Client.GetAsync("/api/v1/users/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateApiClient().LoginAsync(leaver.Email, cookies: true)).StatusCode);
        Assert.False(await t.Db(db => db.Users.AnyAsync(u => u.Id == leaver.Id)));
        Assert.False(await t.Db(db => db.Profiles.AnyAsync(p => p.UserId == leaver.Id)));
        Assert.False(await t.Db(db => db.Families.AnyAsync(f => f.OwnerUserId == leaver.Id)));
        Assert.False(await t.Db(db => db.CommunityMemberships.AnyAsync(m => m.UserId == leaver.Id)));

        var entry = await t.Db(db => db.AuditLog.SingleAsync(a => a.Action == AuditActions.UserDeleted && a.TargetId == leaver.Id));
        Assert.Null(entry.ActorId);
    }

    [Fact]
    public async Task AWrongPassword_ChangesNothing_AndRepeatedTriesLockIt()
    {
        var leaver = await MemberAsync(await t.TopicAsync());

        var res = await DeleteAsync(leaver.Client, "not-my-password");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("PasswordIncorrect", await CodeAsync(res));
        Assert.Equal(HttpStatusCode.BadRequest, (await DeleteAsync(leaver.Client, null)).StatusCode);
        Assert.True(await t.Db(db => db.Users.AnyAsync(u => u.Id == leaver.Id)));

        HttpResponseMessage last = res;
        for (var i = 0; i < 5; i++) last = await DeleteAsync(leaver.Client, "still-wrong");
        Assert.Equal(HttpStatusCode.TooManyRequests, last.StatusCode);
        Assert.Equal("LockedOut", await CodeAsync(last));
        // Locked: even the right password waits.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await DeleteAsync(leaver.Client)).StatusCode);
        Assert.True(await t.Db(db => db.Users.AnyAsync(u => u.Id == leaver.Id)));
    }

    [Fact]
    public async Task AListedAdmin_IsRefused_AndSignedOutPeopleCant()
    {
        var admin = await factory.CookieClientAsync(await factory.AdminEmailAsync());
        var res = await DeleteAsync(admin);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("AdminListed", await CodeAsync(res));

        Assert.Equal(HttpStatusCode.Unauthorized, (await DeleteAsync(factory.CreateApiClient())).StatusCode);
    }

    [Fact]
    public async Task PublishedWords_StayAsFormerMember_TheRestGoes_WithEveryPicture()
    {
        var community = await t.TopicAsync();
        var leaver = await MemberAsync(community, name: "Leaving Lou");
        var other = await MemberAsync(community, name: "Other Ola");

        var kept = await PostAsync(leaver.Client, community, "Our bedtime routine");
        var keptPicture = await UploadAsync(leaver.Client);
        var keptWithPicture = await PostAsync(leaver.Client, community, "Our walk", keptPicture);
        var onlyPicture = await UploadAsync(leaver.Client);
        var pictureOnly = await PostAsync(leaver.Client, community, "", onlyPicture);
        var pending = await PostAsync(leaver.Client, community, "Waiting");
        await t.Db(db => db.Posts.Where(p => p.Id == pending).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ContentStatus.Pending)));
        var unattached = await UploadAsync(leaver.Client);

        // Other people's things: a post the leaver comments on, and a comment with a picture under the
        // leaver's picture-only post (removed with it).
        var othersPost = await PostAsync(other.Client, community, "Any tips?");
        var keptComment = await CommentAsync(leaver.Client, othersPost, "Two weeks of routine");
        var commentPicture = await UploadAsync(leaver.Client);
        var pictureComment = await CommentAsync(leaver.Client, othersPost, "", commentPicture);
        var othersPicture = await UploadAsync(other.Client);
        var othersComment = await CommentAsync(other.Client, pictureOnly, "Lovely", othersPicture);
        var othersCommentOnKept = await CommentAsync(other.Client, kept, "Thanks!");
        var before = await t.Db(db => db.Posts.Where(p => p.Id == othersPost).Select(p => p.CommentCount).SingleAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(leaver.Client)).StatusCode);

        var posts = await t.Db(db => db.Posts.Where(p => new[] { kept, keptWithPicture, pictureOnly, pending }.Contains(p.Id)).ToListAsync());
        Assert.Equal(new[] { kept, keptWithPicture }.Order(), posts.Select(p => p.Id).Order());
        Assert.All(posts, p => Assert.Equal(FormerMember.Id, p.AuthorId));
        Assert.All(posts, p => Assert.Equal(0, p.ImageCount));
        var comments = await t.Db(db => db.PostComments.Where(c => new[] { keptComment, pictureComment, othersComment, othersCommentOnKept }.Contains(c.Id)).ToListAsync());
        Assert.Equal(FormerMember.Id, comments.Single(c => c.Id == keptComment).AuthorId);
        Assert.Equal(other.Id, comments.Single(c => c.Id == othersCommentOnKept).AuthorId);
        Assert.DoesNotContain(comments, c => c.Id == pictureComment || c.Id == othersComment);
        Assert.Equal(before - 1, await t.Db(db => db.Posts.Where(p => p.Id == othersPost).Select(p => p.CommentCount).SingleAsync()));

        foreach (var picture in new[] { keptPicture, onlyPicture, unattached, commentPicture, othersPicture })
            Assert.False(Stored(Store, picture), "a picture was left in the store");
        Assert.False(await t.Db(db => db.ContentImages.AnyAsync(i => i.UploaderId == leaver.Id)));

        // What others see: the words, as Former member, with no trace of the name.
        var feed = await (await other.Client.GetAsync($"/api/v1/communities/{community}/posts")).Content.ReadAsStringAsync();
        Assert.Contains("Our bedtime routine", feed);
        Assert.DoesNotContain("Leaving Lou", feed);
    }

    [Fact]
    public async Task CountsOnOtherPeoplesThings_GoDown()
    {
        var community = await t.TopicAsync();
        var leaver = await MemberAsync(community);
        var other = await MemberAsync(community);
        var post = await PostAsync(other.Client, community, "Nap time");
        var comment = await CommentAsync(other.Client, post, "Ours too");
        var video = await VideoAsync(other.Id, community);
        await t.Db(async db =>
        {
            db.PostLikes.Add(new PostLike { PostId = post, UserId = leaver.Id, CreatedAt = DateTimeOffset.UtcNow });
            db.CommentLikes.Add(new CommentLike { CommentId = comment, UserId = leaver.Id, CreatedAt = DateTimeOffset.UtcNow });
            db.VideoLikes.Add(new VideoLike { VideoId = video, UserId = leaver.Id, CreatedAt = DateTimeOffset.UtcNow });
            db.VideoViews.Add(new VideoViewRecord { VideoId = video, UserId = leaver.Id, ViewedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            await db.Posts.Where(p => p.Id == post).ExecuteUpdateAsync(s => s.SetProperty(p => p.LikeCount, 3));
            await db.PostComments.Where(c => c.Id == comment).ExecuteUpdateAsync(s => s.SetProperty(c => c.LikeCount, 1));
            await db.Videos.Where(v => v.Id == video).ExecuteUpdateAsync(s => s.SetProperty(v => v.LikeCount, 2).SetProperty(v => v.ViewCount, 7));
        });

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(leaver.Client)).StatusCode);

        Assert.Equal(2, await t.Db(db => db.Posts.Where(p => p.Id == post).Select(p => p.LikeCount).SingleAsync()));
        Assert.Equal(0, await t.Db(db => db.PostComments.Where(c => c.Id == comment).Select(c => c.LikeCount).SingleAsync()));
        var v = await t.Db(db => db.Videos.SingleAsync(x => x.Id == video));
        Assert.Equal((1, 6), (v.LikeCount, v.ViewCount));
    }

    [Fact]
    public async Task VideosLeaveTheVideoService_OrWaitForTheDailyCleanup()
    {
        var community = await t.TopicAsync();
        var leaver = await MemberAsync(community, Role.Mentor);
        var other = await MemberAsync(community);
        var start = await (await leaver.Client.PostAsJsonAsync("/api/v1/videos/uploads", new
        {
            communityId = community, title = "Bath time", fileName = "clip.mp4", contentType = "video/mp4", sizeBytes = 1000, confirmedRights = true,
        })).JsonAsync();
        var providerId = start.GetProperty("uploadHeaders").GetProperty("VideoId").GetString()!;
        var videoId = start.GetProperty("video").GetProperty("id").GetGuid();
        var othersVideo = await VideoAsync(other.Id, community);
        var keptComment = Guid.NewGuid();
        await t.Db(async db =>
        {
            db.VideoComments.Add(new VideoComment { Id = keptComment, VideoId = othersVideo, AuthorId = leaver.Id, Body = "Kept", Status = ContentStatus.Published, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        Assert.True(Videos.Has(providerId));

        // The video service is down at first: the copy waits in pending_provider_deletions.
        Videos.FailNextCall = true;
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(leaver.Client)).StatusCode);
        Assert.False(await t.Db(db => db.Videos.AnyAsync(x => x.Id == videoId)));
        var waiting = await t.Db(db => db.PendingProviderDeletions.SingleAsync(p => p.ProviderVideoId == providerId));
        Assert.Equal(1, waiting.Attempts);
        Assert.True(Videos.Has(providerId));
        Assert.Equal(FormerMember.Id, await t.Db(db => db.VideoComments.Where(c => c.Id == keptComment).Select(c => c.AuthorId).SingleAsync()));

        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<VideoService>().CleanupAsync();
        Assert.False(Videos.Has(providerId));
        Assert.False(await t.Db(db => db.PendingProviderDeletions.AnyAsync(p => p.ProviderVideoId == providerId)));
    }

    [Fact]
    public async Task HostedSessions_AreCancelledWithNotice_AndTheirPlacesGoToTheWaitlist()
    {
        var community = await t.TopicAsync();
        var leaver = await MemberAsync(community, Role.Mentor);
        var host = await MemberAsync(community, Role.Mentor);
        var attendee = await MemberAsync(community);
        var waiting = await MemberAsync(community);

        async Task<Guid> SessionAsync(HttpClient c, int capacity)
        {
            var res = await c.PostAsJsonAsync("/api/v1/sessions", new
            {
                communityId = community, title = "Weaning, step by step", startsAt = DateTimeOffset.UtcNow.AddHours(2), durationMinutes = 45, capacity,
            });
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            return (await res.JsonAsync()).GetProperty("id").GetGuid();
        }
        var hosted = await SessionAsync(leaver.Client, 5);
        Assert.Equal(HttpStatusCode.OK, (await attendee.Client.PostAsync($"/api/v1/sessions/{hosted}/registration", null)).StatusCode);
        var full = await SessionAsync(host.Client, 2);
        Assert.Equal(HttpStatusCode.OK, (await leaver.Client.PostAsync($"/api/v1/sessions/{full}/registration", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await attendee.Client.PostAsync($"/api/v1/sessions/{full}/registration", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await waiting.Client.PostAsync($"/api/v1/sessions/{full}/registration", null)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(leaver.Client)).StatusCode);

        var s = await t.Db(db => db.LiveSessions.SingleAsync(x => x.Id == hosted));
        Assert.Equal((LiveSessionStatus.Cancelled, FormerMember.Id), (s.Status, s.HostId));
        Assert.True(await t.Db(db => db.Notifications.AnyAsync(n => n.UserId == attendee.Id && n.SessionId == hosted && n.Kind == NotificationKind.SessionCancelled)));
        Assert.Equal(RegistrationStatus.Registered,
            await t.Db(db => db.SessionRegistrations.Where(r => r.SessionId == full && r.UserId == waiting.Id).Select(r => r.Status).SingleAsync()));
    }

    [Fact]
    public async Task IfThePictureStoreIsDown_NothingIsDeleted()
    {
        var community = await t.TopicAsync();
        var leaver = await MemberAsync(community);
        await UploadAsync(leaver.Client);
        Store.Unavailable = true;
        try
        {
            var res = await DeleteAsync(leaver.Client);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
            Assert.Equal("StorageUnavailable", await CodeAsync(res));
        }
        finally { Store.Unavailable = false; }
        Assert.True(await t.Db(db => db.Users.AnyAsync(u => u.Id == leaver.Id)));
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(leaver.Client)).StatusCode);
    }

    [Fact]
    public async Task NothingTheyWroteIsLogged()
    {
        var community = await t.TopicAsync();
        var leaver = await MemberAsync(community);
        await PostAsync(leaver.Client, community, "Secretive sentence about naps");
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(leaver.Client)).StatusCode);
        Assert.DoesNotContain(factory.Logs.Lines, l => l.Contains("Secretive sentence"));
        var details = await t.Db(db => db.AuditLog.Where(a => a.TargetId == leaver.Id && a.Action == AuditActions.UserDeleted).Select(a => a.Details).SingleAsync());
        Assert.DoesNotContain("Secretive", details);
    }
}
