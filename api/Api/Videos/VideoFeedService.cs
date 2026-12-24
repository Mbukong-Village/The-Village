using System.Globalization;
using System.Text;
using Api.Data;
using Api.Data.Entities;
using Api.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Videos;

// One card in the home feed: what it shows, and nothing personal (SPEC.md Sprint 5, "The video feed").
public record FeedVideoView(
    Guid VideoId, string Title, string CreatorDisplayName, Guid CreatorId, string CommunityName, string? ThumbnailUrl,
    double? DurationSeconds, int LikeCount, int CommentCount, bool IsLiked, bool HasCaptions, PlaybackView Playback);

public record FeedPageView(IReadOnlyList<FeedVideoView> Items, string? NextCursor, bool AllCaughtUp, bool JoinedNothing);

/*
 * The Parent home feed. The order is worked out from what was published and seen when the feed was
 * opened (the cursor carries that time), so watching or new uploads never move the next page. What must
 * take effect at once (blocks, child-safety reports, removals, deletions, archiving, "not interested",
 * leaving a community) is checked on each page, so a page can hold fewer than PageSize. A video that
 * stops being Published between pages leaves the order, which can skip one video on a later page.
 */
public class VideoFeedService(
    AppDbContext db, PublishingService publishing, IVideoRanker ranker, IVideoProvider provider, TimeProvider time,
    IOptions<VideoSettings> settings)
{
    public const int PageSize = 10;
    public static readonly TimeSpan CursorLifetime = TimeSpan.FromHours(24);

    public async Task<VideoResult<FeedPageView>> FeedAsync(Guid userId, string? cursor, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        DateTimeOffset opened;
        int offset;
        if (cursor is null) (opened, offset) = (now, 0);
        else if (ReadCursor(cursor) is { } c && c.Opened <= now && now - c.Opened < CursorLifetime) (opened, offset) = c;
        else return VideoError.CursorInvalid;

        var viewer = await publishing.ViewerAsync(userId, ct);
        if (viewer.Memberships.Count == 0) return new VideoResult<FeedPageView>(new FeedPageView([], null, AllCaughtUp: true, JoinedNothing: true));

        var memberships = viewer.Memberships.ToList();
        var pool = Math.Clamp(settings.Value.FeedPoolSize, PageSize, 5000);
        var candidates = await db.Videos.AsNoTracking()
            .Where(v => memberships.Contains(v.CommunityId) && v.Status == VideoStatus.Published && v.DeletedAt == null
                && v.FailureCode == null && v.PublishedAt != null && v.PublishedAt <= opened && v.UploaderId != userId
                && !db.VideoViews.Any(w => w.VideoId == v.Id && w.UserId == userId && w.ViewedAt <= opened))
            .OrderByDescending(v => v.PublishedAt).ThenByDescending(v => v.Id)
            .Take(pool)
            .Select(v => new RankCandidate(v.Id, v.CommunityId, v.PublishedAt!.Value))
            .ToListAsync(ct);
        var order = ranker.Rank(userId, candidates);
        var slice = order.Skip(offset).Take(PageSize).Select(c => c.VideoId).ToList();
        var next = offset + PageSize < order.Count ? WriteCursor(opened, offset + PageSize) : null;

        var hidden = viewer.HiddenAuthors.ToList();
        var rows = await db.Videos.AsNoTracking()
            .Where(v => slice.Contains(v.Id) && v.Status == VideoStatus.Published && v.DeletedAt == null && v.FailureCode == null
                && memberships.Contains(v.CommunityId) && !hidden.Contains(v.UploaderId)
                && !db.VideoNotInterested.Any(n => n.VideoId == v.Id && n.UserId == userId)
                && !db.ContentReports.Any(r => r.TargetType == ReportTarget.Video && r.TargetId == v.Id
                    && r.Status == ReportStatus.Open && r.Reason == VideoRules.ChildSafetyReason))
            .Join(db.Communities.Where(c => c.ArchivedAt == null && c.IsActive), v => v.CommunityId, c => c.Id,
                (v, c) => new { Video = v, CommunityName = c.Name })
            .ToListAsync(ct);
        var ids = rows.Select(r => r.Video.Id).ToList();
        var liked = (await db.VideoLikes.Where(l => l.UserId == userId && ids.Contains(l.VideoId)).Select(l => l.VideoId).ToListAsync(ct)).ToHashSet();
        var names = await PublicProfile.ForUsersAsync(db, rows.Select(r => r.Video.UploaderId), ct);
        var lifetime = TimeSpan.FromMinutes(Math.Clamp(settings.Value.PlaybackMinutes, 1, 24 * 60));

        var byId = rows.ToDictionary(r => r.Video.Id);
        var items = slice.Where(byId.ContainsKey).Select(id =>
        {
            var (v, community) = (byId[id].Video, byId[id].CommunityName);
            var signed = provider.CreateSignedPlayback(v.ProviderVideoId, v.ThumbnailFileName, lifetime);
            return new FeedVideoView(v.Id, v.Title, names[v.UploaderId].DisplayName, v.UploaderId, community,
                v.ThumbnailFileName is null ? null : signed.ThumbnailUrl?.ToString(), v.DurationSeconds, v.LikeCount,
                v.CommentCount, liked.Contains(v.Id), HasCaptions: false,
                new PlaybackView(signed.PlaylistUrl.ToString(), signed.ExpiresAt, []));
        }).ToList();
        return new VideoResult<FeedPageView>(new FeedPageView(items, next, AllCaughtUp: next is null, JoinedNothing: false));
    }

    // "Not interested": only for a video the person can see. Repeating it changes nothing.
    public async Task<VideoResult<bool>> NotInterestedAsync(Guid userId, Guid videoId, CancellationToken ct = default)
    {
        if (await SeeableAsync(userId, videoId, ct) is ({ } error, var join)) return new VideoResult<bool>(false, error, Join: join);
        var now = time.GetUtcNow();
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO video_not_interested (user_id, video_id, created_at) VALUES ({userId}, {videoId}, {now}) ON CONFLICT DO NOTHING", ct);
        return new VideoResult<bool>(true);
    }

    // Undo: always fine, whether or not it was hidden.
    public async Task UndoNotInterestedAsync(Guid userId, Guid videoId, CancellationToken ct = default) =>
        await db.VideoNotInterested.Where(n => n.UserId == userId && n.VideoId == videoId).ExecuteDeleteAsync(ct);

    // Blocks the video's uploader, as blocking a post's author does (both ways, never told). Reveals no id.
    public async Task<VideoResult<bool>> BlockCreatorAsync(Guid userId, Guid videoId, CancellationToken ct = default)
    {
        if (await SeeableAsync(userId, videoId, ct) is ({ } error, var join)) return new VideoResult<bool>(false, error, Join: join);
        var uploader = await db.Videos.Where(v => v.Id == videoId).Select(v => v.UploaderId).SingleAsync(ct);
        if (uploader == userId) return VideoError.CannotBlockSelf;
        var now = time.GetUtcNow();
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO user_blocks (blocker_id, blocked_id, created_at) VALUES ({userId}, {uploader}, {now}) ON CONFLICT DO NOTHING", ct);
        return new VideoResult<bool>(true);
    }

    private async Task<(VideoError? Error, JoinCommunity? Join)> SeeableAsync(Guid userId, Guid videoId, CancellationToken ct)
    {
        var video = await db.Videos.AsNoTracking().SingleOrDefaultAsync(v => v.Id == videoId, ct);
        if (video is null) return (VideoError.VideoNotFound, null);
        return await publishing.AccessAsync(await publishing.ViewerAsync(userId, ct), video, watch: false, ct);
    }

    // "v1.{opened unix ms}.{offset}", base64url: opaque to the app, checked here.
    public static string WriteCursor(DateTimeOffset opened, int offset) =>
        Convert.ToBase64String(Encoding.ASCII.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"v1.{opened.ToUnixTimeMilliseconds()}.{offset}")))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static (DateTimeOffset Opened, int Offset)? ReadCursor(string cursor)
    {
        try
        {
            var b64 = cursor.Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            var parts = Encoding.ASCII.GetString(Convert.FromBase64String(b64)).Split('.');
            if (parts.Length == 3 && parts[0] == "v1"
                && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ms)
                && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var offset)
                && offset % PageSize == 0 && offset <= 5000)
                return (DateTimeOffset.FromUnixTimeMilliseconds(ms), offset);
        }
        catch (FormatException) { }
        catch (ArgumentOutOfRangeException) { }
        return null;
    }
}
