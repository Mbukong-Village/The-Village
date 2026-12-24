using System.Text.Json;
using Api.Data;
using Api.Data.Entities;
using Api.Posting;
using Api.Profiles;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// PostService against a real Postgres: who may read and write, plain text, screening, editing,
// deleting, comments and their count, locking, house rules and blocking. Screening uses the
// appsettings.json term lists ("buy followers" is blocked, "hurt myself" is flagged).
[Collection("api")]
public class PostServiceTests(ApiFactory factory)
{
    private const string Blocked = "buy followers";
    private const string Flagged = "Some nights I want to hurt myself.";

    private readonly TestPosting t = new(factory);

    private Task<T> Svc<T>(Func<PostService, Task<T>> work) => t.Svc(work);
    private Task<T> Db<T>(Func<AppDbContext, Task<T>> work) => t.Db(work);
    private Task Db(Func<AppDbContext, Task> work) => t.Db(work);
    private Task<Guid> IdOfAsync(string email) => t.IdOfAsync(email);
    private Task<Guid> WriterAsync(string role = Role.Parent, string? displayName = null) => t.WriterAsync(role, displayName);
    private Task<Guid> TopicAsync() => t.TopicAsync();
    private Task JoinAsync(Guid userId, Guid communityId) => t.JoinAsync(userId, communityId);
    private Task<(Guid Community, Guid Alice, Guid Bob)> CommunityWithTwoAsync() => t.CommunityWithTwoAsync();
    private Task<PostView> PostAsync(Guid user, Guid community, string body = "Any tips for naps?") => t.PostAsync(user, community, body);
    private Task<CommentView> CommentAsync(Guid user, Guid post, string body = "Same here!") => t.CommentAsync(user, post, body);
    private Task<List<Guid>> FeedIdsAsync(Guid user, Guid community) => t.FeedIdsAsync(user, community);
    private Task<int> CommentCountAsync(Guid post) => t.Db(db => db.Posts.Where(p => p.Id == post).Select(p => p.CommentCount).SingleAsync());

    // ---- Who may post ----

    [Fact]
    public async Task Member_Posts_AndOtherMembersSeeIt()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();

        var post = await PostAsync(alice, community);

        Assert.False(post.IsPending);
        Assert.Equal("Alice", post.Author.DisplayName);
        Assert.Contains(post.Id, await FeedIdsAsync(bob, community));
    }

    [Fact]
    public async Task NonMember_CanNeitherReadNorPost()
    {
        var (community, alice, _) = await CommunityWithTwoAsync();
        await PostAsync(alice, community);
        var outsider = await WriterAsync();

        Assert.Equal(PostingError.NotAMember, (await Svc(s => s.FeedAsync(outsider, community))).Error);
        Assert.Equal(PostingError.NotAMember, (await Svc(s => s.CreatePostAsync(outsider, community, new PostInput("hi")))).Error);
    }

    [Fact]
    public async Task FormerMember_LosesAccess()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        await Db(db => db.CommunityMemberships.Where(m => m.UserId == bob).ExecuteUpdateAsync(s => s.SetProperty(m => m.LeftAt, DateTimeOffset.UtcNow)));

        Assert.Equal(PostingError.NotAMember, (await Svc(s => s.FeedAsync(bob, community))).Error);
        var read = await Svc(s => s.GetPostAsync(bob, post.Id));
        Assert.Equal((PostingError.NotAMember, community), (read.Error!.Value, read.CommunityId!.Value));
        Assert.Null(read.Value);
        Assert.Equal(PostingError.NotAMember, (await Svc(s => s.AddCommentAsync(bob, post.Id, new PostInput("hi")))).Error);
    }

    [Fact]
    public async Task NonMember_AskingForAPost_GetsNotAMember_WithTheCommunityIdOnly()
    {
        var (community, alice, _) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        var outsider = await WriterAsync();

        var r = await Svc(s => s.GetPostAsync(outsider, post.Id));

        Assert.Equal(PostingError.NotAMember, r.Error);
        Assert.Equal(community, r.CommunityId);
        Assert.Null(r.Value);
        Assert.Equal(PostingError.NotAMember, (await Svc(s => s.FeedAsync(outsider, community))).Error);
        Assert.Equal(community, (await Svc(s => s.FeedAsync(outsider, community))).CommunityId);
    }

    [Fact]
    public async Task NonMember_AskingForAHiddenPost_GetsNotFound()
    {
        var (community, alice, _) = await CommunityWithTwoAsync();
        var deleted = await PostAsync(alice, community);
        await Svc(s => s.DeletePostAsync(alice, deleted.Id));
        var pending = await PostAsync(alice, community, Flagged);
        var outsider = await WriterAsync();

        // Deleted and pending posts don't confirm anything, even to someone who could join.
        Assert.Equal(PostingError.PostNotFound, (await Svc(s => s.GetPostAsync(outsider, deleted.Id))).Error);
        Assert.Equal(PostingError.PostNotFound, (await Svc(s => s.GetPostAsync(outsider, pending.Id))).Error);
        Assert.Null((await Svc(s => s.GetPostAsync(outsider, pending.Id))).CommunityId);
        Assert.Equal(PostingError.PostNotFound, (await Svc(s => s.GetPostAsync(outsider, Guid.NewGuid()))).Error);
    }

    [Fact]
    public async Task SuspendedMember_CannotPostOrComment()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        await Db(db => db.Users.Where(u => u.Id == bob).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UserStatus.Suspended)));

        Assert.Equal(PostingError.AccountSuspended, (await Svc(s => s.CreatePostAsync(bob, community, new PostInput("hi")))).Error);
        Assert.Equal(PostingError.AccountSuspended, (await Svc(s => s.AddCommentAsync(bob, post.Id, new PostInput("hi")))).Error);
    }

    [Fact]
    public async Task UnverifiedEmail_CannotPost()
    {
        var (community, _, bob) = await CommunityWithTwoAsync();
        await Db(db => db.Users.Where(u => u.Id == bob).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, false)));

        Assert.Equal(PostingError.EmailUnverified, (await Svc(s => s.CreatePostAsync(bob, community, new PostInput("hi")))).Error);
        Assert.Equal(PostingError.EmailUnverified, await Svc(s => s.WriteAccessAsync(bob)));
    }

    [Fact]
    public async Task HouseRules_MustBeAccepted_BeforePosting_ButNotBeforeReading()
    {
        var community = await TopicAsync();
        var carol = await IdOfAsync(await factory.CreateUserAsync());
        await JoinAsync(carol, community);

        Assert.True((await Svc(s => s.FeedAsync(carol, community))).Ok);
        Assert.Equal(PostingError.HouseRulesNotAccepted, (await Svc(s => s.CreatePostAsync(carol, community, new PostInput("hi")))).Error);

        var rules = await Svc(s => s.HouseRulesAsync(carol));
        Assert.False(rules.AcceptedByMe);
        Assert.True((await Svc(s => s.AcceptHouseRulesAsync(carol, rules.Version))).Ok);
        Assert.True((await Svc(s => s.AcceptHouseRulesAsync(carol, rules.Version))).Ok); // twice is safe
        Assert.True((await Svc(s => s.CreatePostAsync(carol, community, new PostInput("hi")))).Ok);
    }

    [Fact]
    public async Task HouseRules_OnlyTheCurrentVersion_CanBeAccepted()
    {
        var dave = await IdOfAsync(await factory.CreateUserAsync());
        var current = (await Svc(s => s.HouseRulesAsync(dave))).Version;

        Assert.Equal(PostingError.HouseRulesOutdated, (await Svc(s => s.AcceptHouseRulesAsync(dave, current + 1))).Error);
        Assert.Equal(PostingError.HouseRulesOutdated, (await Svc(s => s.AcceptHouseRulesAsync(dave, current - 1))).Error);
    }

    [Fact]
    public async Task HouseRules_NewVersion_MustBeAcceptedAgain()
    {
        var (community, alice, _) = await CommunityWithTwoAsync();
        var next = (await Svc(s => s.HouseRulesAsync(alice))).Version + 1;
        await Db(async db =>
        {
            db.HouseRules.Add(new HouseRulesVersion { Version = next, Text = "House rules, next version", PublishedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        try
        {
            Assert.Equal(PostingError.HouseRulesNotAccepted, (await Svc(s => s.CreatePostAsync(alice, community, new PostInput("hi")))).Error);
            await Svc(s => s.AcceptHouseRulesAsync(alice, next));
            Assert.True((await Svc(s => s.CreatePostAsync(alice, community, new PostInput("hi")))).Ok);
        }
        finally
        {
            // Other tests share the database: put the house rules back.
            await Db(async db =>
            {
                await db.HouseRulesAcceptances.Where(a => a.Version == next).ExecuteDeleteAsync();
                await db.HouseRules.Where(h => h.Version == next).ExecuteDeleteAsync();
            });
        }
    }

    [Fact]
    public async Task ArchivedCommunity_IsReadOnly()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        await Db(db => db.Communities.Where(c => c.Id == community).ExecuteUpdateAsync(s => s.SetProperty(c => c.ArchivedAt, DateTimeOffset.UtcNow)));

        Assert.Contains(post.Id, await FeedIdsAsync(bob, community));
        Assert.Equal(PostingError.CommunityArchived, (await Svc(s => s.CreatePostAsync(bob, community, new PostInput("hi")))).Error);
        Assert.Equal(PostingError.CommunityArchived, (await Svc(s => s.AddCommentAsync(bob, post.Id, new PostInput("hi")))).Error);
        Assert.Equal(PostingError.CommunityArchived, (await Svc(s => s.EditPostAsync(alice, post.Id, new PostInput("edited")))).Error);
        // Not members: still not found, as everywhere for archived communities.
        var outsider = await WriterAsync();
        Assert.Equal(PostingError.CommunityNotFound, (await Svc(s => s.FeedAsync(outsider, community))).Error);
    }

    [Fact]
    public async Task MonthlyCommunity_IsNotFoundForNonParents()
    {
        var monthly = await Db(db => db.Communities.Where(c => c.Key == "month-3").Select(c => c.Id).SingleAsync());
        var mentor = await WriterAsync(Role.Mentor);
        await JoinAsync(mentor, monthly); // even with a membership row

        Assert.Equal(PostingError.CommunityNotFound, (await Svc(s => s.FeedAsync(mentor, monthly))).Error);
        Assert.Equal(PostingError.CommunityNotFound, (await Svc(s => s.CreatePostAsync(mentor, monthly, new PostInput("hi")))).Error);
    }

    [Fact]
    public async Task UnknownCommunity_IsNotFound()
    {
        var alice = await WriterAsync();
        Assert.Equal(PostingError.CommunityNotFound, (await Svc(s => s.FeedAsync(alice, Guid.NewGuid()))).Error);
    }

    // ---- Plain text ----

    [Fact]
    public async Task Text_IsTrimmed_AndHtmlIsNeverStoredOrReturned()
    {
        var (community, alice, _) = await CommunityWithTwoAsync();

        var post = await PostAsync(alice, community, "  <b>Bold</b> <script>alert(1)</script> ideas  ");

        Assert.Equal("Bold alert(1) ideas", post.Body);
        Assert.Equal("Bold alert(1) ideas", await Db(db => db.Posts.Where(p => p.Id == post.Id).Select(p => p.Body).SingleAsync()));
    }

    [Fact]
    public async Task Text_LengthLimits_ForPostsAndComments()
    {
        var (community, alice, _) = await CommunityWithTwoAsync();

        Assert.Equal(PostingError.BodyEmpty, (await Svc(s => s.CreatePostAsync(alice, community, new PostInput("   ")))).Error);
        Assert.Equal(PostingError.BodyTooLong, (await Svc(s => s.CreatePostAsync(alice, community, new PostInput(new string('a', 2001))))).Error);
        var post = await PostAsync(alice, community, new string('a', 2000));
        Assert.Equal(PostingError.BodyTooLong, (await Svc(s => s.AddCommentAsync(alice, post.Id, new PostInput(new string('b', 1001))))).Error);
        Assert.Equal(PostingError.BodyEmpty, (await Svc(s => s.AddCommentAsync(alice, post.Id, new PostInput("<br>")))).Error);
        await CommentAsync(alice, post.Id, new string('b', 1000));
    }

    // ---- Screening ----

    [Fact]
    public async Task Screening_Blocked_IsRefused_AndNothingIsSaved()
    {
        var (community, alice, _) = await CommunityWithTwoAsync();

        var r = await Svc(s => s.CreatePostAsync(alice, community, new PostInput($"Want to {Blocked}?", Confirmed: true)));

        Assert.Equal(PostingError.ContentBlocked, r.Error);
        Assert.Equal(0, await Db(db => db.Posts.CountAsync(p => p.CommunityId == community)));
    }

    [Fact]
    public async Task Screening_Flagged_IsSavedPending_ShownToTheAuthorOnly()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();

        var post = await PostAsync(alice, community, Flagged);

        Assert.True(post.IsPending);
        Assert.Contains(post.Id, await FeedIdsAsync(alice, community));
        Assert.True((await Svc(s => s.GetPostAsync(alice, post.Id))).Ok);
        Assert.DoesNotContain(post.Id, await FeedIdsAsync(bob, community));
        Assert.Equal(PostingError.PostNotFound, (await Svc(s => s.GetPostAsync(bob, post.Id))).Error);
    }

    [Fact]
    public async Task Screening_PersonalDetails_NeedConfirming()
    {
        var (community, alice, _) = await CommunityWithTwoAsync();
        const string text = "Crib free to collect from 12 Oak Street, call 555-123-4567";

        var warned = await Svc(s => s.CreatePostAsync(alice, community, new PostInput(text)));
        Assert.Equal(PostingError.PersonalDetailsWarning, warned.Error);
        Assert.Equal([PersonalDetail.PhoneNumber, PersonalDetail.StreetAddress], warned.Details);
        Assert.Equal(0, await Db(db => db.Posts.CountAsync(p => p.CommunityId == community)));

        var confirmed = await Svc(s => s.CreatePostAsync(alice, community, new PostInput(text, Confirmed: true)));
        Assert.True(confirmed.Ok);
        Assert.False(confirmed.Value!.IsPending);
    }

    [Fact]
    public async Task Screening_AppliesToComments()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);

        Assert.Equal(PostingError.ContentBlocked, (await Svc(s => s.AddCommentAsync(bob, post.Id, new PostInput(Blocked)))).Error);
        Assert.Equal(PostingError.PersonalDetailsWarning, (await Svc(s => s.AddCommentAsync(bob, post.Id, new PostInput("me@example.com")))).Error);
        var flagged = await CommentAsync(bob, post.Id, Flagged);
        Assert.True(flagged.IsPending);
        Assert.Empty((await Svc(s => s.CommentsAsync(alice, post.Id))).Value!.Items);
        Assert.Single((await Svc(s => s.CommentsAsync(bob, post.Id))).Value!.Items);
        Assert.Equal(0, await CommentCountAsync(post.Id)); // pending comments aren't counted
    }

    // ---- Editing ----

    [Fact]
    public async Task Edit_ByTheAuthor_ShowsEdited()
    {
        var (community, alice, _) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        Assert.Null(post.EditedAt);

        var edited = await Svc(s => s.EditPostAsync(alice, post.Id, new PostInput("  Any tips for <i>night</i> sleep? ")));

        Assert.Equal("Any tips for night sleep?", edited.Value!.Body);
        Assert.NotNull(edited.Value.EditedAt); // the "Edited" label
    }

    [Fact]
    public async Task Edit_BySomeoneElse_IsRefused()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        var comment = await CommentAsync(alice, post.Id);

        Assert.Equal(PostingError.NotAuthor, (await Svc(s => s.EditPostAsync(bob, post.Id, new PostInput("mine now")))).Error);
        Assert.Equal(PostingError.NotAuthor, (await Svc(s => s.EditCommentAsync(bob, comment.Id, new PostInput("mine now")))).Error);
    }

    [Fact]
    public async Task Edit_IsScreenedAgain()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community, "Original");

        Assert.Equal(PostingError.ContentBlocked, (await Svc(s => s.EditPostAsync(alice, post.Id, new PostInput(Blocked)))).Error);
        Assert.Equal("Original", (await Svc(s => s.GetPostAsync(alice, post.Id))).Value!.Body);
        Assert.Equal(PostingError.PersonalDetailsWarning, (await Svc(s => s.EditPostAsync(alice, post.Id, new PostInput("call 555-123-4567")))).Error);

        var flagged = await Svc(s => s.EditPostAsync(alice, post.Id, new PostInput(Flagged)));
        Assert.True(flagged.Value!.IsPending);
        Assert.DoesNotContain(post.Id, await FeedIdsAsync(bob, community));

        // A clean edit doesn't take it out of review.
        var clean = await Svc(s => s.EditPostAsync(alice, post.Id, new PostInput("All better now")));
        Assert.True(clean.Value!.IsPending);
    }

    [Fact]
    public async Task EditComment_FlaggedLeavesTheCount()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        var comment = await CommentAsync(bob, post.Id);
        Assert.Equal(1, await CommentCountAsync(post.Id));

        var edited = await Svc(s => s.EditCommentAsync(bob, comment.Id, new PostInput(Flagged)));

        Assert.True(edited.Value!.IsPending);
        Assert.NotNull(edited.Value.EditedAt);
        Assert.Equal(0, await CommentCountAsync(post.Id));
    }

    // ---- Deleting ----

    [Fact]
    public async Task Delete_ByTheAuthor_HidesAtOnce_WithItsComments()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        var comment = await CommentAsync(bob, post.Id);

        Assert.True((await Svc(s => s.DeletePostAsync(alice, post.Id))).Ok);

        Assert.DoesNotContain(post.Id, await FeedIdsAsync(alice, community));
        Assert.DoesNotContain(post.Id, await FeedIdsAsync(bob, community));
        Assert.Equal(PostingError.PostNotFound, (await Svc(s => s.GetPostAsync(alice, post.Id))).Error);
        Assert.Equal(PostingError.PostNotFound, (await Svc(s => s.CommentsAsync(bob, post.Id))).Error);
        Assert.Equal(PostingError.CommentNotFound, (await Svc(s => s.EditCommentAsync(bob, comment.Id, new PostInput("x")))).Error);
        // Hidden, not removed: the daily purge removes it later.
        Assert.NotNull(await Db(db => db.Posts.Where(p => p.Id == post.Id).Select(p => p.DeletedAt).SingleAsync()));
        Assert.Equal(PostingError.PostNotFound, (await Svc(s => s.DeletePostAsync(alice, post.Id))).Error);
    }

    [Fact]
    public async Task Delete_BySomeoneElse_IsRefused_AndOutsidersLearnNothing()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        var outsider = await WriterAsync();

        Assert.Equal(PostingError.NotAuthor, (await Svc(s => s.DeletePostAsync(bob, post.Id))).Error);
        Assert.Equal(PostingError.NotAMember, (await Svc(s => s.DeletePostAsync(outsider, post.Id))).Error);
        Assert.Contains(post.Id, await FeedIdsAsync(bob, community));
    }

    [Fact]
    public async Task DeleteComment_ByTheAuthor_HidesItAndLowersTheCount()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        var comment = await CommentAsync(bob, post.Id);

        Assert.Equal(PostingError.NotAuthor, (await Svc(s => s.DeleteCommentAsync(alice, comment.Id))).Error);
        Assert.True((await Svc(s => s.DeleteCommentAsync(bob, comment.Id))).Ok);
        Assert.Equal(PostingError.CommentNotFound, (await Svc(s => s.DeleteCommentAsync(bob, comment.Id))).Error);

        Assert.Empty((await Svc(s => s.CommentsAsync(alice, post.Id))).Value!.Items);
        Assert.Equal(0, await CommentCountAsync(post.Id));
    }

    // ---- Comments and locking ----

    [Fact]
    public async Task Comments_AreOneLevel_OldestFirst_AndCounted()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        var first = await CommentAsync(bob, post.Id, "first");
        var second = await CommentAsync(alice, post.Id, "second");

        var comments = (await Svc(s => s.CommentsAsync(bob, post.Id))).Value!.Items;
        Assert.Equal([first.Id, second.Id], comments.Select(c => c.Id));
        Assert.All(comments, c => Assert.Equal(post.Id, c.PostId));
        Assert.Equal(2, (await Svc(s => s.GetPostAsync(bob, post.Id))).Value!.CommentCount);
    }

    [Fact]
    public async Task Comments_CountStaysRight_WhenManyArriveTogether()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);

        await Task.WhenAll(Enumerable.Range(0, 10).Select(i => CommentAsync(i % 2 == 0 ? alice : bob, post.Id, $"comment {i}")));

        Assert.Equal(10, await CommentCountAsync(post.Id));
    }

    [Fact]
    public async Task LockedPost_AcceptsNoNewComments_UntilUnlocked()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        var admin = await IdOfAsync(await factory.AdminEmailAsync());

        Assert.Equal(PostingError.NotModerator, (await Svc(s => s.SetLockedAsync(alice, post.Id, true))).Error);
        Assert.True((await Svc(s => s.SetLockedAsync(admin, post.Id, true))).Ok);

        Assert.True((await Svc(s => s.GetPostAsync(bob, post.Id))).Value!.IsLocked);
        Assert.Equal(PostingError.PostLocked, (await Svc(s => s.AddCommentAsync(bob, post.Id, new PostInput("hi")))).Error);
        Assert.Equal(PostingError.PostLocked, (await Svc(s => s.AddCommentAsync(alice, post.Id, new PostInput("hi")))).Error);

        Assert.True((await Svc(s => s.SetLockedAsync(admin, post.Id, false))).Ok);
        await CommentAsync(bob, post.Id);
    }

    [Fact]
    public async Task PendingPost_TakesNoComments()
    {
        var (community, alice, _) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community, Flagged);

        Assert.Equal(PostingError.PostAwaitingReview, (await Svc(s => s.AddCommentAsync(alice, post.Id, new PostInput("hi")))).Error);
    }

    // ---- Blocking ----

    [Fact]
    public async Task Blocking_HidesContent_InBothDirections()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var alicePost = await PostAsync(alice, community, "from Alice");
        var bobPost = await PostAsync(bob, community, "from Bob");
        var shared = await PostAsync(alice, community, "thread");
        await CommentAsync(bob, shared.Id, "Bob's comment");

        Assert.True((await Svc(s => s.BlockAuthorAsync(alice, ReportTarget.Post, bobPost.Id))).Ok);
        // His post is now hidden from her, so it can't be found again.
        Assert.Equal(PostingError.PostNotFound, (await Svc(s => s.BlockAuthorAsync(alice, ReportTarget.Post, bobPost.Id))).Error);

        // Alice no longer sees Bob's content...
        Assert.DoesNotContain(bobPost.Id, await FeedIdsAsync(alice, community));
        Assert.Empty((await Svc(s => s.CommentsAsync(alice, shared.Id))).Value!.Items);
        // ...and Bob no longer sees Alice's, nor can he comment on it.
        var bobFeed = await FeedIdsAsync(bob, community);
        Assert.DoesNotContain(alicePost.Id, bobFeed);
        Assert.DoesNotContain(shared.Id, bobFeed);
        Assert.Equal(PostingError.PostNotFound, (await Svc(s => s.GetPostAsync(bob, alicePost.Id))).Error);
        Assert.Equal(PostingError.PostNotFound, (await Svc(s => s.AddCommentAsync(bob, alicePost.Id, new PostInput("hi")))).Error);

        await Svc(async s => { await s.UnblockAsync(alice, bob); return true; });
        Assert.Contains(bobPost.Id, await FeedIdsAsync(alice, community));
        Assert.Contains(alicePost.Id, await FeedIdsAsync(bob, community));
    }

    [Fact]
    public async Task Blocking_ByComment_AndNeverYourself()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);
        var comment = await CommentAsync(bob, post.Id);

        Assert.Equal(PostingError.CannotBlockSelf, (await Svc(s => s.BlockAuthorAsync(alice, ReportTarget.Post, post.Id))).Error);
        Assert.True((await Svc(s => s.BlockAuthorAsync(alice, ReportTarget.Comment, comment.Id))).Ok);
        Assert.Equal(1, await Db(db => db.UserBlocks.CountAsync(b => b.BlockerId == alice && b.BlockedId == bob)));
    }

    // ---- Paging and privacy ----

    [Fact]
    public async Task Feed_IsNewestFirst_TwentyAPage()
    {
        var (community, alice, bob) = await CommunityWithTwoAsync();
        var created = new List<Guid>();
        for (var i = 0; i < 25; i++) created.Add((await PostAsync(i % 2 == 0 ? alice : bob, community, $"post {i}")).Id);

        var first = (await Svc(s => s.FeedAsync(bob, community))).Value!;
        var second = (await Svc(s => s.FeedAsync(bob, community, first.NextCursor))).Value!;

        Assert.Equal(20, first.Items.Count);
        Assert.NotNull(first.NextCursor);
        Assert.Equal(5, second.Items.Count);
        Assert.Null(second.NextCursor);
        Assert.Equal(Enumerable.Reverse(created), first.Items.Concat(second.Items).Select(p => p.Id));
    }

    [Fact]
    public async Task Feed_BadCursor_StartsFromTheTop()
    {
        var (community, alice, _) = await CommunityWithTwoAsync();
        var post = await PostAsync(alice, community);

        Assert.Equal([post.Id], (await Svc(s => s.FeedAsync(alice, community, "not-a-cursor"))).Value!.Items.Select(p => p.Id));
    }

    [Fact]
    public async Task Views_ShowTheDisplayNameOnly_NeverEmailsOrUserIds()
    {
        var community = await TopicAsync();
        var mentor = await WriterAsync(Role.Mentor, displayName: "Morgan");
        var parent = await WriterAsync();
        await JoinAsync(mentor, community);
        await JoinAsync(parent, community);
        var post = await PostAsync(mentor, community);
        await CommentAsync(parent, post.Id);

        var view = (await Svc(s => s.GetPostAsync(parent, post.Id))).Value!;
        var comments = (await Svc(s => s.CommentsAsync(parent, post.Id))).Value!;
        var json = JsonSerializer.Serialize(new { view, comments });

        Assert.Equal(new PublicProfile("Morgan"), view.Author);
        Assert.Equal(new PublicProfile(PublicProfile.DefaultDisplayName), comments.Items[0].Author);
        Assert.DoesNotContain(Role.Mentor, json); // display name only
        Assert.False(view.IsMine);
        Assert.True(comments.Items[0].IsMine);
        Assert.DoesNotContain(mentor.ToString(), json);
        Assert.DoesNotContain(parent.ToString(), json);
        Assert.DoesNotContain("@", json);
    }
}
