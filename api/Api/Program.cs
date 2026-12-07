using Api.Auth;
using Api.Data;
using Api.Endpoints;
using Api.Journey;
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
app.MapGroup("/api/v1").MapAuthEndpoints().MapUserEndpoints().MapAdminUserEndpoints().MapFamilyEndpoints();

// Sync the Admin role with the owners' Admin:Emails list before serving requests.
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<AdminRoster>().SyncAsync();
}

app.Run();
