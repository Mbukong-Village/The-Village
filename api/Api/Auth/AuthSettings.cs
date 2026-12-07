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
    public int MaxFailedAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
}

public class RateLimitSettings
{
    public const string Login = "login";
    public const string Register = "register";
    public const string ForgotPassword = "forgot-password";

    public int LoginPerMinute { get; set; } = 10;
    public int RegisterPerHour { get; set; } = 5;
    public int ForgotPasswordPerHour { get; set; } = 5;
}
