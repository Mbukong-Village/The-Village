using Api.Data;
using Api.Data.Entities;
using Api.Images;
using Microsoft.EntityFrameworkCore;

namespace Api.Accounts;

/*
 * "Download my data" (SPEC.md "Account deletion and data export"): everything the person gave or did, as
 * plain JSON. Only their own data: never other people's text or names, who viewed or liked their
 * things, reviewer identities or reviewer notes, or mentor references. Other things appear by id only
 * (a post they liked, a session they joined), except community names, which are public. Pictures come
 * with short-lived links (Images:LinkMinutes), so the file is complete without lasting addresses.
 */
public class AccountExportService(AppDbContext db, ImageService images, TimeProvider time)
{
    public async Task<object?> ExportAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().Include(u => u.Profile).SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return null;
        var p = user.Profile;
        var roles = await db.UserRoles.Where(r => r.UserId == userId).Join(db.Roles, r => r.RoleId, r => r.Id, (_, r) => r.Name).ToListAsync(ct);

        var children = await db.Children.AsNoTracking().Where(c => c.Family.OwnerUserId == userId).OrderBy(c => c.CreatedAt)
            .Select(c => new { c.Nickname, c.BirthYear, c.BirthMonth, c.IsExpecting, c.CreatedAt }).ToListAsync(ct);
        var communities = await db.CommunityMemberships.AsNoTracking().Where(m => m.UserId == userId).OrderBy(m => m.JoinedAt)
            .Select(m => new { community = m.Community.Name, m.JoinedAt, m.LeftAt, m.OptedOut, source = m.Source.ToString() }).ToListAsync(ct);
        var houseRules = await db.HouseRulesAcceptances.AsNoTracking().Where(a => a.UserId == userId).OrderBy(a => a.AcceptedAt)
            .Select(a => new { a.Version, a.AcceptedAt }).ToListAsync(ct);

        var posts = await db.Posts.AsNoTracking().Where(x => x.AuthorId == userId).OrderBy(x => x.CreatedAt)
            .Select(x => new
            {
                x.Id, community = db.Communities.Where(c => c.Id == x.CommunityId).Select(c => c.Name).FirstOrDefault(), x.Body,
                status = x.Status.ToString(), x.CreatedAt, x.EditedAt, x.DeletedAt, x.LikeCount, x.CommentCount, x.RejectionReason,
            }).ToListAsync(ct);
        var comments = await db.PostComments.AsNoTracking().Where(x => x.AuthorId == userId).OrderBy(x => x.CreatedAt)
            .Select(x => new { x.Id, x.PostId, x.Body, status = x.Status.ToString(), x.CreatedAt, x.EditedAt, x.DeletedAt, x.RejectionReason })
            .ToListAsync(ct);
        var videoComments = await db.VideoComments.AsNoTracking().Where(x => x.AuthorId == userId).OrderBy(x => x.CreatedAt)
            .Select(x => new { x.Id, x.VideoId, x.Body, status = x.Status.ToString(), x.CreatedAt, x.EditedAt, x.DeletedAt }).ToListAsync(ct);

        var pictureRows = await db.ContentImages.AsNoTracking().Where(i => i.UploaderId == userId && i.RemovedAt == null)
            .OrderBy(i => i.CreatedAt).Select(i => new { i.Id, i.PostId, i.CommentId, i.Width, i.Height, i.CreatedAt }).ToListAsync(ct);
        var pictures = new List<object>();
        foreach (var i in pictureRows)
        {
            Uri? url = null;
            DateTimeOffset? linkExpiresAt = null;
            try { var links = await images.LinksAsync(i.Id, ct); url = links.Full; linkExpiresAt = links.ExpiresAt; }
            catch (ImageStoreUnavailableException) { /* listed without a link */ }
            pictures.Add(new { i.Id, i.PostId, i.CommentId, i.Width, i.Height, i.CreatedAt, url, linkExpiresAt });
        }

        var videos = await db.Videos.AsNoTracking().Where(v => v.UploaderId == userId).OrderBy(v => v.CreatedAt)
            .Select(v => new
            {
                v.Id, community = db.Communities.Where(c => c.Id == v.CommunityId).Select(c => c.Name).FirstOrDefault(), v.Title, v.Description,
                status = v.Status.ToString(), v.CreatedAt, v.PublishedAt, v.DeletedAt, v.DurationSeconds, v.LikeCount, v.CommentCount, v.ViewCount,
                // Decisions and reasons only: never who reviewed it or their notes.
                reviews = db.VideoReviews.Where(r => r.VideoId == v.Id).OrderBy(r => r.CreatedAt)
                    .Select(r => new { decision = r.Decision.ToString(), reason = r.Reason.ToString(), r.KidSafe, r.CreatedAt }).ToList(),
            }).ToListAsync(ct);

        var likes = new
        {
            posts = await db.PostLikes.AsNoTracking().Where(l => l.UserId == userId).OrderBy(l => l.CreatedAt).Select(l => new { l.PostId, l.CreatedAt }).ToListAsync(ct),
            comments = await db.CommentLikes.AsNoTracking().Where(l => l.UserId == userId).OrderBy(l => l.CreatedAt).Select(l => new { l.CommentId, l.CreatedAt }).ToListAsync(ct),
            videos = await db.VideoLikes.AsNoTracking().Where(l => l.UserId == userId).OrderBy(l => l.CreatedAt).Select(l => new { l.VideoId, l.CreatedAt }).ToListAsync(ct),
            videoComments = await db.VideoCommentLikes.AsNoTracking().Where(l => l.UserId == userId).OrderBy(l => l.CreatedAt).Select(l => new { l.CommentId, l.CreatedAt }).ToListAsync(ct),
        };
        var videosWatched = await db.VideoViews.AsNoTracking().Where(w => w.UserId == userId).OrderBy(w => w.ViewedAt)
            .Select(w => new { w.VideoId, w.ViewedAt }).ToListAsync(ct);
        var reportsMade = await db.ContentReports.AsNoTracking().Where(r => r.ReporterId == userId).OrderBy(r => r.CreatedAt)
            .Select(r => new { target = r.TargetType.ToString(), r.TargetId, r.Reason, r.Note, status = r.Status.ToString(), r.CreatedAt }).ToListAsync(ct);
        // Who they blocked is theirs, but by id only: the other person's name is not.
        var blocked = await db.UserBlocks.AsNoTracking().Where(b => b.BlockerId == userId).OrderBy(b => b.CreatedAt)
            .Select(b => new { userId = b.BlockedId, b.CreatedAt }).ToListAsync(ct);
        var creatorBio = await db.CreatorProfiles.AsNoTracking().Where(c => c.UserId == userId).Select(c => c.Bio).SingleOrDefaultAsync(ct);

        var sessionsHosted = await db.LiveSessions.AsNoTracking().Where(s => s.HostId == userId).OrderBy(s => s.StartsAt)
            .Select(s => new { s.Id, s.Title, s.Description, s.StartsAt, s.DurationMinutes, s.Capacity, status = s.Status.ToString() }).ToListAsync(ct);
        var sessionsJoined = await db.SessionRegistrations.AsNoTracking().Where(r => r.UserId == userId).OrderBy(r => r.RequestedAt)
            .Select(r => new { r.SessionId, status = r.Status.ToString(), r.RequestedAt, r.RegisteredAt }).ToListAsync(ct);
        // Their own statement and the status history, never reviewers' notes or references.
        var mentorApplications = await db.MentorApplications.AsNoTracking().Where(a => a.UserId == userId).OrderBy(a => a.SubmittedAt)
            .Select(a => new
            {
                status = a.Status.ToString(), a.Statement, a.CodeOfConductVersion, a.CodeOfConductAcceptedAt, a.SubmittedAt, a.DecidedAt,
                history = db.MentorApplicationEvents.Where(e => e.ApplicationId == a.Id).OrderBy(e => e.CreatedAt)
                    .Select(e => new { to = e.ToStatus.ToString(), e.CreatedAt }).ToList(),
            }).ToListAsync(ct);
        var notifications = await db.Notifications.AsNoTracking().Where(n => n.UserId == userId).OrderBy(n => n.CreatedAt)
            .Select(n => new { kind = n.Kind.ToString(), n.VideoId, n.SessionId, n.CreatedAt, n.ReadAt }).ToListAsync(ct);

        return new
        {
            exportedAt = time.GetUtcNow(),
            data = new
            {
                account = new
                {
                    user.Email, status = user.Status.ToString(), user.CreatedAt, user.EmailVerifiedAt, user.LastLoginAt, user.Country, roles,
                    profile = p is null ? null : new { p.FirstName, p.LastName, p.DisplayName, p.DateOfBirth, p.Phone, p.Bio, p.CreatedAt, p.UpdatedAt },
                },
                children, communities, houseRules, posts, comments, videoComments, pictures, videos, likes, videosWatched,
                reportsMade, blocked, creatorBio, sessionsHosted, sessionsJoined, mentorApplications, notifications,
            },
        };
    }
}
