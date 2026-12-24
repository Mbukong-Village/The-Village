using System.Collections.Concurrent;

namespace Api.Images;

// Pictures in memory, for tests. Links look like https://images.fake/{key}?expires={unix}; IsValidLink
// checks one against the clock the way the real stores' signatures do.
public class FakeImageStore(TimeProvider clock) : IImageStore
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new();

    /** Makes the next calls fail as if the storage service were down. */
    public bool Unavailable { get; set; }

    public IReadOnlyCollection<string> Keys => _files.Keys.ToList();
    public byte[]? Read(string key) => _files.TryGetValue(key, out var data) ? data : null;

    public Task PutAsync(string key, byte[] data, CancellationToken ct = default)
    {
        Check(key);
        _files[key] = data;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        Check(key);
        _files.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task<Uri> LinkAsync(string key, TimeSpan lifetime, CancellationToken ct = default)
    {
        Check(key);
        var expires = clock.GetUtcNow().Add(lifetime).ToUnixTimeSeconds();
        return Task.FromResult(new Uri($"https://images.fake/{key}?expires={expires}"));
    }

    public bool IsValidLink(Uri link)
    {
        if (link.Host != "images.fake") return false;
        var key = link.AbsolutePath.TrimStart('/');
        var query = System.Web.HttpUtility.ParseQueryString(link.Query);
        return _files.ContainsKey(key) && long.TryParse(query["expires"], out var expires)
            && clock.GetUtcNow().ToUnixTimeSeconds() < expires;
    }

    private void Check(string key)
    {
        if (Unavailable) throw new ImageStoreUnavailableException("The fake image store is set to unavailable.");
        if (!ImageRules.IsKey(key)) throw new ArgumentException("Not an image key.", nameof(key));
    }
}
