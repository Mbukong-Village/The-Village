using Api.Data;
using Api.Data.Entities;
using Api.Posting;
using Api.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Videos;

// Who is looking: reviewers are Moderators and Admins; only Admins see the kid-safe flag.
public record VideoViewer(Guid UserId, bool IsReviewer, bool IsAdmin, IReadOnlySet<Guid> Memberships, IReadOnlySet<Guid> HiddenAuthors, bool IsParent);

// The community a non-member is asked to join (NotAMember): its id and name, nothing about the video.
public record JoinCommunity(Guid CommunityId, string CommunityName);

/*
 * Publishing (SPEC.md Sprint 5): the one place that decides who can see and watch a video, builds what
 * a video looks like to each viewer, lists a community's published videos, and makes the moves in and
 * out of Published. Every endpoint that returns a video or a playback link goes through CanSee/CanWatch
 * here, so a video is only visible to anyone but its uploader and reviewers while it is Published.
 */
public class PublishingService(AppDbContext db, PostService posts, IVideoProvider provider, TimeProvider time, IOptions<VideoSettings> settings)
{
    public const int PageSize = 20;
    // Reviewers get shorter playback links than viewers.
    public static readonly TimeSpan ReviewerPlaybackLifetime = TimeSpan.FromMinutes(15);

    public async Task<VideoViewer> ViewerAsync(Guid userId, CancellationToken ct = default)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        var isAdmin = await db.UserRoles.Where(ur => ur.UserId == userId)
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name).AnyAsync(n => n == Role.Admin, ct);
        return new VideoViewer(userId, reader.IsModerator, isAdmin, reader.Memberships, reader.HiddenAuthors, reader.IsParent);
    }

    public static VideoError? CanSee(VideoViewer viewer, Video v) =>
        v.DeletedAt is not null ? VideoError.VideoNotFound
            : VideoRules.CanSee(v.Status, v.UploaderId == viewer.UserId, viewer.IsReviewer, viewer.HiddenAuthors.Contains(v.UploaderId));

    // A video refused by processing (failure_code set) has no copy left to play.
    public static VideoError? CanWatch(VideoViewer viewer, Video v) =>
        v.DeletedAt is not null || v.FailureCode is not null ? VideoError.VideoNotFound
            : VideoRules.CanWatch(v.Status, v.UploaderId == viewer.UserId, viewer.IsReviewer, viewer.HiddenAuthors.Contains(v.UploaderId));

    // Everything that shows a video, its playback link or takes a report goes through here: CanSee (or
    // CanWatch), then the community rule. Only NotAMember carries anything back: the community to join.
    public async Task<(VideoError? Error, JoinCommunity? Join)> AccessAsync(VideoViewer viewer, Video video, bool watch, CancellationToken ct)
    {
        if ((watch ? CanWatch(viewer, video) : CanSee(viewer, video)) is { } error) return (error, null);
        var mine = video.UploaderId == viewer.UserId;
        if (mine || viewer.IsReviewer) return (null, null);
        var c = await db.Communities.AsNoTracking().Where(x => x.Id == video.CommunityId)
            .Select(x => new { x.Name, x.Kind, x.IsActive, x.ArchivedAt }).SingleOrDefaultAsync(ct);
        var reach = VideoRules.CanReach(mine, viewer.IsReviewer,
            communityVisible: c is not null && (viewer.IsParent || c.Kind == CommunityKind.Topic),
            isMember: viewer.Memberships.Contains(video.CommunityId),
            communityClosed: c is null || c.ArchivedAt is not null || !c.IsActive);
        return reach == VideoError.NotAMember ? (reach, new JoinCommunity(video.CommunityId, c!.Name)) : (reach, null);
    }

    // A signed playback link, for anyone who can watch. Reviewers watching someone else's video that
    // isn't published get a shorter one.
    public async Task<VideoResult<PlaybackView>> PlaybackAsync(Guid userId, Guid videoId, bool reviewing = false, CancellationToken ct = default)
    {
        var viewer = await ViewerAsync(userId, ct);
        if (reviewing && !viewer.IsReviewer) return VideoError.NotModerator;
        var video = await db.Videos.AsNoTracking().SingleOrDefaultAsync(v => v.Id == videoId, ct);
        if (video is null) return VideoError.VideoNotFound;
        if (await AccessAsync(viewer, video, watch: true, ct) is ({ } error, var join)) return new VideoResult<PlaybackView>(default, error, Join: join);
        var lifetime = reviewing ? ReviewerPlaybackLifetime : TimeSpan.FromMinutes(Math.Clamp(settings.Value.PlaybackMinutes, 1, 24 * 60));
        var playback = provider.CreateSignedPlayback(video.ProviderVideoId, lifetime: lifetime);
        return new VideoResult<PlaybackView>(new PlaybackView(playback.PlaylistUrl.ToString(), playback.ExpiresAt, []));
    }

    // A community's published videos, newest first, for its members (and reviewers).
    public async Task<VideoResult<ItemsPage<VideoView>>> CommunityVideosAsync(Guid userId, Guid communityId, string? cursor = null, CancellationToken ct = default)
    {
        var viewer = await ViewerAsync(userId, ct);
        if (!await db.Communities.AnyAsync(c => c.Id == communityId && c.ArchivedAt == null, ct)) return VideoError.CommunityNotFound;
        if (!viewer.Memberships.Contains(communityId) && !viewer.IsReviewer) return VideoError.NotAMember;

        var hidden = viewer.HiddenAuthors.ToList();
        var query = db.Videos.AsNoTracking().Where(v => v.CommunityId == communityId && v.Status == VideoStatus.Published
            && v.DeletedAt == null && v.PublishedAt != null && !hidden.Contains(v.UploaderId));
        if (PostService.Cursor.Decode(cursor) is { } c)
            query = query.Where(v => EF.Functions.LessThan(ValueTuple.Create(v.PublishedAt!.Value, v.Id), ValueTuple.Create(c.At, c.Id)));
        var rows = await query.OrderByDescending(v => v.PublishedAt).ThenByDescending(v => v.Id).Take(PageSize + 1).ToListAsync(ct);
        var page = rows.Take(PageSize).ToList();
        var next = rows.Count > PageSize ? PostService.Cursor.Encode(page[^1].PublishedAt!.Value, page[^1].Id) : null;
        return new VideoResult<ItemsPage<VideoView>>(new ItemsPage<VideoView>(await ViewsAsync(viewer, page, ct), next));
    }

    // ---- The moves in and out of Published. Each is one UPDATE guarded by the status it starts from
    // (and, for approval, the version the reviewer saw), so it happens once; the caller saves the review,
    // evidence, audit entry and notification in the same transaction. ----

    public Task<int> PublishAsync(Guid videoId, DateTimeOffset seenSubmittedAt, Guid reviewerId, bool kidSafe, DateTimeOffset now, CancellationToken ct) =>
        db.Videos.Where(v => v.Id == videoId && v.Status == VideoStatus.PendingReview && v.DeletedAt == null && v.SubmittedAt == seenSubmittedAt)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Status, VideoStatus.Published)
                .SetProperty(v => v.PublishedAt, v => v.PublishedAt ?? now).SetProperty(v => v.IsKidSafe, kidSafe)
                .SetProperty(v => v.ReviewedAt, now).SetProperty(v => v.ReviewedById, reviewerId)
                .SetProperty(v => v.RejectionReason, (string?)null).SetProperty(v => v.RejectionCode, (VideoRejectReason?)null), ct);

    public Task<int> RejectAsync(Guid videoId, DateTimeOffset seenSubmittedAt, Guid reviewerId, VideoRejectReason reason, string? note, DateTimeOffset now, CancellationToken ct) =>
        db.Videos.Where(v => v.Id == videoId && v.Status == VideoStatus.PendingReview && v.DeletedAt == null && v.SubmittedAt == seenSubmittedAt)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Status, VideoStatus.Rejected)
                .SetProperty(v => v.ReviewedAt, now).SetProperty(v => v.ReviewedById, reviewerId)
                .SetProperty(v => v.RejectionCode, reason).SetProperty(v => v.RejectionReason, note), ct);

    // The uploader's edit (VideoService.EditAsync): the new title and description, guarded by the status it
    // was decided from. A Published video whose new text screening flags goes back to PendingReview with a
    // new submittedAt (hidden from members until approved again); editing one waiting for review gives it
    // a new submittedAt too, so a reviewer who opened the old version gets ChangedDuringReview.
    public Task<int> EditAsync(Guid videoId, VideoStatus from, VideoStatus to, string title, string? description, bool flagged,
        DateTimeOffset now, CancellationToken ct) =>
        db.Videos.Where(v => v.Id == videoId && v.Status == from && v.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Title, title).SetProperty(v => v.Description, description)
                .SetProperty(v => v.Status, to).SetProperty(v => v.EditedAt, now)
                .SetProperty(v => v.FlaggedByScreening, v => v.FlaggedByScreening || flagged)
                .SetProperty(v => v.SubmittedAt, v => to == VideoStatus.PendingReview ? now : v.SubmittedAt), ct);

    // Hidden at once: every read checks the status.
    public Task<int> UnpublishAsync(Guid videoId, CancellationToken ct) =>
        db.Videos.Where(v => v.Id == videoId && v.Status == VideoStatus.Published && v.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Status, VideoStatus.Removed), ct);

    public Task<int> RepublishAsync(Guid videoId, CancellationToken ct) =>
        db.Videos.Where(v => v.Id == videoId && v.Status == VideoStatus.Removed && v.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Status, VideoStatus.Published), ct);

    // ---- What a video looks like to a viewer ----

    public async Task<List<VideoView>> ViewsAsync(VideoViewer viewer, IReadOnlyList<Video> videos, CancellationToken ct)
    {
        var authors = await PublicProfile.ForUsersAsync(db, videos.Select(v => v.UploaderId), ct);
        var ids = videos.Select(v => v.Id).ToList();
        var communityIds = videos.Select(v => v.CommunityId).Distinct().ToList();
        var communities = await db.Communities.Where(c => communityIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var liked = (await db.VideoLikes.Where(l => l.UserId == viewer.UserId && ids.Contains(l.VideoId))
            .Select(l => l.VideoId).ToListAsync(ct)).ToHashSet();
        // Why a video was removed: only for its uploader and reviewers, from the latest removal not undone.
        var removedIds = videos.Where(v => v.Status == VideoStatus.Removed && (v.UploaderId == viewer.UserId || viewer.IsReviewer)).Select(v => v.Id).ToList();
        var removals = removedIds.Count == 0 ? [] : (await db.VideoRemovals.Where(r => removedIds.Contains(r.VideoId) && r.RestoredAt == null)
            .Select(r => new { r.VideoId, r.Reason, r.RemovedAt }).ToListAsync(ct))
            .GroupBy(r => r.VideoId).ToDictionary(g => g.Key, g => g.MaxBy(r => r.RemovedAt)!.Reason);
        return videos.Select(v =>
        {
            var mine = v.UploaderId == viewer.UserId;
            return new VideoView(v.Id, v.Title, v.Description, VideoService.StatusName(v.Status), mine || viewer.IsReviewer ? v.FailureCode?.ToString() : null,
                Thumbnail(v), v.DurationSeconds, v.CreatedAt, mine,
                mine || viewer.IsReviewer ? v.RejectionReason : null,
                mine || viewer.IsReviewer ? (v.RejectionCode is { } code ? VideoService.StatusName(code) : null) : null,
                v.CommunityId, v.PublishedAt, viewer.IsAdmin ? v.IsKidSafe : null, authors[v.UploaderId],
                v.LikeCount, v.CommentCount, v.ViewCount, liked.Contains(v.Id), v.EditedAt,
                mine || viewer.IsReviewer ? v.ReviewedAt : null,
                removals.TryGetValue(v.Id, out var removal) ? VideoService.StatusName(removal) : null,
                communities.GetValueOrDefault(v.CommunityId));
        }).ToList();
    }

    // A thumbnail exists once the provider has a playable video; its address is signed each time.
    public string? Thumbnail(Video v) =>
        v.ThumbnailFileName is { } name && VideoRules.IsReviewable(v.Status)
            ? provider.CreateSignedPlayback(v.ProviderVideoId, name).ThumbnailUrl?.ToString()
            : null;

    public DateTimeOffset Now => time.GetUtcNow();
}
