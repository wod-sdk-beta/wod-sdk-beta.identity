using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;

namespace WoD.Sdk.Beta.Be.Identity.Core.AccessChanges;

/// <summary>
/// Keeps a cookie's roles and permissions current: a role change signs nobody out, so each request's principal is rebuilt from
/// the store, keeping only what the sign-in itself decided (<c>sid</c> and <c>amr</c>). Only the sign-in cookie is touched; a
/// token says what it said when it was issued, and a person with no account left is the cookie checks' to refuse.
/// </summary>
/// <remarks>
///   - the person is the one the session check of this request already loaded, else one read of the store
///   - the claims come from <see cref="PrincipalCache"/> when the host registered a cache: a change evicts them, so the next request still sees it
///   - the answer is kept for the request: the authentication service transforms the handler's principal on every authenticate, and an input that is the principal or its answer returns the answer
///   - the request's abort token reaches the store and the cache, as the interface carries none
/// </remarks>
/// <param name="options">Identity options carrying the claim types.</param>
/// <param name="accounts">The account service.</param>
/// <param name="factory">Builds the current claims.</param>
/// <param name="requestUser">The user the session check loaded.</param>
/// <param name="cache">Keeps the built claims.</param>
/// <param name="httpContext">The request, for its abort token; absent outside a request.</param>
internal sealed class CurrentAccessClaimsTransformation(
    IdentityCoreOptions options,
    UserAccountService accounts,
    UserClaimsPrincipalFactory factory,
    RequestUser requestUser,
    PrincipalCache cache,
    IHttpContextAccessor? httpContext = null) : IClaimsTransformation
{
    private ClaimsPrincipal? _input;
    private ClaimsPrincipal? _output;

    /// <inheritdoc />
    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (_output is not null && (ReferenceEquals(principal, _input) || ReferenceEquals(principal, _output)))
            return _output;

        var types = options.Claims;
        var cancellationToken = httpContext?.HttpContext?.RequestAborted ?? CancellationToken.None;
        if (principal.Identity is not ClaimsIdentity { IsAuthenticated: true, AuthenticationType: UserClaimsPrincipalFactory.DefaultAuthenticationType or CookieAuthenticationDefaults.AuthenticationScheme } cookie
            || !Guid.TryParse(cookie.FindFirst(types.UserIdClaimType)?.Value, out var userId)
            || (requestUser.User is { } held && held.Id == userId ? held : await accounts.FindByIdAsync(userId, cancellationToken)) is not { } user)
            return principal;

        var claims = await cache.GetOrBuildAsync(user, token => new ValueTask<(IReadOnlyList<CachedClaim>, IReadOnlyList<string>)>(factory.BuildClaimsAsync(user, token)), cancellationToken);
        var current = factory.Assemble(user, claims, cookie.AuthenticationType!);
        ((ClaimsIdentity)current.Identity!).AddClaims(cookie.Claims.Where(claim => claim.Type == types.SessionIdClaimType || claim.Type == AuthenticationMethodConstants.ClaimType));
        _input = principal;
        _output = current;
        return current;
    }
}
