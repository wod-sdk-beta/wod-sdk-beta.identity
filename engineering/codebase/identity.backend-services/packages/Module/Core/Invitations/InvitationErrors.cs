using WoD.Sdk.Beta.Be.Foundation.Errors;

namespace WoD.Sdk.Beta.Be.Identity.Core.Invitations;

/// <summary>Turns refusals of invitations and memberships into coded API errors.</summary>
internal static class InvitationErrors
{
    /// <summary>
    /// The API error for <paramref name="refusal"/>, its code in the problem's <c>identityCode</c> extension and message key:
    /// <c>404</c> for an unknown link or member, <c>409</c> for a used, expired or withdrawn invitation and an existing member,
    /// <c>403</c> for an invitation naming another identifier or a caller who manages nothing, else <c>400</c>.
    /// </summary>
    /// <param name="refusal">The refused result.</param>
    public static AppError Of(IdentityResult refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        var hasError = refusal.Errors.Count > 0;
        var code = hasError ? refusal.Errors[0].Code : IdentityErrorCodeConstants.InvitationNotFound;
        var type = code switch
        {
            IdentityErrorCodeConstants.InvitationNotFound or IdentityErrorCodeConstants.UserNotMember or IdentityErrorCodeConstants.OrganizationNotFound => AppErrorType.NotFound,
            IdentityErrorCodeConstants.InvitationExpired or IdentityErrorCodeConstants.InvitationAccepted or IdentityErrorCodeConstants.InvitationRevoked
                or IdentityErrorCodeConstants.UserAlreadyMember => AppErrorType.Conflict,
            IdentityErrorCodeConstants.InvitationIdentifierMismatch or IdentityErrorCodeConstants.OrganizationManagerRequired => AppErrorType.Forbidden,
            _ => AppErrorType.Validation,
        };
        return IdentityErrors.Of(type, hasError ? refusal.Errors[0].Description : "The invitation link is not valid.", code);
    }
}
