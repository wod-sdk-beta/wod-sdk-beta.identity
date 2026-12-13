using Microsoft.EntityFrameworkCore;
using WoD.Sdk.Beta.Be.Caching.Core;
using WoD.Sdk.Beta.Be.Caching.Invalidation.Extensions;
using WoD.Sdk.Beta.Be.Data.EntityFrameworkCore.Transactions;

namespace WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;

/// <summary>
/// Evicts cached cookie principals after a write that changes what they say: a person's roles, claims or memberships, or a
/// role's claims or name. Each eviction tells the other hosts through the database (commit-aware inside a transaction,
/// at once outside) and then this host's own cache, which waits for the commit of the unit the write is in
/// (<c>OnCommittedAsync</c>: at once when none is open).
/// </summary>
/// <remarks>
///   - every writer of roles, role claims, user claims, memberships and erasure calls it after its save; a host's own code that writes those tables behind these services calls it too
///   - the notification is sent whether or not this host caches, so a sibling that does hears of the write; it reaches a sibling only where the host registered <c>AddPostgresCacheInvalidation</c>, and otherwise the sibling's entry ends within its local lifetime
///   - nothing happens locally without an <see cref="ICacheRepository"/>
/// </remarks>
/// <param name="context">The identity context whose connection and transaction the notification rides.</param>
/// <param name="cache">The host's cache; null evicts nothing here.</param>
public sealed class PrincipalCacheInvalidator(IdentityDbContext context, ICacheRepository? cache = null)
{
    /// <summary>Evict every cached principal of <paramref name="userId"/>.</summary>
    /// <param name="userId">The person.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task InvalidateUserAsync(Guid userId, CancellationToken cancellationToken = default)
        => EvictAsync(PrincipalCache.UserTag(userId), cancellationToken);

    /// <summary>Evict every cached principal of every holder of the role.</summary>
    /// <param name="normalizedRoleName">The role's name, in any case.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task InvalidateRoleAsync(string normalizedRoleName, CancellationToken cancellationToken = default)
        => EvictAsync(PrincipalCache.RoleTag(normalizedRoleName), cancellationToken);

    private async Task EvictAsync(string tag, CancellationToken cancellationToken)
    {
        if (context.Database.IsNpgsql())
            await context.Database.PublishCacheTagInvalidationAsync(tag, cancellationToken: cancellationToken);

        // After the commit when a unit is open (a rolled-back write evicts nothing), at once otherwise.
        if (cache is not null)
            await context.OnCommittedAsync(async token => await cache.RemoveByTagAsync(tag, token), dedupKey: "principal-cache:" + tag);
    }
}
