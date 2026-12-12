using System.Security.Claims;
using Identity.Api.Settings;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Foundation.Options;
using WoD.Sdk.Beta.Be.Foundation.Results;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Notices;
using WoD.Sdk.Beta.Be.Identity.OidcServer;
using WoD.Sdk.Beta.Be.Web.Contracts;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Identity.Api.AppNotices;

/// <summary>
/// Hosts app notices: <c>POST /api/identity/v1/notices</c> for services calling with a client-credentials token whose
/// audience is <c>Identity:Notices:Audience</c> and whose scopes hold <c>identity.notices.send</c>, granted per client
/// under <c>Identity:Server:Clients</c>. The Module sends each notice through the bot as the token's client.
/// </summary>
/// <remarks>
///   - no audience maps no route; the limits come from the Module's <c>Identity:Notices</c> keys
///   - a person's token (it carries <c>sid</c> or <c>act</c>) or a token without the scope answers <c>403</c>
///   - <c>202</c> sent, <c>200</c> muted, <c>404</c> not linked, <c>400</c>, <c>409</c>, <c>429</c>, <c>502</c> and
///     <c>503</c> problems carry their code in <c>identityCode</c>, a retry's wait in <c>Retry-After</c>
/// </remarks>
internal static class AppNoticeRoute
{
    private const string Policy = "identity-app-notices";

    internal static WebApplicationBuilder AddAppNoticeRoute(this WebApplicationBuilder builder)
    {
        builder.Services.AddValidatedSettings<AppNoticeSettings>(builder.Configuration, AppNoticeSettings.SectionName,
            rules => rules.ValidateSetting(nameof(AppNoticeSettings.Audience), "https-resource",
                settings => settings.Audience is null || ServiceAudienceRule.IsResourceUri(settings.Audience),
                "The app notice route's audience must be an absolute HTTPS resource URI."));
        new IdentityBuilder(builder.Services).AddAppNotices();
        builder.Services.AddServiceTokenRoute(AppNoticeSettings.SectionName, AppNoticeConstants.Scope, Policy,
            policy => policy.RequireAssertion(context
                => context.User.GetClaim(ServiceClaimTypeConstants.ClientId) is { Length: <= AppNoticeOptions.MaxClientIdLength }));
        return builder;
    }

    internal static WebApplication MapAppNotices(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IOptions<AppNoticeSettings>>().Value.Audience is null)
            return app;

        app.MapPost(AppNoticeConstants.Path, SendAsync).RequireAuthorization(Policy);
        return app;
    }

    private static async Task<IResult> SendAsync(AppNotice notice, ClaimsPrincipal principal, AppNoticeService notices, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await notices.SendAsync(principal.GetClaim(ServiceClaimTypeConstants.ClientId)!, notice, cancellationToken);
        return result.Match<IResult>(delivery => delivery.Status switch
        {
            AppNoticeStatusConstants.Sent => Results.Json(ApiResponse<AppNoticeDelivery>.Ok(delivery), statusCode: StatusCodes.Status202Accepted),
            AppNoticeStatusConstants.Muted => Results.Ok(ApiResponse<AppNoticeDelivery>.Ok(delivery)),
            _ => ServiceTokenProblem.Of(StatusCodes.Status404NotFound, "The person has no confirmed phone linked to the instance's Telegram bot.",
                AppNoticeErrorCodeConstants.NotLinked, new Dictionary<string, object?> { ["status"] = AppNoticeStatusConstants.NotLinked }),
        }, error => Problem(error, http));
    }

    /// <summary>A failure as a problem: its status by code, <c>identityCode</c>, Telegram's <c>reason</c>, and <c>Retry-After</c>.</summary>
    private static IResult Problem(AppError error, HttpContext http)
    {
        var metadata = error.Metadata ?? new Dictionary<string, object?>();
        var code = metadata.TryGetValue(AppNoticeConstants.CodeMetadataKey, out var value) ? value as string : null;
        var status = code switch
        {
            AppNoticeErrorCodeConstants.Invalid => StatusCodes.Status400BadRequest,
            AppNoticeErrorCodeConstants.IdempotencyKeyReused or AppNoticeErrorCodeConstants.InProgress => StatusCodes.Status409Conflict,
            AppNoticeErrorCodeConstants.RateLimited => StatusCodes.Status429TooManyRequests,
            AppNoticeErrorCodeConstants.Refused => StatusCodes.Status502BadGateway,
            AppNoticeErrorCodeConstants.Unavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError,
        };
        var extensions = new Dictionary<string, object?>();
        if (metadata.TryGetValue(AppNoticeConstants.ReasonMetadataKey, out var reason))
            extensions[AppNoticeConstants.ReasonMetadataKey] = reason;
        if (metadata.TryGetValue(AppNoticeConstants.RetryAfterMetadataKey, out var retryAfter) && retryAfter is string seconds)
            http.Response.Headers.RetryAfter = seconds;
        return ServiceTokenProblem.Of(status, error.Message, code, extensions);
    }
}
