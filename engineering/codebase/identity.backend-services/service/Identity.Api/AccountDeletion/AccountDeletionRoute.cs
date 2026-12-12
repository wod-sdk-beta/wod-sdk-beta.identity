using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using WoD.Sdk.Beta.Be.Identity.AccountDeletion;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.OidcServer;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Identity.Api.AccountDeletion;

/// <summary>
/// Hosts <c>DELETE /api/service/people/{personId}</c> for the products' deletion clients: a client-credentials token whose
/// audience is <c>Identity:AccountDeletion:Audience</c>, whose scope is <c>accounts.delete</c> and whose client is a key of
/// <c>Identity:AccountDeletion:Clients</c>, each naming the sign-in clients its product owns in <c>ProductClientIds</c>.
/// </summary>
/// <remarks>
///   - no audience maps no route; a client not listed answers <c>403</c>
///   - <c>404</c> when the person never authorized a client of the caller's product; <c>409</c> when the person holds an
///     organization role or an instance role; <c>200</c> <c>{ "erased": false }</c> when the person also uses another
///     product's client (the caller's authorizations and tokens are revoked, the person stays); otherwise <c>204</c>, also
///     for a retry of an erased person
///   - every call writes a sign-in log row (<see cref="ServiceDeletionAuditConstants"/>)
/// </remarks>
internal static class AccountDeletionRoute
{
    private const string Policy = "identity-service-account-delete";
    private const string Scope = "accounts.delete";

    internal static WebApplicationBuilder AddAccountDeletion(this WebApplicationBuilder builder)
    {
        new IdentityBuilder(builder.Services).AddServiceAccountDeletion(builder.Configuration);
        builder.Services.AddSingleton<IAuthorizationHandler, ListedDeletionClientHandler>();
        builder.Services.AddServiceTokenRoute(AccountDeletionSettings.SectionName, Scope, Policy,
            policy => policy.AddRequirements(new ListedDeletionClientRequirement()));
        return builder;
    }

    internal static WebApplication MapAccountDeletion(this WebApplication app)
    {
        if (app.Services.GetRequiredService<AccountDeletionSettings>().Audience is null)
            return app;

        app.MapDelete("/api/service/people/{personId:guid}", DeleteAsync).RequireAuthorization(Policy);
        return app;
    }

    private static async Task<IResult> DeleteAsync(Guid personId, ClaimsPrincipal principal, ServiceAccountDeletionService deletion, CancellationToken cancellationToken)
    {
        var outcome = await deletion.DeleteAsync(principal.GetClaim(ServiceClaimTypeConstants.ClientId)!, personId, cancellationToken);
        return outcome switch
        {
            ServiceDeletionOutcome.NotThisProductsPerson => ServiceTokenProblem.Of(StatusCodes.Status404NotFound, "No such person for this client's product.", IdentityErrorCodeConstants.PersonNotFound),
            ServiceDeletionOutcome.HoldsAccess => ServiceTokenProblem.Of(StatusCodes.Status409Conflict, "The person holds an organization role or a console permission.", IdentityErrorCodeConstants.PersonHoldsAccess),
            ServiceDeletionOutcome.Kept => Results.Ok(new { erased = false }),
            _ => Results.NoContent(),
        };
    }

    /// <summary>Requires the token's client to be a key of <c>Identity:AccountDeletion:Clients</c>.</summary>
    private sealed class ListedDeletionClientRequirement : IAuthorizationRequirement;

    private sealed class ListedDeletionClientHandler(AccountDeletionSettings settings) : AuthorizationHandler<ListedDeletionClientRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ListedDeletionClientRequirement requirement)
        {
            if (context.User.GetClaim(ServiceClaimTypeConstants.ClientId) is { Length: > 0 } clientId && settings.Clients.ContainsKey(clientId))
                context.Succeed(requirement);

            return Task.CompletedTask;
        }
    }
}
