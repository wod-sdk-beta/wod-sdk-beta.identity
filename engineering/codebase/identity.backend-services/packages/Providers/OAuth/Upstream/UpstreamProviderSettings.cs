namespace WoD.Sdk.Beta.Be.Identity.OAuth.Upstream;

/// <summary>One upstream provider's settings, bound from <c>Identity:Providers:{Name}</c>; a provider without a client id is not registered.</summary>
public sealed record UpstreamProviderSettings
{
    /// <summary>Gets the OAuth client id (Apple: the services id); empty leaves the provider unregistered.</summary>
    public string? ClientId { get; init; }

    /// <summary>Gets the OAuth client secret; a secret. Apple signs its own and takes none.</summary>
    public string? ClientSecret { get; init; }

    /// <summary>Gets the additional scopes to request, merged with the provider's own.</summary>
    public string[] Scopes { get; init; } = [];

    /// <summary>Gets the Apple developer team id; Apple only.</summary>
    public string? TeamId { get; init; }

    /// <summary>Gets the Apple sign-in key id; Apple only.</summary>
    public string? KeyId { get; init; }

    /// <summary>Gets the path to Apple's <c>.p8</c> private key file; Apple only.</summary>
    public string? PrivateKeyPath { get; init; }
}
