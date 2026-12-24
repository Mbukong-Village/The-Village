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
    bool ProfileComplete, ProfileResponse? Profile,
    // True only when Auth:RequireEmailVerification is on and the email isn't verified yet: the one case
    // that stops posting and commenting. With verification off, unverified accounts write freely.
    bool MustVerifyEmail);

public record DashboardMilestone(string Title, string Description);
public record DashboardStage(string Name, string Summary, IReadOnlyList<DashboardMilestone> Milestones);
public record DashboardChild(Guid Id, string Nickname, string AgeLabel, Api.Journey.AgeRange? AgeRange, DashboardStage? Stage);
public record DashboardResponse(string? DisplayName, IReadOnlyList<DashboardChild> Children);

public record ChildRequest(string? Nickname, int? BirthYear, int? BirthMonth);
public record ChildResponse(
    Guid Id, string Nickname, int BirthYear, int BirthMonth, bool IsExpecting,
    int? AgeInMonths, string AgeLabel, Api.Journey.AgeRange? AgeRange, Api.Journey.JourneyStageRef? JourneyStage,
    DateTimeOffset CreatedAt);
