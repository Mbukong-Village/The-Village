using Api.Audit;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Api.Videos;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// The video tables (videos, rights_declarations, video_reviews, video_removals), notifications, video
// reports, the Creator badge, and the provider the API is configured with.
[Collection("api")]
public class VideoTableTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private Guid _community;

    private Video NewVideo(Guid uploader, string providerId) => new()
    {
        Id = Guid.NewGuid(), UploaderId = uploader, CommunityId = _community, ProviderVideoId = providerId, Title = "A video",
        Status = VideoStatus.Draft, ContentType = "video/mp4", DeclaredSizeBytes = 1000,
        UploadExpiresAt = DateTimeOffset.UtcNow.AddHours(1), CreatedAt = DateTimeOffset.UtcNow,
    };

    private async Task<Guid> UploaderAsync()
    {
        _community = await t.TopicAsync();
        return await t.WriterAsync(Role.Mentor);
    }

    [Fact]
    public async Task AVideo_IsSaved_WithItsStatusAsText()
    {
        var uploader = await UploaderAsync();
        var video = NewVideo(uploader, Guid.NewGuid().ToString());
        await t.Db(async db => { db.Videos.Add(video); await db.SaveChangesAsync(); });

        var status = await t.Db(db => db.Database
            .SqlQuery<string>($"SELECT status AS \"Value\" FROM videos WHERE id = {video.Id}").SingleAsync());
        Assert.Equal("Draft", status);
    }

    [Fact]
    public async Task TheProviderId_IsUnique()
    {
        var uploader = await UploaderAsync();
        var providerId = Guid.NewGuid().ToString();
        await t.Db(async db => { db.Videos.Add(NewVideo(uploader, providerId)); await db.SaveChangesAsync(); });

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            t.Db(async db => { db.Videos.Add(NewVideo(uploader, providerId)); await db.SaveChangesAsync(); }));
    }

    [Fact]
    public async Task ABlankTitle_IsRefusedByTheDatabase()
    {
        var uploader = await UploaderAsync();
        var video = NewVideo(uploader, Guid.NewGuid().ToString());
        video.Title = "   ";
        await Assert.ThrowsAsync<DbUpdateException>(() => t.Db(async db => { db.Videos.Add(video); await db.SaveChangesAsync(); }));
    }

    [Fact]
    public async Task ARightsDeclaration_IsOnePerVideo_AndGoesWithIt()
    {
        var uploader = await UploaderAsync();
        var video = NewVideo(uploader, Guid.NewGuid().ToString());
        await t.Db(async db =>
        {
            db.Videos.Add(video);
            db.RightsDeclarations.Add(new RightsDeclaration { VideoId = video.Id, UserId = uploader, DeclarationVersion = 1, AcceptedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => t.Db(async db =>
        {
            db.RightsDeclarations.Add(new RightsDeclaration { VideoId = video.Id, UserId = uploader, DeclarationVersion = 1, AcceptedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }));
        await Assert.ThrowsAsync<DbUpdateException>(() => t.Db(async db =>
        {
            db.RightsDeclarations.Add(new RightsDeclaration { VideoId = Guid.NewGuid(), UserId = uploader, DeclarationVersion = 1, AcceptedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }));

        await t.Db(db => db.Videos.Where(v => v.Id == video.Id).ExecuteDeleteAsync());
        Assert.False(await t.Db(db => db.RightsDeclarations.AnyAsync(d => d.VideoId == video.Id)));
    }

    [Fact]
    public async Task AVideoNeedsACommunity_AndACommunityWithVideosCantBeDeleted()
    {
        var uploader = await UploaderAsync();
        var orphan = NewVideo(uploader, Guid.NewGuid().ToString());
        orphan.CommunityId = Guid.NewGuid();
        await Assert.ThrowsAsync<DbUpdateException>(() => t.Db(async db => { db.Videos.Add(orphan); await db.SaveChangesAsync(); }));

        await t.Db(async db => { db.Videos.Add(NewVideo(uploader, Guid.NewGuid().ToString())); await db.SaveChangesAsync(); });
        await Assert.ThrowsAnyAsync<Exception>(() => t.Db(db => db.Communities.Where(c => c.Id == _community).ExecuteDeleteAsync()));
    }

    [Fact]
    public async Task TheVideoTables_HoldNoSecretsTokensOrFilePaths()
    {
        var columns = await t.Db(db => db.Database.SqlQuery<string>($"""
            SELECT table_name || '.' || column_name AS "Value" FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name IN ('videos', 'rights_declarations', 'video_reviews', 'video_removals', 'notifications')
            """).ToListAsync());
        Assert.Contains("videos.provider_video_id", columns);
        Assert.Contains("videos.thumbnail_file_name", columns);
        Assert.DoesNotContain(columns, c => c.Contains("key") || c.Contains("secret") || c.Contains("token") || c.Contains("signature")
            || c.Contains("path") || c.Contains("url") || c.Contains("folder"));
    }

    [Fact]
    public async Task TheIndexes_ServeUploaderAndCommunityLists()
    {
        var indexes = await t.Db(db => db.Database.SqlQuery<string>($"""
            SELECT indexdef AS "Value" FROM pg_indexes WHERE tablename = 'videos'
            """).ToListAsync());
        Assert.Contains(indexes, i => i.Contains("ix_videos_community_published") && i.Contains("(community_id, published_at DESC)")
            && i.Contains("WHERE (((status)::text = 'Published'::text) AND (deleted_at IS NULL))"));
        Assert.Contains(indexes, i => i.Contains("ix_videos_uploader") && i.Contains("(uploader_id, created_at DESC)"));
        Assert.Contains(indexes, i => i.Contains("UNIQUE INDEX ix_videos_provider_video_id"));
    }

    // ---- Reviews, removals, notifications and reports ----

    private async Task<(Guid Uploader, Video Video)> SavedVideoAsync(VideoStatus status = VideoStatus.Published)
    {
        var uploader = await UploaderAsync();
        var video = NewVideo(uploader, Guid.NewGuid().ToString());
        video.Status = status;
        await t.Db(async db => { db.Videos.Add(video); await db.SaveChangesAsync(); });
        return (uploader, video);
    }

    private Task SaveAsync(object row) => t.Db(async db => { db.Add(row); await db.SaveChangesAsync(); });

    private static VideoReview Review(Guid videoId, VideoReviewDecision decision, VideoRejectReason? reason = null, string? note = null, bool kidSafe = false) =>
        new() { Id = Guid.NewGuid(), VideoId = videoId, Decision = decision, Reason = reason, Note = note, KidSafe = kidSafe, CreatedAt = DateTimeOffset.UtcNow };

    [Fact]
    public async Task AReview_RejectsWithAReason_ApprovesWithout_AndOtherNeedsANote()
    {
        var (_, video) = await SavedVideoAsync();
        await SaveAsync(Review(video.Id, VideoReviewDecision.Approved, kidSafe: true));
        await SaveAsync(Review(video.Id, VideoReviewDecision.Rejected, VideoRejectReason.Privacy));
        await SaveAsync(Review(video.Id, VideoReviewDecision.Rejected, VideoRejectReason.Other, "Wrong community for this"));

        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Review(video.Id, VideoReviewDecision.Rejected)));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Review(video.Id, VideoReviewDecision.Approved, VideoRejectReason.Unsafe)));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Review(video.Id, VideoReviewDecision.Rejected, VideoRejectReason.Other)));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Review(video.Id, VideoReviewDecision.Rejected, VideoRejectReason.Other, "  ")));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Review(video.Id, VideoReviewDecision.Rejected, VideoRejectReason.Rights, kidSafe: true)));

        var reason = await t.Db(db => db.Database.SqlQuery<string>($"SELECT reason AS \"Value\" FROM video_reviews WHERE video_id = {video.Id} AND reason IS NOT NULL ORDER BY reason").FirstAsync());
        Assert.Equal("Other", reason);
    }

    [Fact]
    public async Task OnlyOneRemoval_IsInForce_AndTheEvidenceStaysAfterRestoring()
    {
        var (uploader, video) = await SavedVideoAsync(VideoStatus.Removed);
        VideoRemoval Removal(VideoRejectReason reason = VideoRejectReason.Unsafe, string? note = null) => new()
        {
            Id = Guid.NewGuid(), VideoId = video.Id, Reason = reason, Note = note, RemovedAt = DateTimeOffset.UtcNow,
            UploaderId = uploader, CommunityId = video.CommunityId, Title = video.Title,
        };
        var first = Removal();
        await SaveAsync(first);
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Removal()));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Removal(VideoRejectReason.Other)));

        await t.Db(db => db.VideoRemovals.Where(r => r.Id == first.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.RestoredAt, DateTimeOffset.UtcNow)));
        await SaveAsync(Removal(VideoRejectReason.Other, "Shared again with the same problem"));
        Assert.Equal(2, await t.Db(db => db.VideoRemovals.CountAsync(r => r.VideoId == video.Id)));
        Assert.Equal("Removed", await t.Db(db => db.Database.SqlQuery<string>($"SELECT status AS \"Value\" FROM videos WHERE id = {video.Id}").SingleAsync()));
    }

    [Fact]
    public async Task Notifications_GoWithTheirPerson_AndOutliveTheVideoRow()
    {
        var (uploader, video) = await SavedVideoAsync();
        var note = new Notification { Id = Guid.NewGuid(), UserId = uploader, Kind = NotificationKind.VideoApproved, VideoId = video.Id, CreatedAt = DateTimeOffset.UtcNow };
        await SaveAsync(note);
        Assert.Equal("VideoApproved", await t.Db(db => db.Database.SqlQuery<string>($"SELECT kind AS \"Value\" FROM notifications WHERE id = {note.Id}").SingleAsync()));

        await t.Db(db => db.Videos.Where(v => v.Id == video.Id).ExecuteDeleteAsync());
        Assert.Null(await t.Db(db => db.Notifications.Where(n => n.Id == note.Id).Select(n => n.VideoId).SingleAsync()));

        await t.Db(db => db.Users.Where(u => u.Id == uploader).ExecuteDeleteAsync());
        Assert.False(await t.Db(db => db.Notifications.AnyAsync(n => n.Id == note.Id)));
    }

    [Fact]
    public async Task Reports_TakeVideos_OncePerPerson()
    {
        var (_, video) = await SavedVideoAsync();
        var reporter = await t.WriterAsync();
        ContentReport Report(Guid? by) => new()
        {
            Id = Guid.NewGuid(), TargetType = ReportTarget.Video, TargetId = video.Id, ReporterId = by, Reason = "harmful",
            Note = "Shows another family's child", Status = ReportStatus.Open, CreatedAt = DateTimeOffset.UtcNow,
        };
        await SaveAsync(Report(reporter));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Report(reporter)));
        // Reports whose reporters deleted their accounts don't clash.
        await SaveAsync(Report(null));
        await SaveAsync(Report(null));
        Assert.Equal("Video", await t.Db(db => db.Database.SqlQuery<string>(
            $"SELECT DISTINCT target_type AS \"Value\" FROM content_reports WHERE target_id = {video.Id}").SingleAsync()));
    }

    // ---- The Creator badge ----

    [Fact]
    public async Task Creator_IsGrantedOnlyByAnAdmin_AndOpensNoCommunitiesOnItsOwn()
    {
        Assert.DoesNotContain(Role.Creator, Role.SelfSelectable);
        Assert.True(await t.Db(db => db.Roles.AnyAsync(r => r.Name == Role.Creator)));

        // Not at sign-up.
        var signup = await factory.CreateApiClient().PostAsJsonAsync("/api/v1/auth/register", new
        {
            email = TestApi.NewEmail(), password = TestApi.Password, dateOfBirth = "1990-01-01", role = Role.Creator,
        });
        Assert.Equal(HttpStatusCode.BadRequest, signup.StatusCode);

        // Not through the general roles endpoint either: the badge has its own, which needs a reason.
        var email = await factory.CreateUserAsync(Role.Parent);
        var id = await t.IdOfAsync(email);
        var admin = await factory.CookieClientAsync(await factory.AdminEmailAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { Role.Creator })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/v1/users/{id}/creator", new { granted = true, reason = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync($"/api/v1/users/{id}/creator", new { granted = true, reason = new string('a', 501) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"/api/v1/users/{Guid.NewGuid()}/creator", new { granted = true, reason = "x" })).StatusCode);

        // An Admin grants it, with a reason in the audit entry; on its own it doesn't open communities.
        var granted = await admin.PutAsJsonAsync($"/api/v1/users/{id}/creator", new { granted = true, reason = "Runs the sleep clinic" });
        Assert.Equal(HttpStatusCode.OK, granted.StatusCode);
        Assert.Contains(Role.Creator, (await granted.JsonAsync()).GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        var entry = await t.Db(db => db.AuditLog.SingleAsync(a => a.TargetId == id && a.Action == AuditActions.CreatorGranted));
        Assert.Contains("Runs the sleep clinic", entry.Details);
        await t.Db(db => db.UserRoles.Where(ur => ur.UserId == id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == Role.Parent)).ExecuteDeleteAsync());
        var creator = await factory.CookieClientAsync(email);
        Assert.Equal(HttpStatusCode.Forbidden, (await creator.GetAsync("/api/v1/communities")).StatusCode);

        // Granting again changes nothing and isn't audited; replacing roles keeps the badge.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/v1/users/{id}/creator", new { granted = true, reason = "again" })).StatusCode);
        Assert.Equal(1, await t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == id && a.Action == AuditActions.CreatorGranted)));
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { Role.Parent })).StatusCode);
        Assert.True(await HasCreatorAsync(id));

        // Nobody else can grant it.
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync(Role.Parent));
        Assert.Equal(HttpStatusCode.Forbidden, (await parent.PutAsJsonAsync($"/api/v1/users/{id}/creator", new { granted = false, reason = "no" })).StatusCode);
        Assert.True(await HasCreatorAsync(id));

        // The Admin removes it, again with a reason.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/v1/users/{id}/creator", new { granted = false, reason = "Clinic closed" })).StatusCode);
        Assert.False(await HasCreatorAsync(id));
        Assert.Equal(1, await t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == id && a.Action == AuditActions.CreatorRemoved)));
    }

    private Task<bool> HasCreatorAsync(Guid userId) =>
        t.Db(db => db.UserRoles.AnyAsync(ur => ur.UserId == userId && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == Role.Creator)));

    [Fact]
    public void TheApi_UsesTheFakeProvider() =>
        Assert.IsType<FakeVideoProvider>(factory.Services.GetRequiredService<IVideoProvider>());

    [Fact]
    public void Bunny_IsUsed_WhenConfigured()
    {
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Video:Provider", "Bunny");
            b.UseSetting("Video:Bunny:LibraryId", "12345");
            b.UseSetting("Video:Bunny:ApiKey", "api-key");
            b.UseSetting("Video:Bunny:TokenKey", "token-key");
            b.UseSetting("Video:Bunny:CdnHostname", "vz-test.b-cdn.net");
            b.UseSetting("Video:Bunny:WebhookKey", "webhook-key");
        });
        Assert.IsType<BunnyStreamProvider>(app.Services.GetRequiredService<IVideoProvider>());
    }

    [Fact]
    public void Bunny_WithoutItsSettings_StopsTheApiFromStarting_NamingThemButNoValues()
    {
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Video:Provider", "Bunny");
            b.UseSetting("Video:Bunny:ApiKey", "api-key-value");
        });
        var e = Assert.ThrowsAny<Exception>(() => app.CreateClient()).ToString();
        Assert.Contains("Video:Bunny:LibraryId", e);
        Assert.Contains("Video:Bunny:TokenKey", e);
        Assert.DoesNotContain("api-key-value", e);
    }

    [Fact]
    public void AnUnknownProvider_StopsTheApiFromStarting()
    {
        using var app = factory.WithWebHostBuilder(b => b.UseSetting("Video:Provider", "Mux"));
        Assert.Contains("Unknown Video:Provider 'Mux'", Assert.ThrowsAny<Exception>(() => app.CreateClient()).ToString());
    }

    // ---- Views, comments and likes ----

    private async Task<(Guid Video, Guid Uploader)> SavedVideoIdAsync()
    {
        var (uploader, video) = await SavedVideoAsync();
        return (video.Id, uploader);
    }

    [Fact]
    public async Task AVideo_StartsWithNoLikesCommentsOrViews_AndCountsCantGoNegative()
    {
        var (video, _) = await SavedVideoIdAsync();
        var row = await t.Db(db => db.Videos.AsNoTracking().SingleAsync(v => v.Id == video));
        Assert.Equal((0, 0, 0, (DateTimeOffset?)null), (row.LikeCount, row.CommentCount, row.ViewCount, row.EditedAt));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            t.Db(db => db.Videos.Where(v => v.Id == video).ExecuteUpdateAsync(s => s.SetProperty(v => v.LikeCount, -1))));
    }

    [Fact]
    public async Task ViewsAndLikes_AreOnePerPerson()
    {
        var (video, _) = await SavedVideoIdAsync();
        var viewer = await t.WriterAsync();
        await SaveAsync(new VideoViewRecord { VideoId = video, UserId = viewer, ViewedAt = DateTimeOffset.UtcNow });
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(new VideoViewRecord { VideoId = video, UserId = viewer, ViewedAt = DateTimeOffset.UtcNow }));
        await SaveAsync(new VideoLike { VideoId = video, UserId = viewer, CreatedAt = DateTimeOffset.UtcNow });
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(new VideoLike { VideoId = video, UserId = viewer, CreatedAt = DateTimeOffset.UtcNow }));
    }

    [Fact]
    public async Task Comments_CantBeBlank_TheirLikesAreOnePerPerson_AndAllGoWithTheVideo()
    {
        var (video, uploader) = await SavedVideoIdAsync();
        VideoComment Comment(string body) => new()
        {
            Id = Guid.NewGuid(), VideoId = video, AuthorId = uploader, Body = body, Status = ContentStatus.Published, CreatedAt = DateTimeOffset.UtcNow,
        };
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Comment("   ")));
        var comment = Comment("Lovely, thank you");
        await SaveAsync(comment);
        Assert.Equal("Published", await t.Db(db => db.Database.SqlQuery<string>($"SELECT status AS \"Value\" FROM video_comments WHERE id = {comment.Id}").SingleAsync()));
        var liker = await t.WriterAsync();
        await SaveAsync(new VideoCommentLike { CommentId = comment.Id, UserId = liker, CreatedAt = DateTimeOffset.UtcNow });
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(new VideoCommentLike { CommentId = comment.Id, UserId = liker, CreatedAt = DateTimeOffset.UtcNow }));
        await SaveAsync(new VideoViewRecord { VideoId = video, UserId = liker, ViewedAt = DateTimeOffset.UtcNow });
        await SaveAsync(new VideoLike { VideoId = video, UserId = liker, CreatedAt = DateTimeOffset.UtcNow });

        await t.Db(db => db.Videos.Where(v => v.Id == video).ExecuteDeleteAsync());
        Assert.False(await t.Db(db => db.VideoComments.AnyAsync(c => c.VideoId == video)));
        Assert.False(await t.Db(db => db.VideoCommentLikes.AnyAsync(l => l.CommentId == comment.Id)));
        Assert.False(await t.Db(db => db.VideoLikes.AnyAsync(l => l.VideoId == video)));
        Assert.False(await t.Db(db => db.VideoViews.AnyAsync(v => v.VideoId == video)));
    }

    [Fact]
    public async Task TheCommentThreadIndex_ServesOldestFirst_SkippingDeleted()
    {
        var indexes = await t.Db(db => db.Database.SqlQuery<string>($"""
            SELECT indexdef AS "Value" FROM pg_indexes WHERE tablename = 'video_comments'
            """).ToListAsync());
        Assert.Contains(indexes, i => i.Contains("ix_video_comments_thread") && i.Contains("(video_id, created_at, id)") && i.Contains("deleted_at IS NULL"));
        Assert.Contains(indexes, i => i.Contains("ix_video_comments_author") && i.Contains("(author_id, created_at)"));
    }
}
