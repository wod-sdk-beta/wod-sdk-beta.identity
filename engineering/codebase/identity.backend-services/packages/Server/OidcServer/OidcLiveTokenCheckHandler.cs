using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;
using static OpenIddict.Server.OpenIddictServerHandlers.Introspection;

namespace WoD.Sdk.Beta.Be.Identity.OidcServer;

/// <summary>
/// Answers introspection with what stands now, not what the token says: <c>active: false</c> once the person's account is gone,
/// their session ended, or their membership or role in the token's organization differs. Only an access token is answered, and
/// only to a party it concerns: the client that presented it, or one answering for a resource the token names. A service's
/// client id is not its resource URI, so this takes the place of OpenIddict's presenter-or-audience rule and reads the client's
/// <see cref="OidcClientProfile.Audience"/> and the resources it may call as itself (<c>Resources</c>) as the ones it answers for.
/// </summary>
/// <param name="services">The request's services.</param>
internal sealed class OidcLiveTokenCheckHandler(IServiceProvider services) : IOpenIddictServerHandler<ValidateIntrospectionRequestContext>
{
    /// <summary>The handler's registration, at the place of <see cref="ValidateAuthorizedParty"/>.</summary>
    public static OpenIddictServerHandlerDescriptor Descriptor { get; }
        = OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateIntrospectionRequestContext>()
            .UseScopedHandler<OidcLiveTokenCheckHandler>()
            .SetOrder(ValidateAuthorizedParty.Descriptor.Order)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    /// <inheritdoc />
    public async ValueTask HandleAsync(ValidateIntrospectionRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.GenericTokenPrincipal is not { } token)
            return;

        var cancellationToken = context.CancellationToken;
        if (token.GetTokenType() is not (TokenTypeIdentifiers.AccessToken or TokenTypeHints.AccessToken))
        {
            context.Reject(Errors.InvalidToken, "Only an access token can be introspected.");
            return;
        }

        if (!await IsAskedByAPartyAsync(context, token, cancellationToken))
        {
            context.Reject(Errors.InvalidToken, "The token concerns neither this client nor a resource it answers for.");
            return;
        }

        if (!Guid.TryParse(token.GetClaim(Claims.Subject), out var subject))
            return;

        var person = await services.GetRequiredService<UserAccountService>().FindByIdAsync(subject, cancellationToken);
        if (person is null)
        {
            context.Reject(Errors.InvalidToken, "The token's person is gone.");
            return;
        }

        var (isLive, _) = await OidcServerEndpointRouteBuilderExtensions.SessionOfAsync(services, token, person, cancellationToken);
        if (!isLive)
        {
            context.Reject(Errors.InvalidToken, "The token's sign-in session has ended.");
            return;
        }

        if (!await IsRoleCurrentAsync(token, person, cancellationToken))
            context.Reject(Errors.InvalidToken, "The token's organization role has changed.");
    }

    /// <summary>Whether the asking client presented the token, or its audience is one the client answers for.</summary>
    private async Task<bool> IsAskedByAPartyAsync(ValidateIntrospectionRequestContext context, ClaimsPrincipal token, CancellationToken cancellationToken)
    {
        if (context.ClientId is not { Length: > 0 } caller)
            return false;
        if (token.GetPresenters().Contains(caller, StringComparer.Ordinal))
            return true;

        var profile = await OidcClientProfile.FindAsync(services.GetRequiredService<IOpenIddictApplicationManager>(), caller, cancellationToken);
        return profile is not null && token.GetAudiences().Any(audience =>
            string.Equals(audience, profile.Audience, StringComparison.Ordinal) || profile.ServiceAccess.CredentialResources.Contains(audience, StringComparer.Ordinal));
    }

    /// <summary>Whether the token's organization and role still stand; a token naming no organization has nothing to differ.</summary>
    private async Task<bool> IsRoleCurrentAsync(ClaimsPrincipal token, IdentityUserEntity person, CancellationToken cancellationToken)
    {
        if (token.GetClaim(OrganizationClaimTypeConstants.Id) is not { } organization
            || services.GetService<OrganizationService>() is not { } organizations)
            return true;

        var memberships = await organizations.ListForUserAsync(person, cancellationToken);
        var current = memberships.FirstOrDefault(membership => string.Equals(membership.OrganizationId.ToString("D"), organization, StringComparison.OrdinalIgnoreCase));
        return current is not null && string.Equals(token.GetClaim(OrganizationClaimTypeConstants.Role), $"{organization}:{current.Role}", StringComparison.OrdinalIgnoreCase);
    }
}
