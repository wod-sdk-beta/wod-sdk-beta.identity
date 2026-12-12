using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;

namespace WoD.Sdk.Beta.Be.Identity.OidcServer;

/// <summary>
/// Removes OpenIddict's used-up tokens and authorizations once they are older than <see cref="OidcServerOptions.StoreRetention"/>:
/// each sign-in writes an authorization and each refresh a token, and nothing else ever deletes them. OpenIddict keeps a live
/// token and a live authorization, so only revoked, redeemed, expired and orphaned rows go.
/// </summary>
/// <param name="tokens">OpenIddict's token manager.</param>
/// <param name="authorizations">OpenIddict's authorization manager.</param>
/// <param name="options">The retention.</param>
/// <param name="time">The clock the threshold is read from.</param>
/// <param name="logger">Receives each pass's counts.</param>
internal sealed partial class OidcStorePruner(
    IOpenIddictTokenManager tokens,
    IOpenIddictAuthorizationManager authorizations,
    IOptions<OidcServerOptions> options,
    TimeProvider time,
    ILogger<OidcStorePruner> logger)
{
    /// <summary>The periodic job's name.</summary>
    public const string JobName = "identity-oidc-prune";

    /// <summary>Prune the tokens first, so an authorization with no token left goes in the same pass.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task PruneAsync(CancellationToken cancellationToken)
    {
        var threshold = time.GetUtcNow() - options.Value.StoreRetention;
        var prunedTokens = await tokens.PruneAsync(threshold, cancellationToken);
        var prunedAuthorizations = await authorizations.PruneAsync(threshold, cancellationToken);
        if (prunedTokens > 0 || prunedAuthorizations > 0)
            LogPruned(logger, prunedTokens, prunedAuthorizations, threshold);
    }

    [LoggerMessage(EventId = 7204, Level = LogLevel.Information, Message = "OIDC store prune removed {Tokens} token(s) and {Authorizations} authorization(s) created before {Threshold:u}")]
    private static partial void LogPruned(ILogger logger, long tokens, long authorizations, DateTimeOffset threshold);
}
