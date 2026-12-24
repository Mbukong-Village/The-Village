using System.Net.Http.Json;

namespace Api.Tests.Infrastructure;

public static class TestFamily
{
    public const string Children = "/api/v1/family/children";
    public const string Dashboard = "/api/v1/family/dashboard";

    // Birth (or due) year and month for a child `months` old today; negative = due in the future.
    public static (int Year, int Month) MonthsAgo(int months)
    {
        var d = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1).AddMonths(-months);
        return (d.Year, d.Month);
    }

    public static Task<HttpResponseMessage> AddChildAsync(this HttpClient client, string nickname, int monthsOld)
    {
        var (birthYear, birthMonth) = MonthsAgo(monthsOld);
        return client.PostAsJsonAsync(Children, new { nickname, birthYear, birthMonth });
    }

    // Adds a child and returns its id.
    public static async Task<string> AddChildIdAsync(this HttpClient client, string nickname, int monthsOld)
    {
        var res = await client.AddChildAsync(nickname, monthsOld);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.JsonAsync()).GetProperty("id").GetString()!;
    }
}
