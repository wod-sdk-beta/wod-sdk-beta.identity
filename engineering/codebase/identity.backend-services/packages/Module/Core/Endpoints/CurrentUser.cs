using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Foundation.Errors;

namespace WoD.Sdk.Beta.Be.Identity.Core.Endpoints;

/// <summary>The signed-in person a request names, loaded once; binds as a minimal-API parameter.</summary>
/// <param name="User">The live account the principal names.</param>
/// <param name="SessionId">The cookie session's id; null for a principal without <c>sid</c>, such as a bearer token.</param>
internal sealed record CurrentUser(IdentityUserEntity User, Guid? SessionId)
{
    /// <summary>Loads the person the principal names; 401 "The account no longer exists." when none is live.</summary>
    /// <param name="http">The request.</param>
    public static async ValueTask<CurrentUser?> BindAsync(HttpContext http)
        => await LoadAsync(http) ?? throw Gone();

    /// <summary>The person when the request is authenticated (401 when the account is gone), else null.</summary>
    /// <param name="http">The request.</param>
    internal static async ValueTask<CurrentUser?> TryReadAsync(HttpContext http)
        => http.User.Identity?.IsAuthenticated == true ? await LoadAsync(http) ?? throw Gone() : null;

    /// <summary>The person and session a cookie principal names; null without <c>sid</c>.</summary>
    /// <param name="principal">The request's principal.</param>
    /// <param name="claims">The claim types the module writes.</param>
    internal static (Guid UserId, Guid SessionId)? SessionOf(ClaimsPrincipal principal, IdentityClaimOptions claims)
        => Guid.TryParse(principal.FindFirst(claims.UserIdClaimType)?.Value, out var userId)
            && Guid.TryParse(principal.FindFirst(claims.SessionIdClaimType)?.Value, out var sessionId)
                ? (userId, sessionId)
                : null;

    private static async ValueTask<CurrentUser?> LoadAsync(HttpContext http)
    {
        // The one place a handler's person is read from the container: a binder has no handler parameters to carry it.
        var services = http.RequestServices;
        var claims = services.GetRequiredService<IdentityCoreOptions>().Claims;
        if (!Guid.TryParse(http.User.FindFirst(claims.UserIdClaimType)?.Value, out var userId))
            return null;

        var user = await services.GetRequiredService<UserAccountService>().FindByIdAsync(userId, http.RequestAborted);
        return user is null ? null : new CurrentUser(user, SessionOf(http.User, claims)?.SessionId);
    }

    private static Exception Gone() => AppErrorFactory.Unauthorized("The account no longer exists.").ToException();
}
