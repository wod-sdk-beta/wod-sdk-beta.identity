/**
 * Mirrors every code of the service's account API: its `IdentityErrorCodeConstants` and the codes declared beside their
 * endpoints (password change, phone sign-in, trusted contacts, bearer sign-in): the code a refused call carries in its problem's `identityCode` extension, beside the
 * message. `tests/ErrorCodeMirror.test.ts` reads every `*ErrorCodeConstants.cs` of the service and fails when one gains a
 * code this object lacks.
 */
export const IdentityErrorCodeConstants = {
  /** The credentials were right but the email is not confirmed yet; a confirmation email can go out again. */
  emailConfirmationRequired: 'EmailConfirmationRequired',
  /** The credentials were right but the phone number is not confirmed yet. */
  phoneConfirmationRequired: 'PhoneConfirmationRequired',
  /** The credentials were right but the account may not sign in yet, for a reason other than a confirmation. */
  signInNotAllowed: 'SignInNotAllowed',
  /** The first factor was right; a second-factor code or a recovery code completes the sign-in. */
  twoFactorRequired: 'TwoFactorRequired',
  /**
   * `403` of a sensitive account change: it needs proof the call did not carry, a current authenticator code or a recovery
   * code, or, for an account with no password and no second factor, a session signed in moments ago.
   */
  reauthenticationRequired: 'ReauthenticationRequired',
  /** `403`: the password is missing or wrong; the wrong try counted toward the lockout. */
  passwordMismatch: 'PasswordMismatch',
  /** `403`: the authenticator code is wrong or its time step was already used. */
  invalidAuthenticatorCode: 'InvalidAuthenticatorCode',
  /** `403`: the recovery code is wrong or already spent. */
  invalidRecoveryCode: 'InvalidRecoveryCode',
  /** `429`: too many wrong proofs; the account is locked out for a while. */
  lockedOut: 'LockedOut',
  /** `404`: no organization has the id, or the signed-in person is outside it. */
  organizationNotFound: 'OrganizationNotFound',
  /** `403`: only an owner or admin of the organization manages its members and invitations. */
  organizationManagerRequired: 'OrganizationManagerRequired',
  /** `404`: the person is not a member of the organization. */
  userNotMember: 'UserNotMember',
  /** `400`: the role is not one of the organization roles. */
  unknownOrganizationRole: 'UnknownOrganizationRole',
  /** `404`: no invitation of the organization has the id, or it was already used or withdrawn. */
  invitationNotFound: 'InvitationNotFound',
  /** `400`: the invitation names neither a valid phone number nor a valid email where one was given. */
  invalidInvitationIdentifier: 'InvalidInvitationIdentifier',
  /** `409`, or an invitation sign-up's `failureCode`: the invitation is past its end. */
  invitationExpired: 'InvitationExpired',
  /** `409`, or an invitation sign-up's `failureCode`: the invitation was already redeemed. */
  invitationAccepted: 'InvitationAccepted',
  /** `409`, or an invitation sign-up's `failureCode`: an owner or admin withdrew the invitation. */
  invitationRevoked: 'InvitationRevoked',
  /** An invitation sign-up's `failureCode`: the invitation names another phone number than the one shared. */
  invitationIdentifierMismatch: 'InvitationIdentifierMismatch',
  /** `400`: the sign-up asks for a name and none was given. */
  displayNameRequired: 'DisplayNameRequired',
  /** `400`: the name is longer than the service keeps. */
  displayNameTooLong: 'DisplayNameTooLong',
  /** `400`: the sign-up asks for a picture and none was given. */
  pictureRequired: 'PictureRequired',
  /** `400`: the picture is empty or larger than `pictureRules.maxBytes`. */
  pictureTooLarge: 'PictureTooLarge',
  /** `400`: the picture is not one of `pictureRules.acceptedTypes`, judged by its leading bytes. */
  pictureUnsupportedType: 'PictureUnsupportedType',
  /** `400`: a side of the picture is shorter than `pictureRules.minDimension`. */
  pictureTooSmall: 'PictureTooSmall',
  /** `400`: a side of the picture is longer than `pictureRules.maxDimension`. */
  pictureTooBig: 'PictureTooBig',
  /** `400`: the picture starts like an accepted type but does not decode. */
  pictureUnreadable: 'PictureUnreadable',
  /** `404`: the instance has no phone sign-in, so an invitation sign-up cannot verify a phone. */
  phoneSignInUnavailable: 'PhoneSignInUnavailable',
  /** `429`: too many phone verifications started in a short time. */
  phoneCodeRateLimited: 'PhoneCodeRateLimited',
  /** `404`: no invitation sign-up is bound to this browser, or it is gone. */
  signUpVerificationNotFound: 'SignUpVerificationNotFound',
  /** `400`: an invitation sign-up's `verification` is neither `telegram` nor `trusted-contact`. */
  invalidSignUpVerification: 'InvalidSignUpVerification',
  /** An invitation sign-up's `failureCode`: the shared phone number is outside the instance's allowed countries. */
  phoneCountryNotAllowed: 'PhoneCountryNotAllowed',
  /** `404`: no Telegram account change of the member's confirmed phone number waits for approval. */
  telegramChangeNotFound: 'TelegramChangeNotFound',
  /**
   * `403`: revoking a trusted contact, or changing the own phone, needs a session signed in with the account's own phone.
   * The slice 1 API table writes it `main_phone_required`; `isIdentityCode` reads either spelling.
   */
  mainPhoneRequired: 'MainPhoneRequired',
  /**
   * `409`: the person is the last trusted contact of an account with no phone of its own, so they cannot leave. The slice 1
   * API table writes it `last_trusted_contact`; `isIdentityCode` reads either spelling.
   */
  lastTrustedContact: 'LastTrustedContact',
  /** `403` of `phone-sign-in/confirmation`: a contact pressed Deny, so the sign-in stops. */
  deviceConfirmationDenied: 'DeviceConfirmationDenied',
  /** `401` of `phone-sign-in/confirmation`: the token is unknown, spent, replaced or past its end. */
  deviceConfirmationExpired: 'DeviceConfirmationExpired',
  /** `409` of `phone-sign-in` and `phone-sign-in/choose`: no contact's chat took the notice; the person tries again. */
  deviceConfirmationUnavailable: 'DeviceConfirmationUnavailable',
  /** A user was created without a user name. */
  userNameRequired: 'UserNameRequired',
  /** Another account holds the normalized user name. */
  duplicateUserName: 'DuplicateUserName',
  /** Another account holds the normalized email. */
  duplicateEmail: 'DuplicateEmail',
  /** The password is shorter than the configured minimum. */
  passwordTooShort: 'PasswordTooShort',
  /** The password is longer than the configured maximum. */
  passwordTooLong: 'PasswordTooLong',
  /** The password lacks a required digit. */
  passwordRequiresDigit: 'PasswordRequiresDigit',
  /** The password lacks a required lowercase letter. */
  passwordRequiresLower: 'PasswordRequiresLower',
  /** The password lacks a required uppercase letter. */
  passwordRequiresUpper: 'PasswordRequiresUpper',
  /** The password lacks a required non-alphanumeric character. */
  passwordRequiresNonAlphanumeric: 'PasswordRequiresNonAlphanumeric',
  /** The password has fewer distinct characters than required. */
  passwordRequiresUniqueChars: 'PasswordRequiresUniqueChars',
  /** The password equals the account's user name or email. */
  passwordMatchesAccount: 'PasswordMatchesAccount',
  /** The password appears in a known breach corpus. */
  passwordBreached: 'PasswordBreached',
  /** The breach corpus could not be queried and the check fails closed. */
  passwordBreachCheckUnavailable: 'PasswordBreachCheckUnavailable',
  /** A password was added to an account that already has one. */
  userAlreadyHasPassword: 'UserAlreadyHasPassword',
  /**
   * `429`: too many passwords are being checked at once, so the hash queue is full or the wait for a slot ran out; the
   * `Retry-After` header names the seconds to wait (`readRetryAfterSeconds`).
   */
  passwordChecksBusy: 'PasswordChecksBusy',
  /** A purpose token is malformed, expired, for another purpose or user, or voided by a stamp rotation. */
  invalidToken: 'InvalidToken',
  /** Lockout is disabled for the account. */
  lockoutNotEnabled: 'LockoutNotEnabled',
  /** Another role holds the normalized role name. */
  duplicateRoleName: 'DuplicateRoleName',
  /** A role was created without a name. */
  roleNameRequired: 'RoleNameRequired',
  /** No role carries the requested name. */
  roleNotFound: 'RoleNotFound',
  /** The user already holds the role. */
  userAlreadyInRole: 'UserAlreadyInRole',
  /** The user does not hold the role. */
  userNotInRole: 'UserNotInRole',
  /** The external account already belongs to an account. */
  externalAccountAlreadyLinked: 'ExternalAccountAlreadyLinked',
  /** The phone number already belongs to another account. */
  duplicatePhone: 'DuplicatePhone',
  /** A one-time code sent to the phone does not verify. */
  invalidPhoneCode: 'InvalidPhoneCode',
  /** The identifier (user name or email) or password is wrong, or the account does not exist. */
  signInFailed: 'SignInFailed',
  /** The email address is malformed or longer than 320 characters. */
  invalidEmail: 'InvalidEmail',
  /** The user name is longer than 256 characters. */
  invalidUserName: 'InvalidUserName',
  /** The instance takes no self sign-up: an admin adds every account. */
  signUpClosed: 'SignUpClosed',
  /** The refresh token is unknown, spent, expired or revoked. */
  invalidRefreshToken: 'InvalidRefreshToken',
  /** Two-factor was enabled before an authenticator key was verified. */
  authenticatorNotConfigured: 'AuthenticatorNotConfigured',
  /** The two-factor method is not configured, or the account has no confirmed address for it. */
  twoFactorMethodUnavailable: 'TwoFactorMethodUnavailable',
  /** The delivered two-factor code is wrong, spent or expired. */
  invalidTwoFactorCode: 'InvalidTwoFactorCode',
  /** The email sign-in link or code is wrong, spent or expired. */
  invalidEmailSignIn: 'InvalidEmailSignIn',
  /**
   * The passkey ceremony failed: expired state, a foreign or reused credential, or a signature that does not verify.
   */
  invalidPasskey: 'InvalidPasskey',
  /** An organization was given an empty or over-long name. */
  organizationNameRequired: 'OrganizationNameRequired',
  /** An organization handle is empty, too long, or not lowercase kebab-case. */
  invalidOrganizationSlug: 'InvalidOrganizationSlug',
  /** Another organization holds the handle. */
  duplicateOrganizationSlug: 'DuplicateOrganizationSlug',
  /** Another organization holds the id a console creation asked to keep. */
  duplicateOrganizationId: 'DuplicateOrganizationId',
  /** The user is already a member of the organization. */
  userAlreadyMember: 'UserAlreadyMember',
  /** The route's sign-in method or channel is off on this instance (`Identity:Methods`). */
  signInMethodOff: 'SignInMethodOff',
  /** The role is not one of the instance role catalog. */
  unknownInstanceRole: 'UnknownInstanceRole',
  /**
   * `401`: the signed-in person's account no longer exists: the cookie or token still verifies but names no live
   * account, so the client signs out. A session cookie whose session row is gone answers a plain `401` without a code.
   */
  accountNotFound: 'AccountNotFound',
  /**
   * The service account deletion found no such person for the caller's product: the person never authorized one of
   * its clients, or does not exist.
   */
  personNotFound: 'PersonNotFound',
  /** The service account deletion refused a person who holds an organization role or a console permission. */
  personHoldsAccess: 'PersonHoldsAccess',
  /** The host issues no bearer tokens, so the sign-in must ask for a cookie session (`useCookies=true`). */
  bearerSignInUnsupported: 'BearerSignInUnsupported',
  /** The password change code is wrong, spent or expired, or none was entered while confirmation is a code. */
  invalidPasswordChangeCode: 'InvalidPasswordChangeCode',
  /** The password change link's token is wrong, spent or expired, or links are not how this instance confirms a change. */
  invalidPasswordChangeLink: 'InvalidPasswordChangeLink',
  /** The password change must go through the link sent to the person, not the signed-in form. */
  passwordChangeLinkRequired: 'PasswordChangeLinkRequired',
  /** `429`: a password change code or link was sent moments ago; the person waits before asking again. */
  passwordChangeRateLimited: 'PasswordChangeRateLimited',
  /** The person has no verified channel to receive the password change code or link. */
  noVerifiedChannel: 'NoVerifiedChannel',
  /** The channel refused the password change code or link. */
  passwordChangeDeliveryFailed: 'PasswordChangeDeliveryFailed',
  /** The password breaks the current rules, so the person must change it before signing in. */
  passwordChangeRequired: 'PasswordChangeRequired',
  /** The phone is no E.164 number. */
  invalidPhoneNumber: 'InvalidPhoneNumber',
  /** No such trusted contact exists for the account. */
  trustedContactNotFound: 'TrustedContactNotFound',
  /** The trusted contact cannot be reached in Telegram now. */
  trustedContactUnavailable: 'TrustedContactUnavailable',
  /** The person cannot be added as a trusted contact. */
  invalidTrustedContact: 'InvalidTrustedContact',
  /** The instance has trusted contacts off. */
  trustedContactsOff: 'TrustedContactsOff',
  /** The phone has no trusted contact to send the code to. */
  noTrustedContact: 'NoTrustedContact',
  /** The account picked is not one the trusted contact may sign in as, or the choice has ended. */
  invalidAccountChoice: 'InvalidAccountChoice',
  /** The account already has the most trusted contacts the instance allows. */
  tooManyTrustedContacts: 'TooManyTrustedContacts',
  /** The person holds an instance role, which a trusted contact sign-in cannot take over. */
  instanceRoleHolder: 'InstanceRoleHolder',
} as const;
