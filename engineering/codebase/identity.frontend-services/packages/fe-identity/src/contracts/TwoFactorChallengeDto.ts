/**
 * Mirrors the `401` problem a sign-in answers when the account needs a second factor (`identityCode`
 * `TwoFactorRequired`): the method it asks for and the ticket `sign-in/two-factor` takes, so the first factor is
 * never sent again.
 */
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
