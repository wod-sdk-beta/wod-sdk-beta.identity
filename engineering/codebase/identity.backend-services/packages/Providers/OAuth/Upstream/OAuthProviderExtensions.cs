using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Identity.OAuth.Extensions;

namespace WoD.Sdk.Beta.Be.Identity.OAuth.Upstream;

/// <summary>Registers one upstream OAuth provider the same way for every provider.</summary>
public static class OAuthProviderExtensions
{
    /// <summary>
    /// Register an OAuth provider under <paramref name="scheme"/> with the uniform baseline: tokens are saved, the scopes are
    /// merged, and the <c>wod:provider</c> claim names the scheme. Pair with <c>AddCookieAuthentication</c> for the sign-in cookie.
    /// </summary>
    /// <typeparam name="TOptions">The provider's options, such as <c>GitHubAuthenticationOptions</c>.</typeparam>
    /// <typeparam name="THandler">The provider's handler, such as <c>GitHubAuthenticationHandler</c>.</typeparam>
    /// <param name="auth">The authentication builder to extend.</param>
    /// <param name="scheme">The authentication scheme, also its display name.</param>
    /// <param name="clientId">The OAuth client id.</param>
    /// <param name="clientSecret">The OAuth client secret.</param>
    /// <param name="configure">Optional tweak of the provider options, run after the baseline.</param>
    /// <param name="scopes">Additional OAuth scopes to request.</param>
    public static AuthenticationBuilder AddOAuthProvider<TOptions, THandler>(
        this AuthenticationBuilder auth,
        string scheme,
        string clientId,
        string clientSecret,
        Action<TOptions>? configure = null,
        params string[] scopes)
        where TOptions : OAuthOptions, new()
        where THandler : OAuthHandler<TOptions>
    {
        ArgumentNullException.ThrowIfNull(auth);
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientSecret);

        return auth.AddOAuth<TOptions, THandler>(scheme, scheme, options =>
        {
            options.ClientId = clientId;
            options.ClientSecret = clientSecret;
            options.ApplyBaseline(scopes);
            configure?.Invoke(options);
            options.StampProvider();
        });
    }
}
