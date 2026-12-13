using System.Security.Claims;
using WoD.Sdk.Beta.Be.Foundation.Naming;
using WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.Roles;
using WoD.Sdk.Beta.Be.Identity.Core.UserClaims;

namespace WoD.Sdk.Beta.Be.Identity.Core;

/// <summary>
/// Creates the <see cref="ClaimsPrincipal"/> a sign-in issues for a user: id, user name, email and security stamp, plus
/// role names, role claims, user claims and organization claims when those slices are registered. Claim types follow
/// <see cref="IdentityCoreOptions.Claims"/>, so a cookie and a JWT built from it read back the same way.
/// </summary>
/// <param name="options">Identity options carrying the claim types.</param>
/// <param name="roles">The user-role repository; null without the roles slice.</param>
/// <param name="userClaims">The user-claim repository; null without the user-claims slice.</param>
/// <param name="organizations">The organization service; null without the organizations slice.</param>
public sealed class UserClaimsPrincipalFactory(
    IdentityCoreOptions options,
    IUserRoleRepository? roles = null,
    IUserClaimRepository? userClaims = null,
    OrganizationService? organizations = null)
{
    /// <summary>The authentication type given to identities unless the caller names one.</summary>
    public const string DefaultAuthenticationType = "Identity.Application";

    /// <summary>Create the principal for <paramref name="user"/>.</summary>
    /// <param name="user">The signed-in user.</param>
    /// <param name="authenticationType">The identity's authentication type; must be non-empty for the identity to count as authenticated.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<ClaimsPrincipal> CreateAsync(IdentityUserEntity user, string authenticationType = DefaultAuthenticationType, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(authenticationType);

        return Assemble(user, (await BuildClaimsAsync(user, cancellationToken)).Claims, authenticationType);
    }

    /// <summary>The claims of <paramref name="user"/> from the store, and the canonical names of the roles that made them.</summary>
    /// <remarks>The security stamp is not among them: they are what a cache keeps, and a stamp never rests in a cache. <see cref="Assemble"/> adds it from the user.</remarks>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    internal async Task<(IReadOnlyList<CachedClaim> Claims, IReadOnlyList<string> NormalizedRoleNames)> BuildClaimsAsync(IdentityUserEntity user, CancellationToken cancellationToken)
    {
        var types = options.Claims;
        var claims = new List<Claim>
        {
            new(types.UserIdClaimType, user.Id.ToString()),
        };
        if (!string.IsNullOrEmpty(user.UserName))
            claims.Add(new Claim(types.UserNameClaimType, user.UserName));
        if (!string.IsNullOrEmpty(user.Email))
            claims.Add(new Claim(types.EmailClaimType, user.Email));

        var roleNames = new List<string>();
        if (roles is not null)
        {
            foreach (var role in await roles.GetRoleNamesAsync(user.Id, cancellationToken))
            {
                claims.Add(new Claim(types.RoleClaimType, role));
                if (role.ToCanonical() is { } canonical)
                    roleNames.Add(canonical);
            }

            claims.AddRange(await roles.GetRoleClaimsAsync(user.Id, cancellationToken));
        }

        if (userClaims is not null)
            claims.AddRange(await userClaims.GetAsync(user.Id, cancellationToken));

        if (organizations is not null)
            claims.AddRange(await organizations.GetClaimsAsync(user, types, cancellationToken));

        return ([.. claims.Select(claim => new CachedClaim(claim.Type, claim.Value, claim.ValueType))], roleNames);
    }

    /// <summary>A principal of one identity holding <paramref name="claims"/> and the security stamp of <paramref name="user"/>.</summary>
    /// <param name="user">The person the claims are of, held in memory: the security stamp comes from it, never from a cached claim.</param>
    /// <param name="claims">The claims, built or cached.</param>
    /// <param name="authenticationType">The identity's authentication type.</param>
    internal ClaimsPrincipal Assemble(IdentityUserEntity user, IEnumerable<CachedClaim> claims, string authenticationType)
    {
        var types = options.Claims;
        var identity = new ClaimsIdentity(authenticationType, types.UserNameClaimType, types.RoleClaimType);
        identity.AddClaims(claims.Select(claim => new Claim(claim.Type, claim.Value, claim.ValueType)));
        if (!string.IsNullOrEmpty(user.SecurityStamp))
            identity.AddClaim(new Claim(types.SecurityStampClaimType, user.SecurityStamp));
        return new ClaimsPrincipal(identity);
    }
}
