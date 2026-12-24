using Microsoft.AspNetCore.Identity;

namespace Api.Data.Entities;

public enum UserStatus { Pending, Active, Suspended }

// Maps to "users". Identity supplies email, password_hash, access_failed_count (= failed logins)
// and lockout_end (= locked_until), plus security/concurrency stamps.
public class User : IdentityUser<Guid>
{
    public UserStatus Status { get; set; } = UserStatus.Pending;
    public DateTimeOffset? EmailVerifiedAt { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    // ISO 3166-1 country code ("GB"), for the assistant's local emergency contacts (Sprint 11). Never sent
    // to the AI service or Content Safety.
    public string? Country { get; set; }

    public Profile? Profile { get; set; }
    public ICollection<UserRole> UserRoles { get; set; } = [];
}
