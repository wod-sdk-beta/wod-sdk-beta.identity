using System.Security.Cryptography;
using System.Text;
using WoD.Sdk.Beta.Be.Caching.Core;
using WoD.Sdk.Beta.Be.Foundation.Naming;

namespace WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;

/// <summary>The rebuilt claims of a person, cached per user and stamps and evicted by access tags; inert without an <see cref="ICacheRepository"/>.</summary>
/// <remarks>
///   - the key holds the user and a hash of the security and concurrency stamps, so a sign-out everywhere and any update of the user row (name, email) miss at once
///   - the tags are the person's and one per role the person holds, so a role or role-claim change reaches every holder without touching them
///   - the tags are known only after the build, which HybridCache takes up front: a miss builds as a transient result and the entry is stored after, with its tags
///   - an eviction that lands between a build and its store leaves that one entry until it expires: <see cref="Expiration"/> bounds it
/// </remarks>
/// <param name="cache">The host's cache; null caches nothing.</param>
internal sealed class PrincipalCache(ICacheRepository? cache)
{
    /// <summary>The longest an entry lives in every tier.</summary>
    public static readonly TimeSpan Expiration = TimeSpan.FromMinutes(10);

    /// <summary>The longest an entry lives in a host's own memory, which another host's eviction reaches only through the database's notification.</summary>
    public static readonly TimeSpan LocalExpiration = TimeSpan.FromMinutes(1);

    private const string KeyPrefix = "identity:principal:";
    private const string UserTagPrefix = "identity:access:user:";
    private const string RoleTagPrefix = "identity:access:role:";
    private const int HashHexLength = 32;

    /// <summary>The key of <paramref name="user"/>'s principal: the user and the first 32 hex characters of SHA-256 over the security stamp, <c>|</c> and the concurrency stamp.</summary>
    /// <param name="user">The person.</param>
    public static string KeyOf(IdentityUserEntity user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{user.SecurityStamp}|{user.ConcurrencyStamp}"));
        return $"{KeyPrefix}{user.Id:N}:{Convert.ToHexStringLower(hash)[..HashHexLength]}";
    }

    /// <summary>The tag every entry of one person carries.</summary>
    /// <param name="userId">The person.</param>
    public static string UserTag(Guid userId) => $"{UserTagPrefix}{userId:N}";

    /// <summary>The tag every entry of a holder of the role carries.</summary>
    /// <param name="normalizedRoleName">The role name, in any case; it is made canonical.</param>
    public static string RoleTag(string normalizedRoleName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedRoleName);
        return $"{RoleTagPrefix}{normalizedRoleName.ToCanonical()}";
    }

    /// <summary>The cached claims of <paramref name="user"/>, built and stored on a miss; built every time without a cache.</summary>
    /// <param name="user">The person, with the stamps the key is made of.</param>
    /// <param name="build">Builds the claims and the canonical names of the roles that made them.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async ValueTask<IReadOnlyList<CachedClaim>> GetOrBuildAsync(
        IdentityUserEntity user,
        Func<CancellationToken, ValueTask<(IReadOnlyList<CachedClaim> Claims, IReadOnlyList<string> NormalizedRoleNames)>> build,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(build);
        if (cache is null)
            return (await build(cancellationToken)).Claims;

        var key = KeyOf(user);
        CachedClaim[]? built = null;
        IReadOnlyList<string> roles = [];
        var claims = await cache.GetOrCreateUnlessTransientAsync(
            key,
            async token =>
            {
                var result = await build(token);
                built = [.. result.Claims];
                roles = result.NormalizedRoleNames;
                return CacheResult.Transient(built);
            },
            options: null,
            cancellationToken);

        // Only the caller whose factory ran stores: the ones coalesced onto its miss got the same value and built nothing.
        if (built is not null)
        {
            await cache.SetAsync(
                key,
                built,
                new CacheEntryOptions
                {
                    Expiration = Expiration,
                    LocalCacheExpiration = LocalExpiration,
                    Tags = [UserTag(user.Id), .. roles.Distinct(StringComparer.Ordinal).Select(RoleTag)],
                },
                cancellationToken);
        }

        return claims;
    }
}
