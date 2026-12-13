using System.Security.Claims;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;

namespace WoD.Sdk.Beta.Be.Identity.Core.UserClaims;

/// <summary>
/// Provides per-user claims: read, add, remove and replace. Removing or replacing a claim rotates the security stamp, so
/// principals still carrying the old claim end; an added claim appears from the next sign-in.
/// </summary>
/// <param name="repository">The claim repository.</param>
/// <param name="accounts">The core account service, for stamp rotation.</param>
/// <param name="invalidator">Evicts the person's cached principal after a change; required, since a writer built without it would skip every eviction in silence.</param>
public sealed class UserClaimService(IUserClaimRepository repository, UserAccountService accounts, PrincipalCacheInvalidator invalidator)
{
    /// <summary>The user's claims.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<IReadOnlyList<Claim>> GetClaimsAsync(IdentityUserEntity user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        return repository.GetAsync(user.Id, cancellationToken);
    }

    /// <summary>Add claims to the user.</summary>
    /// <param name="user">The user.</param>
    /// <param name="claims">The claims.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> AddClaimsAsync(IdentityUserEntity user, IEnumerable<Claim> claims, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        await repository.AddAsync(user.Id, claims, cancellationToken);
        await InvalidateAsync(user, cancellationToken);
        return IdentityResult.Success;
    }

    /// <summary>Remove a claim and rotate the security stamp when one was removed.</summary>
    /// <param name="user">The user.</param>
    /// <param name="claim">The claim.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> RemoveClaimAsync(IdentityUserEntity user, Claim claim, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (await repository.RemoveAsync(user.Id, claim, cancellationToken) <= 0)
            return IdentityResult.Success;

        await InvalidateAsync(user, cancellationToken);
        return await accounts.RotateSecurityStampAsync(user, cancellationToken);
    }

    /// <summary>Replace a claim and rotate the security stamp when one was replaced.</summary>
    /// <param name="user">The user.</param>
    /// <param name="claim">The claim to replace.</param>
    /// <param name="replacement">The claim taking its place.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IdentityResult> ReplaceClaimAsync(IdentityUserEntity user, Claim claim, Claim replacement, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (await repository.ReplaceAsync(user.Id, claim, replacement, cancellationToken) <= 0)
            return IdentityResult.Success;

        await InvalidateAsync(user, cancellationToken);
        return await accounts.RotateSecurityStampAsync(user, cancellationToken);
    }

    private Task InvalidateAsync(IdentityUserEntity user, CancellationToken cancellationToken)
        => invalidator.InvalidateUserAsync(user.Id, cancellationToken);
}
