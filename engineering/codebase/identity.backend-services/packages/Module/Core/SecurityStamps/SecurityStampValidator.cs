using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace WoD.Sdk.Beta.Be.Identity.Core.SecurityStamps;

/// <summary>
/// Validates that a principal's security stamp still equals the stored user's, so rotating the stamp revokes cookies and
/// bearer tokens. The stored stamp is cached per host for <see cref="SecurityStampValidationOptions.ValidationInterval"/>;
/// a stamp the cache does not hold is judged against a fresh read, which refreshes the cache.
/// </summary>
/// <param name="repository">The core user store.</param>
/// <param name="identity">Identity options carrying the claim types.</param>
/// <param name="options">Interval and missing-stamp behavior.</param>
/// <param name="cache">Holds recently read stamps.</param>
/// <param name="logger">Receives the rejection event.</param>
public sealed class SecurityStampValidator(
    IUserRepository repository,
    IdentityCoreOptions identity,
    SecurityStampValidationOptions options,
    IMemoryCache cache,
    ILogger<SecurityStampValidator> logger)
{
    /// <summary>Whether <paramref name="principal"/> may stay signed in. A principal without a user id is not ours and passes.</summary>
    /// <param name="principal">The authenticated principal.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<bool> ValidateAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var userId = principal.FindFirst(identity.Claims.UserIdClaimType)?.Value;
        if (string.IsNullOrEmpty(userId))
            return true;

        var presented = principal.FindFirst(identity.Claims.SecurityStampClaimType)?.Value;
        if (presented is null)
            return !options.IsStamplessPrincipalRejected;

        var cacheKey = CacheKey(userId);
        if (options.ValidationInterval > TimeSpan.Zero && cache.TryGetValue(cacheKey, out string? cached) && Matches(cached, presented))
            return true;

        var stored = await ReadStoredStampAsync(userId, cacheKey, cancellationToken);
        var valid = Matches(stored, presented);
        if (!valid)
            logger.SecurityStampRejected(userId);

        return valid;
    }

    /// <summary>
    /// Drops the cached stamp of <paramref name="userId"/>, so the old stamp is refused on this host at once; other hosts
    /// refuse it within <see cref="SecurityStampValidationOptions.ValidationInterval"/>.
    /// </summary>
    /// <param name="userId">The person whose stamp rotated.</param>
    public void Forget(Guid userId) => cache.Remove(CacheKey(userId.ToString()));

    private static string CacheKey(string userId) => $"identity:security-stamp:{userId}";

    private static bool Matches(string? stamp, string presented)
        => stamp is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(stamp), Encoding.UTF8.GetBytes(presented));

    private async Task<string?> ReadStoredStampAsync(string userId, string cacheKey, CancellationToken cancellationToken)
    {
        var stamp = Guid.TryParse(userId, out var key)
            ? (await repository.FindByIdAsync(key, cancellationToken))?.SecurityStamp
            : null;

        if (options.ValidationInterval > TimeSpan.Zero)
        {
            if (stamp is not null)
                cache.Set(cacheKey, stamp, options.ValidationInterval);
            else
                cache.Remove(cacheKey);
        }

        return stamp;
    }
}
