using System.Linq.Expressions;
using Api.Audit;
using Api.Auth;
using Api.Calls;
using Api.Data;
using Api.Data.Entities;
using Api.Images;
using Api.Notifications;
using Api.Posting;
using Api.Sessions;
using Api.Videos;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Accounts;

public enum DeletionError { NotFound, SystemAccount, AdminListed, PasswordIncorrect, LockedOut, StorageUnavailable }

/*
 * Deleting your own account (SPEC.md "Account deletion and data export"), at once, after the password.
 *
 * Kept, as "Former member" (Accounts/FormerMember.cs): published posts, comments and video comments that
 * still have text; sessions they hosted (upcoming ones are cancelled and everyone registered is told).
 * Removed: everything else of theirs. Their pictures leave the picture store first (with any on other
 * people's comments under their removed posts); if the store can't be reached nothing else happens and
 * they can try again. Their videos leave the video service after the database commits; a copy the
 * service couldn't take is kept in pending_provider_deletions for the daily cleanup. Like, view and
 * comment counts on other people's things go down by what they gave. The database then removes the
 * account and every row that belongs to it (cascades). Audited as user.deleted with counts only:
 * nothing they wrote is ever logged.
 */
public class AccountDeletionService(
    AppDbContext db, UserManager<User> users, AdminRoster roster, ContentImageService pictures, VideoService videos,
    SessionService sessions, ICallProvider calls, AuditLog audit, NotificationService notifications, TimeProvider time,
    ILogger<AccountDeletionService> log)
{
    public async Task<DeletionError?> DeleteAsync(Guid userId, string? password, CancellationToken ct = default)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return DeletionError.NotFound;
        if (user.Id == TeamAccount.Id || user.Id == FormerMember.Id) return DeletionError.SystemAccount;
        // Startup gives the Admin role back to listed emails: the owner takes them off the list first.
        if (user.Email is { } email && roster.IsListed(email)) return DeletionError.AdminListed;

        // The password, with the same lockout as signing in.
        if (await users.IsLockedOutAsync(user)) return DeletionError.LockedOut;
        if (string.IsNullOrEmpty(password) || !await users.CheckPasswordAsync(user, password))
        {
            await users.AccessFailedAsync(user);
            return await users.IsLockedOutAsync(user) ? DeletionError.LockedOut : DeletionError.PasswordIncorrect;
        }
        await users.ResetAccessFailedCountAsync(user);

        // 1. Pictures, before anything else: theirs, and others' on comments under their removed posts.
        var removedPosts = db.Posts.Where(p => p.AuthorId == userId).Where(RemovedPost);
        var pictureQuery = db.ContentImages.Where(i => i.RemovedAt == null && (i.UploaderId == userId
            || (i.PostId != null && removedPosts.Any(p => p.Id == i.PostId))
            || (i.CommentId != null && db.PostComments.Any(c => c.Id == i.CommentId && removedPosts.Any(p => p.Id == c.PostId)))));
        var pictureCount = await pictureQuery.CountAsync(ct);
        if (await pictures.RemoveAsync(pictureQuery, ct) < pictureCount) return DeletionError.StorageUnavailable;

        // 2. Places in upcoming sessions are given up as when leaving, so the waitlist moves on.
        var registered = await db.SessionRegistrations
            .Where(r => r.UserId == userId && (r.Status == RegistrationStatus.Registered || r.Status == RegistrationStatus.Waitlisted))
            .Select(r => r.SessionId).ToListAsync(ct);
        foreach (var sessionId in registered) await sessions.LeaveAsync(userId, sessionId, ct);

        // 3. The database, in one transaction.
        var now = time.GetUtcNow();
        var providerIds = await db.Videos.Where(v => v.UploaderId == userId && v.ProviderDeletedAt == null)
            .Select(v => v.ProviderVideoId).ToListAsync(ct);
        var hosted = await db.LiveSessions.Where(s => s.HostId == userId && s.Status == LiveSessionStatus.Scheduled).ToListAsync(ct);
        var cancelled = hosted.Where(s => SessionRules.Phase(s.Status, s.StartsAt, s.DurationMinutes, now) is SessionPhase.Scheduled or SessionPhase.Live).ToList();
        var rooms = cancelled.Select(s => s.AcsRoomId).OfType<string>().ToList();

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // What they gave to other people's things comes off the counts.
            await db.Posts.Where(p => db.PostLikes.Any(l => l.PostId == p.Id && l.UserId == userId))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.LikeCount, p => p.LikeCount > 0 ? p.LikeCount - 1 : 0), ct);
            await db.PostComments.Where(c => db.CommentLikes.Any(l => l.CommentId == c.Id && l.UserId == userId))
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.LikeCount, c => c.LikeCount > 0 ? c.LikeCount - 1 : 0), ct);
            await db.Videos.Where(v => db.VideoLikes.Any(l => l.VideoId == v.Id && l.UserId == userId))
                .ExecuteUpdateAsync(s => s.SetProperty(v => v.LikeCount, v => v.LikeCount > 0 ? v.LikeCount - 1 : 0), ct);
            await db.VideoComments.Where(c => db.VideoCommentLikes.Any(l => l.CommentId == c.Id && l.UserId == userId))
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.LikeCount, c => c.LikeCount > 0 ? c.LikeCount - 1 : 0), ct);
            await db.Videos.Where(v => db.VideoViews.Any(w => w.VideoId == v.Id && w.UserId == userId))
                .ExecuteUpdateAsync(s => s.SetProperty(v => v.ViewCount, v => v.ViewCount > 0 ? v.ViewCount - 1 : 0), ct);

            // Comments: picture-only published ones are removed, so their posts count one fewer.
            var pictureOnly = db.PostComments.Where(c => c.AuthorId == userId && c.Status == ContentStatus.Published && c.DeletedAt == null && c.Body == "");
            await db.Posts.Where(p => pictureOnly.Any(c => c.PostId == p.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.CommentCount, p => Math.Max(0, p.CommentCount - pictureOnly.Count(c => c.PostId == p.Id))), ct);
            await db.PostComments.Where(c => c.AuthorId == userId).Where(RemovedComment).ExecuteDeleteAsync(ct);
            await db.PostComments.Where(c => c.AuthorId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.AuthorId, FormerMember.Id).SetProperty(c => c.ImageCount, 0), ct);

            // Posts: the same rule; a removed post takes every comment on it.
            await removedPosts.ExecuteDeleteAsync(ct);
            await db.Posts.Where(p => p.AuthorId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.AuthorId, FormerMember.Id).SetProperty(p => p.ImageCount, 0), ct);

            // Video comments (no pictures): published ones stay.
            await db.VideoComments.Where(c => c.AuthorId == userId && !(c.Status == ContentStatus.Published && c.DeletedAt == null)).ExecuteDeleteAsync(ct);
            await db.VideoComments.Where(c => c.AuthorId == userId).ExecuteUpdateAsync(s => s.SetProperty(c => c.AuthorId, FormerMember.Id), ct);

            // Sessions they host: upcoming ones are cancelled and everyone registered or waiting is told;
            // all are kept under Former member, so attendees' history stays.
            foreach (var s in cancelled)
            {
                s.Status = LiveSessionStatus.Cancelled;
                s.CancelledAt = now;
                s.UpdatedAt = now;
                var people = await db.SessionRegistrations
                    .Where(r => r.SessionId == s.Id && (r.Status == RegistrationStatus.Registered || r.Status == RegistrationStatus.Waitlisted))
                    .Select(r => r.UserId).ToListAsync(ct);
                foreach (var person in people) notifications.AddForSession(person, NotificationKind.SessionCancelled, s.Id);
            }
            await db.SaveChangesAsync(ct);
            await db.LiveSessions.Where(s => s.HostId == userId).ExecuteUpdateAsync(s => s.SetProperty(x => x.HostId, FormerMember.Id), ct);

            // Their videos' copies at the video service, removed after the commit (or by the daily cleanup).
            foreach (var id in providerIds)
                db.PendingProviderDeletions.Add(new PendingProviderDeletion { Id = Guid.NewGuid(), ProviderVideoId = id, RequestedAt = now });

            audit.Record(null, AuditActions.UserDeleted, "user", userId,
                new { videos = providerIds.Count, pictures = pictureCount, sessionsCancelled = cancelled.Count });
            await db.SaveChangesAsync(ct);

            // The account itself: the database removes every row that belongs to it.
            await db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);
        }

        await videos.RemovePendingAsync(providerIds, ct);
        foreach (var room in rooms)
        {
            try { await calls.DeleteRoomAsync(room, CancellationToken.None); }
            catch (CallProviderUnavailableException) { log.LogWarning("A cancelled session's call room couldn't be deleted; it closes at its end time."); }
        }
        return null;
    }

    // What isn't kept: anything not published, deleted by its writer, or with no text (picture-only).
    private static readonly Expression<Func<Post, bool>> RemovedPost =
        p => !(p.Status == ContentStatus.Published && p.DeletedAt == null && p.Body != "");
    private static readonly Expression<Func<PostComment, bool>> RemovedComment =
        c => !(c.Status == ContentStatus.Published && c.DeletedAt == null && c.Body != "");
}
