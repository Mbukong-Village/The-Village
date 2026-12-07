namespace Api.Endpoints;

public record RegisterRequest(string Email, string Password, DateOnly DateOfBirth, string Role);
public record VerifyEmailRequest(Guid UserId, string Token);
public record LoginRequest(string Email, string Password);
public record RefreshRequest(string RefreshToken);
public record ForgotPasswordRequest(string Email);
public record ResetPasswordRequest(string Email, string Token, string NewPassword);
public record UpdateProfileRequest(string? FirstName, string? LastName, string? DisplayName, string? Phone, string? Bio);

public record ProfileResponse(
    string? FirstName, string? LastName, string? DisplayName, DateOnly DateOfBirth,
    string? Phone, string? AvatarUrl, string? Bio, DateTimeOffset? ProfileCompletedAt);

public record MeResponse(
    Guid Id, string Email, string Status, bool EmailVerified,
    IReadOnlyList<string> Roles, IReadOnlyList<string> PendingRoles,
    bool ProfileComplete, ProfileResponse? Profile);
