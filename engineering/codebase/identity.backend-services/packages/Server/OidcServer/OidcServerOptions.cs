using WoD.Sdk.Beta.Be.Identity.Keys;
using WoD.Sdk.Beta.Be.Identity.Signals;

namespace WoD.Sdk.Beta.Be.Identity.OidcServer;

/// <summary>Holds the OpenID Connect server's settings: issuer, sign-in path, token lifetimes, keys and the client registry.</summary>
/// <remarks>Set in code with <c>.AddOidcServer(o => …)</c> or in the host section <c>Identity:Server</c>, which is applied last.</remarks>
public sealed record OidcServerOptions
{
    /// <summary>The host configuration section.</summary>
    public const string SectionName = "Identity:Server";

    /// <summary>Gets or sets the issuer, such as <c>https://identity.example.com/</c>; null derives it from each request's host.</summary>
    /// <remarks>Set it on a deployed instance, so tokens never carry a host a proxy or a probe chose.</remarks>
    public Uri? Issuer { get; set; }

    /// <summary>Gets or sets where an authorization request without a session sends the person, with <c>returnUrl</c> appended. Default <c>/sign-in</c>.</summary>
    public string SignInPath { get; set; } = "/sign-in";

    /// <summary>Gets or sets how long an authorization code stays redeemable. Default 60 seconds.</summary>
    public TimeSpan AuthorizationCodeLifetime { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets or sets how long an access token stays valid. Default 10 minutes.</summary>
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Gets or sets how long an ID token stays valid. Default 5 minutes.</summary>
    public TimeSpan IdentityTokenLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets or sets the absolute lifetime of a refresh token chain whose grant names no sign-in session, counted from the
    /// sign-in; each use rotates the token without extending it. A chain under a session ends with the session
    /// (<c>Identity:Sessions</c>). Default 12 hours.
    /// </summary>
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromHours(12);

    /// <summary>
    /// Gets or sets how long a service token stays valid, from client credentials or token exchange; no refresh token goes
    /// with it, so the caller asks again. At most 10 minutes. Default 5 minutes.
    /// </summary>
    public TimeSpan ServiceTokenLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets or sets how long OpenIddict's tokens and authorizations are kept once they are used up, revoked or expired; the
    /// periodic prune removes them past it, and never a live one. Default 14 days.
    /// </summary>
    public TimeSpan StoreRetention { get; set; } = TimeSpan.FromDays(14);

    /// <summary>Gets or sets how often the prune runs; zero or less turns it off. Default 1 hour.</summary>
    public TimeSpan StorePruneInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Gets or sets where the signing and encryption certificates come from (<c>Identity:Server:Keys</c>).</summary>
    public ServerKeyOptions Keys { get; set; } = new();

    /// <summary>Gets or sets the registered clients, seeded at startup (<c>Identity:Server:Clients</c>).</summary>
    public List<OidcClientOptions> Clients { get; set; } = [];

    /// <summary>Gets or sets how revocation signals reach the services naming a signal URL (<c>Identity:Server:Signals</c>).</summary>
    public OidcSignalOptions Signals { get; set; } = new();

    /// <summary>Gets or sets the APIs service tokens may be issued for (<c>Identity:Server:Resources</c>).</summary>
    public List<OidcResourceOptions> Resources { get; set; } = [];
}
