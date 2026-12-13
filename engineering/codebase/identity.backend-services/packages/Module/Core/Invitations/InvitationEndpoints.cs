using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.TrustedContacts;
using WoD.Sdk.Beta.Be.Web.Contracts;

namespace WoD.Sdk.Beta.Be.Identity.Core.Invitations;

// The Auth package has a CurrentUser namespace, which an imported type would lose to.
using CurrentUser = WoD.Sdk.Beta.Be.Identity.Core.Endpoints.CurrentUser;

/// <summary>The invitation routes of the account API: the public preview of a link and its acceptance by a signed-in person.</summary>
internal static class InvitationEndpoints
{
    /// <summary>
    /// Maps <c>GET invitations/{token}</c>, the public preview of an invitation link (<c>404</c> when it names none), and
    /// <c>POST invitations/{token}/accept</c>, which adds the signed-in person to its organization with its role; they stay
    /// signed in, and their next token carries it.
    /// </summary>
    /// <param name="endpoints">The route builder or group.</param>
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/invitations/{token}", PreviewAsync);
        endpoints.MapPost("/invitations/{token}/accept", AcceptAsync).RequireAuthorization();
    }

    /// <summary>
    /// The pending invitation <paramref name="token"/> names, checked against the identifier signing up; null without a token.
    /// A token naming none, or an invitation that is not pending or names another identifier, is refused.
    /// </summary>
    /// <param name="invitations">The invitation service; null when the slice is not registered, which refuses any token.</param>
    /// <param name="token">The invitation's token.</param>
    /// <param name="email">The email signing up, if any.</param>
    /// <param name="phoneNumber">The normalized phone number signing up, if any.</param>
    /// <param name="cancellationToken">The request's cancellation token.</param>
    internal static async Task<IdentityInvitationEntity?> InvitationOfAsync(InvitationService? invitations, string? token, string? email, string? phoneNumber, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;

        if (invitations is null)
            throw InvitationErrors.Of(InvitationService.NotFound()).ToException();

        var lookup = await invitations.FindAsync(token, cancellationToken)
            ?? throw InvitationErrors.Of(InvitationService.NotFound()).ToException();
        var check = invitations.Check(lookup.Invitation, email, phoneNumber);
        return check.IsSuccess ? lookup.Invitation : throw InvitationErrors.Of(check).ToException();
    }

    private static async Task<IResult> PreviewAsync(
        string token,
        [FromServices] InvitationService invitations,
        [FromServices] UserAccountService accounts,
        [FromServices] TrustedContactService? trusted,
        CancellationToken cancellationToken)
    {
        var lookup = await invitations.FindAsync(token, cancellationToken)
            ?? throw InvitationErrors.Of(InvitationService.NotFound()).ToException();
        var invitation = lookup.Invitation;
        return Results.Ok(ApiResponse<InvitationPreviewDto>.Ok(new InvitationPreviewDto
        {
            OrganizationName = lookup.Organization.Name,
            Role = invitation.Role,
            Status = lookup.Status.ToString().ToLowerInvariant(),
            PhoneNumberHint = PersonalDataMasks.MaskSubject(invitation.PhoneNumber),
            EmailHint = PersonalDataMasks.MaskSubject(invitation.Email),
            ExpiresAt = invitation.ExpiresAt,
            TrustedContactHint = await TrustedContactHintAsync(accounts, trusted, invitation, cancellationToken),
        }));
    }

    /// <summary>The invitation's trusted contact, masked, while trusted contacts are on; null otherwise.</summary>
    private static async Task<string?> TrustedContactHintAsync(UserAccountService accounts, TrustedContactService? trusted, IdentityInvitationEntity invitation, CancellationToken cancellationToken)
    {
        if (invitation.TrustedContactUserId is not { } contactId || trusted is not { IsEnabled: true })
            return null;

        var contact = await accounts.FindByIdAsync(contactId, cancellationToken);
        return contact is null
            ? null
            : PersonalDataMasks.MaskName(contact.DisplayName) ?? PersonalDataMasks.MaskSubject(contact.IsPhoneNumberConfirmed ? contact.PhoneNumber : null);
    }

    private static async Task<IResult> AcceptAsync(
        string token,
        CurrentUser current,
        [FromServices] InvitationService invitations,
        CancellationToken cancellationToken)
    {
        var lookup = await invitations.FindAsync(token, cancellationToken)
            ?? throw InvitationErrors.Of(InvitationService.NotFound()).ToException();
        var redeemed = await invitations.RedeemAsync(lookup.Invitation, current.User, cancellationToken);
        if (!redeemed.IsSuccess)
            throw InvitationErrors.Of(redeemed).ToException();

        return Results.NoContent();
    }
}
