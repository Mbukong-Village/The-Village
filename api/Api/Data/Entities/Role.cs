using Microsoft.AspNetCore.Identity;

namespace Api.Data.Entities;

public class Role : IdentityRole<Guid>
{
    public const string Member = "Member";
    public const string Moderator = "Moderator";
    public const string Admin = "Admin";

    public string? Description { get; set; }

    public ICollection<UserRole> UserRoles { get; set; } = [];
}

public class UserRole : IdentityUserRole<Guid>
{
    public Guid? GrantedBy { get; set; }
    public DateTimeOffset GrantedAt { get; set; }

    public User User { get; set; } = null!;
    public Role Role { get; set; } = null!;
}
