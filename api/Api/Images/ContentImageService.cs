using Api.Auth;
using Api.Data;
using Api.Data.Entities;
using Api.Posting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Images;

/** A picture as shown: its size and short-lived links (never stored). */
public record ImageView(Guid Id, int Width, int Height, Uri Url, Uri ThumbnailUrl, DateTimeOffset ExpiresAt);

public enum UploadError { NotAllowed, RateLimited }

/*
 * Pictures in posts and comments (SPEC.md "Pictures in posts and comments"). Upload first (cleaned and
 * stored by ImageService, a content_images row with no owner), then attach to the post or comment being
 * written, in its transaction. Pictures never attached are removed after a day (the purge job); deleting
 * a post or comment removes its pictures at once unless it has an open report.
 */
public class ContentImageService(
    AppDbContext db, ImageService images, TimeProvider time, IOptions<RateLimitSettings> limits, ILogger<ContentImageService> log)
{
    public static readonly TimeSpan UnattachedLife = TimeSpan.FromDays(1);

    public async Task<(ImageView? Image, ImageError? Error, TimeSpan? RetryAfter)> UploadAsync(Guid userId, byte[] data, CancellationToken ct = default)
    {
        var since = time.GetUtcNow().AddHours(-1);
        var recent = await db.ContentImages.Where(i => i.UploaderId == userId && i.CreatedAt > since)
            .OrderBy(i => i.CreatedAt).Select(i => i.CreatedAt).Take(limits.Value.ImageUploadsPerHour + 1).ToListAsync(ct);
        if (recent.Count >= limits.Value.ImageUploadsPerHour)
        {
            var wait = recent[0].AddHours(1) - time.GetUtcNow();
            return (null, null, wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1));
        }

        var (stored, error) = await images.StoreAsync(data, ct);
        if (stored is null) return (null, error, null);
        var row = new ContentImage
        {
            Id = stored.Id, UploaderId = userId, Width = stored.Width, Height = stored.Height,
            ThumbnailWidth = stored.ThumbnailWidth, ThumbnailHeight = stored.ThumbnailHeight, Bytes = stored.Bytes,
            CreatedAt = time.GetUtcNow(),
        };
        db.ContentImages.Add(row);
        await db.SaveChangesAsync(ct);
        return ((await ViewsAsync([row], ct))[0], null, null);
    }

    /**
     * Attaches the writer's own unattached pictures, in the given order. Runs inside the caller's
     * transaction: false when any id isn't theirs, is already used, removed, or repeated, and the caller
     * then rolls back. Each update re-checks "unattached", so two posts can't take the same picture.
     */
    public async Task<bool> AttachAsync(Guid userId, IReadOnlyList<Guid> ids, Guid? postId, Guid? commentId, DateTimeOffset now, CancellationToken ct)
    {
        if (ids.Distinct().Count() != ids.Count) return false;
        for (var position = 0; position < ids.Count; position++)
        {
            var id = ids[position];
            var at = position;
            var changed = await db.ContentImages
                .Where(i => i.Id == id && i.UploaderId == userId && i.PostId == null && i.CommentId == null && i.RemovedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.PostId, postId).SetProperty(i => i.CommentId, commentId)
                    .SetProperty(i => i.Position, at).SetProperty(i => i.AttachedAt, now).SetProperty(i => i.DeclaredAt, now), ct);
            if (changed != 1) return false;
        }
        return true;
    }

    public async Task<Dictionary<Guid, List<ImageView>>> ForPostsAsync(IReadOnlyCollection<Guid> postIds, CancellationToken ct)
    {
        if (postIds.Count == 0) return [];
        var rows = await db.ContentImages.AsNoTracking()
            .Where(i => i.PostId != null && postIds.Contains(i.PostId.Value) && i.RemovedAt == null)
            .OrderBy(i => i.Position).ToListAsync(ct);
        var views = await ViewsAsync(rows, ct);
        return rows.Zip(views).GroupBy(x => x.First.PostId!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Second).ToList());
    }

    public async Task<Dictionary<Guid, List<ImageView>>> ForCommentsAsync(IReadOnlyCollection<Guid> commentIds, CancellationToken ct)
    {
        if (commentIds.Count == 0) return [];
        var rows = await db.ContentImages.AsNoTracking()
            .Where(i => i.CommentId != null && commentIds.Contains(i.CommentId.Value) && i.RemovedAt == null)
            .OrderBy(i => i.Position).ToListAsync(ct);
        var views = await ViewsAsync(rows, ct);
        return rows.Zip(views).GroupBy(x => x.First.CommentId!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Second).ToList());
    }

    /**
     * After a post or comment is deleted: removes its pictures (a post's include its comments') at once,
     * unless it or its post has an open report: then the purge removes them with the row.
     */
    public async Task RemoveDeletedAsync(Guid? postId, Guid? commentId, CancellationToken ct)
    {
        var open = db.ContentReports.Where(r => r.Status == ReportStatus.Open);
        IQueryable<ContentImage> query;
        if (postId is { } p)
        {
            if (await open.AnyAsync(r => r.TargetType == ReportTarget.Post && r.TargetId == p, ct)) return;
            var reportedComments = db.PostComments.Where(c => c.PostId == p)
                .Where(c => open.Any(r => r.TargetType == ReportTarget.Comment && r.TargetId == c.Id)).Select(c => c.Id);
            query = db.ContentImages.Where(i => i.PostId == p
                || (i.CommentId != null && db.PostComments.Any(c => c.Id == i.CommentId && c.PostId == p) && !reportedComments.Contains(i.CommentId.Value)));
        }
        else if (commentId is { } c)
        {
            var parent = await db.PostComments.Where(x => x.Id == c).Select(x => x.PostId).SingleAsync(ct);
            if (await open.AnyAsync(r => (r.TargetType == ReportTarget.Comment && r.TargetId == c)
                || (r.TargetType == ReportTarget.Post && r.TargetId == parent), ct)) return;
            query = db.ContentImages.Where(i => i.CommentId == c);
        }
        else return;
        await RemoveAsync(query.Where(i => i.RemovedAt == null), ct);
    }

    /** Removes the stored copies of these pictures and marks them removed. Returns how many. */
    public async Task<int> RemoveAsync(IQueryable<ContentImage> query, CancellationToken ct)
    {
        var ids = await query.Select(i => i.Id).ToListAsync(ct);
        var removed = new List<Guid>();
        foreach (var id in ids)
            if (await images.DeleteAsync(id, ct)) removed.Add(id);
        if (removed.Count > 0)
        {
            var now = time.GetUtcNow();
            await db.ContentImages.Where(i => removed.Contains(i.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.RemovedAt, now), ct);
        }
        if (removed.Count < ids.Count) log.LogWarning("{Failed} pictures could not be removed; the purge will try again", ids.Count - removed.Count);
        return removed.Count;
    }

    /** Pictures uploaded more than a day ago and never attached. */
    public IQueryable<ContentImage> Unattached()
    {
        var cutoff = time.GetUtcNow() - UnattachedLife;
        return db.ContentImages.Where(i => i.PostId == null && i.CommentId == null && i.RemovedAt == null && i.CreatedAt <= cutoff);
    }

    private async Task<List<ImageView>> ViewsAsync(IReadOnlyList<ContentImage> rows, CancellationToken ct)
    {
        var views = new List<ImageView>(rows.Count);
        foreach (var r in rows)
        {
            var links = await images.LinksAsync(r.Id, ct);
            views.Add(new ImageView(r.Id, r.Width, r.Height, links.Full, links.Thumbnail, links.ExpiresAt));
        }
        return views;
    }
}
