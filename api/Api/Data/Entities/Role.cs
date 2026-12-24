using Microsoft.AspNetCore.Identity;

namespace Api.Data.Entities;

public class Role : IdentityRole<Guid>
{
    public const string Parent = "Parent";
    public const string Mentor = "Mentor";
    public const string Specialist = "Specialist";
    public const string Moderator = "Moderator";
    public const string Admin = "Admin";
    // A badge only an Admin grants (PUT /users/{id}/roles): lets someone upload videos, up to 10 a day.
    // On its own it opens no communities.
    public const string Creator = "Creator";

    // Roles a user can pick at sign-up. Parent is granted at once; the others need Admin approval.
    public static readonly string[] SelfSelectable = [Parent, Mentor, Specialist];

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
