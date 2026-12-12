/**
 * Mirrors `DeleteAccountApiRequest` of the be contract: confirms deleting the signed-in account. An account with a
 * password sends it; one without sends `code` or `recoveryCode` when its second factor is on and its session is older
 * than the service's fresh-session window, and a session signed in moments ago needs none.
 */
export interface DeleteAccountApiRequest {
  /** The account's password; required when the account has one. */
  readonly password?: string;
  /** A current authenticator code, for an account with no password. */
  readonly code?: string;
  /** One unused recovery code, used when no `code` is given. */
  readonly recoveryCode?: string;
}
