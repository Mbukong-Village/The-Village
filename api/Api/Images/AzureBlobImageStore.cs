using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.Extensions.Options;

namespace Api.Images;

// Pictures in Azure Blob Storage (Images:Store=Azure), in a private container. Two ways in:
// - Images:BlobServiceUri: the app's managed identity (DefaultAzureCredential; the identity needs
//   "Storage Blob Data Contributor" on the account). Links carry a user delegation SAS, read-only and
//   short-lived; the delegation key is reused until shortly before it expires.
// - Images:ConnectionString (env var only, e.g. Azurite): links carry an account-key SAS.
// Links name the blob and allow reading it only (sp=r), until LinkMinutes after they're made.
public class AzureBlobImageStore : IImageStore
{
    private static readonly TimeSpan DelegationKeyLife = TimeSpan.FromHours(6);
    private readonly BlobServiceClient _service;
    private readonly BlobContainerClient _container;
    private readonly bool _useDelegation;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _keyLock = new(1, 1);
    private UserDelegationKey? _key;

    public AzureBlobImageStore(IOptions<ImageSettings> options, TimeProvider clock, BlobClientOptions? clientOptions = null, TokenCredential? credential = null)
    {
        var settings = options.Value;
        clientOptions ??= new BlobClientOptions();
        if (!string.IsNullOrWhiteSpace(settings.ConnectionString))
        {
            _service = new BlobServiceClient(settings.ConnectionString, clientOptions);
        }
        else if (Uri.TryCreate(settings.BlobServiceUri, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            _service = new BlobServiceClient(uri, credential ?? new DefaultAzureCredential(), clientOptions);
            _useDelegation = true;
        }
        else
        {
            throw new InvalidOperationException("Images:Store=Azure needs Images:BlobServiceUri (https) or Images__ConnectionString.");
        }
        _container = _service.GetBlobContainerClient(settings.Container);
        _clock = clock;
    }

    public async Task PutAsync(string key, byte[] data, CancellationToken ct = default)
    {
        try
        {
            await Blob(key).UploadAsync(new BinaryData(data), new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders { ContentType = "image/jpeg", CacheControl = "private, max-age=900" },
            }, ct);
        }
        catch (RequestFailedException e) { throw new ImageStoreUnavailableException("Blob upload failed.", e); }
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default)
    {
        try { await Blob(key).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: ct); }
        catch (RequestFailedException e) { throw new ImageStoreUnavailableException("Blob delete failed.", e); }
    }

    public async Task<Uri> LinkAsync(string key, TimeSpan lifetime, CancellationToken ct = default)
    {
        var blob = Blob(key);
        var now = _clock.GetUtcNow();
        var sas = new BlobSasBuilder(BlobSasPermissions.Read, now.Add(lifetime))
        {
            BlobContainerName = blob.BlobContainerName,
            BlobName = blob.Name,
            Resource = "b",
            StartsOn = now.AddMinutes(-5), // allows for clock drift
            Protocol = SasProtocol.Https,
        };
        if (!_useDelegation) return blob.GenerateSasUri(sas);

        var key0 = await DelegationKeyAsync(now, lifetime, ct);
        return new BlobUriBuilder(blob.Uri) { Sas = sas.ToSasQueryParameters(key0, _service.AccountName) }.ToUri();
    }

    private async Task<UserDelegationKey> DelegationKeyAsync(DateTimeOffset now, TimeSpan lifetime, CancellationToken ct)
    {
        await _keyLock.WaitAsync(ct);
        try
        {
            if (_key is null || _key.SignedExpiresOn < now.Add(lifetime).AddMinutes(5))
            {
                try { _key = (await _service.GetUserDelegationKeyAsync(now.AddMinutes(-5), now.Add(DelegationKeyLife), ct)).Value; }
                catch (RequestFailedException e) { throw new ImageStoreUnavailableException("Could not get a delegation key.", e); }
            }
            return _key;
        }
        finally { _keyLock.Release(); }
    }

    private BlobClient Blob(string key) =>
        ImageRules.IsKey(key) ? _container.GetBlobClient(key) : throw new ArgumentException("Not an image key.", nameof(key));
}
