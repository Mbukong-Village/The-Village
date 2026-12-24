using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Api.Data.Entities;
using Api.Journey;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Api.Data;

// Table and column names follow SPEC.md in snake_case (UseSnakeCaseNamingConvention in Program.cs).
public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<User, Role, Guid, IdentityUserClaim<Guid>, UserRole,
        IdentityUserLogin<Guid>, IdentityRoleClaim<Guid>, IdentityUserToken<Guid>>(options), IDataProtectionKeyContext
{
    public DbSet<Profile> Profiles => Set<Profile>();
    // ASP.NET Core Data Protection keys (they protect sign-in cookies and tokens), kept here so restarts
    // and extra instances don't sign everyone out.
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<Family> Families => Set<Family>();
    public DbSet<Child> Children => Set<Child>();
    public DbSet<JourneyStage> JourneyStages => Set<JourneyStage>();
    public DbSet<JourneyMilestone> JourneyMilestones => Set<JourneyMilestone>();
    public DbSet<Community> Communities => Set<Community>();
    public DbSet<CommunityMembership> CommunityMemberships => Set<CommunityMembership>();
    public DbSet<CommunityAgeRange> CommunityAgeRanges => Set<CommunityAgeRange>();
    public DbSet<CommunityMembershipEvent> CommunityMembershipEvents => Set<CommunityMembershipEvent>();
    public DbSet<CohortMoveEvent> CohortMoveEvents => Set<CohortMoveEvent>();
    public DbSet<ScheduledJobRun> ScheduledJobRuns => Set<ScheduledJobRun>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<RoleRequest> RoleRequests => Set<RoleRequest>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostComment> PostComments => Set<PostComment>();
    public DbSet<ContentImage> ContentImages => Set<ContentImage>();
    public DbSet<PostLike> PostLikes => Set<PostLike>();
    public DbSet<CommentLike> CommentLikes => Set<CommentLike>();
    public DbSet<VideoViewRecord> VideoViews => Set<VideoViewRecord>();
    public DbSet<VideoComment> VideoComments => Set<VideoComment>();
    public DbSet<VideoLike> VideoLikes => Set<VideoLike>();
    public DbSet<VideoNotInterested> VideoNotInterested => Set<VideoNotInterested>();
    public DbSet<VideoCommentLike> VideoCommentLikes => Set<VideoCommentLike>();
    public DbSet<HouseRulesVersion> HouseRules => Set<HouseRulesVersion>();
    public DbSet<HouseRulesAcceptance> HouseRulesAcceptances => Set<HouseRulesAcceptance>();
    public DbSet<UserBlock> UserBlocks => Set<UserBlock>();
    public DbSet<ContentReport> ContentReports => Set<ContentReport>();
    public DbSet<AuditEntry> AuditLog => Set<AuditEntry>();
    public DbSet<Video> Videos => Set<Video>();
    public DbSet<RightsDeclaration> RightsDeclarations => Set<RightsDeclaration>();
    public DbSet<VideoReview> VideoReviews => Set<VideoReview>();
    public DbSet<VideoRemoval> VideoRemovals => Set<VideoRemoval>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<LiveSession> LiveSessions => Set<LiveSession>();
    public DbSet<CodeOfConductVersion> CodesOfConduct => Set<CodeOfConductVersion>();
    public DbSet<MentorApplication> MentorApplications => Set<MentorApplication>();
    public DbSet<MentorReference> MentorReferences => Set<MentorReference>();
    public DbSet<CreatorProfile> CreatorProfiles => Set<CreatorProfile>();
    public DbSet<PendingProviderDeletion> PendingProviderDeletions => Set<PendingProviderDeletion>();
    public DbSet<KidsZonePin> KidsZonePins => Set<KidsZonePin>();
    public DbSet<KidsWatchEntry> KidsWatchHistory => Set<KidsWatchEntry>();
    public DbSet<KidsChildSettings> KidsSettings => Set<KidsChildSettings>();
    public DbSet<Resource> Resources => Set<Resource>();
    public DbSet<AssistantPrompt> AssistantPrompts => Set<AssistantPrompt>();
    public DbSet<AssistantConversation> AssistantConversations => Set<AssistantConversation>();
    public DbSet<AssistantMessage> AssistantMessages => Set<AssistantMessage>();
    public DbSet<MentorApplicationEvent> MentorApplicationEvents => Set<MentorApplicationEvent>();
    public DbSet<SessionRegistration> SessionRegistrations => Set<SessionRegistration>();
    public DbSet<SessionChatMessage> SessionChatMessages => Set<SessionChatMessage>();
    public DbSet<SessionReminderSent> SessionRemindersSent => Set<SessionReminderSent>();

    // Fixed IDs and stamps so the seed data is identical in every migration.
    private static readonly Role[] SeedRoles =
    [
        SeedRole("0b6f1a7e-1c1e-4d2a-9a01-000000000001", Role.Parent, "Parent; can manage child profiles"),
        SeedRole("0b6f1a7e-1c1e-4d2a-9a01-000000000002", Role.Mentor, "Community volunteer; needs Admin approval"),
        SeedRole("0b6f1a7e-1c1e-4d2a-9a01-000000000003", Role.Specialist, "Works with children under 10; needs Admin approval"),
        SeedRole("0b6f1a7e-1c1e-4d2a-9a01-000000000004", Role.Moderator, "Can view and suspend users"),
        SeedRole("0b6f1a7e-1c1e-4d2a-9a01-000000000005", Role.Admin, "Full access, including approving roles"),
        SeedRole("0b6f1a7e-1c1e-4d2a-9a01-000000000006", Role.Creator, "Badge granted by an Admin; can upload up to 10 videos a day"),
    ];

    private static Role SeedRole(string id, string name, string description) => new()
    {
        Id = Guid.Parse(id),
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = id,
        Description = description,
    };

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        // Trigram indexes make "contains" search on community names and descriptions fast.
        b.HasPostgresExtension("pg_trgm");
        // Numeric-aware ordering for community names ("Month 2" before "Month 10").
        b.HasCollation(Api.Communities.CommunityService.NaturalCollation, locale: "und-u-kn-true", provider: "icu", deterministic: true);

        b.Entity<User>(e =>
        {
            e.ToTable("users", t => t.HasCheckConstraint("ck_users_country", "country IS NULL OR country ~ '^[A-Z]{2}$'"));
            e.Property(u => u.Country).HasMaxLength(2);
            e.HasIndex(u => u.NormalizedEmail).IsUnique().HasDatabaseName("ix_users_normalized_email");
            e.HasIndex(u => u.NormalizedUserName).HasDatabaseName("ix_users_normalized_user_name");
            e.Property(u => u.Status).HasConversion<string>().HasMaxLength(20);
        });
        b.Entity<Role>(e =>
        {
            e.ToTable("roles");
            e.HasIndex(r => r.NormalizedName).HasDatabaseName("ix_roles_normalized_name");
            e.HasData(SeedRoles);
        });
        b.Entity<UserRole>(e =>
        {
            e.ToTable("user_roles");
            e.HasOne(ur => ur.User).WithMany(u => u.UserRoles).HasForeignKey(ur => ur.UserId);
            e.HasOne(ur => ur.Role).WithMany(r => r.UserRoles).HasForeignKey(ur => ur.RoleId);
        });
        b.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        b.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        b.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        b.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");

        b.Entity<Profile>(e =>
        {
            e.HasKey(p => p.UserId);
            e.HasOne(p => p.User).WithOne(u => u.Profile)
                .HasForeignKey<Profile>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(p => p.FirstName).HasMaxLength(100);
            e.Property(p => p.LastName).HasMaxLength(100);
            e.Property(p => p.DisplayName).HasMaxLength(100);
            e.Property(p => p.Phone).HasMaxLength(32);
        });

        b.Entity<Family>(e =>
        {
            e.HasIndex(f => f.OwnerUserId).IsUnique();
            e.HasOne(f => f.Owner).WithOne()
                .HasForeignKey<Family>(f => f.OwnerUserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Child>(e =>
        {
            e.ToTable("children", t => t.HasCheckConstraint("ck_children_birth_month", "birth_month BETWEEN 1 AND 12"));
            e.HasOne(c => c.Family).WithMany(f => f.Children)
                .HasForeignKey(c => c.FamilyId).OnDelete(DeleteBehavior.Cascade);
            e.Property(c => c.Nickname).HasMaxLength(50);
        });

        b.Entity<JourneyStage>(e =>
        {
            e.Property(s => s.Name).HasMaxLength(50);
            e.Property(s => s.Id).ValueGeneratedNever(); // IDs are fixed in JourneySeed
            e.Property(s => s.Summary).HasMaxLength(500);
            e.HasData(JourneySeed.Stages);
        });

        b.Entity<JourneyMilestone>(e =>
        {
            e.HasOne(m => m.Stage).WithMany(s => s.Milestones)
                .HasForeignKey(m => m.StageId).OnDelete(DeleteBehavior.Cascade);
            e.Property(m => m.Id).ValueGeneratedNever();
            e.Property(m => m.Title).HasMaxLength(100);
            e.Property(m => m.Description).HasMaxLength(500);
            e.HasData(JourneySeed.Milestones);
        });

        b.Entity<Community>(e =>
        {
            e.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Key).HasMaxLength(50);
            e.HasIndex(c => c.Key).IsUnique();
            e.Property(c => c.Name).HasMaxLength(100);
            e.Property(c => c.Description).HasMaxLength(500);
            e.HasIndex(c => new { c.Kind, c.SortOrder });
            e.HasOne<User>().WithMany().HasForeignKey(c => c.CreatedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.Ignore(c => c.IsArchived);
            e.HasMany(c => c.AgeRanges).WithOne().HasForeignKey(r => r.CommunityId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => c.Name, "ix_communities_name_trgm").HasDatabaseName("ix_communities_name_trgm").HasMethod("gin").HasOperators("gin_trgm_ops");
            e.HasIndex(c => c.Description, "ix_communities_description_trgm").HasDatabaseName("ix_communities_description_trgm").HasMethod("gin").HasOperators("gin_trgm_ops");
            // Topic names are unique ignoring case: ux_communities_topic_name on lower(name) where
            // kind = 'Topic', created in raw SQL by the CommunityTopicsAndIndexes migration (EF can't model it).
            e.HasData(CommunitySeed.Communities);
        });

        b.Entity<CommunityAgeRange>(e =>
        {
            e.HasKey(r => new { r.CommunityId, r.AgeRangeCode });
            e.Property(r => r.AgeRangeCode).HasMaxLength(20);
            // "Which communities suit 3-5y?" looks rows up by code.
            e.HasIndex(r => r.AgeRangeCode);
            var codes = string.Join(", ", AgeCalculationEngine.AgeRanges.Select(r => $"'{r.Key}'"));
            e.ToTable(t => t.HasCheckConstraint("ck_community_age_ranges_age_range_code", $"age_range_code IN ({codes})"));
            e.HasData(CommunitySeed.AgeRanges);
        });

        b.Entity<CommunityMembership>(e =>
        {
            e.Property(m => m.Source).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(m => new { m.UserId, m.CommunityId }).IsUnique();
            // Postgres's xmin system column as a row version: two copies changing the same row conflict.
            e.Property<uint>("xmin").IsRowVersion();
            e.HasIndex(m => m.CommunityId);
            // Member counts only look at current memberships.
            e.HasIndex(m => m.CommunityId, "ix_community_memberships_current").HasDatabaseName("ix_community_memberships_current").HasFilter("left_at IS NULL");
            e.HasOne<User>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(m => m.Community).WithMany().HasForeignKey(m => m.CommunityId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CommunityMembershipEvent>(e =>
        {
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Cause).HasConversion<string>().HasMaxLength(20);
            // Feed: a community's recent changes. Analytics: one user's history.
            e.HasIndex(x => new { x.CommunityId, x.OccurredAt });
            e.HasIndex(x => new { x.UserId, x.OccurredAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Community>().WithMany().HasForeignKey(x => x.CommunityId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CohortMoveEvent>(e =>
        {
            e.HasIndex(m => new { m.UserId, m.MovedOn });
            e.HasOne<User>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(m => m.From).WithMany().HasForeignKey(m => m.FromCommunityId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(m => m.To).WithMany().HasForeignKey(m => m.ToCommunityId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ScheduledJobRun>(e =>
        {
            e.HasKey(r => r.JobName);
            e.Property(r => r.JobName).HasMaxLength(100);
        });

        b.Entity<RefreshToken>(e =>
        {
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RoleRequest>(e =>
        {
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(r => r.Status);
            e.HasOne(r => r.User).WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(r => r.Role).WithMany().HasForeignKey(r => r.RoleId).OnDelete(DeleteBehavior.Cascade);
        });

        ConfigurePosting(b);

        b.Entity<AuditEntry>(e =>
        {
            e.ToTable("audit_log");
            e.Property(a => a.Action).HasMaxLength(64);
            e.Property(a => a.TargetType).HasMaxLength(32);
            e.Property(a => a.Details).HasColumnType("jsonb");
            e.HasIndex(a => a.CreatedAt);
            e.HasIndex(a => new { a.TargetType, a.TargetId });
            e.HasIndex(a => a.ActorId);
            // The log outlives the people in it: a deleted account leaves its entries, without the actor.
            e.HasOne(a => a.Actor).WithMany().HasForeignKey(a => a.ActorId).OnDelete(DeleteBehavior.SetNull);
        });
    }

    private static void ConfigurePosting(ModelBuilder b)
    {
        b.Entity<Post>(e =>
        {
            e.Property(p => p.Body).HasMaxLength(Post.MaxBodyLength);
            e.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
            e.Property<uint>("xmin").IsRowVersion();
            e.ToTable(t =>
            {
                // Text, pictures, or both.
                t.HasCheckConstraint("ck_posts_body", "char_length(btrim(body)) >= 1 OR image_count > 0");
                t.HasCheckConstraint("ck_posts_image_count", "image_count BETWEEN 0 AND 4");
                t.HasCheckConstraint("ck_posts_counts", "like_count >= 0 AND comment_count >= 0");
            });
            // The feed: a community's posts that aren't deleted, newest first.
            e.HasIndex(p => new { p.CommunityId, p.CreatedAt, p.Id }, "ix_posts_feed").HasDatabaseName("ix_posts_feed")
                .IsDescending(false, true, true).HasFilter("deleted_at IS NULL");
            // The review queue: posts waiting for a Moderator, oldest first.
            e.Property(p => p.RejectionReason).HasMaxLength(Post.MaxRejectionReasonLength);
            e.HasIndex(p => new { p.SubmittedAt, p.Id }, "ix_posts_review_queue").HasDatabaseName("ix_posts_review_queue")
                .HasFilter("status = 'Pending' AND deleted_at IS NULL");
            // The daily purge looks up deleted posts.
            e.HasIndex(p => p.DeletedAt, "ix_posts_deleted").HasDatabaseName("ix_posts_deleted").HasFilter("deleted_at IS NOT NULL");
            e.HasIndex(p => p.AuthorId);
            e.HasOne<Community>().WithMany().HasForeignKey(p => p.CommunityId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(p => p.AuthorId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PostComment>(e =>
        {
            e.ToTable("post_comments", t =>
            {
                t.HasCheckConstraint("ck_post_comments_body", "char_length(btrim(body)) >= 1 OR image_count > 0");
                t.HasCheckConstraint("ck_post_comments_image_count", "image_count BETWEEN 0 AND 1");
            });
            e.Property(c => c.RejectionReason).HasMaxLength(Post.MaxRejectionReasonLength);
            // The comment review queue, oldest first.
            e.HasIndex(c => new { c.SubmittedAt, c.Id }, "ix_post_comments_review_queue").HasDatabaseName("ix_post_comments_review_queue")
                .HasFilter("status = 'Pending' AND deleted_at IS NULL");
            e.Property(c => c.Body).HasMaxLength(PostComment.MaxBodyLength);
            e.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
            e.Property<uint>("xmin").IsRowVersion();
            // One post's comments that aren't deleted, oldest first.
            e.HasIndex(c => new { c.PostId, c.CreatedAt, c.Id }, "ix_post_comments_thread").HasDatabaseName("ix_post_comments_thread")
                .HasFilter("deleted_at IS NULL");
            e.HasIndex(c => c.DeletedAt, "ix_post_comments_deleted").HasDatabaseName("ix_post_comments_deleted").HasFilter("deleted_at IS NOT NULL");
            e.HasIndex(c => c.AuthorId);
            e.HasOne<Post>().WithMany().HasForeignKey(c => c.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ContentImage>(e =>
        {
            e.ToTable("content_images", t =>
            {
                t.HasCheckConstraint("ck_content_images_one_owner", "post_id IS NULL OR comment_id IS NULL");
                t.HasCheckConstraint("ck_content_images_position", "position BETWEEN 0 AND 3");
            });
            e.Property(i => i.Id).ValueGeneratedNever();
            e.HasIndex(i => new { i.PostId, i.Position }, "ix_content_images_post").HasDatabaseName("ix_content_images_post")
                .HasFilter("post_id IS NOT NULL");
            e.HasIndex(i => i.CommentId, "ix_content_images_comment").HasDatabaseName("ix_content_images_comment")
                .HasFilter("comment_id IS NOT NULL");
            // The upload limit (per person, per hour) and the clean-up of pictures never attached.
            e.HasIndex(i => new { i.UploaderId, i.CreatedAt }, "ix_content_images_uploader").HasDatabaseName("ix_content_images_uploader");
            e.HasIndex(i => i.CreatedAt, "ix_content_images_unattached").HasDatabaseName("ix_content_images_unattached")
                .HasFilter("post_id IS NULL AND comment_id IS NULL AND removed_at IS NULL");
            e.HasOne<User>().WithMany().HasForeignKey(i => i.UploaderId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Post>().WithMany().HasForeignKey(i => i.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<PostComment>().WithMany().HasForeignKey(i => i.CommentId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PostLike>(e =>
        {
            e.HasKey(l => new { l.PostId, l.UserId });
            e.HasIndex(l => l.UserId);
            e.HasOne<Post>().WithMany().HasForeignKey(l => l.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CommentLike>(e =>
        {
            e.ToTable("comment_likes");
            e.HasKey(l => new { l.CommentId, l.UserId });
            e.HasIndex(l => l.UserId, "ix_comment_likes_user").HasDatabaseName("ix_comment_likes_user");
            e.HasOne<PostComment>().WithMany().HasForeignKey(l => l.CommentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<HouseRulesVersion>(e =>
        {
            e.ToTable("house_rules");
            e.HasKey(h => h.Version);
            e.Property(h => h.Version).ValueGeneratedNever();
            e.Property(h => h.Text).HasMaxLength(20000);
            e.HasData(
                new HouseRulesVersion
                {
                    Version = 1,
                    Text = RulesSeed.HouseRulesV1,
                    PublishedAt = new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero),
                },
                new HouseRulesVersion
                {
                    Version = RulesSeed.HouseRulesVersion,
                    Text = RulesSeed.HouseRules,
                    PublishedAt = RulesSeed.HouseRulesPublishedAt,
                });
        });

        b.Entity<HouseRulesAcceptance>(e =>
        {
            e.ToTable("house_rules_acceptances");
            e.HasKey(a => new { a.UserId, a.Version });
            e.HasOne<User>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<HouseRulesVersion>().WithMany().HasForeignKey(a => a.Version).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<UserBlock>(e =>
        {
            e.HasKey(x => new { x.BlockerId, x.BlockedId });
            e.ToTable(t => t.HasCheckConstraint("ck_user_blocks_not_self", "blocker_id <> blocked_id"));
            // "Who has blocked me?" is the other direction of the check.
            e.HasIndex(x => x.BlockedId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.BlockerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.BlockedId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ContentReport>(e =>
        {
            e.Property(r => r.TargetType).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Reason).HasMaxLength(50);
            // "Does this item have an open report?" (the purge keeps reported content).
            e.Property(r => r.Note).HasMaxLength(ContentReport.MaxNoteLength);
            e.HasIndex(r => new { r.TargetType, r.TargetId }, "ix_content_reports_open").HasDatabaseName("ix_content_reports_open")
                .HasFilter("status = 'Open'");
            // Reporting the same item twice adds nothing.
            e.HasIndex(r => new { r.TargetType, r.TargetId, r.ReporterId }, "ix_content_reports_once").HasDatabaseName("ix_content_reports_once")
                .IsUnique().HasFilter("reporter_id IS NOT NULL");
            e.HasOne<User>().WithMany().HasForeignKey(r => r.ReporterId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(r => r.ResolvedById).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Video>(e =>
        {
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_videos_title", "char_length(btrim(title)) >= 1");
                t.HasCheckConstraint("ck_videos_counts", "like_count >= 0 AND comment_count >= 0 AND view_count >= 0");
            });
            e.Property(v => v.ProviderVideoId).HasMaxLength(Video.MaxProviderIdLength);
            e.Property(v => v.Title).HasMaxLength(Video.MaxTitleLength);
            e.Property(v => v.Description).HasMaxLength(Video.MaxDescriptionLength);
            e.Property(v => v.ContentType).HasMaxLength(50);
            e.Property(v => v.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(v => v.FailureCode).HasConversion<string>().HasMaxLength(30);
            // The daily cleanup's two sweeps: unfinished videos, and provider copies still to remove.
            e.HasIndex(v => v.CreatedAt, "ix_videos_unfinished").HasDatabaseName("ix_videos_unfinished")
                .HasFilter("status IN ('Draft', 'Uploaded', 'Processing') AND deleted_at IS NULL");
            e.HasIndex(v => v.Id, "ix_videos_provider_cleanup").HasDatabaseName("ix_videos_provider_cleanup")
                .HasFilter("provider_deleted_at IS NULL AND (deleted_at IS NOT NULL OR failure_code IS NOT NULL)");
            e.Property(v => v.ThumbnailFileName).HasMaxLength(Video.MaxThumbnailFileNameLength);
            e.Property(v => v.RejectionReason).HasMaxLength(Video.MaxRejectionReasonLength);
            e.Property(v => v.RejectionCode).HasConversion<string>().HasMaxLength(30);
            e.Property<uint>("xmin").IsRowVersion();
            // One row per provider video.
            e.HasIndex(v => v.ProviderVideoId, "ix_videos_provider_video_id").HasDatabaseName("ix_videos_provider_video_id").IsUnique();
            // "My videos", newest first.
            e.HasIndex(v => new { v.UploaderId, v.CreatedAt }, "ix_videos_uploader").HasDatabaseName("ix_videos_uploader")
                .IsDescending(false, true);
            // The review queue, oldest first.
            e.HasIndex(v => new { v.SubmittedAt, v.Id }, "ix_videos_review_queue").HasDatabaseName("ix_videos_review_queue")
                .HasFilter("status = 'PendingReview' AND deleted_at IS NULL");
            // The daily job finds upload addresses that expired unused.
            e.HasIndex(v => new { v.Status, v.UploadExpiresAt }, "ix_videos_expiry").HasDatabaseName("ix_videos_expiry");
            // A community's published videos, newest first.
            e.HasIndex(v => new { v.CommunityId, v.PublishedAt }, "ix_videos_community_published").HasDatabaseName("ix_videos_community_published")
                .IsDescending(false, true).HasFilter("status = 'Published' AND deleted_at IS NULL");
            e.HasOne<User>().WithMany().HasForeignKey(v => v.UploaderId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(v => v.ReviewedById).OnDelete(DeleteBehavior.SetNull);
            // Communities are archived, never deleted: a delete that would orphan videos is refused.
            e.HasOne<Community>().WithMany().HasForeignKey(v => v.CommunityId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<VideoReview>(e =>
        {
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_video_reviews_reason", "(decision = 'Rejected') = (reason IS NOT NULL)");
                t.HasCheckConstraint("ck_video_reviews_other_note", "reason IS DISTINCT FROM 'Other' OR (note IS NOT NULL AND char_length(btrim(note)) >= 1)");
                t.HasCheckConstraint("ck_video_reviews_kid_safe", "decision = 'Approved' OR NOT kid_safe");
            });
            e.Property(r => r.Decision).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Reason).HasConversion<string>().HasMaxLength(30);
            e.Property(r => r.Note).HasMaxLength(VideoReview.MaxNoteLength);
            e.HasIndex(r => new { r.VideoId, r.CreatedAt }, "ix_video_reviews_video").HasDatabaseName("ix_video_reviews_video");
            e.HasOne<Video>().WithMany().HasForeignKey(r => r.VideoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(r => r.ReviewerId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<VideoRemoval>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("ck_video_removals_other_note", "reason <> 'Other' OR (note IS NOT NULL AND char_length(btrim(note)) >= 1)"));
            e.Property(r => r.Reason).HasConversion<string>().HasMaxLength(30);
            e.Property(r => r.Note).HasMaxLength(VideoRemoval.MaxNoteLength);
            e.Property(r => r.Title).HasMaxLength(Video.MaxTitleLength);
            e.Property(r => r.Description).HasMaxLength(Video.MaxDescriptionLength);
            // At most one removal in force per video.
            e.HasIndex(r => r.VideoId, "ix_video_removals_active").HasDatabaseName("ix_video_removals_active")
                .IsUnique().HasFilter("restored_at IS NULL");
            e.HasOne<Video>().WithMany().HasForeignKey(r => r.VideoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(r => r.RemovedById).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(r => r.RestoredById).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Notification>(e =>
        {
            e.Property(n => n.Kind).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(n => new { n.UserId, n.CreatedAt }, "ix_notifications_user").HasDatabaseName("ix_notifications_user").IsDescending(false, true);
            e.HasIndex(n => n.UserId, "ix_notifications_unread").HasDatabaseName("ix_notifications_unread").HasFilter("read_at IS NULL");
            // At most one unread "someone commented on your video" per video (SPEC.md Sprint 5, "The bell").
            e.HasIndex(n => new { n.UserId, n.VideoId }, "ux_notifications_video_commented_unread").IsUnique()
                .HasDatabaseName("ux_notifications_video_commented_unread").HasFilter("kind = 'VideoCommented' AND read_at IS NULL");
            e.HasOne<User>().WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Video>().WithMany().HasForeignKey(n => n.VideoId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<LiveSession>().WithMany().HasForeignKey(n => n.SessionId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<MentorApplication>().WithMany().HasForeignKey(n => n.MentorApplicationId).OnDelete(DeleteBehavior.SetNull);
            // The email dispatcher's queue.
            e.HasIndex(n => n.CreatedAt, "ix_notifications_to_email").HasDatabaseName("ix_notifications_to_email")
                .HasFilter("email AND emailed_at IS NULL");
        });

        // ---- Video views, comments and likes (SPEC.md Sprint 5, shaped like the post tables) ----

        b.Entity<VideoViewRecord>(e =>
        {
            e.ToTable("video_views");
            e.HasKey(v => new { v.VideoId, v.UserId });
            e.HasIndex(v => v.UserId, "ix_video_views_user").HasDatabaseName("ix_video_views_user");
            e.HasOne<Video>().WithMany().HasForeignKey(v => v.VideoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(v => v.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<VideoComment>(e =>
        {
            e.ToTable("video_comments", t => t.HasCheckConstraint("ck_video_comments_body", "char_length(btrim(body)) >= 1"));
            e.Property(c => c.Body).HasMaxLength(VideoComment.MaxBodyLength);
            e.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
            e.Property<uint>("xmin").IsRowVersion();
            // One video's comments that aren't deleted, oldest first.
            e.HasIndex(c => new { c.VideoId, c.CreatedAt, c.Id }, "ix_video_comments_thread").HasDatabaseName("ix_video_comments_thread")
                .HasFilter("deleted_at IS NULL");
            // The hourly comment limit counts post and video comments together.
            e.HasIndex(c => new { c.AuthorId, c.CreatedAt }, "ix_video_comments_author").HasDatabaseName("ix_video_comments_author");
            e.HasOne<Video>().WithMany().HasForeignKey(c => c.VideoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<VideoLike>(e =>
        {
            e.HasKey(l => new { l.VideoId, l.UserId });
            e.HasIndex(l => l.UserId, "ix_video_likes_user").HasDatabaseName("ix_video_likes_user");
            e.HasOne<Video>().WithMany().HasForeignKey(l => l.VideoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<VideoNotInterested>(e =>
        {
            e.ToTable("video_not_interested");
            e.HasKey(n => new { n.UserId, n.VideoId });
            e.HasOne<Video>().WithMany().HasForeignKey(n => n.VideoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<VideoCommentLike>(e =>
        {
            e.HasKey(l => new { l.CommentId, l.UserId });
            e.HasIndex(l => l.UserId, "ix_video_comment_likes_user").HasDatabaseName("ix_video_comment_likes_user");
            e.HasOne<VideoComment>().WithMany().HasForeignKey(l => l.CommentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // ---- Sprint 7: Mentor applications ----

        b.Entity<CodeOfConductVersion>(e =>
        {
            e.ToTable("codes_of_conduct");
            e.HasKey(c => c.Version);
            e.Property(c => c.Version).ValueGeneratedNever();
            e.Property(c => c.Text).HasMaxLength(20000);
            e.HasData(new CodeOfConductVersion
            {
                Version = 1,
                Text = RulesSeed.MentorCodeOfConduct,
                PublishedAt = new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero),
            });
        });

        b.Entity<CreatorProfile>(e =>
        {
            e.ToTable("creator_profiles", t =>
            {
                // A bio is 1-200 characters or absent; only a bio can wait for review.
                t.HasCheckConstraint("ck_creator_profiles_bio", $"bio IS NULL OR char_length(btrim(bio)) BETWEEN 1 AND {CreatorProfile.MaxBioLength}");
                t.HasCheckConstraint("ck_creator_profiles_pending", "NOT bio_pending_review OR bio IS NOT NULL");
            });
            e.HasKey(p => p.UserId);
            e.Property(p => p.Bio).HasMaxLength(CreatorProfile.MaxBioLength);
            e.HasOne<User>().WithOne().HasForeignKey<CreatorProfile>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PendingProviderDeletion>(e =>
        {
            e.ToTable("pending_provider_deletions", t => t.HasCheckConstraint("ck_pending_provider_deletions_attempts", "attempts >= 0"));
            e.Property(p => p.ProviderVideoId).HasMaxLength(Video.MaxProviderIdLength);
            // Asking twice for the same copy keeps one row.
            e.HasIndex(p => p.ProviderVideoId).IsUnique();
        });

        // Kids Zone (SPEC.md Sprint 10, migration KidsZone).
        b.Entity<KidsZonePin>(e =>
        {
            e.ToTable("kids_zone_pins", t =>
            {
                t.HasCheckConstraint("ck_kids_zone_pins_hash", "char_length(pin_hash) >= 1");
                t.HasCheckConstraint("ck_kids_zone_pins_failed_attempts", "failed_attempts >= 0");
            });
            e.HasKey(p => p.UserId);
            e.Property(p => p.PinHash).HasMaxLength(KidsZonePin.MaxHashLength);
            e.HasOne<User>().WithOne().HasForeignKey<KidsZonePin>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<KidsWatchEntry>(e =>
        {
            e.ToTable("kids_watch_history", t => t.HasCheckConstraint("ck_kids_watch_history_seconds", "seconds >= 0"));
            e.HasOne<Child>().WithMany().HasForeignKey(w => w.ChildId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Video>().WithMany().HasForeignKey(w => w.VideoId).OnDelete(DeleteBehavior.SetNull);
            // The parent's view (newest first) and today's watching time both read one child's rows by time.
            e.HasIndex(w => new { w.ChildId, w.StartedAt }).IsDescending(false, true);
        });

        b.Entity<KidsChildSettings>(e =>
        {
            e.ToTable("kids_child_settings", t =>
            {
                t.HasCheckConstraint("ck_kids_child_settings_daily_minutes",
                    $"daily_minutes IS NULL OR daily_minutes BETWEEN {KidsChildSettings.MinDailyMinutes} AND {KidsChildSettings.MaxDailyMinutes}");
                t.HasCheckConstraint("ck_kids_child_settings_extra_minutes",
                    "extra_minutes_today >= 0 AND (extra_minutes_today = 0 OR extra_minutes_date IS NOT NULL)");
                t.HasCheckConstraint("ck_kids_child_settings_time_zone", "char_length(time_zone) >= 1");
            });
            e.HasKey(s => s.ChildId);
            e.Property(s => s.PlayNext).HasDefaultValue(false);
            e.Property(s => s.TimeZone).HasMaxLength(KidsChildSettings.MaxTimeZoneLength);
            e.HasOne<Child>().WithOne().HasForeignKey<KidsChildSettings>(s => s.ChildId).OnDelete(DeleteBehavior.Cascade);
        });

        // Resources (SPEC.md Sprint 11, migration Resources).
        b.Entity<Resource>(e =>
        {
            e.ToTable("resources", t =>
            {
                t.HasCheckConstraint("ck_resources_title", $"char_length(btrim(title)) BETWEEN 1 AND {Resource.MaxTitleLength}");
                t.HasCheckConstraint("ck_resources_summary", $"char_length(btrim(summary)) BETWEEN 1 AND {Resource.MaxSummaryLength}");
                t.HasCheckConstraint("ck_resources_source_name", $"char_length(btrim(source_name)) BETWEEN 1 AND {Resource.MaxSourceNameLength}");
                t.HasCheckConstraint("ck_resources_source_url", "source_url LIKE 'https://_%'");
                t.HasCheckConstraint("ck_resources_age_ranges", "cardinality(age_ranges) >= 1");
                t.HasCheckConstraint("ck_resources_topics", "cardinality(topics) >= 1");
                // Reviewed needs a reviewer and date; a Draft has neither (editing clears them).
                t.HasCheckConstraint("ck_resources_review",
                    "(status <> 'Reviewed' OR (reviewer_name IS NOT NULL AND char_length(btrim(reviewer_name)) >= 1 AND reviewed_on IS NOT NULL))"
                    + " AND (status <> 'Draft' OR (reviewer_name IS NULL AND reviewed_on IS NULL AND reviewed_by IS NULL))");
            });
            e.Property(r => r.Title).HasMaxLength(Resource.MaxTitleLength);
            e.Property(r => r.Summary).HasMaxLength(Resource.MaxSummaryLength);
            e.Property(r => r.SourceName).HasMaxLength(Resource.MaxSourceNameLength);
            e.Property(r => r.SourceUrl).HasMaxLength(Resource.MaxSourceUrlLength);
            e.Property(r => r.ReviewerName).HasMaxLength(Resource.MaxReviewerNameLength);
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            e.Property<uint>("xmin").IsRowVersion();
            e.HasOne<User>().WithMany().HasForeignKey(r => r.ReviewedBy).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(r => r.CreatedBy).OnDelete(DeleteBehavior.SetNull);
            // resource_topics_text is an IMMUTABLE wrapper (array_to_string isn't), made in the migration.
            e.Property(r => r.Search).HasComputedColumnSql(
                "setweight(to_tsvector('english', title), 'A') || setweight(to_tsvector('english', resource_topics_text(topics)), 'B')"
                + " || setweight(to_tsvector('english', summary), 'C')", stored: true);
            // The search index: Reviewed rows only.
            e.HasIndex(r => r.Search, "ix_resources_search").HasDatabaseName("ix_resources_search").HasMethod("gin").HasFilter("status = 'Reviewed'");
            e.HasIndex(r => r.Title, "ix_resources_title_trgm").HasDatabaseName("ix_resources_title_trgm")
                .HasMethod("gin").HasOperators("gin_trgm_ops").HasFilter("status = 'Reviewed'");
            e.HasIndex(r => r.AgeRanges).HasMethod("gin");
            e.HasIndex(r => r.Topics).HasMethod("gin");
            e.HasIndex(r => new { r.Status, r.UpdatedAt });
        });

        // The Family Assistant (SPEC.md Sprint 11, migration Assistant).
        b.Entity<AssistantPrompt>(e =>
        {
            e.ToTable("assistant_prompts", t =>
            {
                t.HasCheckConstraint("ck_assistant_prompts_text", $"char_length(btrim(text)) BETWEEN 1 AND {AssistantPrompt.MaxTextLength}");
                t.HasCheckConstraint("ck_assistant_prompts_version", "version >= 1");
            });
            e.Property(p => p.Text).HasMaxLength(AssistantPrompt.MaxTextLength);
            e.HasIndex(p => p.Version).IsUnique();
            // Exactly one active (at most one here; the service always activates one).
            e.HasIndex(p => p.IsActive, "ix_assistant_prompts_active").HasDatabaseName("ix_assistant_prompts_active").IsUnique().HasFilter("is_active");
            e.HasOne<User>().WithMany().HasForeignKey(p => p.CreatedBy).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<AssistantConversation>(e =>
        {
            e.ToTable("assistant_conversations");
            e.HasOne<User>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Child>().WithMany().HasForeignKey(c => c.ChildId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(c => new { c.UserId, c.LastMessageAt }).IsDescending(false, true);
            // The 30-day cleanup.
            e.HasIndex(c => c.LastMessageAt);
        });

        b.Entity<AssistantMessage>(e =>
        {
            e.ToTable("assistant_messages", t =>
            {
                t.HasCheckConstraint("ck_assistant_messages_text", $"char_length(text) BETWEEN 1 AND {AssistantMessage.MaxTextLength}");
                // Every answer has an outcome; a question never does.
                t.HasCheckConstraint("ck_assistant_messages_outcome", "(role = 'User') = (outcome IS NULL)");
                t.HasCheckConstraint("ck_assistant_messages_safety_topics",
                    "(outcome = 'SafeGuidance') = (safety_topics IS NOT NULL AND cardinality(safety_topics) >= 1)");
                t.HasCheckConstraint("ck_assistant_messages_feedback",
                    "(feedback IS NULL OR role = 'Assistant') AND (feedback_reason IS NULL OR feedback = 'NotHelpful')");
            });
            e.Property(m => m.Text).HasMaxLength(AssistantMessage.MaxTextLength);
            e.Property(m => m.Role).HasConversion<string>().HasMaxLength(20);
            e.Property(m => m.Outcome).HasConversion<string>().HasMaxLength(20);
            e.Property(m => m.Feedback).HasConversion<string>().HasMaxLength(20);
            e.Property(m => m.FeedbackReason).HasMaxLength(AssistantMessage.MaxFeedbackReasonLength);
            e.Property(m => m.CitedResourceIds).HasDefaultValueSql("'{}'::uuid[]");
            e.HasOne<AssistantConversation>().WithMany().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(m => new { m.ConversationId, m.CreatedAt });
        });

        b.Entity<MentorApplication>(e =>
        {
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_mentor_applications_statement", "char_length(btrim(statement)) >= 1");
                t.HasCheckConstraint("ck_mentor_applications_decided", "status NOT IN ('Approved', 'Rejected', 'Suspended') OR decided_at IS NOT NULL");
            });
            e.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(a => a.Statement).HasMaxLength(MentorApplication.MaxStatementLength);
            // One open application per person.
            e.HasIndex(a => a.UserId, "ix_mentor_applications_open").HasDatabaseName("ix_mentor_applications_open").IsUnique()
                .HasFilter("status IN ('Submitted', 'InReview', 'Approved', 'Suspended')");
            // The Admin list: by status, oldest first.
            e.HasIndex(a => new { a.Status, a.SubmittedAt, a.Id }, "ix_mentor_applications_queue").HasDatabaseName("ix_mentor_applications_queue");
            e.HasOne<User>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<CodeOfConductVersion>().WithMany().HasForeignKey(a => a.CodeOfConductVersion).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<MentorReference>(e =>
        {
            e.ToTable("mentor_application_references", t =>
            {
                t.HasCheckConstraint("ck_mentor_references_contact", "email IS NOT NULL OR phone IS NOT NULL");
                t.HasCheckConstraint("ck_mentor_references_name", "char_length(btrim(name)) >= 1");
            });
            e.Property(r => r.Name).HasMaxLength(MentorReference.MaxNameLength);
            e.Property(r => r.Email).HasMaxLength(MentorReference.MaxEmailLength);
            e.Property(r => r.Phone).HasMaxLength(MentorReference.MaxPhoneLength);
            e.Property(r => r.Relationship).HasMaxLength(MentorReference.MaxRelationshipLength);
            e.HasIndex(r => r.ApplicationId, "ix_mentor_references_application").HasDatabaseName("ix_mentor_references_application");
            e.HasOne<MentorApplication>().WithMany().HasForeignKey(r => r.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MentorApplicationEvent>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("ck_mentor_application_events_note",
                "to_status NOT IN ('Rejected', 'Suspended') OR (note IS NOT NULL AND char_length(btrim(note)) >= 1)"));
            e.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(MentorApplicationEvent.MaxNoteLength);
            e.HasIndex(x => new { x.ApplicationId, x.CreatedAt }, "ix_mentor_application_events_history").HasDatabaseName("ix_mentor_application_events_history");
            e.HasOne<MentorApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ChangedById).OnDelete(DeleteBehavior.SetNull);
        });

        // ---- Sprint 6: live sessions ----

        b.Entity<LiveSession>(e =>
        {
            e.ToTable("sessions", t =>
            {
                t.HasCheckConstraint("ck_sessions_capacity", $"capacity BETWEEN {LiveSession.MinCapacity} AND {LiveSession.MaxCapacity}");
                t.HasCheckConstraint("ck_sessions_duration", $"duration_minutes BETWEEN {LiveSession.MinDurationMinutes} AND {LiveSession.MaxDurationMinutes}");
                t.HasCheckConstraint("ck_sessions_title", "char_length(btrim(title)) >= 1");
                t.HasCheckConstraint("ck_sessions_cancelled", "(status = 'Cancelled') = (cancelled_at IS NOT NULL)");
            });
            e.Property(s => s.Title).HasMaxLength(LiveSession.MaxTitleLength);
            e.Property(s => s.Description).HasMaxLength(LiveSession.MaxDescriptionLength);
            e.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(s => s.AcsRoomId).HasMaxLength(LiveSession.MaxRoomIdLength);
            e.Ignore(s => s.EndsAt);
            // A community's upcoming sessions, and the reminder job's sweep.
            e.HasIndex(s => new { s.CommunityId, s.StartsAt }, "ix_sessions_community_upcoming").HasDatabaseName("ix_sessions_community_upcoming")
                .HasFilter("status = 'Scheduled'");
            e.HasIndex(s => s.StartsAt, "ix_sessions_scheduled_start").HasDatabaseName("ix_sessions_scheduled_start")
                .HasFilter("status = 'Scheduled'");
            e.HasIndex(s => s.HostId, "ix_sessions_host").HasDatabaseName("ix_sessions_host");
            e.HasIndex(s => s.AcsRoomId, "ix_sessions_room").HasDatabaseName("ix_sessions_room").IsUnique().HasFilter("acs_room_id IS NOT NULL");
            // A community with sessions can't be deleted (it's archived instead); a host's sessions go with their account.
            e.HasOne<Community>().WithMany().HasForeignKey(s => s.CommunityId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(s => s.HostId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(s => s.CancelledById).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<SessionRegistration>(e =>
        {
            e.HasKey(r => new { r.SessionId, r.UserId });
            e.ToTable(t => t.HasCheckConstraint("ck_session_registrations_registered_at", "status <> 'Registered' OR registered_at IS NOT NULL"));
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.AcsUserId).HasMaxLength(SessionRegistration.MaxAcsUserIdLength);
            // Places taken, and the waitlist in order.
            e.HasIndex(r => new { r.SessionId, r.Status, r.RequestedAt }, "ix_session_registrations_queue").HasDatabaseName("ix_session_registrations_queue");
            e.HasIndex(r => r.UserId, "ix_session_registrations_user").HasDatabaseName("ix_session_registrations_user");
            e.HasOne<LiveSession>().WithMany().HasForeignKey(r => r.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SessionChatMessage>(e =>
        {
            e.ToTable(t => t.HasCheckConstraint("ck_session_chat_messages_text", "char_length(btrim(text)) >= 1"));
            e.Property(m => m.Text).HasMaxLength(SessionChatMessage.MaxTextLength);
            e.HasIndex(m => new { m.SessionId, m.CreatedAt }, "ix_session_chat_messages_session").HasDatabaseName("ix_session_chat_messages_session");
            e.HasOne<LiveSession>().WithMany().HasForeignKey(m => m.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(m => m.AuthorId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(m => m.DeletedById).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<SessionReminderSent>(e =>
        {
            e.ToTable("session_reminders_sent");
            e.HasKey(r => new { r.SessionId, r.UserId, r.Kind, r.StartsAt });
            e.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20);
            e.HasOne<LiveSession>().WithMany().HasForeignKey(r => r.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RightsDeclaration>(e =>
        {
            e.HasKey(d => d.VideoId);
            e.ToTable(t => t.HasCheckConstraint("ck_rights_declarations_version", "declaration_version >= 1"));
            e.HasOne<Video>().WithOne().HasForeignKey<RightsDeclaration>(d => d.VideoId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(d => d.UserId, "ix_rights_declarations_user").HasDatabaseName("ix_rights_declarations_user");
        });
    }
}
