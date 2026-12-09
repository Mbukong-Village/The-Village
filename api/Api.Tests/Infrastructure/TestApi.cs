using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace Api.Tests.Infrastructure;

public record TokenResponse(string TokenType, string AccessToken, int ExpiresIn, string RefreshToken);

public static class TestApi
{
    public const string Password = "Str0ng!pass";

    public static string NewEmail(string prefix = "user") => $"{prefix}-{Guid.NewGuid():N}@village.test";

    public static Task<HttpResponseMessage> RegisterAsync(this HttpClient client, string email,
        string role = "Parent", string password = Password, string dateOfBirth = "1990-01-01") =>
        client.PostAsJsonAsync("/api/v1/auth/register", new { email, password, dateOfBirth, role });

    public static async Task VerifyAsync(this ApiFactory factory, HttpClient client, string email)
    {
        var query = QueryHelpers.ParseQuery(new Uri(factory.Emails.VerifyLinks[email]).Query);
        var res = await client.PostAsJsonAsync("/api/v1/auth/verify-email",
            new { userId = query["userId"].ToString(), token = query["token"].ToString() });
        res.EnsureSuccessStatusCode();
    }

    // Registered + verified user; returns the user's email.
    public static async Task<string> CreateUserAsync(this ApiFactory factory, string role = "Parent", string? email = null)
    {
        email ??= NewEmail(role.ToLowerInvariant());
        var client = factory.CreateApiClient();
        (await client.RegisterAsync(email, role)).EnsureSuccessStatusCode();
        await factory.VerifyAsync(client, email);
        return email;
    }

    // A Mentor or Specialist the Admin has approved (granted the role); returns the email. Sign in
    // after this so the session carries the role.
    public static async Task<string> ApprovedAsync(this ApiFactory factory, string role)
    {
        var email = await factory.CreateUserAsync(role);
        var me = await (await (await factory.CookieClientAsync(email)).GetAsync("/api/v1/users/me")).JsonAsync();
        var admin = await factory.CookieClientAsync(await factory.AdminEmailAsync());
        (await admin.PutAsJsonAsync($"/api/v1/users/{me.GetProperty("id").GetGuid()}/roles", new[] { role })).EnsureSuccessStatusCode();
        return email;
    }

    private static readonly SemaphoreSlim AdminLock = new(1, 1);
    private static bool _adminCreated;

    // The configured Admin email (ApiFactory.AdminEmail), registered once per test run.
    public static async Task<string> AdminEmailAsync(this ApiFactory factory)
    {
        await AdminLock.WaitAsync();
        try
        {
            if (!_adminCreated)
            {
                await factory.CreateUserAsync("Parent", ApiFactory.AdminEmail);
                _adminCreated = true;
            }
            return ApiFactory.AdminEmail;
        }
        finally { AdminLock.Release(); }
    }

    public static Task<HttpResponseMessage> LoginAsync(this HttpClient client, string email,
        string password = Password, bool cookies = false) =>
        client.PostAsJsonAsync($"/api/v1/auth/login{(cookies ? "?useCookies=true" : "")}", new { email, password });

    // A client that carries the user's auth cookie (web).
    public static async Task<HttpClient> CookieClientAsync(this ApiFactory factory, string email)
    {
        var client = factory.CreateApiClient();
        (await client.LoginAsync(email, cookies: true)).EnsureSuccessStatusCode();
        return client;
    }

    // A client that sends the user's bearer token (mobile).
    public static async Task<(HttpClient Client, TokenResponse Tokens)> BearerClientAsync(this ApiFactory factory, string email)
    {
        var client = factory.CreateApiClient();
        var res = await client.LoginAsync(email);
        res.EnsureSuccessStatusCode();
        var tokens = (await res.Content.ReadFromJsonAsync<TokenResponse>())!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", tokens.AccessToken);
        return (client, tokens);
    }

    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage res) =>
        await res.Content.ReadFromJsonAsync<JsonElement>();

    public static string[] Strings(this JsonElement e, string property) =>
        e.GetProperty(property).EnumerateArray().Select(x => x.GetString()!).ToArray();
}
