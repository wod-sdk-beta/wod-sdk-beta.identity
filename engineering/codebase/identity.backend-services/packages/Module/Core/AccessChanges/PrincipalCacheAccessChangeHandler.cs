using WoD.Sdk.Beta.Be.Identity.Core.Signals;

namespace WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;

/// <summary>Evicts the cached principal of a person whose access to an organization changed: a member added, re-roled or removed, an organization deleted.</summary>
/// <param name="invalidator">Evicts the person's tag.</param>
internal sealed class PrincipalCacheAccessChangeHandler(PrincipalCacheInvalidator invalidator) : IAccessChangeHandler
{
    /// <inheritdoc />
    public Task HandleAsync(AccessChangedEvent change, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        return Guid.TryParse(change.Subject, out var userId) ? invalidator.InvalidateUserAsync(userId, cancellationToken) : Task.CompletedTask;
    }
}
