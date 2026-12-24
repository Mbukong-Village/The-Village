using System.Buffers.Text;
using System.Text;
using Api.Accounts;
using Api.Cohorts;
using Api.Data;
using Api.Data.Entities;
using Api.Profiles;
using Api.Audit;
using Api.Auth;
using Api.Images;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Posting;

// ImageIds: pictures uploaded first (POST /images), in order; ChildDeclaration: "any child shown is my
// own or I have permission", required with pictures.
public record PostInput(string? Body, bool Confirmed = false, IReadOnlyList<Guid>? ImageIds = null, bool ChildDeclaration = false)
{
    public IReadOnlyList<Guid> Images => ImageIds ?? [];
}

// What a post or comment shows. The author is a PublicProfile (display name only); IsPending items are
// only ever returned to their author ("awaiting review"); EditedAt set means "Edited".
public record PostView(
    Guid Id, Guid CommunityId, PublicProfile Author, string Body, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt,
    int LikeCount, int CommentCount, bool IsLiked, bool IsMine, bool IsPending, bool IsLocked,
    bool IsRejected = false, string? RejectionReason = null, bool IsTeam = false, IReadOnlyList<ImageView>? Images = null,
    bool IsFormerMember = false);

public record CommentView(
    Guid Id, Guid PostId, PublicProfile Author, string Body, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt,
    bool IsMine, bool IsPending, int LikeCount = 0, bool IsLiked = false,
    bool IsRejected = false, string? RejectionReason = null, IReadOnlyList<ImageView>? Images = null,
    bool IsFormerMember = false);

public record ItemsPage<T>(IReadOnlyList<T> Items, string? NextCursor);

public record HouseRulesView(int Version, string Text, DateTimeOffset PublishedAt, bool AcceptedByMe);

// Why something was refused. CommunityId is set only for NotAMember, so the caller can offer Join
// without learning anything about the post.
// RetryAfter is set only for RateLimited.
public record Refusal(PostingError Error, Guid? CommunityId = null, TimeSpan? RetryAfter = null);

// Value on success; otherwise Error, with Details for PersonalDetailsWarning and CommunityId for NotAMember.
public record PostingResult<T>(
    T? Value, PostingError? Error = null, IReadOnlyList<PersonalDetail>? Details = null, Guid? CommunityId = null,
    TimeSpan? RetryAfter = null)
{
    public bool Ok => Error is null;
    public static implicit operator PostingResult<T>(PostingError e) => new(default, e);
    public static implicit operator PostingResult<T>(Refusal r) => new(default, r.Error, null, r.CommunityId, r.RetryAfter);
}

// Posts and comments (SPEC.md Sprint 4): who may read and write, plain-text cleaning, screening,
// editing, deleting, locking, house rules and blocking. PostingRules decides; this loads the facts and
// applies the answers. Post and comment text never goes into logs or error messages.
public class PostService(
    AppDbContext db, IContentScreeningService screen, CohortService cohorts, TimeProvider time, IOptions<RateLimitSettings> limits,
    IOptions<PostingSettings> posting, AuditLog audit, IOptions<Api.Auth.AuthSettings> auth, ContentImageService images)
{
    private bool ReviewAll => posting.Value.ReviewAllPosts;

    public const int FeedPageSize = 20;
    public const int CommentsPageSize = 50;

    // Everything about the reader that the rules need, loaded once per request.
    internal record Reader(
        Guid UserId, bool IsParent, bool IsModerator, bool IsSuspended, bool EmailVerified, bool AcceptedCurrentHouseRules,
        IReadOnlySet<Guid> Memberships, IReadOnlySet<Guid> HiddenAuthors);

    internal record CommunityAccess(Guid Id, bool Visible, bool ReadOnly);

    // ---- Feed and posts ----

    public async Task<PostingResult<ItemsPage<PostView>>> FeedAsync(
        Guid userId, Guid communityId, string? before = null, CancellationToken ct = default)
    {
        var reader = await ReaderAsync(userId, ct);
        var community = await CommunityAsync(reader, communityId, ct);
        if (PostingRules.CanRead(community.Visible, reader.Memberships.Contains(communityId), community.ReadOnly) is { } e)
            return new Refusal(e, e == PostingError.NotAMember ? communityId : null);

        var query = VisiblePosts(reader).Where(p => p.CommunityId == communityId);
        if (Cursor.Decode(before) is { } c)
            query = query.Where(p => EF.Functions.LessThan(ValueTuple.Create(p.CreatedAt, p.Id), ValueTuple.Create(c.At, c.Id)));
        var posts = await query.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Take(FeedPageSize + 1).ToListAsync(ct);
        var page = posts.Take(FeedPageSize).ToList();
        var next = posts.Count > FeedPageSize ? Cursor.Encode(page[^1].CreatedAt, page[^1].Id) : null;
        return new PostingResult<ItemsPage<PostView>>(new ItemsPage<PostView>(await PostViewsAsync(reader, page, ct), next));
    }

    public async Task<PostingResult<PostView>> GetPostAsync(Guid userId, Guid postId, CancellationToken ct = default)
    {
        var reader = await ReaderAsync(userId, ct);
        var (post, error) = await ReadablePostAsync(reader, postId, ct);
        return post is null ? error! : new PostingResult<PostView>((await PostViewsAsync(reader, [post], ct))[0]);
    }

    public async Task<PostingResult<PostView>> CreatePostAsync(
        Guid userId, Guid communityId, PostInput input, CancellationToken ct = default)
    {
        var reader = await ReaderAsync(userId, ct);
        var community = await CommunityAsync(reader, communityId, ct);
        var member = reader.Memberships.Contains(communityId);
        if (PostingRules.CanRead(community.Visible, member, community.ReadOnly) is { } readError)
            return new Refusal(readError, readError == PostingError.NotAMember ? communityId : null);
        if (PostingRules.CanWrite(Facts(reader, member, community.ReadOnly)) is { } writeError) return writeError;

        var pictures = input.Images;
        if (PostingRules.CheckImages(pictures.Count, ContentImage.MaxPerPost, input.ChildDeclaration) is { } imageError) return imageError;
        // Every post with pictures waits for a Moderator.
        var prep = await PrepareAsync(input, Post.MaxBodyLength, null, ReviewAll || pictures.Count > 0, ct, pictures.Count > 0);
        if (prep.Error is not null) return prep.Refusal<PostView>();
        var (text, status) = (prep.Text, prep.Status);

        var now = Now();
        var post = new Post
        {
            Id = Guid.NewGuid(), CommunityId = communityId, AuthorId = userId, Body = text!, Status = status,
            CreatedAt = now, SubmittedAt = status == ContentStatus.Pending ? now : null, FlaggedByScreening = prep.Flagged,
            ImageCount = pictures.Count,
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var recent = db.Posts.Where(p => p.AuthorId == userId).Select(p => p.CreatedAt);
        if (await HourlyLimitAsync("posts", userId, recent, limits.Value.PostsPerHour, ct) is { } limited) return limited;
        db.Posts.Add(post);
        await db.SaveChangesAsync(ct);
        // Not committed (rolled back) when a picture isn't this writer's unused upload.
        if (!await images.AttachAsync(userId, pictures, post.Id, null, now, ct)) return PostingError.ImageNotAvailable;
        await tx.CommitAsync(ct);
        return new PostingResult<PostView>((await PostViewsAsync(reader, [post], ct))[0]);
    }

    // An Admin publishes a post as the Community Team (the policy checks the Admin role) in any active
    // community, member or not. It skips screening, review and the hourly limit, and is saved with an
    // audit entry naming the Admin, so the post itself never shows who wrote it.
    public async Task<PostingResult<PostView>> PublishTeamPostAsync(
        Guid adminId, Guid communityId, string? body, CancellationToken ct = default)
    {
        var active = await db.Communities.AnyAsync(c => c.Id == communityId && c.IsActive && c.ArchivedAt == null, ct);
        if (!active) return PostingError.CommunityNotFound;
        var cleaned = PostingRules.Clean(body, Post.MaxBodyLength);
        if (cleaned.Error is { } e) return e;

        var post = new Post
        {
            Id = Guid.NewGuid(), CommunityId = communityId, AuthorId = TeamAccount.Id, Body = cleaned.Text!,
            Status = ContentStatus.Published, CreatedAt = Now(),
        };
        db.Posts.Add(post);
        audit.Record(adminId, AuditActions.TeamPostPublished, "post", post.Id, new { communityId });
        await db.SaveChangesAsync(ct);
        return new PostingResult<PostView>((await PostViewsAsync(await ReaderAsync(adminId, ct), [post], ct))[0]);
    }

    // The author, any time, while they could still post there. The new text is screened again.
    public async Task<PostingResult<PostView>> EditPostAsync(Guid userId, Guid postId, PostInput input, CancellationToken ct = default)
    {
        var reader = await ReaderAsync(userId, ct);
        var (post, error) = await ReadablePostAsync(reader, postId, ct);
        if (post is null) return error!;
        if (PostingRules.CanChange(userId, post.AuthorId) is { } notAuthor) return notAuthor;
        var community = await CommunityAsync(reader, post.CommunityId, ct);
        if (PostingRules.CanWrite(Facts(reader, true, community.ReadOnly)) is { } writeError) return writeError;

        var prep = await PrepareAsync(input, Post.MaxBodyLength, post.Status, ReviewAll, ct, post.ImageCount > 0);
        if (prep.Error is not null) return prep.Refusal<PostView>();
        var (text, status) = (prep.Text, prep.Status);

        // Going (back) into review puts it at the end of the queue and clears an old rejection.
        var editedAt = Now();
        var pending = status == ContentStatus.Pending;
        var changed = await db.Posts.Where(p => p.Id == postId && p.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Body, text!).SetProperty(p => p.Status, status)
                .SetProperty(p => p.EditedAt, editedAt)
                .SetProperty(p => p.FlaggedByScreening, prep.Flagged)
                .SetProperty(p => p.SubmittedAt, p => pending ? editedAt : p.SubmittedAt)
                .SetProperty(p => p.RejectionReason, p => pending ? null : p.RejectionReason), ct);
        if (changed == 0) return PostingError.PostNotFound;
        return await GetPostAsync(userId, postId, ct);
    }

    // The author can always delete their own post: it is hidden at once (with its comments), and the
    // daily purge removes it 30 days later unless it has an open report.
    public async Task<PostingResult<bool>> DeletePostAsync(Guid userId, Guid postId, CancellationToken ct = default)
    {
        var post = await db.Posts.AsNoTracking().SingleOrDefaultAsync(p => p.Id == postId && p.DeletedAt == null, ct);
        if (post is null) return PostingError.PostNotFound;
        if (post.AuthorId != userId)
        {
            // Someone who can't see the post doesn't learn it exists.
            var reader = await ReaderAsync(userId, ct);
            var (visible, error) = await ReadablePostAsync(reader, postId, ct);
            return visible is null ? error! : PostingError.NotAuthor;
        }
        var deletedAt = Now();
        await db.Posts.Where(p => p.Id == postId && p.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.DeletedAt, deletedAt), ct);
        await images.RemoveDeletedAsync(postId, null, ct);
        return new PostingResult<bool>(true);
    }

    // Moderators and Admins lock or unlock any post; a locked post takes no new comments.
    public async Task<PostingResult<bool>> SetLockedAsync(Guid userId, Guid postId, bool locked, CancellationToken ct = default)
    {
        var reader = await ReaderAsync(userId, ct);
        if (!reader.IsModerator) return PostingError.NotModerator;
        var posts = db.Posts.Where(p => p.Id == postId && p.DeletedAt == null);
        var now = Now();
        var changed = locked
            ? await posts.ExecuteUpdateAsync(s => s.SetProperty(p => p.LockedAt, p => p.LockedAt ?? now), ct)
            : await posts.ExecuteUpdateAsync(s => s.SetProperty(p => p.LockedAt, (DateTimeOffset?)null), ct);
        return changed == 0 ? PostingError.PostNotFound : new PostingResult<bool>(true);
    }

    // ---- Comments ----

    public async Task<PostingResult<ItemsPage<CommentView>>> CommentsAsync(
        Guid userId, Guid postId, string? after = null, CancellationToken ct = default)
    {
        var reader = await ReaderAsync(userId, ct);
        var (post, error) = await ReadablePostAsync(reader, postId, ct);
        if (post is null) return error!;

        var query = VisibleComments(reader).Where(c => c.PostId == postId);
        if (Cursor.Decode(after) is { } cur)
            query = query.Where(c => EF.Functions.GreaterThan(ValueTuple.Create(c.CreatedAt, c.Id), ValueTuple.Create(cur.At, cur.Id)));
        var comments = await query.OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).Take(CommentsPageSize + 1).ToListAsync(ct);
        var page = comments.Take(CommentsPageSize).ToList();
        var next = comments.Count > CommentsPageSize ? Cursor.Encode(page[^1].CreatedAt, page[^1].Id) : null;
        return new PostingResult<ItemsPage<CommentView>>(new ItemsPage<CommentView>(await CommentViewsAsync(reader, page, ct), next));
    }

    public async Task<PostingResult<CommentView>> AddCommentAsync(Guid userId, Guid postId, PostInput input, CancellationToken ct = default)
    {
        var reader = await ReaderAsync(userId, ct);
        var (post, error) = await ReadablePostAsync(reader, postId, ct);
        if (post is null) return error!;
        var community = await CommunityAsync(reader, post.CommunityId, ct);
        if (PostingRules.CanWrite(Facts(reader, true, community.ReadOnly)) is { } writeError) return writeError;
        if (PostingRules.CanComment(post.LockedAt is not null, post.Status) is { } commentError) return commentError;

        var pictures = input.Images;
        if (PostingRules.CheckImages(pictures.Count, ContentImage.MaxPerComment, input.ChildDeclaration) is { } imageError) return imageError;
        // A comment with a picture waits for a Moderator.
        var prep = await PrepareAsync(input, PostComment.MaxBodyLength, null, pictures.Count > 0, ct, pictures.Count > 0);
        if (prep.Error is not null) return prep.Refusal<CommentView>();
        var (text, status) = (prep.Text, prep.Status);

        var now = Now();
        var comment = new PostComment
        {
            Id = Guid.NewGuid(), PostId = postId, AuthorId = userId, Body = text!, Status = status, CreatedAt = now,
            SubmittedAt = status == ContentStatus.Pending ? now : null, FlaggedByScreening = prep.Flagged, ImageCount = pictures.Count,
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await HourlyLimitAsync("comments", userId, RecentComments(userId), limits.Value.CommentsPerHour, ct) is { } limited) return limited;
        db.PostComments.Add(comment);
        await db.SaveChangesAsync(ct);
        if (!await images.AttachAsync(userId, pictures, null, comment.Id, now, ct)) return PostingError.ImageNotAvailable;
        // One UPDATE adding 1, so two comments at once both count.
        if (status == ContentStatus.Published) await AdjustCommentCountAsync(postId, +1, ct);
        await tx.CommitAsync(ct);
        return new PostingResult<CommentView>((await CommentViewsAsync(reader, [comment], ct))[0]);
    }

    public async Task<PostingResult<CommentView>> EditCommentAsync(Guid userId, Guid commentId, PostInput input, CancellationToken ct = default)
    {
        var reader = await ReaderAsync(userId, ct);
        var (comment, post, error) = await ReadableCommentAsync(reader, commentId, ct);
        if (comment is null) return error!;
        if (PostingRules.CanChange(userId, comment.AuthorId) is { } notAuthor) return notAuthor;
        var community = await CommunityAsync(reader, post!.CommunityId, ct);
        if (PostingRules.CanWrite(Facts(reader, true, community.ReadOnly)) is { } writeError) return writeError;

        var prep = await PrepareAsync(input, PostComment.MaxBodyLength, comment.Status, false, ct, comment.ImageCount > 0);
        if (prep.Error is not null) return prep.Refusal<CommentView>();
        var (text, status) = (prep.Text, prep.Status);

        var editedAt = Now();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.PostComments.Where(c => c.Id == commentId && c.DeletedAt == null && c.Status == comment.Status)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Body, text!).SetProperty(c => c.Status, status)
                .SetProperty(c => c.EditedAt, editedAt)
                .SetProperty(c => c.FlaggedByScreening, prep.Flagged)
                // Going (back) into review puts it at the end of the queue and clears an old rejection.
                .SetProperty(c => c.SubmittedAt, c => status == ContentStatus.Pending ? editedAt : c.SubmittedAt)
                .SetProperty(c => c.RejectionReason, c => status == ContentStatus.Pending ? null : c.RejectionReason), ct);
        if (changed == 0) return PostingError.CommentNotFound;
        // Flagged on edit: it leaves the count until a Moderator approves it.
        if (comment.Status == ContentStatus.Published && status == ContentStatus.Pending) await AdjustCommentCountAsync(comment.PostId, -1, ct);
        await tx.CommitAsync(ct);

        var updated = await db.PostComments.AsNoTracking().SingleAsync(c => c.Id == commentId, ct);
        return new PostingResult<CommentView>((await CommentViewsAsync(reader, [updated], ct))[0]);
    }

    public async Task<PostingResult<bool>> DeleteCommentAsync(Guid userId, Guid commentId, CancellationToken ct = default)
    {
        var comment = await db.PostComments.AsNoTracking().SingleOrDefaultAsync(c => c.Id == commentId && c.DeletedAt == null, ct);
        if (comment is null) return PostingError.CommentNotFound;
        if (comment.AuthorId != userId)
        {
            var reader = await ReaderAsync(userId, ct);
            var (visible, _, error) = await ReadableCommentAsync(reader, commentId, ct);
            return visible is null ? error! : PostingError.NotAuthor;
        }
        var deletedAt = Now();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.PostComments.Where(c => c.Id == commentId && c.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.DeletedAt, deletedAt), ct);
        if (changed == 1 && comment.Status == ContentStatus.Published) await AdjustCommentCountAsync(comment.PostId, -1, ct);
        await tx.CommitAsync(ct);
        await images.RemoveDeletedAsync(null, commentId, ct);
        return new PostingResult<bool>(true);
    }

    // ---- House rules ----

    public async Task<HouseRulesView> HouseRulesAsync(Guid userId, CancellationToken ct = default)
    {
        var current = await db.HouseRules.AsNoTracking().OrderByDescending(h => h.Version).FirstAsync(ct);
        var accepted = await db.HouseRulesAcceptances.AnyAsync(a => a.UserId == userId && a.Version == current.Version, ct);
        return new HouseRulesView(current.Version, current.Text, current.PublishedAt, accepted);
    }

    // Only the current version can be accepted; accepting twice is safe.
    public async Task<PostingResult<HouseRulesView>> AcceptHouseRulesAsync(Guid userId, int version, CancellationToken ct = default)
    {
        var current = await db.HouseRules.MaxAsync(h => h.Version, ct);
        if (version != current) return PostingError.HouseRulesOutdated;
        var now = Now();
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO house_rules_acceptances (user_id, version, accepted_at) VALUES ({userId}, {version}, {now}) ON CONFLICT DO NOTHING", ct);
        return new PostingResult<HouseRulesView>(await HouseRulesAsync(userId, ct));
    }

    // Whether this person could post anywhere, ignoring membership: for "canPost" on the account.
    public async Task<PostingError?> WriteAccessAsync(Guid userId, CancellationToken ct = default)
    {
        var reader = await ReaderAsync(userId, ct);
        return PostingRules.CanWrite(Facts(reader, true, false));
    }

    // ---- Blocking ----

    // Blocks the author of a post or comment the user can see, so no user id is ever revealed.
    // Blocking twice is safe. From then on neither sees the other's posts or comments.
    public async Task<PostingResult<bool>> BlockAuthorAsync(Guid userId, ReportTarget target, Guid id, CancellationToken ct = default)
    {
        var reader = await ReaderAsync(userId, ct);
        Guid authorId;
        if (target == ReportTarget.Post)
        {
            var (post, error) = await ReadablePostAsync(reader, id, ct);
            if (post is null) return error!;
            authorId = post.AuthorId;
        }
        else
        {
            var (comment, _, error) = await ReadableCommentAsync(reader, id, ct);
            if (comment is null) return error!;
            authorId = comment.AuthorId;
        }
        if (authorId == userId) return PostingError.CannotBlockSelf;
        if (authorId == TeamAccount.Id) return PostingError.CannotBlockTeam;
        if (authorId == FormerMember.Id) return PostingError.CannotBlockFormerMember;
        var now = Now();
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO user_blocks (blocker_id, blocked_id, created_at) VALUES ({userId}, {authorId}, {now}) ON CONFLICT DO NOTHING", ct);
        return new PostingResult<bool>(true);
    }

    public async Task UnblockAsync(Guid userId, Guid blockedUserId, CancellationToken ct = default) =>
        await db.UserBlocks.Where(b => b.BlockerId == userId && b.BlockedId == blockedUserId).ExecuteDeleteAsync(ct);

    // ---- Reporting ----

    // Any member who can see a post or comment can report it (not their own), with a reason and an
    // optional note; reporting twice changes nothing. The note is never logged.
    public async Task<PostingResult<bool>> ReportAsync(
        Guid userId, ReportTarget target, Guid id, string? reason, string? note, CancellationToken ct = default)
    {
        var reader = await ReaderAsync(userId, ct);
        Guid authorId;
        if (target == ReportTarget.Post)
        {
            var (post, error) = await ReadablePostAsync(reader, id, ct);
            if (post is null) return error!;
            authorId = post.AuthorId;
        }
        else
        {
            var (comment, _, error) = await ReadableCommentAsync(reader, id, ct);
            if (comment is null) return error!;
            authorId = comment.AuthorId;
        }
        if (authorId == userId) return PostingError.CannotReportOwn;
        if (PostingRules.CheckReport(reason, note) is { } invalid) return invalid;

        var now = Now();
        var code = reason!.Trim().ToLowerInvariant();
        var cleaned = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO content_reports (id, target_type, target_id, reporter_id, reason, note, status, created_at)
            VALUES ({Guid.NewGuid()}, {target.ToString()}, {id}, {userId}, {code}, {cleaned}, {ReportStatus.Open.ToString()}, {now})
            ON CONFLICT DO NOTHING
            """, ct);
        return new PostingResult<bool>(true);
    }

    // ---- Loading facts ----

    internal async Task<Reader> ReaderAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.Status, u.EmailConfirmed }).SingleAsync(ct);
        var roles = await db.UserRoles.Where(ur => ur.UserId == userId)
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name!).ToListAsync(ct);

        // Monthly memberships follow the children's ages: bring them up to date before checking them.
        var familyId = await db.Families.Where(f => f.OwnerUserId == userId).Select(f => (Guid?)f.Id).SingleOrDefaultAsync(ct);
        if (familyId is { } family) await cohorts.ReconcileAsync(family, ct);

        var memberships = (await db.CommunityMemberships.Where(m => m.UserId == userId && m.LeftAt == null)
            .Select(m => m.CommunityId).ToListAsync(ct)).ToHashSet();
        var hidden = (await db.UserBlocks.Where(b => b.BlockerId == userId).Select(b => b.BlockedId)
            .Concat(db.UserBlocks.Where(b => b.BlockedId == userId).Select(b => b.BlockerId))
            .ToListAsync(ct)).ToHashSet();
        var current = await db.HouseRules.MaxAsync(h => h.Version, ct);
        var accepted = await db.HouseRulesAcceptances.AnyAsync(a => a.UserId == userId && a.Version == current, ct);

        return new Reader(userId, roles.Contains(Role.Parent), roles.Contains(Role.Moderator) || roles.Contains(Role.Admin),
            user.Status == UserStatus.Suspended,
            // "Verified" for writing: confirmed, or verification is off (Auth:RequireEmailVerification), when
            // accounts are never sent a link and so could never post otherwise.
            user.EmailConfirmed || !auth.Value.RequireEmailVerification, accepted, memberships, hidden);
    }

    // Visible: the community exists, and it is a Topic one or the reader is a Parent (as in Sprint 3).
    // Archived ones, and Monthly ones no longer in use, are read-only.
    internal async Task<CommunityAccess> CommunityAsync(Reader reader, Guid communityId, CancellationToken ct)
    {
        var c = await db.Communities.AsNoTracking().Where(x => x.Id == communityId)
            .Select(x => new { x.Kind, x.IsActive, x.ArchivedAt }).SingleOrDefaultAsync(ct);
        return c is null
            ? new CommunityAccess(communityId, false, true)
            : new CommunityAccess(communityId, reader.IsParent || c.Kind == CommunityKind.Topic, c.ArchivedAt is not null || !c.IsActive);
    }

    internal static WriterFacts Facts(Reader r, bool member, bool readOnly) =>
        new(member, readOnly, r.IsSuspended, r.EmailVerified, r.AcceptedCurrentHouseRules);

    // A post the reader may see. Missing, deleted, someone else's pending post, a blocked author, or a
    // community hidden from the reader (including an archived one they aren't in): PostNotFound.
    // Otherwise a non-member gets NotAMember with the community id, and nothing about the post.
    internal async Task<(Post? Post, Refusal? Error)> ReadablePostAsync(Reader reader, Guid postId, CancellationToken ct)
    {
        var notFound = new Refusal(PostingError.PostNotFound);
        var post = await db.Posts.AsNoTracking().SingleOrDefaultAsync(p => p.Id == postId, ct);
        if (post is null) return (null, notFound);
        if (!PostingRules.CanSee(reader.UserId, post.AuthorId, post.Status, post.DeletedAt is not null, reader.HiddenAuthors.Contains(post.AuthorId)))
            return (null, notFound);
        var community = await CommunityAsync(reader, post.CommunityId, ct);
        return PostingRules.CanRead(community.Visible, reader.Memberships.Contains(post.CommunityId), community.ReadOnly) switch
        {
            null => (post, null),
            PostingError.NotAMember => (null, new Refusal(PostingError.NotAMember, post.CommunityId)),
            _ => (null, notFound),
        };
    }

    // The same for comments: NotAMember passes through from the post; anything else is CommentNotFound.
    internal async Task<(PostComment? Comment, Post? Post, Refusal? Error)> ReadableCommentAsync(
        Reader reader, Guid commentId, CancellationToken ct)
    {
        var notFound = new Refusal(PostingError.CommentNotFound);
        var comment = await db.PostComments.AsNoTracking().SingleOrDefaultAsync(c => c.Id == commentId, ct);
        if (comment is null) return (null, null, notFound);
        if (!PostingRules.CanSee(reader.UserId, comment.AuthorId, comment.Status, comment.DeletedAt is not null, reader.HiddenAuthors.Contains(comment.AuthorId)))
            return (null, null, notFound);
        var (post, error) = await ReadablePostAsync(reader, comment.PostId, ct);
        if (post is null) return (null, null, error!.Error == PostingError.NotAMember ? error : notFound);
        return (comment, post, null);
    }

    private IQueryable<Post> VisiblePosts(Reader r)
    {
        var hidden = r.HiddenAuthors.ToList();
        return db.Posts.AsNoTracking().Where(p => p.DeletedAt == null && !hidden.Contains(p.AuthorId)
            && (p.Status == ContentStatus.Published || p.AuthorId == r.UserId));
    }

    private IQueryable<PostComment> VisibleComments(Reader r)
    {
        var hidden = r.HiddenAuthors.ToList();
        return db.PostComments.AsNoTracking().Where(c => c.DeletedAt == null && !hidden.Contains(c.AuthorId)
            && (c.Status == ContentStatus.Published || c.AuthorId == r.UserId));
    }

    // Cleans the text and screens it: the text and status to save, or why not.
    internal record Prepared(
        string? Text, ContentStatus Status, PostingError? Error, IReadOnlyList<PersonalDetail>? Details = null, bool Flagged = false)
    {
        public PostingResult<T> Refusal<T>() => new(default, Error, Details);
    }

    internal async Task<Prepared> PrepareAsync(
        PostInput input, int max, ContentStatus? current, bool reviewAll, CancellationToken ct, bool hasImages = false)
    {
        var cleaned = PostingRules.CleanBody(input.Body, max, hasImages);
        if (cleaned.Error is { } e) return new Prepared(null, default, e);
        // Pictures alone have no text to screen; a Moderator sees them anyway.
        var decision = cleaned.Text!.Length == 0
            ? new ScreenDecision(ScreenAction.Publish, [])
            : PostingRules.Decide(await screen.ScreenAsync(cleaned.Text!, ct), input.Confirmed);
        return decision.Action switch
        {
            ScreenAction.Refuse => new Prepared(null, default, PostingError.ContentBlocked),
            ScreenAction.AskToConfirm => new Prepared(null, default, PostingError.PersonalDetailsWarning, decision.Details),
            _ => new Prepared(cleaned.Text, PostingRules.StatusFor(decision.Action, current, reviewAll), null,
                Flagged: decision.Action == ScreenAction.HoldForReview),
        };
    }

    // Posts and comments per hour, counted from what was saved (deleted and pending ones included), so
    // a refused attempt doesn't use one up and the limit holds across servers and restarts. Runs inside
    // the caller's transaction with a per-user lock, so two requests at once can't both squeeze in.
    internal async Task<Refusal?> HourlyLimitAsync(
        string kind, Guid userId, IQueryable<DateTimeOffset> createdTimes, int perHour, CancellationToken ct)
    {
        var lockKey = $"{kind}:{userId}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        var since = time.GetUtcNow().AddHours(-1);
        var times = await createdTimes.Where(t => t > since).OrderBy(t => t).Take(Math.Max(perHour, 0) + 1).ToListAsync(ct);
        if (times.Count < perHour) return null;
        // Free again when the oldest of the last hour's items is an hour old.
        var retry = times[0].AddHours(1) - time.GetUtcNow();
        return new Refusal(PostingError.RateLimited, RetryAfter: retry > TimeSpan.Zero ? retry : TimeSpan.FromSeconds(1));
    }

    // The comment limit is shared by posts and videos (SPEC.md Sprint 5, "Comments and likes"): both count.
    internal IQueryable<DateTimeOffset> RecentComments(Guid userId) =>
        db.PostComments.Where(c => c.AuthorId == userId).Select(c => c.CreatedAt)
            .Concat(db.VideoComments.Where(c => c.AuthorId == userId).Select(c => c.CreatedAt));

    private Task AdjustCommentCountAsync(Guid postId, int by, CancellationToken ct) =>
        db.Posts.Where(p => p.Id == postId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.CommentCount, p => Math.Max(0, p.CommentCount + by)), ct);

    // ---- Views ----

    private async Task<List<PostView>> PostViewsAsync(Reader reader, IReadOnlyList<Post> posts, CancellationToken ct)
    {
        var authors = await PublicProfile.ForUsersAsync(db, posts.Select(p => p.AuthorId), ct);
        var ids = posts.Select(p => p.Id).ToList();
        var liked = (await db.PostLikes.Where(l => l.UserId == reader.UserId && ids.Contains(l.PostId))
            .Select(l => l.PostId).ToListAsync(ct)).ToHashSet();
        var pictures = await images.ForPostsAsync(posts.Where(p => p.ImageCount > 0).Select(p => p.Id).ToList(), ct);
        return posts.Select(p => new PostView(
            p.Id, p.CommunityId, authors[p.AuthorId], p.Body, p.CreatedAt, p.EditedAt, p.LikeCount, p.CommentCount,
            liked.Contains(p.Id), p.AuthorId == reader.UserId, p.Status == ContentStatus.Pending, p.LockedAt is not null,
            p.Status == ContentStatus.Rejected,
            // Only the writer ever sees a rejected post, so the reason is only ever shown to them.
            p.Status == ContentStatus.Rejected && p.AuthorId == reader.UserId ? p.RejectionReason : null,
            p.AuthorId == TeamAccount.Id, pictures.GetValueOrDefault(p.Id) ?? [], p.AuthorId == FormerMember.Id)).ToList();
    }

    private async Task<List<CommentView>> CommentViewsAsync(Reader reader, IReadOnlyList<PostComment> comments, CancellationToken ct)
    {
        var authors = await PublicProfile.ForUsersAsync(db, comments.Select(c => c.AuthorId), ct);
        var ids = comments.Select(c => c.Id).ToList();
        var liked = (await db.CommentLikes.Where(l => l.UserId == reader.UserId && ids.Contains(l.CommentId))
            .Select(l => l.CommentId).ToListAsync(ct)).ToHashSet();
        var pictures = await images.ForCommentsAsync(comments.Where(c => c.ImageCount > 0).Select(c => c.Id).ToList(), ct);
        return comments.Select(c => new CommentView(
            c.Id, c.PostId, authors[c.AuthorId], c.Body, c.CreatedAt, c.EditedAt, c.AuthorId == reader.UserId,
            c.Status == ContentStatus.Pending, c.LikeCount, liked.Contains(c.Id),
            c.Status == ContentStatus.Rejected,
            c.Status == ContentStatus.Rejected && c.AuthorId == reader.UserId ? c.RejectionReason : null,
            pictures.GetValueOrDefault(c.Id) ?? [], c.AuthorId == FormerMember.Id)).ToList();
    }

    // Postgres keeps microseconds; rounding here keeps cursors and values read back identical.
    internal DateTimeOffset Now()
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }

    // An opaque "load more" cursor: the last item's time and id.
    internal static class Cursor
    {
        public static string Encode(DateTimeOffset at, Guid id) =>
            Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{at.UtcTicks}:{id:N}"));

        public static (DateTimeOffset At, Guid Id)? Decode(string? cursor)
        {
            if (string.IsNullOrEmpty(cursor)) return null;
            try
            {
                var parts = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor)).Split(':');
                return parts.Length == 2 && long.TryParse(parts[0], out var ticks) && Guid.TryParse(parts[1], out var id)
                    ? (new DateTimeOffset(ticks, TimeSpan.Zero), id)
                    : null;
            }
            catch (FormatException) { return null; }
        }
    }
}
