/** Mirrors the be `EnableTwoFactorApiRequest`: turns two-factor on by a code of the key shown. */
export interface EnableTwoFactorApiRequest {
  /** A current code from the authenticator that holds the pending key. */
  readonly code: string;
  /** The account's current password, asked while two-factor is off. */
  readonly password?: string;
}
