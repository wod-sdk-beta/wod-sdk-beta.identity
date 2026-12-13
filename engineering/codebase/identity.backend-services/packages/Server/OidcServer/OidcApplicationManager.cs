using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Core;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace WoD.Sdk.Beta.Be.Identity.OidcServer;

/// <summary>
/// OpenIddict's application manager with a secret overlap: a client's secret is valid when it matches the stored hash, or
/// while the application property <see cref="OidcClientProfile.PreviousSecretProperty"/> holds one, that hash too. The seeder
/// writes the property from <see cref="OidcClientOptions.PreviousClientSecret"/> and drops it when the setting goes, so apps
/// still on the old secret keep working through a rolling deploy.
/// </summary>
/// <remarks>
/// The previous secret is kept as a hash only and compared by OpenIddict's own comparison (a fixed-time compare of the derived
/// key), never as a string; nothing here logs it or its hash.
/// </remarks>
/// <typeparam name="TApplication">The application entity.</typeparam>
internal sealed class OidcApplicationManager<TApplication>(
    IOpenIddictApplicationCache<TApplication> cache,
    ILogger<OpenIddictApplicationManager<TApplication>> logger,
    IOptionsMonitor<OpenIddictCoreOptions> options,
    IOpenIddictApplicationStore<TApplication> store)
    : OpenIddictApplicationManager<TApplication>(cache, logger, options, store)
    where TApplication : class
{
    /// <inheritdoc />
    public override async ValueTask<bool> ValidateClientSecretAsync(TApplication application, string secret, CancellationToken cancellationToken = default)
    {
        if (await base.ValidateClientSecretAsync(application, secret, cancellationToken))
            return true;

        return !await HasClientTypeAsync(application, ClientTypes.Public, cancellationToken)
            && await ReadPreviousHashAsync(application, cancellationToken) is { } previousHash
            && await ValidateClientSecretAsync(secret: secret, comparand: previousHash, cancellationToken);
    }

    /// <summary>Whether <paramref name="secret"/> matches the current secret alone, which the seeder asks to tell a changed secret from an unchanged one.</summary>
    /// <param name="application">The application entity.</param>
    /// <param name="secret">The secret to check.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    internal async ValueTask<bool> ValidateCurrentSecretAsync(object application, string secret, CancellationToken cancellationToken)
        => await base.ValidateClientSecretAsync((TApplication)application, secret, cancellationToken);

    /// <summary>Hash <paramref name="secret"/> the way a client secret is stored.</summary>
    /// <param name="secret">The secret.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    internal ValueTask<string> HashSecretAsync(string secret, CancellationToken cancellationToken)
        => ObfuscateClientSecretAsync(secret, cancellationToken);

    /// <summary>Whether <paramref name="secret"/> is the one <paramref name="hash"/> was made from, in fixed time.</summary>
    /// <param name="secret">The secret.</param>
    /// <param name="hash">The stored hash.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    internal ValueTask<bool> MatchesHashAsync(string secret, string hash, CancellationToken cancellationToken)
        => ValidateClientSecretAsync(secret: secret, comparand: hash, cancellationToken);

    private async ValueTask<string?> ReadPreviousHashAsync(TApplication application, CancellationToken cancellationToken)
    {
        var properties = await GetPropertiesAsync(application, cancellationToken);
        return properties.TryGetValue(OidcClientProfile.PreviousSecretProperty, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } hash
            ? hash
            : null;
    }
}
