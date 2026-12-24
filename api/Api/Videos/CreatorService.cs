using Api.Data;
using Api.Data.Entities;
using Api.Posting;
using Api.Profiles;
using Microsoft.EntityFrameworkCore;

namespace Api.Videos;

// What anyone sees on /creators/{id} (SPEC.md Sprint 5, "Creator profiles and My videos"), and nothing
// else: never an email, name, phone, date of birth, children, families or communities. BioStatus is only
// for the creator themselves ("published" or "pending").
public record CreatorProfileView(
    Guid UserId, string DisplayName, string? Bio, string? BioStatus, DateTimeOffset? CreatedAt, bool IsMine, ItemsPage<VideoView> Videos);

public record CreatorBioInput(string? Bio, bool Confirmed = false);

/*
 * Creator profiles: the public page and the creator's own bio. The bio is screened like a comment:
 * blocked words are refused, personal details need confirming, and flagged text is kept but shown only
 * to the creator until it's changed. The bio is never logged.
 */
public class CreatorService(AppDbContext db, PostService posts, PublishingService publishing, IContentScreeningService screen, TimeProvider time)
{
    public const int PageSize = PublishingService.PageSize;

    // A creator's profile and their published videos in communities the viewer has joined, newest first.
    // Blocked either way, or not a creator (no profile and no published video): ProfileNotFound.
    public async Task<VideoResult<CreatorProfileView>> GetAsync(Guid viewerId, Guid creatorId, string? cursor = null, CancellationToken ct = default)
    {
        var viewer = await publishing.ViewerAsync(viewerId, ct);
        if (viewer.HiddenAuthors.Contains(creatorId)) return VideoError.ProfileNotFound;
        var mine = viewerId == creatorId;
        var profile = await db.CreatorProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == creatorId, ct);
        var published = db.Videos.AsNoTracking().Where(v => v.UploaderId == creatorId && v.Status == VideoStatus.Published
            && v.DeletedAt == null && v.PublishedAt != null);
        var isCreator = profile is not null || await published.AnyAsync(ct) || (mine && VideoRules.CanUpload(await RolesAsync(creatorId, ct)));
        if (!isCreator) return VideoError.ProfileNotFound;

        var joined = viewer.Memberships.ToList();
        var query = published.Where(v => joined.Contains(v.CommunityId));
        if (PostService.Cursor.Decode(cursor) is { } c)
            query = query.Where(v => EF.Functions.LessThan(ValueTuple.Create(v.PublishedAt!.Value, v.Id), ValueTuple.Create(c.At, c.Id)));
        var rows = await query.OrderByDescending(v => v.PublishedAt).ThenByDescending(v => v.Id).Take(PageSize + 1).ToListAsync(ct);
        var page = rows.Take(PageSize).ToList();
        var next = rows.Count > PageSize ? PostService.Cursor.Encode(page[^1].PublishedAt!.Value, page[^1].Id) : null;

        var name = (await PublicProfile.ForUsersAsync(db, [creatorId], ct))[creatorId].DisplayName;
        var bioShown = profile?.Bio is { } bio && (mine || !profile.BioPendingReview) ? bio : null;
        var status = !mine || profile?.Bio is null ? null : profile.BioPendingReview ? "pending" : "published";
        return new VideoResult<CreatorProfileView>(new CreatorProfileView(
            creatorId, name, bioShown, status, profile?.CreatedAt, mine,
            new ItemsPage<VideoView>(await publishing.ViewsAsync(viewer, page, ct), next)));
    }

    // PUT /me/creator-profile: anyone who can upload. An empty bio clears it.
    public async Task<VideoResult<CreatorProfileView>> SetBioAsync(Guid userId, CreatorBioInput input, CancellationToken ct = default)
    {
        if (!VideoRules.CanUpload(await RolesAsync(userId, ct))) return VideoError.NotACreator;

        string? bio = null;
        var pending = false;
        if (!string.IsNullOrWhiteSpace(input.Bio))
        {
            var cleaned = PostingRules.Clean(input.Bio, CreatorProfile.MaxBioLength);
            if (cleaned.Error is not null) return VideoError.BioTooLong;
            var decision = PostingRules.Decide(await screen.ScreenAsync(cleaned.Text!, ct), input.Confirmed);
            if (decision.Action == ScreenAction.Refuse) return VideoError.ContentBlocked;
            if (decision.Action == ScreenAction.AskToConfirm)
                return new VideoResult<CreatorProfileView>(default, VideoError.PersonalDetailsWarning, decision.Details);
            bio = cleaned.Text;
            pending = decision.Action == ScreenAction.HoldForReview;
        }

        // One statement, so two saves at once can't collide on the key.
        var now = time.GetUtcNow();
        now = now.AddTicks(-(now.Ticks % 10));
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO creator_profiles (user_id, bio, bio_pending_review, created_at, updated_at)
            VALUES ({userId}, {bio}, {pending}, {now}, {now})
            ON CONFLICT (user_id) DO UPDATE SET bio = EXCLUDED.bio, bio_pending_review = EXCLUDED.bio_pending_review, updated_at = EXCLUDED.updated_at
            """, ct);
        return await GetAsync(userId, userId, ct: ct);
    }

    private Task<List<string>> RolesAsync(Guid userId, CancellationToken ct) =>
        db.UserRoles.Where(ur => ur.UserId == userId).Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name!).ToListAsync(ct);
}
