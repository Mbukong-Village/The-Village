using System.Text.Json;
using Api.Audit;
using Api.Auth;
using Api.Data;
using Api.Data.Entities;
using Api.Notifications;
using Api.Posting;
using Api.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Videos;

// What a video shows. The uploader sees every status and the failure; the uploader and reviewers see the
// rejection reason; only Admins see IsKidSafe (null for everyone else). PublishingService decides who
// sees a video at all. Never a provider id, user id, email, file name or size.
public record VideoView(
    Guid Id, string Title, string? Description, string Status, string? FailureCode, string? ThumbnailUrl,
    double? DurationSeconds, DateTimeOffset CreatedAt, bool IsMine, string? RejectionReason, string? RejectionCode,
    Guid CommunityId, DateTimeOffset? PublishedAt, bool? IsKidSafe, PublicProfile Author,
    int LikeCount = 0, int CommentCount = 0, int ViewCount = 0, bool IsLiked = false, DateTimeOffset? EditedAt = null,
    DateTimeOffset? ReviewedAt = null, string? RemovalReason = null, string? CommunityName = null);

// PUT /videos/{id}: the uploader changes the title and description, screened again.
public record VideoEditInput(string? Title, string? Description, bool Confirmed = false);

// What the browser needs to upload straight to the provider: no provider secret.
public record VideoUploadView(
    VideoView Video, string UploadUrl, string Protocol, IReadOnlyDictionary<string, string> UploadHeaders, DateTimeOffset UploadExpiresAt);

// A caption track the player can add (filled in when captions are built).
public record PlaybackCaption(string Language, string Label, string Url);

// Where to play a video from (an adaptive HLS playlist), until when.
public record PlaybackView(string Url, DateTimeOffset ExpiresAt, IReadOnlyList<PlaybackCaption> Captions);

public record VideoUploadInput(
    Guid CommunityId, string? Title, string? Description, string? FileName, string? ContentType, long SizeBytes, bool ConfirmedRights,
    bool Confirmed = false);

// Join is set only for NotAMember: the community to join, and nothing about the video.
public record VideoResult<T>(T? Value, VideoError? Error = null, IReadOnlyList<PersonalDetail>? Details = null, TimeSpan? RetryAfter = null,
    JoinCommunity? Join = null)
{
    public bool Ok => Error is null;
    public static implicit operator VideoResult<T>(VideoError e) => new(default, e);
}

/*
 * Videos (SPEC.md Sprint 5): starting an upload, checking with the provider how far it has got, reading
 * a video, the uploader's own videos, and deleting. Review is VideoModerationService; who can see what,
 * and the moves in and out of Published, are PublishingService. VideoRules decides every status move; each move is one
 * UPDATE guarded by the status it was decided from, so repeated or concurrent checks act once. Titles
 * and descriptions never go into logs or error messages.
 */
// What a cleanup run did, as counts only.
public record VideoCleanupResult(int Finished, int Failed, int ProviderCopiesRemoved, bool ProviderUnavailable);

public class VideoService(
    AppDbContext db, PostService posts, PublishingService publishing, IVideoProvider provider, IContentScreeningService screen, AuditLog audit,
    NotificationService notifications,
    TimeProvider time, IOptions<VideoSettings> settings, IOptions<RateLimitSettings> limits, ILogger<VideoService> log)
{
    public const int PageSize = 20;
    private VideoSettings Settings => settings.Value;

    // ---- Uploading ----

    public async Task<VideoResult<VideoUploadView>> StartUploadAsync(Guid userId, VideoUploadInput input, CancellationToken ct = default)
    {
        var roles = await RolesAsync(userId, ct);
        if (!VideoRules.CanUpload(roles)) return VideoError.NotACreator;
        var reader = await posts.ReaderAsync(userId, ct);
        if (PostingRules.CanWrite(PostService.Facts(reader, true, false)) is { } writeError) return Map(writeError);
        if (!input.ConfirmedRights) return VideoError.RightsNotConfirmed;
        // The community must exist and not be archived, and the uploader must be an active member.
        if (!await db.Communities.AnyAsync(c => c.Id == input.CommunityId && c.ArchivedAt == null, ct)) return VideoError.CommunityNotFound;
        if (!reader.Memberships.Contains(input.CommunityId)) return VideoError.NotAMember;
        if (VideoRules.CheckFile(input.FileName, input.ContentType, input.SizeBytes, Settings.MaxSizeBytes) is { } fileError) return fileError;

        var title = PostingRules.Clean(input.Title, Video.MaxTitleLength);
        if (title.Error is { } t) return t == PostingError.BodyEmpty ? VideoError.TitleEmpty : VideoError.TitleTooLong;
        string? description = null;
        if (!string.IsNullOrWhiteSpace(input.Description))
        {
            var d = PostingRules.Clean(input.Description, Video.MaxDescriptionLength);
            if (d.Error is not null) return VideoError.DescriptionTooLong;
            description = d.Text;
        }
        var decision = PostingRules.Decide(await screen.ScreenAsync(description is null ? title.Text! : $"{title.Text}\n\n{description}", ct), input.Confirmed);
        if (decision.Action == ScreenAction.Refuse) return VideoError.ContentBlocked;
        if (decision.Action == ScreenAction.AskToConfirm) return new VideoResult<VideoUploadView>(default, VideoError.PersonalDetailsWarning, decision.Details);

        var now = time.GetUtcNow();
        var expires = now.AddMinutes(Settings.UploadLinkMinutes);
        var video = new Video
        {
            Id = Guid.NewGuid(), UploaderId = userId, CommunityId = input.CommunityId, Title = title.Text!, Description = description, Status = VideoStatus.Draft,
            ContentType = input.ContentType!.Split(';')[0].Trim().ToLowerInvariant(), DeclaredSizeBytes = input.SizeBytes,
            UploadExpiresAt = expires, CreatedAt = now, FlaggedByScreening = decision.Action == ScreenAction.HoldForReview,
        };

        // The daily limit is counted from saved videos under a per-user lock, so two requests at once
        // can't both squeeze in. The provider is asked inside the lock; if it fails, nothing is saved.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await DailyLimitAsync(userId, ct) is { } wait) return new VideoResult<VideoUploadView>(default, VideoError.RateLimited, RetryAfter: wait);
        ProviderUpload upload;
        try { upload = await provider.CreateUploadAsync(new UploadRequest(video.Id, userId, Settings.MaxSizeBytes, expires), ct); }
        catch (VideoProviderUnavailableException e)
        {
            log.LogWarning(e, "Starting a video upload failed: the video service is unavailable");
            return VideoError.VideoServiceUnavailable;
        }
        video.ProviderVideoId = upload.ProviderVideoId;
        db.Videos.Add(video);
        db.RightsDeclarations.Add(new RightsDeclaration
        {
            VideoId = video.Id, UserId = userId, DeclarationVersion = RightsDeclaration.CurrentVersion, AcceptedAt = now,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new VideoResult<VideoUploadView>(new VideoUploadView(
            (await ViewAsync(userId, video, ct)).Value!, upload.UploadUrl.ToString(), upload.Protocol, upload.Headers, upload.ExpiresAt));
    }

    // The browser says the upload finished. The provider is asked whether it really has the file; asking
    // twice is harmless.
    public async Task<VideoResult<VideoView>> ConfirmUploadAsync(Guid userId, Guid videoId, CancellationToken ct = default)
    {
        var video = await OwnAsync(userId, videoId, ct);
        if (video is null) return VideoError.VideoNotFound;
        if (video.Status is not (VideoStatus.Draft or VideoStatus.Uploaded or VideoStatus.Processing)) return await ViewAsync(userId, video, ct);
        ProviderVideo state;
        try { state = await provider.GetVideoAsync(video.ProviderVideoId, ct); }
        catch (VideoProviderUnavailableException e)
        {
            log.LogWarning(e, "Checking a video upload failed: the video service is unavailable");
            return VideoError.VideoServiceUnavailable;
        }
        if (video.Status == VideoStatus.Draft && state.State is ProviderState.NotFound or ProviderState.AwaitingUpload)
            return VideoError.UploadNotReceived;
        await ApplyAsync(video.Id, video.Status, state, ct);
        video = await OwnAsync(userId, videoId, ct);
        return video is null ? VideoError.VideoNotFound : await ViewAsync(userId, video, ct);
    }

    // The provider's signed "encoding finished/failed" callback. It is only a prompt: the provider's own
    // state is read again and applied with the same guarded move as polling, so a repeated, late or
    // replayed callback finds nothing left to do. Unknown or deleted videos and other events are ignored.
    // Throws VideoProviderUnavailableException when the provider can't be asked, so it retries later.
    public async Task<bool> HandleCallbackAsync(ProviderCallback callback, CancellationToken ct = default)
    {
        if (callback.Event == CallbackEvent.Other) return false;
        var video = await db.Videos.AsNoTracking()
            .Where(v => v.ProviderVideoId == callback.ProviderVideoId && v.DeletedAt == null)
            .Select(v => new { v.Id, v.Status }).SingleOrDefaultAsync(ct);
        if (video is null || video.Status is not (VideoStatus.Draft or VideoStatus.Uploaded or VideoStatus.Processing)) return false;
        await ApplyAsync(video.Id, video.Status, await provider.GetVideoAsync(callback.ProviderVideoId, ct), ct);
        return true;
    }

    // Brings an unfinished video up to date with the provider, for the uploader who is waiting on it.
    // A provider that can't be reached leaves it as it was.
    private async Task<Video> RefreshAsync(Video video, CancellationToken ct)
    {
        if (video.Status is not (VideoStatus.Uploaded or VideoStatus.Processing)) return video;
        try { await ApplyAsync(video.Id, video.Status, await provider.GetVideoAsync(video.ProviderVideoId, ct), ct); }
        catch (VideoProviderUnavailableException e)
        {
            log.LogWarning(e, "Checking a video failed: the video service is unavailable");
            return video;
        }
        return await db.Videos.AsNoTracking().SingleAsync(v => v.Id == video.Id, ct);
    }

    // One status move from what the provider says, guarded by the status it was decided from: a second
    // check, at the same time or later, finds nothing left to do. Finishing is audited once.
    private async Task ApplyAsync(Guid videoId, VideoStatus from, ProviderVideo state, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (VideoRules.OnProcessed(from, state, Settings.MaxSizeBytes, Settings.MaxDurationSeconds) is { } outcome)
        {
            var ready = outcome.Status == VideoStatus.PendingReview;
            var thumbnail = ready ? state.ThumbnailFileName : null;
            DateTimeOffset? submittedAt = ready ? now : null;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var changed = await db.Videos.Where(v => v.Id == videoId && v.Status == from && v.DeletedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(v => v.Status, outcome.Status)
                    .SetProperty(v => v.FailureCode, outcome.Failure)
                    .SetProperty(v => v.DurationSeconds, state.DurationSeconds)
                    .SetProperty(v => v.SizeBytes, state.SizeBytes)
                    .SetProperty(v => v.ThumbnailFileName, thumbnail)
                    .SetProperty(v => v.ProcessedAt, now)
                    .SetProperty(v => v.UploadedAt, v => v.UploadedAt ?? now)
                    .SetProperty(v => v.SubmittedAt, v => submittedAt ?? v.SubmittedAt), ct);
            if (changed == 0) return;
            audit.Record(null, AuditActions.VideoProcessed, "video", videoId, new { ready, failure = outcome.Failure?.ToString() });
            if (!ready)
            {
                var uploader = await db.Videos.Where(v => v.Id == videoId).Select(v => v.UploaderId).SingleAsync(ct);
                notifications.Add(uploader, NotificationKind.VideoRejected, videoId);
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            // Refused (over our limits or failed): the provider keeps nothing we won't show.
            if (!ready) await RemoveFromProviderAsync(videoId, state.ProviderVideoId, ct);
            return;
        }
        var target = state.State switch
        {
            ProviderState.Uploaded => VideoEvent.UploadConfirmed,
            ProviderState.Processing => VideoEvent.ProcessingStarted,
            _ => (VideoEvent?)null,
        };
        if (target is { } e2 && VideoRules.Next(from, e2) is { } next)
            await db.Videos.Where(v => v.Id == videoId && v.Status == from && v.DeletedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(v => v.Status, next).SetProperty(v => v.UploadedAt, v => v.UploadedAt ?? now), ct);
    }

    // ---- Reading and deleting ----

    // A video, if this person can see it (PublishingService.CanSee). The uploader's own unfinished video
    // is first brought up to date with the provider.
    public async Task<VideoResult<VideoView>> GetAsync(Guid userId, Guid videoId, CancellationToken ct = default)
    {
        var viewer = await publishing.ViewerAsync(userId, ct);
        var video = await db.Videos.AsNoTracking().SingleOrDefaultAsync(v => v.Id == videoId, ct);
        if (video is null) return VideoError.VideoNotFound;
        if (await publishing.AccessAsync(viewer, video, watch: false, ct) is ({ } error, var join))
            return new VideoResult<VideoView>(default, error == VideoError.NotAMember ? error : VideoError.VideoNotFound, Join: join);
        if (video.UploaderId == userId) video = await RefreshAsync(video, ct);
        return new VideoResult<VideoView>((await publishing.ViewsAsync(viewer, [video], ct))[0]);
    }

    // PUT /videos/{id} (SPEC.md Sprint 5, "Editing"): the uploader only (404 for anyone else), not while
    // Removed (409 VideoRemoved), the same limits and screening as uploading. Text screening only flags:
    // a Published video goes back to review. Audited without the text.
    public async Task<VideoResult<VideoView>> EditAsync(Guid userId, Guid videoId, VideoEditInput input, CancellationToken ct = default)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        if (PostingRules.CanWrite(PostService.Facts(reader, true, false)) is { } writeError) return Map(writeError);

        var title = PostingRules.Clean(input.Title, Video.MaxTitleLength);
        if (title.Error is { } t) return t == PostingError.BodyEmpty ? VideoError.TitleEmpty : VideoError.TitleTooLong;
        string? description = null;
        if (!string.IsNullOrWhiteSpace(input.Description))
        {
            var d = PostingRules.Clean(input.Description, Video.MaxDescriptionLength);
            if (d.Error is not null) return VideoError.DescriptionTooLong;
            description = d.Text;
        }
        var decision = PostingRules.Decide(await screen.ScreenAsync(description is null ? title.Text! : $"{title.Text}\n\n{description}", ct), input.Confirmed);
        if (decision.Action == ScreenAction.Refuse) return VideoError.ContentBlocked;
        if (decision.Action == ScreenAction.AskToConfirm) return new VideoResult<VideoView>(default, VideoError.PersonalDetailsWarning, decision.Details);
        var flagged = decision.Action == ScreenAction.HoldForReview;

        // Guarded by the status read; if a reviewer acted in between, read again and decide again (once).
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var video = await db.Videos.AsNoTracking().SingleOrDefaultAsync(v => v.Id == videoId && v.DeletedAt == null, ct);
            if (video is null || video.UploaderId != userId) return VideoError.VideoNotFound;
            if (video.Status == VideoStatus.Removed) return VideoError.VideoRemoved;
            var to = flagged && video.Status == VideoStatus.Published ? VideoStatus.PendingReview : video.Status;

            var now = time.GetUtcNow();
            now = now.AddTicks(-(now.Ticks % 10));
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (await publishing.EditAsync(videoId, video.Status, to, title.Text!, description, flagged, now, ct) == 0) continue;
            audit.Record(userId, AuditActions.VideoEdited, "video", videoId, new { backToReview = to != video.Status });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return await GetAsync(userId, videoId, ct);
        }
        return VideoError.ChangedDuringReview;
    }

    public async Task<ItemsPage<VideoView>> MineAsync(Guid userId, string? cursor = null, CancellationToken ct = default)
    {
        var query = db.Videos.AsNoTracking().Where(v => v.UploaderId == userId && v.DeletedAt == null);
        if (PostService.Cursor.Decode(cursor) is { } c)
            query = query.Where(v => EF.Functions.LessThan(ValueTuple.Create(v.CreatedAt, v.Id), ValueTuple.Create(c.At, c.Id)));
        var rows = await query.OrderByDescending(v => v.CreatedAt).ThenByDescending(v => v.Id).Take(PageSize + 1).ToListAsync(ct);
        var page = rows.Take(PageSize).ToList();
        var next = rows.Count > PageSize ? PostService.Cursor.Encode(page[^1].CreatedAt, page[^1].Id) : null;
        return new ItemsPage<VideoView>(await publishing.ViewsAsync(await publishing.ViewerAsync(userId, ct), page, ct), next);
    }

    // Hidden at once; then removed from the provider. If the provider can't be reached, the row stays
    // deleted and the daily job tries the provider again.
    public async Task<VideoResult<bool>> DeleteAsync(Guid userId, Guid videoId, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        var video = await OwnAsync(userId, videoId, ct);
        if (video is null) return VideoError.VideoNotFound;
        var changed = await db.Videos.Where(v => v.Id == videoId && v.DeletedAt == null).ExecuteUpdateAsync(s => s.SetProperty(v => v.DeletedAt, now), ct);
        if (changed == 0) return VideoError.VideoNotFound;
        audit.Record(userId, AuditActions.VideoDeleted, "video", videoId, new { status = video.Status.ToString() });
        await db.SaveChangesAsync(ct);
        await RemoveFromProviderAsync(video.Id, video.ProviderVideoId, ct);
        return new VideoResult<bool>(true);
    }

    // Removes the provider's copy and records that it's gone. If the provider can't be reached, the
    // marker stays empty and the daily cleanup tries again.
    private async Task<bool> RemoveFromProviderAsync(Guid videoId, string providerVideoId, CancellationToken ct)
    {
        try { await provider.DeleteAsync(providerVideoId, ct); }
        catch (VideoProviderUnavailableException e)
        {
            log.LogWarning(e, "Removing a video from the video service failed; the daily cleanup will retry");
            return false;
        }
        var now = time.GetUtcNow();
        await db.Videos.Where(v => v.Id == videoId && v.ProviderDeletedAt == null).ExecuteUpdateAsync(s => s.SetProperty(v => v.ProviderDeletedAt, now), ct);
        return true;
    }

    // ---- The daily cleanup (VideoCleanupJob) ----

    public const int CleanupBatch = 200;

    // 1. Unfinished videos past VideoRules.StuckAfter: the provider is asked first (a callback may have
    //    been missed), and a finished one moves on as usual; otherwise it becomes Failed (UploadExpired or
    //    ProcessingTimedOut), the uploader is told, and the provider's copy is removed. Each move is
    //    guarded, so a callback arriving at the same moment acts once.
    // 2. Provider copies still to remove (refused, failed or deleted videos whose removal didn't go
    //    through) are removed again.
    // If the provider can't be reached, the rest of that sweep waits for the next run.
    public async Task<VideoCleanupResult> CleanupAsync(CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        var cutoff = now - VideoRules.StuckAfter;
        int finished = 0, failed = 0, removed = 0;
        var unavailable = false;

        var unfinished = await db.Videos.AsNoTracking()
            .Where(v => (v.Status == VideoStatus.Draft || v.Status == VideoStatus.Uploaded || v.Status == VideoStatus.Processing)
                && v.DeletedAt == null && v.CreatedAt < cutoff)
            .OrderBy(v => v.CreatedAt).Take(CleanupBatch).ToListAsync(ct);
        foreach (var v in unfinished)
        {
            if (VideoRules.Stuck(v.Status, v.CreatedAt, v.UploadedAt, v.UploadExpiresAt, now) is not { } stuck) continue;
            ProviderVideo state;
            try { state = await provider.GetVideoAsync(v.ProviderVideoId, ct); }
            catch (VideoProviderUnavailableException) { unavailable = true; break; }

            if (state.State is ProviderState.Ready or ProviderState.Failed)
            {
                await ApplyAsync(v.Id, v.Status, state, ct);
                finished++;
                continue;
            }
            if (VideoRules.Next(v.Status, stuck) is not { } next) continue;
            var failure = stuck == VideoEvent.UploadExpired ? VideoFailure.UploadExpired : VideoFailure.ProcessingTimedOut;
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                var changed = await db.Videos.Where(x => x.Id == v.Id && x.Status == v.Status && x.DeletedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, next).SetProperty(x => x.FailureCode, failure).SetProperty(x => x.ProcessedAt, now), ct);
                if (changed == 0) continue;
                audit.Record(null, AuditActions.VideoTimedOut, "video", v.Id, new { from = v.Status.ToString(), failure = failure.ToString() });
                notifications.Add(v.UploaderId, NotificationKind.VideoFailed, v.Id);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            failed++;
            if (!await RemoveFromProviderAsync(v.Id, v.ProviderVideoId, ct)) { unavailable = true; break; }
            removed++;
        }

        if (!unavailable)
        {
            var leftovers = await db.Videos.AsNoTracking()
                .Where(v => v.ProviderDeletedAt == null && (v.DeletedAt != null || v.FailureCode != null))
                .OrderBy(v => v.Id).Select(v => new { v.Id, v.ProviderVideoId }).Take(CleanupBatch).ToListAsync(ct);
            foreach (var v in leftovers)
            {
                if (!await RemoveFromProviderAsync(v.Id, v.ProviderVideoId, ct)) { unavailable = true; break; }
                removed++;
            }
        }
        if (!unavailable)
        {
            var (gone, down) = await RemovePendingAsync(null, ct);
            removed += gone;
            unavailable = down;
        }
        return new VideoCleanupResult(finished, failed, removed, unavailable);
    }

    // Provider copies whose video rows are already gone (a deleted account's videos): recorded in
    // pending_provider_deletions in the same transaction, removed here (only those ids, or the oldest
    // batch when null). A copy the provider couldn't take stays, with one more attempt, for the next run.
    public async Task<(int Removed, bool Unavailable)> RemovePendingAsync(IReadOnlyCollection<string>? only, CancellationToken ct = default)
    {
        var query = db.PendingProviderDeletions.AsNoTracking();
        if (only is not null) query = query.Where(p => only.Contains(p.ProviderVideoId));
        var rows = await query.OrderBy(p => p.RequestedAt).Take(CleanupBatch).ToListAsync(ct);
        var removed = 0;
        foreach (var row in rows)
        {
            try { await provider.DeleteAsync(row.ProviderVideoId, ct); }
            catch (VideoProviderUnavailableException e)
            {
                log.LogWarning(e, "Removing a deleted account's video from the video service failed; the daily cleanup will retry");
                var now = time.GetUtcNow();
                await db.PendingProviderDeletions.Where(p => p.Id == row.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Attempts, p => p.Attempts + 1).SetProperty(p => p.LastTriedAt, now), ct);
                return (removed, true);
            }
            await db.PendingProviderDeletions.Where(p => p.Id == row.Id).ExecuteDeleteAsync(ct);
            removed++;
        }
        return (removed, false);
    }

    // ---- Helpers ----

    private Task<Video?> OwnAsync(Guid userId, Guid videoId, CancellationToken ct) =>
        db.Videos.AsNoTracking().SingleOrDefaultAsync(v => v.Id == videoId && v.UploaderId == userId && v.DeletedAt == null, ct);

    private async Task<HashSet<string>> RolesAsync(Guid userId, CancellationToken ct) =>
        (await db.UserRoles.Where(ur => ur.UserId == userId).Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name!).ToListAsync(ct)).ToHashSet();

    private async Task<TimeSpan?> DailyLimitAsync(Guid userId, CancellationToken ct)
    {
        var lockKey = $"video-uploads:{userId}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        var perDay = Math.Max(limits.Value.VideoUploadsPerDay, 0);
        var since = time.GetUtcNow().AddDays(-1);
        var times = await db.Videos.Where(v => v.UploaderId == userId && v.CreatedAt > since)
            .OrderBy(v => v.CreatedAt).Select(v => v.CreatedAt).Take(perDay + 1).ToListAsync(ct);
        if (times.Count < perDay) return null;
        var retry = (times.Count > 0 ? times[0].AddDays(1) : time.GetUtcNow().AddDays(1)) - time.GetUtcNow();
        return retry > TimeSpan.Zero ? retry : TimeSpan.FromSeconds(1);
    }

    private static VideoError Map(PostingError e) => e switch
    {
        PostingError.AccountSuspended => VideoError.AccountSuspended,
        PostingError.EmailUnverified => VideoError.EmailUnverified,
        _ => VideoError.HouseRulesNotAccepted,
    };

    private async Task<VideoResult<VideoView>> ViewAsync(Guid userId, Video video, CancellationToken ct) =>
        new VideoResult<VideoView>((await publishing.ViewsAsync(await publishing.ViewerAsync(userId, ct), [video], ct))[0]);

    public static string StatusName(Enum value) => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
