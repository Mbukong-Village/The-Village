using Api.Audit;
using Api.Auth;
using Api.Cohorts;
using Api.Communities;
using Api.Data;
using Api.Endpoints;
using Api.Journey;
using Api.Posting;
using Api.Videos;
using Api.Calls;
using Api.Images;
using Api.KidsZone;
using Api.Sessions;
using Api.Web;
using Ops.Alerts;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<AppDbContext>(options => options
    .UseNpgsql(builder.Configuration.GetConnectionString("Default"))
    .UseSnakeCaseNamingConvention());
builder.Services.AddVillageAuth(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
// Sign-in cookies and tokens are protected with keys kept in the database, so they survive restarts.
Microsoft.AspNetCore.DataProtection.EntityFrameworkCoreDataProtectionExtensions.PersistKeysToDbContext<AppDbContext>(
    Microsoft.AspNetCore.DataProtection.DataProtectionBuilderExtensions.SetApplicationName(builder.Services.AddDataProtection(), "village"));
builder.Services.AddSingleton<AgeCalculationEngine>();
builder.Services.AddScoped<FamilyJourneyService>();
builder.Services.Configure<CohortSettings>(builder.Configuration.GetSection("Cohorts"));
builder.Services.AddScoped<CommunitySync>();
builder.Services.AddScoped<CohortService>();
builder.Services.AddScoped<CommunityService>();
builder.Services.Configure<ScreeningSettings>(builder.Configuration.GetSection("Screening"));
builder.Services.AddSingleton<IContentScreeningService, BasicContentScreeningService>();
builder.Services.AddScoped<AuditLog>();
builder.Services.AddScoped<PostService>();
builder.Services.AddScoped<EngagementService>();
builder.Services.AddScoped<PostReviewService>();
builder.Services.AddScoped<StarterPosts>();
builder.Services.Configure<Api.Staging.LoadDataSettings>(builder.Configuration.GetSection("LoadData"));
builder.Services.AddScoped<Api.Staging.LoadDataSeeder>();
builder.Services.Configure<Api.Staging.DemoSettings>(builder.Configuration.GetSection("Demo"));
builder.Services.AddScoped<Api.Staging.DemoSeeder>();
builder.Services.AddScoped<VideoService>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<Api.Accounts.AccountDeletionService>();
builder.Services.AddScoped<Api.Accounts.AccountExportService>();
builder.Services.AddScoped<KidsZonePinService>();
builder.Services.AddScoped<PublishingService>();
builder.Services.AddScoped<VideoEngagementService>();
builder.Services.AddScoped<CreatorService>();
builder.Services.AddScoped<VideoModerationService>();
builder.Services.AddScoped<Api.Notifications.NotificationService>();
builder.Services.AddSingleton<IReviewQueueAlertJob, ReviewQueueAlertJob>();
builder.Services.AddHostedService<ReviewQueueAlertScheduler>();
builder.Services.AddSingleton<IVideoCleanupJob, VideoCleanupJob>();
builder.Services.AddSingleton<IVideoRanker, FairMixRanker>();
builder.Services.AddScoped<VideoFeedService>();
builder.Services.AddHostedService<VideoCleanupScheduler>();
builder.Services.Configure<PostingSettings>(builder.Configuration.GetSection("Posting"));
builder.Services.AddSingleton<IContentPurgeJob, ContentPurgeJob>();
builder.Services.AddHostedService<ContentPurgeScheduler>();
builder.Services.Configure<VideoSettings>(builder.Configuration.GetSection("Video"));
// Video:FakeUploadUrl (Development, Fake provider only): uploads go to the API's own tus stand-in.
var fakeUploads = builder.Environment.IsDevelopment() && (builder.Configuration["Video:Provider"] ?? "Fake") == "Fake"
    && Uri.TryCreate(builder.Configuration["Video:FakeUploadUrl"], UriKind.Absolute, out var fakeUploadUrl) ? fakeUploadUrl : null;
if (fakeUploads is not null) builder.Services.AddFakeTusUploads(builder.Configuration);
switch (builder.Configuration["Video:Provider"] ?? "Fake")
{
    case "Fake":
        // Video:FakeSampleStreamUrl (development only): a public HLS test video every fake video plays.
        builder.Services.AddSingleton(sp => new FakeVideoProvider(sp.GetRequiredService<TimeProvider>())
        {
            SampleStream = Uri.TryCreate(builder.Configuration["Video:FakeSampleStreamUrl"], UriKind.Absolute, out var sample) ? sample : null,
            UploadEndpoint = fakeUploads,
        });
        builder.Services.AddSingleton<IVideoProvider>(sp => sp.GetRequiredService<FakeVideoProvider>());
        break;
    case "Bunny":
        builder.Services.AddHttpClient(BunnyStreamProvider.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(15));
        builder.Services.AddSingleton<IVideoProvider, BunnyStreamProvider>();
        break;
    case var other:
        throw new InvalidOperationException($"Unknown Video:Provider '{other}'. Use 'Fake' or 'Bunny'.");
}
builder.Services.Configure<ImageSettings>(builder.Configuration.GetSection("Images"));
builder.Services.AddSingleton<ImageProcessor>();
builder.Services.AddScoped<ImageService>();
builder.Services.AddScoped<ContentImageService>();
switch (builder.Configuration["Images:Store"] ?? "Local")
{
    case "Local":
        builder.Services.AddSingleton<IImageStore, LocalImageStore>();
        break;
    case "Azure":
        builder.Services.AddSingleton<IImageStore>(sp => new AzureBlobImageStore(
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ImageSettings>>(), sp.GetRequiredService<TimeProvider>()));
        break;
    case "Fake":
        builder.Services.AddSingleton<FakeImageStore>();
        builder.Services.AddSingleton<IImageStore>(sp => sp.GetRequiredService<FakeImageStore>());
        break;
    case var other:
        throw new InvalidOperationException($"Unknown Images:Store '{other}'. Use 'Local', 'Azure' or 'Fake'.");
}
builder.Services.Configure<CallSettings>(builder.Configuration.GetSection("Calls"));
switch (builder.Configuration["Calls:Provider"] ?? "Fake")
{
    case "Fake":
        builder.Services.AddSingleton<FakeCallProvider>();
        builder.Services.AddSingleton<ICallProvider>(sp => sp.GetRequiredService<FakeCallProvider>());
        break;
    case "Acs":
        builder.Services.AddHttpClient(AcsCallProvider.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(15));
        builder.Services.AddSingleton<ICallProvider, AcsCallProvider>();
        break;
    case var other:
        throw new InvalidOperationException($"Unknown Calls:Provider '{other}'. Use 'Fake' or 'Acs'.");
}
// Alerts to the phone (ntfy), SPEC.md Sprint 12 "Operations".
builder.Services.AddAlertNotifier(builder.Configuration);
builder.Services.AddSingleton<ICohortReconcileJob, CohortReconcileJob>();
builder.Services.AddHostedService<CohortScheduler>();

var app = builder.Build();

// Missing or broken video settings stop the API here, not at the first upload.
app.Services.GetRequiredService<IVideoProvider>();
// The same for picture storage.
app.Services.GetRequiredService<IImageStore>();
// The same for the call service.
app.Services.GetRequiredService<ICallProvider>();
// And the alert sender (Alerts:Provider Ntfy without its URL, topic or token stops here).
app.Services.GetRequiredService<IAlertNotifier>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
// The built web app's files (before auth: they're public). See Web/WebAppHosting.cs.
app.UseWebApp();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health");
app.MapGroup("/api/v1").MapAuthEndpoints().MapUserEndpoints().MapAdminUserEndpoints().MapFamilyEndpoints().MapCohortEndpoints().MapCommunityEndpoints().MapPostEndpoints().MapModerationEndpoints().MapTeamPostEndpoints().MapVideoEndpoints().MapSessionEndpoints().MapKidsZoneEndpoints().MapNotificationEndpoints().MapImageEndpoints();
// The local video stand-in's upload address, in development only.
if (fakeUploads is not null) app.MapGroup("/api/v1").MapFakeTusEndpoints();
// Last: unknown /api paths are a JSON 404; client routes get the web app's index.html.
app.MapWebAppFallback();

// Before serving requests: sync the Admin role with the owners' Admin:Emails list, and the
// Monthly communities with Cohorts:HighestMonth.
using (var scope = app.Services.CreateScope())
{
    // Database:MigrateOnStartup (the Azure container turns it on): apply pending migrations first.
    if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<AdminRoster>().SyncAsync();
    await scope.ServiceProvider.GetRequiredService<CommunitySync>().SyncAsync();
}

// `dotnet run --project Api -- seed-starter-posts`: add the starter posts, then exit without serving.
if (args.Contains(StarterPosts.Command))
{
    using var scope = app.Services.CreateScope();
    var result = await scope.ServiceProvider.GetRequiredService<StarterPosts>().SeedAsync();
    app.Logger.LogInformation("Starter posts: {Added} added, {Updated} updated across {Communities} Topic communities", result.Added, result.Updated, result.Communities);
    return;
}

// `dotnet Api.dll seed-load-data` (Staging or Development only): the load test's accounts and posts, then exit.
if (args.Contains(Api.Staging.LoadDataSeeder.Command))
{
    using var scope = app.Services.CreateScope();
    var r = await scope.ServiceProvider.GetRequiredService<Api.Staging.LoadDataSeeder>().SeedAsync();
    scope.ServiceProvider.GetRequiredService<ILogger<Api.Staging.LoadDataSeeder>>().LogInformation(r.AlreadySeeded ? "Load data: already seeded, nothing added"
        : "Load data: {Users} accounts, {Families} families, {Children} children, {Memberships} memberships, {Posts} posts, {Comments} comments, {Likes} likes",
        r.Users, r.Families, r.Children, r.Memberships, r.Posts, r.Comments, r.Likes);
    return;
}

// `dotnet run --project Api -- seed-demo` (then exit), or Demo:SeedOnStartup=true (then serve): the demo
// Admin, creators and videos. See Staging/DemoSeeder.cs for where it may run.
var seedDemo = args.Contains(Api.Staging.DemoSeeder.Command);
if (seedDemo || app.Configuration.GetValue<bool>("Demo:SeedOnStartup"))
{
    using var scope = app.Services.CreateScope();
    var r = await scope.ServiceProvider.GetRequiredService<Api.Staging.DemoSeeder>().SeedAsync();
    app.Logger.LogInformation(r.AlreadySeeded ? "Demo data: already seeded, nothing added"
        : "Demo data: {Videos} videos in {Communities} communities, {Month6} Month 6 videos, demo child added: {Child}",
        r.TopicVideos, r.Communities, r.Month6Videos, r.ChildAdded);
    if (seedDemo) return;
}

app.Run();
