/** Mirrors the account API's routes: relative to the service or consumer origin, under the contract's HTTP mirror. */
export const AccountRouteConstants = {
  /** The account API's mount point. */
  base: '/api/account',
  /** `POST`: signs an account up while sign-up is open, or with an invitation's token. */
  signUp: '/sign-up',
  /** `POST`: signs in with an identifier and password. */
  signIn: '/sign-in',
  /** `POST`: completes a `TwoFactorRequired` sign-in by its ticket and a second-factor or recovery code. */
  signInTwoFactor: '/sign-in/two-factor',
  /** `POST`: confirms an email by the emailed `userId` and `token` in the body, so no log records the token. */
  confirmEmail: '/confirm-email',
  /** `POST`: sends the confirmation email again; always `204`. */
  resendConfirmationEmail: '/resend-confirmation-email',
  /** `POST`: sends a password reset email; always `204`. */
  forgotPassword: '/forgot-password',
  /** `POST`: sets a new password with the emailed reset token. */
  resetPassword: '/reset-password',
  /** `GET`: the signed-in account. */
  manageInfo: '/manage/info',
  /** `POST`: starts a password change, signed in or with a ticket, and answers how it is confirmed. */
  managePasswordConfirmation: '/manage/password/confirmation',
  /** `POST`: changes the password of the signed-in person or of the one a ticket names. */
  managePassword: '/manage/password',
  /** `POST`: changes a password with the one-time token a change link carries; anonymous. */
  passwordChange: '/password/change',
  /** `POST`: sends a phone sign-in code. */
  phoneSignInSend: '/phone-sign-in/send',
  /** `POST`: signs in by a phone and its code; `200` may answer an `accountChoice` or a `deviceConfirmation`. */
  phoneSignIn: '/phone-sign-in',
  /** `POST`: asks where a new device's confirmation stands, polled with the `deviceConfirmation` token. */
  phoneSignInConfirmation: '/phone-sign-in/confirmation',
  /** `POST`: lists the trusted contacts a phone's sign-in code can go to instead, as masked labels with opaque ids. */
  phoneSignInTargets: '/phone-sign-in/targets',
  /** `POST`: signs in as the account a trusted contact picked from an `accountChoice`, with its token. */
  phoneSignInChoose: '/phone-sign-in/choose',
  /** `GET`, anonymous: the preview at `/{token}`; `POST /{token}/accept` adds the signed-in person. */
  invitations: '/invitations',
  /** `POST`, anonymous, multipart: the segment after `/invitations/{token}` that starts an invitation sign-up. */
  invitationSignUp: '/sign-up',
  /** `GET`, anonymous: where the browser's invitation sign-up stands; the first `completed` sets the session. */
  invitationSignUpStatus: '/invitations/sign-up/status',
  /** `POST`, anonymous: finishes a trusted-contact invitation sign-up by the contact's code; `204` signs in. */
  invitationSignUpVerify: '/invitations/sign-up/verify',
  /** `GET`: the signed-in account's live sessions, with the trusted contact a session went through. */
  manageSessions: '/manage/sessions',
  /** `GET`: the account's own phone and whether this session may change it. */
  managePhone: '/manage/phone',
  /** `POST`: the bot's `add-phone` link that adds or changes the account's own phone. */
  managePhoneTelegramLink: '/manage/phone/telegram-link',
  /** `GET`: the trusted contacts; `DELETE /{userId}` revokes one, from a session signed in with the own phone. */
  manageTrustedContacts: '/manage/trusted-contacts',
  /** `GET`: the accounts that trust the signed-in person; `DELETE /{userId}` stops being their contact. */
  manageTrustedBy: '/manage/trusted-by',
  /** `GET`: the account's two-factor state; mapped only with the two-factor slice. */
  manageTwoFactor: '/manage/2fa',
  /** `POST`: stages a new authenticator key as pending and answers it; the live key stays until it is enabled. */
  manageTwoFactorAuthenticator: '/manage/2fa/authenticator',
  /** `POST`: turns two-factor on, or makes the pending key live, by its `code`; answers fresh recovery codes. */
  manageTwoFactorEnable: '/manage/2fa/enable',
  /** `POST`: turns two-factor off and forgets its keys; the body carries `code` or `recoveryCode`; `204`. */
  manageTwoFactorDisable: '/manage/2fa/disable',
  /** `POST`: replaces the recovery codes, answered once; the body carries `code` or `recoveryCode`. */
  manageTwoFactorRecoveryCodes: '/manage/2fa/recovery-codes',
  /** `POST`: deletes the signed-in account and ends its session; `204`. */
  manageDeleteAccount: '/manage/delete-account',
  /** `POST`: ends the cookie's session. */
  signOut: '/sign-out',
  /** `GET`, anonymous: the sign-in declaration, the look and the enabled methods; `?clientId=`, `?locale=`. */
  signInOptions: '/sign-in-options',
  /** The query parameter that asks a sign-in route for a cookie instead of a bearer session. */
  useCookiesParameter: 'useCookies',
  /** The query parameter naming the OIDC client a sign-in serves, for the sign-in log. */
  clientIdParameter: 'clientId',
  /** The query parameter that picks the locale of the declaration's messages: `uz`, `ru` or `en`. */
  localeParameter: 'locale',
} as const;
