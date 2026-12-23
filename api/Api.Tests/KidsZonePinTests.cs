using System.Net;
using System.Net.Http.Json;
using Api.Audit;
using Api.KidsZone;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

public class KidsZoneRulesTests
{
    [Theory]
    [InlineData("2580"), InlineData("13579"), InlineData("204816"), InlineData("1235"), InlineData("7890")]
    public void AGoodPin_IsAccepted(string pin) => Assert.Null(KidsZoneRules.CheckPin(pin));

    [Theory]
    [InlineData(null), InlineData(""), InlineData("123"), InlineData("1234567"), InlineData("12a4"), InlineData(" 2580"),
     InlineData("２５８０")]   // full-width digits are not ASCII digits
    public void APin_Is4To6AsciiDigits(string? pin) => Assert.Equal(KidsZoneError.PinInvalid, KidsZoneRules.CheckPin(pin));

    [Theory]
    [InlineData("1111"), InlineData("000000"), InlineData("1234"), InlineData("98765"), InlineData("456789"), InlineData("3210")]
    public void RepeatsAndRuns_AreTooEasy(string pin) => Assert.Equal(KidsZoneError.PinTooEasy, KidsZoneRules.CheckPin(pin));

    [Fact]
    public void ALock_EndsAtItsTime()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.False(KidsZoneRules.IsLocked(null, now));
        Assert.True(KidsZoneRules.IsLocked(now.AddSeconds(1), now));
        Assert.False(KidsZoneRules.IsLocked(now, now));
    }
}

// GET/PUT /kids-zone/pin and the wrong-PIN count (KidsZonePinService.CheckAsync, used by leaving and
// more time in later steps).
[Collection("api")]
public class KidsZonePinTests(ApiFactory factory)
{
    private const string Pin = "/api/v1/kids-zone/pin";
    private const string GoodPin = "2580";
    private readonly TestPosting t = new(factory);

    private async Task<(HttpClient Client, Guid Id)> ParentAsync(WebApplicationFactory<Program>? app = null)
    {
        var email = await factory.CreateUserAsync("Parent");
        var client = app is null ? await factory.CookieClientAsync(email) : await CookieClientAsync(app, email);
        return (client, await t.IdOfAsync(email));
    }

    private static async Task<HttpClient> CookieClientAsync(WebApplicationFactory<Program> app, string email)
    {
        var client = app.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        (await client.LoginAsync(email, cookies: true)).EnsureSuccessStatusCode();
        return client;
    }

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, string? pin, string? password = TestApi.Password) =>
        client.PutAsJsonAsync(Pin, new { pin, password });

    private static async Task<T> PinsAsync<T>(WebApplicationFactory<Program> app, Func<KidsZonePinService, Task<T>> work)
    {
        using var scope = app.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<KidsZonePinService>());
    }

    [Fact]
    public async Task AParent_SetsAPin_WithTheirPassword_AndOnlyItsHashIsKept()
    {
        var (parent, id) = await ParentAsync();
        Assert.False((await (await parent.GetAsync(Pin)).JsonAsync()).GetProperty("pinSet").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await SetAsync(parent, GoodPin)).StatusCode);

        var status = await (await parent.GetAsync(Pin)).JsonAsync();
        Assert.True(status.GetProperty("pinSet").GetBoolean());
        Assert.False(status.TryGetProperty("lockedUntil", out var locked) && locked.ValueKind != System.Text.Json.JsonValueKind.Null);
        var hash = await t.Db(db => db.KidsZonePins.Where(p => p.UserId == id).Select(p => p.PinHash).SingleAsync());
        Assert.DoesNotContain(GoodPin, hash);
        Assert.True((await PinsAsync(factory, s => s.CheckAsync(id, GoodPin))).Ok);
    }

    [Fact]
    public async Task AWrongPassword_IsRefused_AndChangesNothing()
    {
        var (parent, id) = await ParentAsync();
        var res = await SetAsync(parent, GoodPin, password: "Wr0ng!pass");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("PasswordIncorrect", (await res.JsonAsync()).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await SetAsync(parent, GoodPin, password: null)).StatusCode);
        Assert.False(await t.Db(db => db.KidsZonePins.AnyAsync(p => p.UserId == id)));
    }

    [Theory]
    [InlineData("123", "PinInvalid"), InlineData("12345678", "PinInvalid"), InlineData("12a4", "PinInvalid"), InlineData(null, "PinInvalid"),
     InlineData("1111", "PinTooEasy"), InlineData("4321", "PinTooEasy")]
    public async Task ABadPin_IsRefused_BeforeThePasswordIsChecked(string? pin, string code)
    {
        var (parent, _) = await ParentAsync();
        var res = await SetAsync(parent, pin, password: "Wr0ng!pass");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(code, (await res.JsonAsync()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task ChangingThePin_ReplacesTheOldOne()
    {
        var (parent, id) = await ParentAsync();
        (await SetAsync(parent, GoodPin)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await SetAsync(parent, "13579")).StatusCode);
        Assert.Equal(KidsZoneError.PinIncorrect, (await PinsAsync(factory, s => s.CheckAsync(id, GoodPin))).Error);
        Assert.True((await PinsAsync(factory, s => s.CheckAsync(id, "13579"))).Ok);
        Assert.Equal(1, await t.Db(db => db.KidsZonePins.CountAsync(p => p.UserId == id)));
    }

    [Fact]
    public async Task OnlyParents_HaveAPin()
    {
        var mentor = await factory.CookieClientAsync(await factory.ApprovedAsync("Mentor"));
        Assert.Equal(HttpStatusCode.Forbidden, (await mentor.GetAsync(Pin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(mentor, GoodPin)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateApiClient().GetAsync(Pin)).StatusCode);
    }

    [Fact]
    public async Task ThePin_IsNeverLoggedOrAudited()
    {
        var (parent, id) = await ParentAsync();
        const string secret = "860427";
        (await SetAsync(parent, secret)).EnsureSuccessStatusCode();
        for (var i = 0; i < KidsZoneRules.MaxWrongPins; i++) await PinsAsync(factory, s => s.CheckAsync(id, "970315"));

        Assert.DoesNotContain(factory.Logs.Lines, l => l.Contains(secret) || l.Contains("970315"));
        var details = await t.Db(db => db.AuditLog.Where(a => a.ActorId == id).Select(a => a.Action + " " + a.Details).ToListAsync());
        Assert.Contains(details, d => d.StartsWith(AuditActions.KidsZonePinSet));
        Assert.Contains(details, d => d.StartsWith(AuditActions.KidsZonePinLocked));
        Assert.DoesNotContain(details, d => d.Contains(secret) || d.Contains("970315"));
    }

    [Fact]
    public async Task CheckingWithoutAPin_SaysNotSet()
    {
        var (_, id) = await ParentAsync();
        Assert.Equal(KidsZoneError.PinNotSet, (await PinsAsync(factory, s => s.CheckAsync(id, GoodPin))).Error);
    }

    [Fact]
    public async Task FiveWrongPins_Lock_ForFiveMinutes_RightOrWrong_ThenTheCountStartsAgain()
    {
        var clock = new FakeClock(DateTimeOffset.UtcNow);
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(clock);
        }));
        var (parent, id) = await ParentAsync(app);
        (await SetAsync(parent, GoodPin)).EnsureSuccessStatusCode();

        for (var left = 4; left >= 1; left--)
        {
            var wrong = await PinsAsync(app, s => s.CheckAsync(id, "1357"));
            Assert.Equal((KidsZoneError.PinIncorrect, left), (wrong.Error!.Value, wrong.TriesLeft!.Value));
        }
        var locked = await PinsAsync(app, s => s.CheckAsync(id, "1357"));
        Assert.Equal(KidsZoneError.PinLocked, locked.Error);
        Assert.Equal(clock.GetUtcNow() + KidsZoneRules.LockFor, locked.LockedUntil);

        // While locked, even the right PIN is refused, and GET shows the lock.
        Assert.Equal(KidsZoneError.PinLocked, (await PinsAsync(app, s => s.CheckAsync(id, GoodPin))).Error);
        Assert.Equal(locked.LockedUntil, (await (await parent.GetAsync(Pin)).JsonAsync()).GetProperty("lockedUntil").GetDateTimeOffset());

        clock.Advance(KidsZoneRules.LockFor);
        Assert.Equal(4, (await PinsAsync(app, s => s.CheckAsync(id, "1357"))).TriesLeft);
        Assert.True((await PinsAsync(app, s => s.CheckAsync(id, GoodPin))).Ok);
        // A right PIN resets the count.
        Assert.Equal(4, (await PinsAsync(app, s => s.CheckAsync(id, "1357"))).TriesLeft);
    }

    [Fact]
    public async Task SettingThePin_ClearsALockout()
    {
        var (parent, id) = await ParentAsync();
        (await SetAsync(parent, GoodPin)).EnsureSuccessStatusCode();
        for (var i = 0; i < KidsZoneRules.MaxWrongPins; i++) await PinsAsync(factory, s => s.CheckAsync(id, "1357"));
        Assert.Equal(KidsZoneError.PinLocked, (await PinsAsync(factory, s => s.CheckAsync(id, GoodPin))).Error);

        Assert.Equal(HttpStatusCode.NoContent, (await SetAsync(parent, "13579")).StatusCode);
        Assert.True((await PinsAsync(factory, s => s.CheckAsync(id, "13579"))).Ok);
    }

    [Theory]
    [InlineData(1), InlineData(2), InlineData(3)]
    public async Task TenGuessesAtOnce_GetOnlyFiveTries(int round)
    {
        _ = round;
        var (parent, id) = await ParentAsync();
        (await SetAsync(parent, GoodPin)).EnsureSuccessStatusCode();

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => PinsAsync(factory, s => s.CheckAsync(id, "1357"))));

        Assert.Equal(4, results.Count(r => r.Error == KidsZoneError.PinIncorrect));
        Assert.Equal(6, results.Count(r => r.Error == KidsZoneError.PinLocked));
        Assert.Equal([1, 2, 3, 4], results.Where(r => r.TriesLeft is not null).Select(r => r.TriesLeft!.Value).Order());
    }
}
