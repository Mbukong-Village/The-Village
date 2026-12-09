using Api.Audit;
using Api.Auth;
using Api.Cohorts;
using Api.Communities;
using Api.Data;
using Api.Endpoints;
using Api.Journey;
using Api.Posting;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<AppDbContext>(options => options
    .UseNpgsql(builder.Configuration.GetConnectionString("Default"))
    .UseSnakeCaseNamingConvention());
builder.Services.AddVillageAuth(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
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
builder.Services.Configure<PostingSettings>(builder.Configuration.GetSection("Posting"));
builder.Services.AddSingleton<IContentPurgeJob, ContentPurgeJob>();
builder.Services.AddHostedService<ContentPurgeScheduler>();
builder.Services.AddSingleton<ICohortReconcileJob, CohortReconcileJob>();
builder.Services.AddHostedService<CohortScheduler>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health");
app.MapGroup("/api/v1").MapAuthEndpoints().MapUserEndpoints().MapAdminUserEndpoints().MapFamilyEndpoints().MapCohortEndpoints().MapCommunityEndpoints().MapPostEndpoints().MapModerationEndpoints().MapTeamPostEndpoints();

// Before serving requests: sync the Admin role with the owners' Admin:Emails list, and the
// Monthly communities with Cohorts:HighestMonth.
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<AdminRoster>().SyncAsync();
    await scope.ServiceProvider.GetRequiredService<CommunitySync>().SyncAsync();
}

// `dotnet run --project Api -- seed-starter-posts`: add the starter posts, then exit without serving.
if (args.Contains(StarterPosts.Command))
{
    using var scope = app.Services.CreateScope();
    var result = await scope.ServiceProvider.GetRequiredService<StarterPosts>().SeedAsync();
    app.Logger.LogInformation("Starter posts: {Added} added across {Communities} Topic communities", result.Added, result.Communities);
    return;
}

app.Run();
