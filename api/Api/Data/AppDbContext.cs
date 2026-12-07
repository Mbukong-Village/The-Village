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
    public DbSet<ChildProfile> ChildProfiles => Set<ChildProfile>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<OneTimeToken> OneTimeTokens => Set<OneTimeToken>();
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

        b.Entity<ChildProfile>(e =>
        {
            e.HasOne(c => c.Parent).WithMany(u => u.Children)
                .HasForeignKey(c => c.ParentUserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(c => c.FirstName).HasMaxLength(100);
            e.Property(c => c.LastName).HasMaxLength(100);
            e.Property(c => c.DisplayName).HasMaxLength(100);
            e.Property(c => c.KeptAfter10At).HasColumnName("kept_after_10_at");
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

        b.Entity<OneTimeToken>(e =>
        {
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.Property(t => t.Purpose).HasConversion<string>().HasMaxLength(20);
            e.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
