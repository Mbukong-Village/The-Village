using Api.Data.Entities;
using Api.Journey;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Api.Data;

// Table and column names follow SPEC.md in snake_case (UseSnakeCaseNamingConvention in Program.cs).
public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<User, Role, Guid, IdentityUserClaim<Guid>, UserRole,
        IdentityUserLogin<Guid>, IdentityRoleClaim<Guid>, IdentityUserToken<Guid>>(options)
{
    public DbSet<Profile> Profiles => Set<Profile>();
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

    // Fixed IDs and stamps so the seed data is identical in every migration.
    private static readonly Role[] SeedRoles =
    [
        SeedRole("0b6f1a7e-1c1e-4d2a-9a01-000000000001", Role.Parent, "Parent; can manage child profiles"),
        SeedRole("0b6f1a7e-1c1e-4d2a-9a01-000000000002", Role.Mentor, "Community volunteer; needs Admin approval"),
        SeedRole("0b6f1a7e-1c1e-4d2a-9a01-000000000003", Role.Specialist, "Works with children under 10; needs Admin approval"),
        SeedRole("0b6f1a7e-1c1e-4d2a-9a01-000000000004", Role.Moderator, "Can view and suspend users"),
        SeedRole("0b6f1a7e-1c1e-4d2a-9a01-000000000005", Role.Admin, "Full access, including approving roles"),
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
            e.ToTable("users");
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
    }
}
