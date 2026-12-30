/** Mirrors the be `DeleteAccountApiRequest`: confirms deleting the signed-in account by password or code. */
export interface DeleteAccountApiRequest {
  /** The account's password; required when the account has one. */
  readonly password?: string;
  /** A current authenticator code, for an account with no password. */
  readonly code?: string;
  /** One unused recovery code, used when no `code` is given. */
  readonly recoveryCode?: string;
}
