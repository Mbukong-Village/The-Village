using Api.Data.Entities;
using Api.Posting;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// The daily purge: deleted posts and comments are removed for good after 30 days, unless something
// has an open report. Other tests share the database, so each test checks only its own rows.
[Collection("api")]
public class ContentPurgeJobTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private Task<PurgeResult> PurgeAsync() => factory.Services.GetRequiredService<IContentPurgeJob>().RunAsync();

    private Task DeletedDaysAgoAsync(Guid postId, int days) => t.Db(db =>
        db.Posts.Where(p => p.Id == postId).ExecuteUpdateAsync(s => s.SetProperty(p => p.DeletedAt, DateTimeOffset.UtcNow.AddDays(-days))));

    private Task CommentDeletedDaysAgoAsync(Guid commentId, int days) => t.Db(db =>
        db.PostComments.Where(c => c.Id == commentId).ExecuteUpdateAsync(s => s.SetProperty(c => c.DeletedAt, DateTimeOffset.UtcNow.AddDays(-days))));

    private Task ReportAsync(ReportTarget target, Guid id, ReportStatus status = ReportStatus.Open) => t.Db(async db =>
    {
        db.ContentReports.Add(new ContentReport
        {
            Id = Guid.NewGuid(), TargetType = target, TargetId = id, Reason = "harmful", Status = status, CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    });

    private Task<bool> PostExistsAsync(Guid id) => t.Db(db => db.Posts.AnyAsync(p => p.Id == id));
    private Task<bool> CommentExistsAsync(Guid id) => t.Db(db => db.PostComments.AnyAsync(c => c.Id == id));

    [Fact]
    public async Task PostDeletedOver30DaysAgo_IsRemoved_WithItsCommentsAndLikes()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var post = await t.PostAsync(alice, community);
        var comment = await t.CommentAsync(bob, post.Id);
        await t.Engagement(e => e.LikeAsync(bob, post.Id));
        await DeletedDaysAgoAsync(post.Id, 31);

        await PurgeAsync();

        Assert.False(await PostExistsAsync(post.Id));
        Assert.False(await CommentExistsAsync(comment.Id));
        Assert.False(await t.Db(db => db.PostLikes.AnyAsync(l => l.PostId == post.Id)));
    }

    [Fact]
    public async Task PostDeletedLessThan30DaysAgo_IsKept()
    {
        var (community, alice, _) = await t.CommunityWithTwoAsync();
        var post = await t.PostAsync(alice, community);
        await DeletedDaysAgoAsync(post.Id, 29);

        await PurgeAsync();

        Assert.True(await PostExistsAsync(post.Id));
    }

    [Fact]
    public async Task PostsThatWereNeverDeleted_AreKept()
    {
        var (community, alice, _) = await t.CommunityWithTwoAsync();
        var post = await t.PostAsync(alice, community);
        await t.Db(db => db.Posts.Where(p => p.Id == post.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, DateTimeOffset.UtcNow.AddDays(-400))));

        await PurgeAsync();

        Assert.True(await PostExistsAsync(post.Id));
    }

    [Fact]
    public async Task OpenReport_KeepsAPost_AClosedOneDoesNot()
    {
        var (community, alice, _) = await t.CommunityWithTwoAsync();
        var reported = await t.PostAsync(alice, community, "reported");
        var dismissed = await t.PostAsync(alice, community, "dismissed");
        await ReportAsync(ReportTarget.Post, reported.Id);
        await ReportAsync(ReportTarget.Post, dismissed.Id, ReportStatus.Dismissed);
        await DeletedDaysAgoAsync(reported.Id, 45);
        await DeletedDaysAgoAsync(dismissed.Id, 45);

        await PurgeAsync();

        Assert.True(await PostExistsAsync(reported.Id));
        Assert.False(await PostExistsAsync(dismissed.Id));
    }

    [Fact]
    public async Task OpenReportOnAComment_KeepsTheCommentAndItsPost()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var post = await t.PostAsync(alice, community);
        var comment = await t.CommentAsync(bob, post.Id);
        await ReportAsync(ReportTarget.Comment, comment.Id);
        await DeletedDaysAgoAsync(post.Id, 40);
        await CommentDeletedDaysAgoAsync(comment.Id, 40);

        await PurgeAsync();

        Assert.True(await PostExistsAsync(post.Id));
        Assert.True(await CommentExistsAsync(comment.Id));
    }

    [Fact]
    public async Task CommentDeletedOver30DaysAgo_IsRemoved_UnlessReported()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var post = await t.PostAsync(alice, community);
        var old = await t.CommentAsync(bob, post.Id, "old");
        var reported = await t.CommentAsync(bob, post.Id, "reported");
        var recent = await t.CommentAsync(bob, post.Id, "recent");
        await CommentDeletedDaysAgoAsync(old.Id, 31);
        await CommentDeletedDaysAgoAsync(reported.Id, 31);
        await CommentDeletedDaysAgoAsync(recent.Id, 10);
        await ReportAsync(ReportTarget.Comment, reported.Id);

        await PurgeAsync();

        Assert.False(await CommentExistsAsync(old.Id));
        Assert.True(await CommentExistsAsync(reported.Id));
        Assert.True(await CommentExistsAsync(recent.Id));
        Assert.True(await PostExistsAsync(post.Id));
    }

    [Fact]
    public async Task DeletedCommentUnderAReportedPost_IsKept()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var post = await t.PostAsync(alice, community);
        var comment = await t.CommentAsync(bob, post.Id);
        await ReportAsync(ReportTarget.Post, post.Id);
        await CommentDeletedDaysAgoAsync(comment.Id, 31);

        await PurgeAsync();

        Assert.True(await CommentExistsAsync(comment.Id));
    }

    [Fact]
    public async Task Run_IsRecorded_ForTheCatchUpCheck()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        await PurgeAsync();

        var last = await t.Db(db => db.ScheduledJobRuns.Where(r => r.JobName == ContentPurgeJob.JobName)
            .Select(r => r.LastCompletedAt).SingleAsync());
        Assert.True(last >= before);
    }
}
