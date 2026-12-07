using Api.Data.Entities;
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
