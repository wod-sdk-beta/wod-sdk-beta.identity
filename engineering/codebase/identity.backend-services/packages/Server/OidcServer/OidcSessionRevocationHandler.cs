using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using OpenIddict.Abstractions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Sessions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace WoD.Sdk.Beta.Be.Identity.OidcServer;

/// <summary>
/// Ties OIDC grants to the sign-in session they came from, and ends them with it: each authorization request creates an
/// ad-hoc authorization whose <see cref="SessionProperty"/> names the session, and revoking the session revokes those
/// authorizations and every token issued under them, refresh chains included. The lookup reads the session id from an
/// indexed expression over the authorization's properties, so it costs the same however many grants the person has had.
/// </summary>
/// <param name="authorizations">OpenIddict's authorization manager.</param>
/// <param name="tokens">OpenIddict's token manager.</param>
/// <param name="context">The identity database, for the lookup by session.</param>
internal sealed class OidcSessionRevocationHandler(IOpenIddictAuthorizationManager authorizations, IOpenIddictTokenManager tokens, IdentityDbContext context) : ISessionRevocationHandler
{
    /// <summary>The authorization property holding the session id.</summary>
    public const string SessionProperty = SessionClaimTypeConstants.SessionId;

    /// <summary>The expression the lookup reads, spelled as the index of migration 015 spells it; a unit test holds its key equal to <see cref="SessionProperty"/>.</summary>
    internal const string SessionExpression = "((properties::jsonb) ->> 'sid')";

    /// <summary>
    /// Create the authorization the tokens of one authorization request hang off, naming <paramref name="sessionId"/>,
    /// and attach it to <paramref name="principal"/>, so OpenIddict stores the tokens under it.
    /// </summary>
    /// <param name="authorizations">OpenIddict's authorization manager.</param>
    /// <param name="applicationId">The client's application id.</param>
    /// <param name="subject">The person's id, as <c>sub</c>.</param>
    /// <param name="sessionId">The sign-in session.</param>
    /// <param name="principal">The principal the tokens are issued for, carrying the granted scopes.</param>
    /// <param name="now">The creation instant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task AttachAsync(
        IOpenIddictAuthorizationManager authorizations,
        string applicationId,
        string subject,
        Guid sessionId,
        ClaimsPrincipal principal,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var descriptor = new OpenIddictAuthorizationDescriptor
        {
            ApplicationId = applicationId,
            CreationDate = now,
            Principal = principal,
            Status = Statuses.Valid,
            Subject = subject,
            Type = AuthorizationTypes.AdHoc,
        };
        descriptor.Scopes.UnionWith(principal.GetScopes());
        descriptor.Properties[SessionProperty] = JsonSerializer.SerializeToElement(sessionId.ToString("D", CultureInfo.InvariantCulture));

        var authorization = await authorizations.CreateAsync(descriptor, cancellationToken);
        principal.SetAuthorizationId(await authorizations.GetIdAsync(authorization, cancellationToken));
    }

    /// <inheritdoc />
    public async Task HandleAsync(IReadOnlyList<IdentitySessionEntity> sessions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        foreach (var person in sessions.GroupBy(session => session.UserId))
            await RevokeAsync(person.Key.ToString("D", CultureInfo.InvariantCulture), person.Select(session => session.Id), cancellationToken);
    }

    /// <summary>
    /// Revoke the authorizations that name one of <paramref name="sessionIds"/> and every token issued under them, and nothing
    /// else of <paramref name="subject"/>: the person's grants of other sessions, such as the same app on a phone, stay.
    /// </summary>
    /// <param name="subject">The person's id, as <c>sub</c>.</param>
    /// <param name="sessionIds">The ended sign-in sessions.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task RevokeAsync(string subject, IEnumerable<Guid> sessionIds, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(subject);
        var ended = sessionIds.Select(id => id.ToString("D", CultureInfo.InvariantCulture)).Distinct(StringComparer.Ordinal).ToArray();
        if (ended.Length == 0)
            return;

        // Read the ids first: the reader holds the connection the revocations need. The expression matches the index of migration 015.
        var entity = context.Model.FindEntityType(typeof(IdentityOidcAuthorizationEntity))!;
        var table = context.GetService<ISqlGenerationHelper>().DelimitIdentifier(entity.GetTableName()!, entity.GetSchema());
#pragma warning disable EF1002 // The table name comes from the model; every value is a parameter.
        var authorizationIds = await context.Database
            .SqlQueryRaw<Guid>($"SELECT id AS \"Value\" FROM {table} WHERE subject = {{0}} AND {SessionExpression} = ANY({{1}})", subject, ended)
            .ToListAsync(cancellationToken);
#pragma warning restore EF1002

        foreach (var id in authorizationIds.Select(id => id.ToString("D", CultureInfo.InvariantCulture)))
        {
            if (await authorizations.FindByIdAsync(id, cancellationToken) is { } authorization)
                await authorizations.TryRevokeAsync(authorization, cancellationToken);

            await tokens.RevokeByAuthorizationIdAsync(id, cancellationToken);
        }
    }
}
