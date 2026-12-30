/** Mirrors the be `TwoFactorProofApiRequest`: proof of the account's owner; send exactly one of the two. */
export interface TwoFactorProofApiRequest {
  /** A current authenticator code. */
  readonly code?: string;
  /** One unused recovery code, used when no `code` is given. */
  readonly recoveryCode?: string;
}
