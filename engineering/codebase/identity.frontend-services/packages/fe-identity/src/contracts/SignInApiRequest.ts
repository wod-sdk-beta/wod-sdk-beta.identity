/** Mirrors `SignInApiRequest` of the be contract: signs in with an identifier and password. */
export interface SignInApiRequest {
  /** The user name or email. */
  readonly identifier: string;
  /** The password. */
  readonly password: string;
  /** A second-factor code sent with the first factor; the kit completes a challenge by its ticket instead. */
  readonly twoFactorCode?: string;
  /** The second-factor method, such as `email`; the account's preferred one when omitted. */
  readonly twoFactorMethod?: string;
  /** A recovery code, instead of a second-factor code. */
  readonly recoveryCode?: string;
  /** Whether to stay signed in; ignored where `SignInOptionsDto.isPersistenceOffered` is false. */
  readonly isPersistent?: boolean;
}
