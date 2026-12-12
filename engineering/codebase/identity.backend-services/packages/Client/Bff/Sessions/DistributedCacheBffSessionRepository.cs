using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

namespace WoD.Sdk.Beta.Be.Identity.Bff.Sessions;

/// <summary>
/// Provides the default <see cref="IBffSessionRepository"/> over <see cref="IDistributedCache"/>: one entry per session,
/// evicted at the session's absolute end. The in-memory cache serves one instance; register a shared cache (Redis, SQL
/// Server) before several instances serve the BFF, or call <c>AddIdentityBffStore</c>. The key names the client id, because
/// the instance's <c>sid</c> is the same for every app a person signs in to, so apps sharing one cache keep their own sessions.
/// </summary>
/// <param name="cache">The distributed cache.</param>
/// <param name="options">The BFF's options, read for the client id.</param>
public sealed class DistributedCacheBffSessionRepository(IDistributedCache cache, IOptions<IdentityBffOptions> options) : IBffSessionRepository
{
    /// <summary>Gets the prefix of every entry's key: <c>identity-bff:{ClientId}:session:</c>.</summary>
    private string KeyPrefix => $"identity-bff:{options.Value.ClientId}:session:";

    /// <inheritdoc />
    public async Task<BffSessionRecord?> FindAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        var bytes = await cache.GetAsync(KeyPrefix + sessionId, cancellationToken);
        if (bytes is null)
            return null;

        try
        {
            return JsonSerializer.Deserialize<BffSessionRecord>(bytes);
        }
        catch (JsonException)
        {
            // An entry this repository did not write reads as no session.
            return null;
        }
    }

    /// <inheritdoc />
    public Task SaveAsync(BffSessionRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        return cache.SetAsync(
            KeyPrefix + record.SessionId,
            JsonSerializer.SerializeToUtf8Bytes(record),
            new DistributedCacheEntryOptions { AbsoluteExpiration = record.ExpiresAt },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task RemoveAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        return cache.RemoveAsync(KeyPrefix + sessionId, cancellationToken);
    }
}
