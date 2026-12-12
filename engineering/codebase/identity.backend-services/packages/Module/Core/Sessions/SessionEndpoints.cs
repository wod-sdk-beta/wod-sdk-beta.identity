using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.RefreshTokens;
using WoD.Sdk.Beta.Be.Identity.Core.TrustedContacts;
using WoD.Sdk.Beta.Be.Web.Contracts;

namespace WoD.Sdk.Beta.Be.Identity.Core.Sessions;

// The Auth package has a CurrentUser namespace, which an imported type would lose to.
using CurrentUser = WoD.Sdk.Beta.Be.Identity.Core.Endpoints.CurrentUser;

/// <summary>The session routes of the account API: list, revoke one, revoke all.</summary>
internal static class SessionEndpoints
{
    /// <summary>Maps <c>manage/sessions</c> (list, revoke one, revoke all) onto <paramref name="endpoints"/>.</summary>
    /// <param name="endpoints">The route builder or group.</param>
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/manage/sessions", ListAsync).RequireAuthorization();
        endpoints.MapDelete("/manage/sessions/{id:guid}", RevokeAsync).RequireAuthorization();
        endpoints.MapDelete("/manage/sessions", RevokeAllAsync).RequireAuthorization();
    }

    private static async Task<IResult> ListAsync(
        CurrentUser current,
        [FromServices] UserSessionService sessions,
        [FromServices] UserAccountService accounts,
        CancellationToken cancellationToken)
    {
        var listed = await sessions.ListAsync(current.User, cancellationToken);
        var contactNames = new Dictionary<Guid, string?>();
        foreach (var contactId in listed.Select(session => session.TrustedContactUserId).OfType<Guid>().Distinct())
        {
            var contact = await accounts.FindByIdAsync(contactId, cancellationToken);
            contactNames[contactId] = contact is null ? null : TrustedContactService.NameOf(contact);
        }

        return Results.Ok(ApiResponse<IReadOnlyList<SessionDto>>.Ok([.. listed.Select(session => new SessionDto
        {
            Id = session.Id,
            CreatedAt = session.CreatedAt,
            LastSeenAt = session.LastSeenAt,
            ExpiresAt = session.ExpiresAt,
            AuthenticationMethods = session.AuthenticationMethods,
            IpMasked = session.IpMasked,
            UserAgent = session.UserAgent,
            IsCurrent = session.Id == current.SessionId,
            TrustedContactDisplayName = session.TrustedContactUserId is { } contactId ? contactNames.GetValueOrDefault(contactId) : null,
        })]));
    }

    private static async Task<IResult> RevokeAsync(
        Guid id,
        CurrentUser current,
        [FromServices] UserSessionService sessions,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!await sessions.RevokeAsync(current.User.Id, id, cancellationToken: cancellationToken))
            throw AppErrorFactory.NotFound("The account has no such live session.").ToException();

        if (current.SessionId == id)
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        return Results.NoContent();
    }

    private static async Task<IResult> RevokeAllAsync(
        bool? keepCurrent,
        CurrentUser current,
        [FromServices] UserSessionService sessions,
        [FromServices] RefreshTokenService? refreshTokens,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        await sessions.RevokeAllAsync(current.User, keepCurrent == true ? current.SessionId : null, cancellationToken);

        // Bearer sign-ins have no session row: their refresh-token families end here too.
        if (refreshTokens is not null)
            await refreshTokens.RevokeAllAsync(current.User, cancellationToken);

        if (current.SessionId is not null && keepCurrent != true)
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        return Results.NoContent();
    }
}
