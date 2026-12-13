using WoD.Sdk.Beta.Be.Caching.Core;

namespace WoD.Sdk.Beta.Be.Identity.Tests.AccessChanges;

/// <summary>An in-memory <see cref="ICacheRepository"/> that keeps what was stored, with its options, tags and the tokens it was called with.</summary>
internal sealed class RecordingCache : ICacheRepository
{
    private readonly Dictionary<string, (object? Value, CacheEntryOptions? Options)> _entries = [];

    public List<CancellationToken> Tokens { get; } = [];

    public IEnumerable<object?> Values => _entries.Values.Select(entry => entry.Value);

    public IEnumerable<(string Key, CacheEntryOptions? Options)> Stored => _entries.Select(entry => (entry.Key, entry.Value.Options));

    public async ValueTask<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, CacheEntryOptions? options = null, CancellationToken cancellationToken = default)
    {
        Tokens.Add(cancellationToken);
        if (_entries.TryGetValue(key, out var held))
            return (T)held.Value!;

        var value = await factory(cancellationToken);
        _entries[key] = (value, options);
        return value;
    }

    public ValueTask SetAsync<T>(string key, T value, CacheEntryOptions? options = null, CancellationToken cancellationToken = default)
    {
        Tokens.Add(cancellationToken);
        _entries[key] = (value, options);
        return ValueTask.CompletedTask;
    }

    public ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        Tokens.Add(cancellationToken);
        _entries.Remove(key);
        return ValueTask.CompletedTask;
    }

    public ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default)
    {
        Tokens.Add(cancellationToken);
        foreach (var key in _entries.Where(entry => entry.Value.Options?.Tags?.Contains(tag) == true).Select(entry => entry.Key).ToList())
            _entries.Remove(key);

        return ValueTask.CompletedTask;
    }
}
