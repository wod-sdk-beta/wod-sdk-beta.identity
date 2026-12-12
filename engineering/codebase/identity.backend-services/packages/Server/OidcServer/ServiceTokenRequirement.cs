using Microsoft.AspNetCore.Authorization;
using OpenIddict.Abstractions;
using WoD.Sdk.Beta.Be.Identity.Core;

namespace WoD.Sdk.Beta.Be.Identity.OidcServer;

/// <summary>
/// Requires a service's own client-credentials token: the scope, the route's audience, a <c>client_id</c> the token's
/// <c>sub</c> repeats, and neither a <c>sid</c> nor an <c>act</c>, so never a person's token nor one acting for a person.
/// </summary>
/// <param name="scope">The scope the route needs.</param>
/// <param name="audience">The route's resource audience.</param>
public sealed class ServiceTokenRequirement(string scope, Uri audience) : IAuthorizationRequirement
{
    /// <summary>Gets the scope the route needs.</summary>
    public string Scope { get; } = scope;

    /// <summary>Gets the route's resource audience.</summary>
    public Uri Audience { get; } = audience;
}

/// <summary>Meets <see cref="ServiceTokenRequirement"/> for a service's own token.</summary>
internal sealed class ServiceTokenAuthorizationHandler : AuthorizationHandler<ServiceTokenRequirement>
{
    /// <inheritdoc />
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ServiceTokenRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);
        var principal = context.User;
        if (principal.HasScope(requirement.Scope)
            && principal.HasAudience(requirement.Audience.AbsoluteUri)
            && principal.GetClaim(ServiceClaimTypeConstants.ClientId) is { Length: > 0 } clientId
            && principal.GetClaim(OpenIddictConstants.Claims.Subject) == clientId
            && principal.FindFirst(SessionClaimTypeConstants.SessionId) is null
            && principal.FindFirst(ServiceClaimTypeConstants.Actor) is null)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
