/** Mirrors the `401` of a sign-in that needs a second factor (`TwoFactorRequired`). */
export interface TwoFactorChallengeDto {
  /** The second-factor method asked for, such as `authenticator` or `email`; `null` when the problem names none. */
  readonly twoFactorMethod: string | null;
  /** Every method the account can confirm with, `twoFactorMethod` among them; empty when the problem lists none. */
  readonly twoFactorMethods: ReadonlyArray<string>;
  /** The account the ticket belongs to. */
  readonly userId: string;
  /** The ticket `sign-in/two-factor` completes. */
  readonly twoFactorTicket: string;
}
