using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace Api.Tests;

[Collection("api")]
public class RateLimitTests(ApiFactory factory)
{
    [Fact]
    public async Task Login_ReturnsTooManyRequests_OverTheLimit()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:LoginPerMinute", "3"));
        var client = limited.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
            codes.Add((await client.LoginAsync("nobody@village.test", password: "Wrong!pass1")).StatusCode);

        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests], codes);
    }

    [Fact]
    public async Task Register_ReturnsTooManyRequests_OverTheLimit()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:RegisterPerHour", "2"));
        var client = limited.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
            codes.Add((await client.RegisterAsync(TestApi.NewEmail())).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, codes[2]);
    }
}
