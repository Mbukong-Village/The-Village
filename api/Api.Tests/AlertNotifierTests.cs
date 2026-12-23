using System.Net;
using System.Text.Json;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ops.Alerts;

namespace Api.Tests;

// Ops.Alerts: the ntfy sender (with a fake HTTP handler: no test calls a real ntfy server) and the fake.
public class AlertNotifierTests
{
    private const string Token = "tk_test_0123456789abcdef";
    private readonly Handler _handler = new();
    private readonly ListLogger _log = new();

    private NtfyAlertNotifier Notifier(string url = "http://ntfy.test:8091", string topic = "village-alerts", string token = Token) =>
        new(new FakeFactory(_handler), Options.Create(new AlertSettings { Provider = "Ntfy", Ntfy = new() { Url = url, Topic = topic, Token = token } }), _log);

    [Fact]
    public async Task ACriticalAlert_IsAnUrgentJsonPublish_WithTheToken()
    {
        await Notifier().SendAsync(new AlertMessage(AlertLevel.Critical, "API down", "No answer for 2 minutes.", "http://localhost:5190/admin/operations"));

        var req = Assert.Single(_handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("http://ntfy.test:8091/", req.Uri);
        Assert.Equal($"Bearer {Token}", req.Authorization);
        var body = JsonDocument.Parse(req.Body).RootElement;
        Assert.Equal("village-alerts", body.GetProperty("topic").GetString());
        Assert.Equal("API down", body.GetProperty("title").GetString());
        Assert.Equal("No answer for 2 minutes.", body.GetProperty("message").GetString());
        Assert.Equal(5, body.GetProperty("priority").GetInt32());
        Assert.Equal(["rotating_light"], body.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal("http://localhost:5190/admin/operations", body.GetProperty("click").GetString());
    }

    [Theory]
    [InlineData(AlertLevel.Warning, 3, "warning", "Slow")]
    [InlineData(AlertLevel.Resolved, 3, "white_check_mark", "Resolved: Slow")]
    public async Task WarningsAndAllClears_AreNormalPriority(AlertLevel level, int priority, string tag, string title)
    {
        await Notifier().SendAsync(new AlertMessage(level, "Slow", "p95 over 1.5 s."));
        var body = JsonDocument.Parse(Assert.Single(_handler.Requests).Body).RootElement;
        Assert.Equal(priority, body.GetProperty("priority").GetInt32());
        Assert.Equal([tag], body.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(title, body.GetProperty("title").GetString());
        Assert.False(body.TryGetProperty("click", out _));
    }

    [Fact]
    public async Task LongText_IsCutToNtfysLimits()
    {
        await Notifier().SendAsync(new AlertMessage(AlertLevel.Warning, new string('t', 500), new string('b', 10_000)));
        var body = JsonDocument.Parse(Assert.Single(_handler.Requests).Body).RootElement;
        Assert.Equal(NtfyAlertNotifier.MaxTitleLength, body.GetProperty("title").GetString()!.Length);
        Assert.Equal(NtfyAlertNotifier.MaxBodyLength, body.GetProperty("message").GetString()!.Length);
    }

    [Fact]
    public async Task ARefusedPublish_Throws_AndLogsOnlyTheStatus()
    {
        _handler.Status = HttpStatusCode.Forbidden;
        await Assert.ThrowsAsync<AlertSendFailedException>(() =>
            Notifier().SendAsync(new AlertMessage(AlertLevel.Critical, "Secret title", "Secret body")));
        Assert.Contains(_log.Lines, l => l.Contains("403"));
        Assert.DoesNotContain(_log.Lines, l => l.Contains("Secret") || l.Contains(Token) || l.Contains("village-alerts"));
    }

    [Fact]
    public async Task AnUnreachableServer_Throws()
    {
        _handler.Throw = new HttpRequestException("connection refused");
        await Assert.ThrowsAsync<AlertSendFailedException>(() => Notifier().SendAsync(new AlertMessage(AlertLevel.Critical, "x", "y")));
        _handler.Throw = new TaskCanceledException("timed out");
        await Assert.ThrowsAsync<AlertSendFailedException>(() => Notifier().SendAsync(new AlertMessage(AlertLevel.Critical, "x", "y")));
    }

    [Theory]
    [InlineData("", "village-alerts", Token, "Alerts:Ntfy:Url")]
    [InlineData("ftp://ntfy.test", "village-alerts", Token, "Alerts:Ntfy:Url")]
    [InlineData("http://ntfy.test", "bad topic!", Token, "Alerts:Ntfy:Topic")]
    [InlineData("http://ntfy.test", "village-alerts", "", "Alerts__Ntfy__Token")]
    public void BadSettings_StopStartup_WithoutRepeatingTheToken(string url, string topic, string token, string mentions)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Notifier(url, topic, token));
        Assert.Contains(mentions, e.Message);
        Assert.DoesNotContain(Token, e.Message);
    }

    [Fact]
    public async Task TheFake_KeepsWhatWasSent_AndCanFail()
    {
        var fake = new FakeAlertNotifier();
        await fake.SendAsync(new AlertMessage(AlertLevel.Warning, "a", "b"));
        fake.FailNext();
        await Assert.ThrowsAsync<AlertSendFailedException>(() => fake.SendAsync(new AlertMessage(AlertLevel.Warning, "c", "d")));
        await fake.SendAsync(new AlertMessage(AlertLevel.Warning, "e", "f"));
        Assert.Equal(["a", "e"], fake.Sent.Select(m => m.Title));
    }

    private sealed record Seen(HttpMethod Method, string Uri, string? Authorization, string Body);

    private sealed class Handler : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public Exception? Throw { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Throw is not null) throw Throw;
            Requests.Add(new Seen(request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(),
                await request.Content!.ReadAsStringAsync(ct)));
            return new HttpResponseMessage(Status);
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ListLogger : ILogger<NtfyAlertNotifier>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format) =>
            Lines.Add(format(state, e));
    }
}

// The API refuses to start with Alerts:Provider Ntfy and no token, and with an unknown provider.
[Collection("api")]
public class AlertStartupTests(ApiFactory factory)
{
    [Theory]
    [InlineData("Ntfy", "Alerts__Ntfy__Token")]
    [InlineData("Pager", "Unknown Alerts:Provider")]
    public void BadAlertSettings_StopTheApi(string provider, string mentions)
    {
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Alerts:Provider", provider);
            b.UseSetting("Alerts:Ntfy:Url", "http://ntfy.test:8091");
        });
        var e = Assert.ThrowsAny<Exception>(() => app.CreateClient());
        Assert.Contains(mentions, (e.InnerException ?? e).Message + e.Message);
    }
}
