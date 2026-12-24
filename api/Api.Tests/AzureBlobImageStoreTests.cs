using System.Net;
using System.Web;
using Api.Images;
using Api.Tests.Infrastructure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Options;

namespace Api.Tests;

// The Azure Blob store against a fake transport: no test calls Azure.
public class AzureBlobImageStoreTests
{
    private const string Account = "villagetest";
    private static readonly string AccountKey = Convert.ToBase64String(new byte[32]);
    private static readonly string Key = ImageRules.FullKey(Guid.NewGuid());
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeTransportHandler _handler = new();

    private AzureBlobImageStore Store(Action<ImageSettings> settings)
    {
        var s = new ImageSettings();
        settings(s);
        var options = new BlobClientOptions { Transport = new HttpClientTransport(new HttpClient(_handler)) };
        options.Retry.MaxRetries = 0;
        return new AzureBlobImageStore(Options.Create(s), _clock, options, new FakeCredential());
    }

    private AzureBlobImageStore WithIdentity() => Store(s => s.BlobServiceUri = $"https://{Account}.blob.core.windows.net");
    private AzureBlobImageStore WithConnectionString() => Store(s => s.ConnectionString =
        $"DefaultEndpointsProtocol=https;AccountName={Account};AccountKey={AccountKey};EndpointSuffix=core.windows.net");

    [Fact]
    public async Task Put_WritesAJpegBlob_IntoThePrivateContainer()
    {
        _handler.Status = HttpStatusCode.Created;
        await WithIdentity().PutAsync(Key, [1, 2, 3]);

        var put = Assert.Single(_handler.Sent);
        Assert.Equal(HttpMethod.Put, put.Method);
        Assert.Equal($"https://{Account}.blob.core.windows.net/images/{Key}", put.Uri.GetLeftPart(UriPartial.Path));
        Assert.Equal("BlockBlob", put.Headers["x-ms-blob-type"]);
        Assert.Equal("image/jpeg", put.Headers["x-ms-blob-content-type"]);
        Assert.Equal("Bearer fake-token", put.Headers["Authorization"]);
        Assert.Equal(new byte[] { 1, 2, 3 }, put.Body);
    }

    [Fact]
    public async Task Links_AreReadOnly_ShortLived_AndSignedWithADelegationKey_FetchedOnce()
    {
        var store = WithIdentity();
        _handler.Status = HttpStatusCode.OK;
        _handler.Body = DelegationKeyXml(_clock.GetUtcNow().AddHours(6));

        var link = await store.LinkAsync(Key, TimeSpan.FromMinutes(15));
        await store.LinkAsync(ImageRules.ThumbnailKey(Guid.NewGuid()), TimeSpan.FromMinutes(15));

        var keyRequest = Assert.Single(_handler.Sent);
        Assert.Equal(HttpMethod.Post, keyRequest.Method);
        Assert.Contains("comp=userdelegationkey", keyRequest.Uri.Query);
        Assert.Equal($"https://{Account}.blob.core.windows.net/images/{Key}", link.GetLeftPart(UriPartial.Path));
        var q = HttpUtility.ParseQueryString(link.Query);
        Assert.Equal("r", q["sp"]);
        Assert.Equal("b", q["sr"]);
        Assert.Equal("https", q["spr"]);
        Assert.Equal("2026-12-01T12:15:00Z", q["se"]);
        Assert.Equal("00000000-0000-0000-0000-000000000001", q["skoid"]);
        Assert.False(string.IsNullOrEmpty(q["sig"]));
    }

    [Fact]
    public async Task TheDelegationKey_IsRenewed_BeforeItRunsOut()
    {
        var store = WithIdentity();
        _handler.Status = HttpStatusCode.OK;
        _handler.Body = DelegationKeyXml(_clock.GetUtcNow().AddHours(6));
        await store.LinkAsync(Key, TimeSpan.FromMinutes(15));

        _clock.Advance(TimeSpan.FromHours(5) + TimeSpan.FromMinutes(45));
        _handler.Body = DelegationKeyXml(_clock.GetUtcNow().AddHours(6));
        await store.LinkAsync(Key, TimeSpan.FromMinutes(15));

        Assert.Equal(2, _handler.Sent.Count);
    }

    [Fact]
    public async Task WithAConnectionString_LinksAreSignedWithoutCallingAzure()
    {
        var link = await WithConnectionString().LinkAsync(Key, TimeSpan.FromMinutes(15));

        Assert.Empty(_handler.Sent);
        var q = HttpUtility.ParseQueryString(link.Query);
        Assert.Equal(("r", "b"), (q["sp"], q["sr"]));
        Assert.Null(q["skoid"]);
        Assert.False(string.IsNullOrEmpty(q["sig"]));
    }

    [Fact]
    public async Task Delete_RemovesTheBlob()
    {
        _handler.Status = HttpStatusCode.Accepted;
        await WithIdentity().DeleteAsync(Key);
        Assert.Equal(HttpMethod.Delete, Assert.Single(_handler.Sent).Method);
    }

    [Fact]
    public async Task Failures_SayStorageIsUnavailable()
    {
        _handler.Status = HttpStatusCode.Forbidden;
        var store = WithIdentity();
        await Assert.ThrowsAsync<ImageStoreUnavailableException>(() => store.PutAsync(Key, [1]));
        await Assert.ThrowsAsync<ImageStoreUnavailableException>(() => store.LinkAsync(Key, TimeSpan.FromMinutes(15)));
    }

    [Fact]
    public async Task OnlyImageKeys_AreUsed()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => WithIdentity().PutAsync("../other", [1]));
        Assert.Empty(_handler.Sent);
    }

    [Fact]
    public void WithoutAnAddressOrConnectionString_TheStoreRefusesToStart()
    {
        Assert.Throws<InvalidOperationException>(() => Store(_ => { }));
        Assert.Throws<InvalidOperationException>(() => Store(s => s.BlobServiceUri = "http://insecure.example"));
    }

    private static string DelegationKeyXml(DateTimeOffset expires) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><UserDelegationKey>" +
        "<SignedOid>00000000-0000-0000-0000-000000000001</SignedOid><SignedTid>00000000-0000-0000-0000-000000000002</SignedTid>" +
        $"<SignedStart>2026-12-01T11:55:00Z</SignedStart><SignedExpiry>{expires.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}</SignedExpiry>" +
        "<SignedService>b</SignedService><SignedVersion>2025-01-05</SignedVersion>" +
        $"<Value>{Convert.ToBase64String(new byte[32])}</Value></UserDelegationKey>";

    private sealed record Sent(HttpMethod Method, Uri Uri, Dictionary<string, string> Headers, byte[] Body);

    private sealed class FakeTransportHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.InternalServerError;
        public string Body { get; set; } = "";
        public List<Sent> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            Sent.Add(new Sent(request.Method, request.RequestUri!, headers,
                request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct)));
            var res = new HttpResponseMessage(Status) { Content = new StringContent(Body) };
            res.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"0x1\"");
            res.Content.Headers.LastModified = DateTimeOffset.UtcNow;
            return res;
        }
    }

    private sealed class FakeCredential : TokenCredential
    {
        private static readonly AccessToken Token = new("fake-token", DateTimeOffset.UtcNow.AddHours(1));
        public override AccessToken GetToken(TokenRequestContext context, CancellationToken ct) => Token;
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken ct) => new(Token);
    }
}
