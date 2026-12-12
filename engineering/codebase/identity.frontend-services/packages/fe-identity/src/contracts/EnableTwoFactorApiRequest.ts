/** Mirrors `EnableTwoFactorApiRequest` of the be contract: turns two-factor on with the code of the key it was shown (or of a delivered method). */
export interface EnableTwoFactorApiRequest {
  /** A current code from the authenticator that holds the pending key. */
  readonly code: string;
  /**
   * The account's current password. Two-factor off asks for it, so a session alone cannot turn it on; leave it out while
   * two-factor is on (a key swap) and for an account with no password, which needs a session signed in moments ago.
   */
  readonly password?: string;
}
