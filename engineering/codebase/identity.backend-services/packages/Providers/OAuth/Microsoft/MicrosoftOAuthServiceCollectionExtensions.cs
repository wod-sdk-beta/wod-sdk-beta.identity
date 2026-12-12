using Microsoft.AspNetCore.Authentication.MicrosoftAccount;
using Microsoft.AspNetCore.Authentication;
using WoD.Sdk.Beta.Be.Identity.OAuth.Upstream;

namespace WoD.Sdk.Beta.Be.Identity.OAuth.Microsoft;

/// <summary>Microsoft Account / Entra ID OAuth provider.</summary>
public static class MicrosoftOAuthServiceCollectionExtensions
{
    /// <summary>Register Microsoft Account / Entra ID as an OAuth provider under its default scheme. Pair with <c>AddCookieAuthentication</c> for the sign-in cookie.</summary>
    /// <param name="auth">The authentication builder to extend.</param>
    /// <param name="clientId">The OAuth client id.</param>
    /// <param name="clientSecret">The OAuth client secret.</param>
    /// <param name="configure">Optional tweak of the provider options.</param>
    /// <param name="scopes">Additional OAuth scopes to request.</param>
    public static AuthenticationBuilder AddMicrosoftAuthentication(this AuthenticationBuilder auth, string clientId, string clientSecret, Action<MicrosoftAccountOptions>? configure = null, params string[] scopes)
        => auth.AddOAuthProvider<MicrosoftAccountOptions, MicrosoftAccountHandler>(MicrosoftAccountDefaults.AuthenticationScheme, clientId, clientSecret, configure, scopes);
}
