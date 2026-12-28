using System.Net;
using System.Text.Json;
using Api.Data.Entities;
using Api.Email;
using Api.Tests.Infrastructure;
using Azure.Communication.Email;
using Azure.Core;
using Azure.Core.Pipeline;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Api.Tests;

// Real email (Email:Provider=Azure) against a fake transport: no test calls Azure. Also the words of the
// emails, the Log sender outside Development, and the startup checks.
public class EmailSenderTests
{
    private const string To = "parent@village.test";
    private const string From = "DoNotReply@village.azurecomm.net";
    private const string Link = "https://village.test/reset-password?email=parent%40village.test&token=abc<def>&x=1";
    private static readonly string AccessKey = Convert.ToBase64String(new byte[32]);
    private readonly FakeTransportHandler _handler = new();
    private readonly CapturedLogs _logs = new();
    private readonly User _user = new() { Id = Guid.NewGuid(), Email = To };

    private AzureEmailSender Sender(Action<EmailSettings> settings)
    {
        var s = new EmailSettings { Provider = EmailSettings.Azure, FromAddress = From };
        settings(s);
        var options = new EmailClientOptions { Transport = new HttpClientTransport(new HttpClient(_handler)) };
        options.Retry.MaxRetries = 0;
        return new AzureEmailSender(Options.Create(s), new Logger<AzureEmailSender>(new LoggerFactory([_logs])), options, new FakeCredential());
    }

    private AzureEmailSender WithKey() => Sender(s => s.ConnectionString = $"endpoint=https://village.communication.azure.com/;accesskey={AccessKey}");

    [Fact]
    public async Task SendsTheResetLink_FromTheSender_ToThePerson()
    {
        await WithKey().SendPasswordResetLinkAsync(_user, To, Link);

        var sent = Assert.Single(_handler.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal("village.communication.azure.com", sent.Uri.Host);
        Assert.Equal("/emails:send", sent.Uri.AbsolutePath);
        Assert.True(sent.Headers.ContainsKey("Authorization"));
        using var body = JsonDocument.Parse(sent.Body);
        var root = body.RootElement;
        Assert.Equal(From, root.GetProperty("senderAddress").GetString());
        Assert.Equal(To, root.GetProperty("recipients").GetProperty("to")[0].GetProperty("address").GetString());
        var content = root.GetProperty("content");
        Assert.Equal("Choose a new password for The Village", content.GetProperty("subject").GetString());
        Assert.Contains(Link, content.GetProperty("plainText").GetString());
        Assert.Contains(WebUtility.HtmlEncode(Link), content.GetProperty("html").GetString());

        // The log has the user id, never the address or the link.
        Assert.Contains(_logs.Lines, l => l.Contains(_user.Id.ToString()));
        Assert.DoesNotContain(_logs.Lines, l => l.Contains(To) || l.Contains("token="));
    }

    [Fact]
    public async Task WithAnEndpoint_UsesTheAppsIdentity()
    {
        await Sender(s => s.Endpoint = "https://village.communication.azure.com").SendConfirmationLinkAsync(_user, To, Link);

        var sent = Assert.Single(_handler.Sent);
        Assert.Equal("Bearer fake-token", sent.Headers["Authorization"]);
        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal("Confirm your email for The Village", body.RootElement.GetProperty("content").GetProperty("subject").GetString());
    }

    [Fact]
    public async Task ARefusal_IsLoggedWithoutTheAddress_AndNotThrown()
    {
        _handler.Status = HttpStatusCode.BadRequest;
        _handler.Body = """{"error":{"code":"InvalidRecipient","message":"Bad address parent@village.test"}}""";

        await WithKey().SendPasswordResetLinkAsync(_user, To, Link);

        Assert.Contains(_logs.Lines, l => l.Contains("InvalidRecipient") && l.Contains(_user.Id.ToString()));
        Assert.DoesNotContain(_logs.Lines, l => l.Contains(To) || l.Contains("token="));
    }

    [Fact]
    public void NeedsASenderAndAWayIn()
    {
        Assert.Throws<InvalidOperationException>(() => Sender(s => s.FromAddress = ""));
        Assert.Throws<InvalidOperationException>(() => Sender(_ => { }));
        Assert.Throws<InvalidOperationException>(() => Sender(s => s.Endpoint = "http://village.communication.azure.com"));
    }

    [Fact]
    public void TheWords_EncodeTheLinkInHtml()
    {
        var verify = EmailText.Verify(Link);
        Assert.Contains(Link, verify.PlainText);
        Assert.Contains("href=\"https://village.test/reset-password?email=parent%40village.test&amp;token=abc&lt;def&gt;&amp;x=1\"", verify.Html);
        Assert.DoesNotContain("<def>", verify.Html);

        var code = EmailText.ResetCode("<123>");
        Assert.Contains("&lt;123&gt;", code.Html);
        Assert.Contains("<123>", code.PlainText);
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    public async Task TheLogSender_WritesLinksOnlyInDevelopment(string environment, bool shown)
    {
        var sender = new LogEmailSender(new Logger<LogEmailSender>(new LoggerFactory([_logs])), new FakeEnvironment(environment));
        await sender.SendPasswordResetLinkAsync(_user, To, Link);

        Assert.Equal(shown, _logs.Lines.Any(l => l.Contains(Link)));
        Assert.Equal(shown, _logs.Lines.Any(l => l.Contains(To)));
        Assert.Single(_logs.Lines);
    }

    private sealed record Sent(HttpMethod Method, Uri Uri, Dictionary<string, string> Headers, byte[] Body);

    private sealed class FakeTransportHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.Accepted;
        public string Body { get; set; } = """{"id":"op-1","status":"Running"}""";
        public List<Sent> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            Sent.Add(new Sent(request.Method, request.RequestUri!, headers,
                request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct)));
            var res = new HttpResponseMessage(Status) { Content = new StringContent(Body, System.Text.Encoding.UTF8, "application/json") };
            if (Status == HttpStatusCode.Accepted)
                res.Headers.Add("Operation-Location", "https://village.communication.azure.com/emails/operations/op-1?api-version=2023-03-31");
            else
                res.Headers.Add("x-ms-error-code", "InvalidRecipient");
            return res;
        }
    }

    private sealed class FakeCredential : TokenCredential
    {
        private static readonly AccessToken Token = new("fake-token", DateTimeOffset.UtcNow.AddHours(1));
        public override AccessToken GetToken(TokenRequestContext context, CancellationToken ct) => Token;
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken ct) => new(Token);
    }

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Api";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}

// Email:Provider is checked when the app starts.
[Collection("api")]
public class EmailStartupTests(ApiFactory factory)
{
    [Theory]
    [InlineData("Azure", "", "https://village.communication.azure.com")] // no sender
    [InlineData("Azure", "DoNotReply@village.azurecomm.net", "")]          // no way in
    [InlineData("Carrier pigeon", "", "")]                                  // unknown provider
    public void ABadEmailSetup_StopsTheApp(string provider, string from, string endpoint)
    {
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Email:Provider", provider);
            b.UseSetting("Email:FromAddress", from);
            b.UseSetting("Email:Endpoint", endpoint);
        });
        Assert.ThrowsAny<Exception>(() => app.CreateClient());
    }

    [Fact]
    public async Task AGoodAzureSetup_Starts()
    {
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Email:Provider", "Azure");
            b.UseSetting("Email:FromAddress", "DoNotReply@village.azurecomm.net");
            b.UseSetting("Email:Endpoint", "https://village.communication.azure.com");
        });
        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().GetAsync("/health")).StatusCode);
    }
}
