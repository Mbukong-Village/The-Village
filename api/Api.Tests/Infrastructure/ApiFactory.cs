using Api.Data;
using Api.Data.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Testcontainers.PostgreSql;

namespace Api.Tests.Infrastructure;

// One throwaway Postgres container per test run, shared by every test class in the "api" collection.
// Tests use unique emails, so they don't interfere with each other.
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@village.test";
    public const string WebOrigin = "http://localhost:5173";

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:18").Build();

    public CapturedEmails Emails { get; } = new();
    public CapturedLogs Logs { get; } = new();

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_db.GetConnectionString())
            .UseSnakeCaseNamingConvention()
            .Options;
        await using var db = new AppDbContext(options);
        await db.Database.MigrateAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", _db.GetConnectionString());
        builder.UseSetting("Admin:Emails:0", AdminEmail);
        // appsettings.Development.json plays a public test stream for every fake video: tests check signed links.
        builder.UseSetting("Video:FakeSampleStreamUrl", "");
        builder.UseSetting("Video:FakeUploadUrl", ""); // tests drive the fake provider directly (FakeTusUploadTests turns it on)
        builder.UseSetting("Images:Store", "Fake");
        builder.UseSetting("Cors:AllowedOrigins:0", WebOrigin);
        // Every test request comes from the same (unknown) IP, so lift the limits; RateLimitTests lowers them again.
        builder.UseSetting("RateLimits:LoginPerMinute", "100000");
        builder.UseSetting("RateLimits:RegisterPerHour", "100000");
        builder.UseSetting("RateLimits:ForgotPasswordPerHour", "100000");
        builder.UseSetting("RateLimits:MembershipChangesPerMinute", "100000");
        builder.UseSetting("RateLimits:PostsPerHour", "100000");
        builder.UseSetting("RateLimits:CommentsPerHour", "100000");
        builder.UseSetting("RateLimits:LikesPerHour", "100000");
        builder.UseSetting("RateLimits:VideoUploadsPerDay", "100000");
        builder.UseSetting("RateLimits:ImageUploadsPerHour", "100000");
        builder.UseSetting("RateLimits:PinSetsPerHour", "100000");
        builder.UseSetting("RateLimits:ExportsPerHour", "100000");
        builder.UseSetting("RateLimits:StaffPasswordResetsPerHour", "100000");
        // Tests send the video "processing finished" callbacks themselves.
        // Tests run the cohort job themselves.
        builder.UseSetting("Cohorts:ScheduleEnabled", "false");
        builder.UseSetting("Posting:PurgeScheduleEnabled", "false");
        builder.UseSetting("Video:QueueAlertEnabled", "false");
        builder.UseSetting("Video:CleanupScheduleEnabled", "false");
        // Most tests publish at once; ReviewTests turn review back on.
        builder.UseSetting("Posting:ReviewAllPosts", "false");
        // Most tests cover the strict path (verify, then log in); OpenSignupTests turns verification off.
        builder.UseSetting("Auth:RequireEmailVerification", "true");

        // Capture every level and category, whatever appsettings says.
        builder.ConfigureLogging(logging => logging
            .AddProvider(Logs)
            .AddFilter<CapturedLogs>(null, LogLevel.Trace));

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailSender<User>>();
            services.AddSingleton<IEmailSender<User>>(Emails);
        });
    }

    // HTTPS base address so the Secure auth cookie is stored and sent back.
    public HttpClient CreateApiClient() =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = true,
            AllowAutoRedirect = false,
        });

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }
}

[CollectionDefinition("api")]
public class ApiCollection : ICollectionFixture<ApiFactory>;
