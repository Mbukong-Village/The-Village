using System.Globalization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Api.Images;

// Pictures in a folder, for development (Images:Store=Local; Images:LocalPath, default App_Data/images).
// Links go to GET /api/v1/image-files/{token}: the token is "key|expiresUnix" protected with the app's
// Data Protection keys, so it can't be made up or changed, and it stops working when it expires.
public class LocalImageStore : IImageStore
{
    private const string Purpose = "Api.Images.LocalLink.v1";
    private readonly string _folder;
    private readonly string _baseUrl;
    private readonly IDataProtector _protector;
    private readonly TimeProvider _clock;

    public LocalImageStore(IOptions<ImageSettings> options, IHostEnvironment env, IDataProtectionProvider protection, TimeProvider clock)
    {
        var settings = options.Value;
        _folder = Path.GetFullPath(string.IsNullOrWhiteSpace(settings.LocalPath)
            ? Path.Combine(env.ContentRootPath, "App_Data", "images")
            : settings.LocalPath);
        Directory.CreateDirectory(_folder);
        _baseUrl = settings.PublicBaseUrl.TrimEnd('/');
        _protector = protection.CreateProtector(Purpose);
        _clock = clock;
    }

    public async Task PutAsync(string key, byte[] data, CancellationToken ct = default) =>
        await File.WriteAllBytesAsync(PathOf(key), data, ct);

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        File.Delete(PathOf(key));
        return Task.CompletedTask;
    }

    public Task<Uri> LinkAsync(string key, TimeSpan lifetime, CancellationToken ct = default)
    {
        PathOf(key);
        var expires = _clock.GetUtcNow().Add(lifetime).ToUnixTimeSeconds();
        var token = _protector.Protect($"{key}|{expires.ToString(CultureInfo.InvariantCulture)}");
        return Task.FromResult(new Uri($"{_baseUrl}/api/v1/image-files/{token}", UriKind.RelativeOrAbsolute));
    }

    /** The file a link's token points to, or null when the token is changed, expired or the file is gone. */
    public string? FileFor(string token)
    {
        string plain;
        try { plain = _protector.Unprotect(token); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
        var parts = plain.Split('|');
        if (parts.Length != 2 || !ImageRules.IsKey(parts[0])
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var expires)
            || _clock.GetUtcNow().ToUnixTimeSeconds() >= expires) return null;
        var path = Path.Combine(_folder, parts[0]);
        return File.Exists(path) ? path : null;
    }

    public DateTimeOffset? ExpiresAt(string token)
    {
        try { return DateTimeOffset.FromUnixTimeSeconds(long.Parse(_protector.Unprotect(token).Split('|')[1], CultureInfo.InvariantCulture)); }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException or IndexOutOfRangeException) { return null; }
    }

    private string PathOf(string key) =>
        ImageRules.IsKey(key) ? Path.Combine(_folder, key) : throw new ArgumentException("Not an image key.", nameof(key));
}
