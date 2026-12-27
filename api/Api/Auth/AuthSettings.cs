namespace Api.Auth;

// Bound from appsettings / environment variables (see .env.example).
public class AppSettings
{
    public string WebBaseUrl { get; set; } = "";
}

public class CorsSettings
{
    public string[] AllowedOrigins { get; set; } = [];
}

public class AuthSettings
{
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 14;
    public int CookieDays { get; set; } = 14;
    // Parents and Specialists (without Admin or Moderator): signed in for this long from the password
    // sign-in, on the web and on phones. See SessionLifetime.
    public int LongSessionDays { get; set; } = 21;
    public int MaxFailedAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;

    // When false (the current choice), new accounts can log in straight away and get no verification
    // link. Emails on the Admin:Emails list are still verified before they get Admin. Defaults to true
    // here, so a missing setting is the safe choice; appsettings.json turns it off.
    public bool RequireEmailVerification { get; set; } = true;
}

public class RateLimitSettings
{
    public const string Login = "login";
    public const string Register = "register";
    public const string ForgotPassword = "forgot-password";
    public const string Membership = "membership";
    public const string Likes = "likes";
    public const string PinSet = "pin-set";
    public const string Export = "export";
    public const string StaffPasswordReset = "staff-password-reset";

    public int LoginPerMinute { get; set; } = 10;
    public int RegisterPerHour { get; set; } = 5;
    public int ForgotPasswordPerHour { get; set; } = 5;
    // Joins and leaves per signed-in user.
    public int MembershipChangesPerMinute { get; set; } = 30;
    // Per signed-in user, per hour. Posts and comments are counted from what was actually saved
    // (PostService), so a refused attempt doesn't use one up; likes and unlikes use the request limiter.
    public int PostsPerHour { get; set; } = 5;
    public int CommentsPerHour { get; set; } = 30;
    public int LikesPerHour { get; set; } = 120;
    // Video uploads started per creator per day, counted from the videos table (VideoService).
    public int VideoUploadsPerDay { get; set; } = 5;
    // Pictures uploaded per person per hour, counted from content_images (ContentImageService).
    public int ImageUploadsPerHour { get; set; } = 30;
    // Kids Zone PIN sets per signed-in user per hour: each one checks the account password.
    public int PinSetsPerHour { get; set; } = 10;
    // "Download my data" per signed-in user per hour: each one reads everything they have.
    public int ExportsPerHour { get; set; } = 1;
    // Reset links an Admin sends for other people, per Admin per hour (request limiter)...
    public int StaffPasswordResetsPerHour { get; set; } = 20;
    // ...and per person per hour, counted from the audit log, so nobody's inbox gets flooded.
    public int PasswordResetsPerPersonPerHour { get; set; } = 3;
}
