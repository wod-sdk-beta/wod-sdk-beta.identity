using System.Security.Claims;
using Identity.Api.Settings;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Foundation.Options;
using WoD.Sdk.Beta.Be.Foundation.Results;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Members;
using WoD.Sdk.Beta.Be.Identity.OidcServer;
using WoD.Sdk.Beta.Be.Web.Contracts;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Identity.Api.Members;

/// <summary>
/// Hosts organization members for services: <c>GET /api/identity/v1/organizations/{organizationId}/members[?role=]</c> for a
/// client-credentials token whose audience is <c>Identity:Members:Audience</c> and whose scopes hold
/// <c>identity.members.read</c>, granted per client under <c>Identity:Server:Clients</c>.
/// </summary>
/// <remarks>
///   - no audience maps no route
///   - a person's token (it carries <c>sid</c> or <c>act</c>) or a token without the scope answers <c>403</c>
///   - <c>200</c> the members (<c>sub</c>, <c>role</c>, <c>hasTelegramLink</c>); <c>404</c> <c>OrganizationNotFound</c> for an
///     organization the instance lacks or one a bound client (its token's <c>org_id</c>) is not bound to; <c>400</c>
///     <c>UnknownOrganizationRole</c> for a role outside the catalog
/// </remarks>
internal static class MemberRoute
{
    private const string Policy = "identity-members-read";

    internal static WebApplicationBuilder AddMemberRoute(this WebApplicationBuilder builder)
    {
        builder.Services.AddValidatedSettings<MemberSettings>(builder.Configuration, MemberSettings.SectionName,
            rules => rules.ValidateSetting(nameof(MemberSettings.Audience), "https-resource",
                settings => settings.Audience is null || ServiceAudienceRule.IsResourceUri(settings.Audience),
                "The members route's audience must be an absolute HTTPS resource URI."));
        builder.Services.AddServiceTokenRoute(MemberSettings.SectionName, MemberConstants.Scope, Policy);
        return builder;
    }

    internal static WebApplication MapMembers(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IOptions<MemberSettings>>().Value.Audience is null)
            return app;

        app.MapGet(MemberConstants.Path.Replace("{organizationId}", "{organizationId:guid}", StringComparison.Ordinal), ListAsync)
            .RequireAuthorization(Policy);
        return app;
    }

    private static async Task<IResult> ListAsync(Guid organizationId, string? role, ClaimsPrincipal principal, IMemberBroker members, CancellationToken cancellationToken)
    {
        if (principal.GetClaim(OrganizationClaimTypeConstants.Id) is { Length: > 0 } bound
            && !(Guid.TryParse(bound, out var boundId) && boundId == organizationId))
        {
            return ServiceTokenProblem.Of(StatusCodes.Status404NotFound, "No such organization.", IdentityErrorCodeConstants.OrganizationNotFound);
        }

        var result = await members.ListAsync(organizationId, role, cancellationToken);
        return result.Match<IResult>(list => Results.Ok(ApiResponse<IReadOnlyList<MemberModel>>.Ok(list)), Problem);
    }

    private static IResult Problem(AppError error)
    {
        var code = error.Metadata?.TryGetValue(MemberConstants.CodeMetadataKey, out var value) == true ? value as string : null;
        var status = error.Type switch
        {
            AppErrorType.NotFound => StatusCodes.Status404NotFound,
            AppErrorType.Validation => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status500InternalServerError,
        };
        return ServiceTokenProblem.Of(status, error.Message, code);
    }
}
