namespace WoD.Sdk.Beta.Be.Identity.Core;

/// <summary>Holds the stable codes the identity slices return as <c>IdentityError.Code</c>; their ru and uz texts are <see cref="IdentityErrorTextConstants"/>.</summary>
public static class IdentityErrorCodeConstants
{
    /// <summary>The problem extension, and error metadata key, that carries a code on the HTTP mirror's service routes (notices, members, account deletion).</summary>
    public const string ProblemCodeKey = "identityCode";

    /// <summary>A user was created without a user name.</summary>
    public const string UserNameRequired = "UserNameRequired";

    /// <summary>Another account holds the normalized user name.</summary>
    public const string DuplicateUserName = "DuplicateUserName";

    /// <summary>Another account holds the normalized email.</summary>
    public const string DuplicateEmail = "DuplicateEmail";

    /// <summary>The password is shorter than the configured minimum.</summary>
    public const string PasswordTooShort = "PasswordTooShort";

    /// <summary>The password is longer than the configured maximum.</summary>
    public const string PasswordTooLong = "PasswordTooLong";

    /// <summary>The password lacks a required digit.</summary>
    public const string PasswordRequiresDigit = "PasswordRequiresDigit";

    /// <summary>The password lacks a required lowercase letter.</summary>
    public const string PasswordRequiresLower = "PasswordRequiresLower";

    /// <summary>The password lacks a required uppercase letter.</summary>
    public const string PasswordRequiresUpper = "PasswordRequiresUpper";

    /// <summary>The password lacks a required non-alphanumeric character.</summary>
    public const string PasswordRequiresNonAlphanumeric = "PasswordRequiresNonAlphanumeric";

    /// <summary>The password has fewer distinct characters than required.</summary>
    public const string PasswordRequiresUniqueChars = "PasswordRequiresUniqueChars";

    /// <summary>The password equals the account's user name or email.</summary>
    public const string PasswordMatchesAccount = "PasswordMatchesAccount";

    /// <summary>The password appears in a known breach corpus.</summary>
    public const string PasswordBreached = "PasswordBreached";

    /// <summary>The breach corpus could not be queried and the check fails closed.</summary>
    public const string PasswordBreachCheckUnavailable = "PasswordBreachCheckUnavailable";

    /// <summary>The supplied current password does not match.</summary>
    public const string PasswordMismatch = "PasswordMismatch";

    /// <summary>A password was added to an account that already has one.</summary>
    public const string UserAlreadyHasPassword = "UserAlreadyHasPassword";

    /// <summary>Too many passwords are being checked at once: the hash queue is full or the wait for a slot ran out; try again in a few seconds.</summary>
    public const string PasswordChecksBusy = "PasswordChecksBusy";

    /// <summary>A purpose token is malformed, expired, for another purpose or user, or voided by a stamp rotation.</summary>
    public const string InvalidToken = "InvalidToken";

    /// <summary>The account is locked out.</summary>
    public const string LockedOut = "LockedOut";

    /// <summary>Lockout is disabled for the account.</summary>
    public const string LockoutNotEnabled = "LockoutNotEnabled";

    /// <summary>Another role holds the normalized role name.</summary>
    public const string DuplicateRoleName = "DuplicateRoleName";

    /// <summary>A role was created without a name.</summary>
    public const string RoleNameRequired = "RoleNameRequired";

    /// <summary>No role carries the requested name.</summary>
    public const string RoleNotFound = "RoleNotFound";

    /// <summary>The user already holds the role.</summary>
    public const string UserAlreadyInRole = "UserAlreadyInRole";

    /// <summary>The user does not hold the role.</summary>
    public const string UserNotInRole = "UserNotInRole";

    /// <summary>The external account already belongs to an account.</summary>
    public const string ExternalAccountAlreadyLinked = "ExternalAccountAlreadyLinked";

    /// <summary>The authenticator code does not verify against the user's key.</summary>
    public const string InvalidAuthenticatorCode = "InvalidAuthenticatorCode";

    /// <summary>The action needs a current authenticator or recovery code, or a session signed in moments ago.</summary>
    public const string ReauthenticationRequired = "ReauthenticationRequired";

    /// <summary>The phone number already belongs to another account.</summary>
    public const string DuplicatePhone = "DuplicatePhone";

    /// <summary>The recovery code is unknown or already redeemed.</summary>
    public const string InvalidRecoveryCode = "InvalidRecoveryCode";

    /// <summary>A one-time code sent to the phone does not verify.</summary>
    public const string InvalidPhoneCode = "InvalidPhoneCode";

    /// <summary>The identifier (user name or email) or password is wrong, or the account does not exist.</summary>
    public const string SignInFailed = "SignInFailed";

    /// <summary>The credentials were right but sign-in is refused, where neither <see cref="EmailConfirmationRequired"/> nor <see cref="PhoneConfirmationRequired"/> names why.</summary>
    public const string SignInNotAllowed = "SignInNotAllowed";

    /// <summary>The credentials were right but the email is not confirmed yet, while sign-in requires it; a new confirmation email can help.</summary>
    public const string EmailConfirmationRequired = "EmailConfirmationRequired";

    /// <summary>The credentials were right but the phone number is not confirmed yet, while sign-in requires it.</summary>
    public const string PhoneConfirmationRequired = "PhoneConfirmationRequired";

    /// <summary>The email address is malformed or longer than 320 characters.</summary>
    public const string InvalidEmail = "InvalidEmail";

    /// <summary>The user name is longer than 256 characters.</summary>
    public const string InvalidUserName = "InvalidUserName";

    /// <summary>The instance takes no self sign-up: an admin adds every account.</summary>
    public const string SignUpClosed = "SignUpClosed";

    /// <summary>The password was right; the request must repeat with a second-factor code.</summary>
    public const string TwoFactorRequired = "TwoFactorRequired";

    /// <summary>The refresh token is unknown, spent, expired or revoked.</summary>
    public const string InvalidRefreshToken = "InvalidRefreshToken";

    /// <summary>Two-factor was enabled before an authenticator key was verified.</summary>
    public const string AuthenticatorNotConfigured = "AuthenticatorNotConfigured";

    /// <summary>The two-factor method is not configured, or the account has no confirmed address for it.</summary>
    public const string TwoFactorMethodUnavailable = "TwoFactorMethodUnavailable";

    /// <summary>The delivered two-factor code is wrong, spent or expired.</summary>
    public const string InvalidTwoFactorCode = "InvalidTwoFactorCode";

    /// <summary>The email sign-in link or code is wrong, spent or expired.</summary>
    public const string InvalidEmailSignIn = "InvalidEmailSignIn";

    /// <summary>The passkey ceremony failed: expired state, a foreign or reused credential, or a signature that does not verify.</summary>
    public const string InvalidPasskey = "InvalidPasskey";

    /// <summary>An organization was given an empty or over-long name.</summary>
    public const string OrganizationNameRequired = "OrganizationNameRequired";

    /// <summary>An organization handle is empty, too long, or not lowercase kebab-case.</summary>
    public const string InvalidOrganizationSlug = "InvalidOrganizationSlug";

    /// <summary>Another organization holds the handle.</summary>
    public const string DuplicateOrganizationSlug = "DuplicateOrganizationSlug";

    /// <summary>Another organization holds the id a console creation asked to keep.</summary>
    public const string DuplicateOrganizationId = "DuplicateOrganizationId";

    /// <summary>The role is not one the organizations slice is configured with.</summary>
    public const string UnknownOrganizationRole = "UnknownOrganizationRole";

    /// <summary>The user is already a member of the organization.</summary>
    public const string UserAlreadyMember = "UserAlreadyMember";

    /// <summary>The user is not a member of the organization.</summary>
    public const string UserNotMember = "UserNotMember";

    /// <summary>No organization has the id.</summary>
    public const string OrganizationNotFound = "OrganizationNotFound";

    /// <summary>Only an owner or admin of the organization manages its members and invitations.</summary>
    public const string OrganizationManagerRequired = "OrganizationManagerRequired";

    /// <summary>No invitation matches the link's token.</summary>
    public const string InvitationNotFound = "InvitationNotFound";

    /// <summary>The invitation is past its end.</summary>
    public const string InvitationExpired = "InvitationExpired";

    /// <summary>The invitation was already redeemed.</summary>
    public const string InvitationAccepted = "InvitationAccepted";

    /// <summary>An owner or admin withdrew the invitation.</summary>
    public const string InvitationRevoked = "InvitationRevoked";

    /// <summary>The invitation names another phone number or email than the one signing up.</summary>
    public const string InvitationIdentifierMismatch = "InvitationIdentifierMismatch";

    /// <summary>The invitation names neither a valid phone number nor a valid email where one was given.</summary>
    public const string InvalidInvitationIdentifier = "InvalidInvitationIdentifier";

    /// <summary>The route's sign-in method or channel is off on this instance (<c>Identity:Methods</c>).</summary>
    public const string SignInMethodOff = "SignInMethodOff";

    /// <summary>The role is not one of the instance role catalog.</summary>
    public const string UnknownInstanceRole = "UnknownInstanceRole";

    /// <summary>The sign-up asks for a name (<c>Identity:SignUp:Profile:DisplayName</c> <c>Required</c>) and none was given.</summary>
    public const string DisplayNameRequired = "DisplayNameRequired";

    /// <summary>The name is longer than 120 characters.</summary>
    public const string DisplayNameTooLong = "DisplayNameTooLong";

    /// <summary>The sign-up asks for a picture (<c>Identity:SignUp:Profile:Picture</c> <c>Required</c>) and none was given.</summary>
    public const string PictureRequired = "PictureRequired";

    /// <summary>The picture is empty or larger than <c>Identity:ProfilePictures:MaxUploadBytes</c>.</summary>
    public const string PictureTooLarge = "PictureTooLarge";

    /// <summary>The picture is not one of the accepted types, judged by its leading bytes: JPEG, PNG or WebP by default.</summary>
    public const string PictureUnsupportedType = "PictureUnsupportedType";

    /// <summary>A side of the picture is shorter than <c>Identity:ProfilePictures:MinDimension</c>.</summary>
    public const string PictureTooSmall = "PictureTooSmall";

    /// <summary>A side of the picture is longer than <c>Identity:ProfilePictures:MaxDimension</c>.</summary>
    public const string PictureTooBig = "PictureTooBig";

    /// <summary>The picture starts like an accepted type but does not decode.</summary>
    public const string PictureUnreadable = "PictureUnreadable";

    /// <summary>No invitation sign-up is bound to this browser, or it is gone.</summary>
    public const string SignUpVerificationNotFound = "SignUpVerificationNotFound";

    /// <summary>The verified phone number is outside the instance's allowed countries.</summary>
    public const string PhoneCountryNotAllowed = "PhoneCountryNotAllowed";

    /// <summary>No Telegram account change of the person's confirmed phone number is waiting for approval.</summary>
    public const string TelegramChangeNotFound = "TelegramChangeNotFound";

    /// <summary>The signed-in person's account no longer exists: the cookie or token still verifies but names no live account, so the client should sign out.</summary>
    public const string AccountNotFound = "AccountNotFound";

    /// <summary>The service account deletion found no such person for the caller's product: the person never authorized one of its clients, or does not exist.</summary>
    public const string PersonNotFound = "PersonNotFound";

    /// <summary>The service account deletion refused a person who holds an organization role or a console permission.</summary>
    public const string PersonHoldsAccess = "PersonHoldsAccess";
}
