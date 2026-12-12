/**
 * Mirrors `TwoFactorProofApiRequest` of the be contract: proves it is the account's owner who changes the second factor.
 * Send exactly one of the two; the service reads `code` first.
 */
export interface TwoFactorProofApiRequest {
  /** A current authenticator code. */
  readonly code?: string;
  /** One unused recovery code, used when no `code` is given. */
  readonly recoveryCode?: string;
}
