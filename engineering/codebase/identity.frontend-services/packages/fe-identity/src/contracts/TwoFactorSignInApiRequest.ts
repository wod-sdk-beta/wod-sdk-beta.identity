/** Mirrors the be `TwoFactorSignInApiRequest`: completes a sign-in that answered with a ticket. */
export interface TwoFactorSignInApiRequest {
  /** The `userId` of the challenge. */
  readonly userId: string;
  /** The `twoFactorTicket` of the challenge. */
  readonly ticket: string;
  /** The second-factor code, from the authenticator or the delivered method. */
  readonly twoFactorCode?: string;
  /** The method, such as `email`; the authenticator when omitted. */
  readonly twoFactorMethod?: string;
  /** A recovery code, instead of a second-factor code. */
  readonly recoveryCode?: string;
  /** Whether to stay signed in, as the first factor's request said. */
  readonly isPersistent?: boolean;
}
