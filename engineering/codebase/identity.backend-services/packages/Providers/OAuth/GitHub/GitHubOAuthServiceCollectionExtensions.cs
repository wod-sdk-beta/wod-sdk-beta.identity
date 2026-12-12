using AspNet.Security.OAuth.GitHub;
using Microsoft.AspNetCore.Authentication;
using WoD.Sdk.Beta.Be.Identity.OAuth.Upstream;

namespace WoD.Sdk.Beta.Be.Identity.OAuth.GitHub;

/// <summary>GitHub OAuth provider.</summary>
public static class GitHubOAuthServiceCollectionExtensions
{
    /// <summary>Register GitHub as an OAuth provider under its default scheme. Pair with <c>AddCookieAuthentication</c> for the sign-in cookie.</summary>
    /// <param name="auth">The authentication builder to extend.</param>
    /// <param name="clientId">The OAuth client id.</param>
    /// <param name="clientSecret">The OAuth client secret.</param>
    /// <param name="configure">Optional tweak of the provider options.</param>
    /// <param name="scopes">Additional OAuth scopes to request.</param>
    public static AuthenticationBuilder AddGitHubAuthentication(this AuthenticationBuilder auth, string clientId, string clientSecret, Action<GitHubAuthenticationOptions>? configure = null, params string[] scopes)
        => auth.AddOAuthProvider<GitHubAuthenticationOptions, GitHubAuthenticationHandler>(GitHubAuthenticationDefaults.AuthenticationScheme, clientId, clientSecret, configure, scopes);
}
