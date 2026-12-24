using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Audit;
using Api.Data.Entities;
using Api.Posting;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// Review before publishing (Posting:ReviewAllPosts, on in the app, off in ApiFactory): every new or
// edited post waits for a Moderator; comments never do.
[Collection("api")]
public class PostReviewTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);
    private readonly WebApplicationFactory<Program> app =
        factory.WithWebHostBuilder(b => b.UseSetting("Posting:ReviewAllPosts", "true"));

    private async Task<T> Posts<T>(Func<PostService, Task<T>> work)
    {
        using var scope = app.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<PostService>());
    }

    private async Task<T> Review<T>(Func<PostReviewService, Task<T>> work)
    {
        using var scope = app.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<PostReviewService>());
    }

    // A Moderator (granted by the Admin), with the email for signing in.
    private async Task<(Guid Id, string Email)> ModeratorAsync()
    {
        var email = await factory.CreateUserAsync("Parent");
        var id = await t.IdOfAsync(email);
        var admin = await factory.CookieClientAsync(await factory.AdminEmailAsync());
        (await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { "Moderator" })).EnsureSuccessStatusCode();
        return (id, email);
    }

    private async Task<PostView> SubmitAsync(Guid author, Guid community, string body = "Any tips for naps?")
    {
        var r = await Posts(s => s.CreatePostAsync(author, community, new PostInput(body)));
        Assert.True(r.Ok, $"post refused: {r.Error}");
        return r.Value!;
    }

    private Task<ReviewItem?> QueuedAsync(Guid moderator, Guid postId) => Review(async s =>
    {
        string? cursor = null;
        do
        {
            var page = (await s.QueueAsync(moderator, cursor)).Value!;
            if (page.Items.FirstOrDefault(i => i.Id == postId) is { } found) return found;
            cursor = page.NextCursor;
        } while (cursor is not null);
        return (ReviewItem?)null;
    });

    private Task<PostingResult<PostView>> GetAsync(Guid user, Guid post) => Posts(s => s.GetPostAsync(user, post));

    [Fact]
    public async Task NewPost_WaitsForReview_SeenOnlyByItsWriter()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();

        var post = await SubmitAsync(alice, community);

        Assert.True(post.IsPending);
        Assert.True((await GetAsync(alice, post.Id)).Value!.IsPending);
        Assert.Equal(PostingError.PostNotFound, (await GetAsync(bob, post.Id)).Error);
        Assert.DoesNotContain(post.Id, (await Posts(s => s.FeedAsync(bob, community))).Value!.Items.Select(p => p.Id));
        Assert.Equal(PostingError.PostAwaitingReview, (await Posts(s => s.AddCommentAsync(alice, post.Id, new PostInput("hi")))).Error);
    }

    [Fact]
    public async Task Approving_PublishesIt_AndIsAudited_WithoutTheText()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var (moderator, _) = await ModeratorAsync();
        var post = await SubmitAsync(alice, community, "Secret nap plan");

        var item = await QueuedAsync(moderator, post.Id);
        Assert.NotNull(item);
        Assert.Equal("Alice", item.Author.DisplayName);
        Assert.Equal("Secret nap plan", item.Body);
        Assert.StartsWith("Posting topic", item.CommunityName);
        Assert.False(item.FlaggedByScreening);

        var decided = await Review(s => s.ApproveAsync(moderator, post.Id, item.SubmittedAt));

        Assert.Equal("published", decided.Value!.Status);
        Assert.False((await GetAsync(bob, post.Id)).Value!.IsPending);
        Assert.Null(await QueuedAsync(moderator, post.Id));
        // Comments on it are published at once: they are never reviewed.
        var comment = await Posts(s => s.AddCommentAsync(bob, post.Id, new PostInput("Same here")));
        Assert.False(comment.Value!.IsPending);

        var entry = await t.Db(db => db.AuditLog.AsNoTracking().SingleAsync(a => a.TargetId == post.Id));
        Assert.Equal(AuditActions.PostApproved, entry.Action);
        Assert.Equal(moderator, entry.ActorId);
        Assert.DoesNotContain("nap", entry.Details, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Queue_IsOldestFirst_AndMarksWhatScreeningFlagged()
    {
        var (community, alice, _) = await t.CommunityWithTwoAsync();
        var (moderator, _) = await ModeratorAsync();
        var first = await SubmitAsync(alice, community, "First");
        var flagged = await SubmitAsync(alice, community, "Some days I want to end it all");

        var a = (await QueuedAsync(moderator, first.Id))!;
        var b = (await QueuedAsync(moderator, flagged.Id))!;
        Assert.True(a.SubmittedAt < b.SubmittedAt);
        Assert.False(a.FlaggedByScreening);
        Assert.True(b.FlaggedByScreening);
    }

    [Fact]
    public async Task EditingAnApprovedPost_SendsItBackForReview()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var (moderator, _) = await ModeratorAsync();
        var post = await SubmitAsync(alice, community);
        var seen = (await QueuedAsync(moderator, post.Id))!.SubmittedAt;
        Assert.True((await Review(s => s.ApproveAsync(moderator, post.Id, seen))).Ok);

        var edited = await Posts(s => s.EditPostAsync(alice, post.Id, new PostInput("Changed after approval")));

        Assert.True(edited.Value!.IsPending);
        Assert.Equal(PostingError.PostNotFound, (await GetAsync(bob, post.Id)).Error);
        var again = await QueuedAsync(moderator, post.Id);
        Assert.Equal("Changed after approval", again!.Body);
        Assert.True(again.SubmittedAt > seen);
    }

    [Fact]
    public async Task AnEditWhileAModeratorReads_IsNotApprovedUnseen()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var (moderator, _) = await ModeratorAsync();
        var post = await SubmitAsync(alice, community, "Harmless");
        var seen = (await QueuedAsync(moderator, post.Id))!.SubmittedAt;

        await Posts(s => s.EditPostAsync(alice, post.Id, new PostInput("Something else entirely")));
        var r = await Review(s => s.ApproveAsync(moderator, post.Id, seen));

        Assert.Equal(PostingError.ChangedDuringReview, r.Error);
        Assert.Equal(PostingError.PostNotFound, (await GetAsync(bob, post.Id)).Error);
    }

    [Fact]
    public async Task Rejecting_ShowsTheWriterNotApprovedWithTheReason_HidesItFromOthers_AndIsAudited()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var (moderator, _) = await ModeratorAsync();
        var post = await SubmitAsync(alice, community);
        var seen = (await QueuedAsync(moderator, post.Id))!.SubmittedAt;

        var r = await Review(s => s.RejectAsync(moderator, post.Id, seen, "  Please keep it about sleep.  "));

        Assert.Equal("rejected", r.Value!.Status);
        var mine = (await GetAsync(alice, post.Id)).Value!;
        Assert.True(mine.IsRejected);
        Assert.False(mine.IsPending);
        Assert.Equal("Please keep it about sleep.", mine.RejectionReason);
        Assert.Equal(PostingError.PostNotFound, (await GetAsync(bob, post.Id)).Error);
        Assert.Equal(PostingError.PostRejected, (await Posts(s => s.AddCommentAsync(alice, post.Id, new PostInput("hi")))).Error);
        Assert.Null(await QueuedAsync(moderator, post.Id));

        var entry = await t.Db(db => db.AuditLog.AsNoTracking().SingleAsync(a => a.TargetId == post.Id));
        Assert.Equal(AuditActions.PostRejected, entry.Action);
        Assert.True(JsonDocument.Parse(entry.Details).RootElement.GetProperty("withReason").GetBoolean());
        Assert.DoesNotContain("sleep", entry.Details);
    }

    [Fact]
    public async Task EditingARejectedPost_SendsItBackForReview_AndClearsTheReason()
    {
        var (community, alice, _) = await t.CommunityWithTwoAsync();
        var (moderator, _) = await ModeratorAsync();
        var post = await SubmitAsync(alice, community);
        var seen = (await QueuedAsync(moderator, post.Id))!.SubmittedAt;
        await Review(s => s.RejectAsync(moderator, post.Id, seen, "Off topic"));

        var edited = (await Posts(s => s.EditPostAsync(alice, post.Id, new PostInput("Back on topic")))).Value!;

        Assert.True(edited.IsPending);
        Assert.False(edited.IsRejected);
        Assert.Null(edited.RejectionReason);
        Assert.NotNull(await QueuedAsync(moderator, post.Id));
    }

    [Fact]
    public async Task Decisions_AreRefused_ForNonModerators_OwnPosts_TwiceOver_DeletedPosts_AndLongReasons()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var (moderator, _) = await ModeratorAsync();
        await t.JoinAsync(moderator, community);
        var rules = await t.Svc(s => s.HouseRulesAsync(moderator));
        Assert.True((await t.Svc(s => s.AcceptHouseRulesAsync(moderator, rules.Version))).Ok);
        var post = await SubmitAsync(alice, community);
        var seen = (await QueuedAsync(moderator, post.Id))!.SubmittedAt;

        Assert.Equal(PostingError.NotModerator, (await Review(s => s.ApproveAsync(bob, post.Id, seen))).Error);
        Assert.Equal(PostingError.NotModerator, (await Review(s => s.QueueAsync(bob))).Error);
        Assert.Equal(PostingError.ReasonTooLong, (await Review(s => s.RejectAsync(moderator, post.Id, seen, new string('a', 501)))).Error);

        var own = await SubmitAsync(moderator, community);
        var ownSeen = (await QueuedAsync(moderator, own.Id))!.SubmittedAt;
        Assert.Equal(PostingError.CannotReviewOwn, (await Review(s => s.ApproveAsync(moderator, own.Id, ownSeen))).Error);

        Assert.True((await Review(s => s.ApproveAsync(moderator, post.Id, seen))).Ok);
        Assert.Equal(PostingError.NotAwaitingReview, (await Review(s => s.RejectAsync(moderator, post.Id, seen, null))).Error);

        var gone = await SubmitAsync(alice, community);
        var goneSeen = (await QueuedAsync(moderator, gone.Id))!.SubmittedAt;
        await Posts(s => s.DeletePostAsync(alice, gone.Id));
        Assert.Equal(PostingError.PostNotFound, (await Review(s => s.ApproveAsync(moderator, gone.Id, goneSeen))).Error);
        Assert.Null(await QueuedAsync(moderator, gone.Id));
    }

    [Fact]
    public async Task OverHttp_TheQueueIsForModerators_AndApproveTakesSubmittedAtBackAsGiven()
    {
        var (community, alice, _) = await t.CommunityWithTwoAsync();
        var (_, moderatorEmail) = await ModeratorAsync();
        var post = await SubmitAsync(alice, community);
        var options = new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true };

        var parent = app.CreateClient(options);
        (await parent.LoginAsync(await factory.CreateUserAsync("Parent"), cookies: true)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await parent.GetAsync("/api/v1/moderation/posts")).StatusCode);

        var mod = app.CreateClient(options);
        (await mod.LoginAsync(moderatorEmail, cookies: true)).EnsureSuccessStatusCode();
        JsonElement item = default;
        string? cursor = null;
        do
        {
            var page = await (await mod.GetAsync($"/api/v1/moderation/posts{(cursor is null ? "" : $"?cursor={cursor}")}")).JsonAsync();
            var match = page.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("id").GetGuid() == post.Id).ToList();
            if (match.Count > 0) { item = match[0]; break; }
            cursor = page.GetProperty("nextCursor").GetString();
        } while (cursor is not null);
        Assert.Equal(["id", "communityId", "communityName", "author", "body", "createdAt", "editedAt", "submittedAt", "flaggedByScreening", "images"],
            item.EnumerateObject().Select(p => p.Name));

        var stale = await mod.PostAsJsonAsync($"/api/v1/moderation/posts/{post.Id}/approve", new { submittedAt = DateTimeOffset.UtcNow });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("ChangedDuringReview", (await stale.JsonAsync()).GetProperty("title").GetString());

        var ok = await mod.PostAsJsonAsync($"/api/v1/moderation/posts/{post.Id}/approve",
            new { submittedAt = item.GetProperty("submittedAt").GetString() });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("published", (await ok.JsonAsync()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task WithReviewOff_PostsPublishAtOnce_AsBefore()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var post = await t.PostAsync(alice, community);
        Assert.False(post.IsPending);
        Assert.True((await t.Svc(s => s.GetPostAsync(bob, post.Id))).Ok);
    }
}
