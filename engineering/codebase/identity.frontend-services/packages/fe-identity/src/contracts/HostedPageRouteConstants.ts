/** Holds the hosted pages the service serves and the parameters each one reads. */
export const HostedPageRouteConstants = {
  /** Signs a person in by every enabled method, then continues to `returnUrl`. */
  signIn: '/sign-in',
  /** Creates an account while sign-up is open, or from an invitation link (`invitation`). */
  signUp: '/sign-up',
  /** Confirms the email a link names (`userId` in the query, `#token=`), then offers sign-in to `returnUrl`. */
  confirmEmail: '/confirm-email',
  /** Sends a password reset email. */
  forgotPassword: '/forgot-password',
  /** Sets a new password from a reset link (`email` in the query, `#token=`), then offers sign-in to `returnUrl`. */
  resetPassword: '/reset-password',
  /** Spends a password change link; the token travels in the URL fragment (`#token=`), `returnUrl` in the query. */
  changePassword: '/change-password',
  /** The signed-in person's security settings: password, two-factor, own phone, contacts and sessions. */
  accountSecurity: '/account/security',
  /** The query parameter that carries the local path a page continues to. */
  returnUrlParameter: 'returnUrl',
  /** The query parameter of an OIDC authorization request that names its client. */
  clientIdParameter: 'client_id',
  /** The sealed return-URL query parameter by which the server asks for a fresh sign-in. */
  freshSignInParameter: 'fresh_sign_in',
  /** The query parameter that carries an account id. */
  userIdParameter: 'userId',
  /** The query parameter that carries an email address. */
  emailParameter: 'email',
  /** The fragment parameter carrying a link's one-time token; pages also read it from an older link's query. */
  tokenParameter: 'token',
  /** The query parameter of an invitation link that carries its token. */
  invitationParameter: 'invitation',
} as const;
