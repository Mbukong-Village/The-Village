namespace Api.Data.Entities;

// Created at registration (date of birth is collected there); names are filled in at
// profile setup, so they are nullable here and required by the setup endpoint.
public class Profile
{
    public Guid UserId { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? DisplayName { get; set; }
    public DateOnly DateOfBirth { get; set; }
    public string? Phone { get; set; }
    public string? AvatarUrl { get; set; }
    public string? Bio { get; set; }
    public DateTimeOffset? ProfileCompletedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public User User { get; set; } = null!;
}

// A child under 10 with no login, managed by exactly one parent account.
public class ChildProfile
{
    public Guid Id { get; set; }
    public Guid ParentUserId { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public DateOnly DateOfBirth { get; set; }
    public string? AvatarUrl { get; set; }
    public DateTimeOffset? KeptAfter10At { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public User Parent { get; set; } = null!;
}
