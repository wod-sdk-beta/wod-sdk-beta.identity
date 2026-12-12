using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;
using WoD.Sdk.Beta.Be.Identity.OAuth.Apple;
using WoD.Sdk.Beta.Be.Identity.OAuth.GitHub;
using WoD.Sdk.Beta.Be.Identity.OAuth.Google;
using WoD.Sdk.Beta.Be.Identity.OAuth.Microsoft;

namespace WoD.Sdk.Beta.Be.Identity.OAuth.Upstream;

/// <summary>Registers the upstream providers a host's configuration names.</summary>
public static class UpstreamProviderExtensions
{
    /// <summary>The settings section the providers bind from: one child per provider name.</summary>
    public const string DefaultSection = "Identity:Providers";

    /// <summary>The provider names <see cref="AddUpstreamProviders"/> knows, as the section's child keys.</summary>
    public static IReadOnlyList<string> KnownProviders { get; } = ["Apple", "GitHub", "Google", "Microsoft"];

    /// <summary>
    /// Registers each provider under <paramref name="section"/> that has a <c>ClientId</c>: <c>GitHub</c>, <c>Google</c> and
    /// <c>Microsoft</c> also need a <c>ClientSecret</c>, <c>Apple</c> a <c>TeamId</c>, <c>KeyId</c> and <c>PrivateKeyPath</c>.
    /// A provider with no client id registers nothing, so one settings file serves every environment.
    /// </summary>
    /// <param name="auth">The authentication builder to extend.</param>
    /// <param name="configuration">The configuration holding the section.</param>
    /// <param name="section">The section whose children are provider names.</param>
    /// <exception cref="InvalidOperationException">A provider is configured without a required key, or its name is not known.</exception>
    public static AuthenticationBuilder AddUpstreamProviders(this AuthenticationBuilder auth, IConfiguration configuration, string section = DefaultSection)
    {
        ArgumentNullException.ThrowIfNull(auth);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(section);

        foreach (var child in configuration.GetSection(section).GetChildren())
        {
            var settings = child.Get<UpstreamProviderSettings>() ?? new UpstreamProviderSettings();
            if (string.IsNullOrWhiteSpace(settings.ClientId))
                continue;

            switch (KnownProviders.FirstOrDefault(name => string.Equals(name, child.Key, StringComparison.OrdinalIgnoreCase)))
            {
                case "Apple":
                    auth.AddAppleAuthentication(settings.ClientId, Require(child, settings.TeamId, nameof(settings.TeamId)),
                        Require(child, settings.KeyId, nameof(settings.KeyId)), Require(child, settings.PrivateKeyPath, nameof(settings.PrivateKeyPath)),
                        scopes: settings.Scopes);
                    break;
                case "GitHub":
                    auth.AddGitHubAuthentication(settings.ClientId, Require(child, settings.ClientSecret, nameof(settings.ClientSecret)), scopes: settings.Scopes);
                    break;
                case "Google":
                    auth.AddGoogleAuthentication(settings.ClientId, Require(child, settings.ClientSecret, nameof(settings.ClientSecret)), scopes: settings.Scopes);
                    break;
                case "Microsoft":
                    auth.AddMicrosoftAuthentication(settings.ClientId, Require(child, settings.ClientSecret, nameof(settings.ClientSecret)), scopes: settings.Scopes);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"{child.Path}:ClientId names the provider '{child.Key}', which is not supported. Known providers: {string.Join(", ", KnownProviders)}.");
            }
        }

        return auth;
    }

    private static string Require(IConfigurationSection provider, string? value, string key)
        => !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"{provider.Path}:{key} is required when {provider.Path}:ClientId is set.");
}
