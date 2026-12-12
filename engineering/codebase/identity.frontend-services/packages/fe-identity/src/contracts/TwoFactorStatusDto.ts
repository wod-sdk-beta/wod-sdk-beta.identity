/** Mirrors `TwoFactorStatusDto` of the be contract: the account's two-factor state. */
export interface TwoFactorStatusDto {
  /** Whether sign-in requires a second factor. */
  readonly isEnabled: boolean;
  /** Whether an authenticator key is set up. */
  readonly hasAuthenticator: boolean;
  /** Unused recovery codes. */
  readonly recoveryCodesLeft: number;
  /** The methods the account can use: `authenticator` once set up, and each delivered method with a confirmed address. */
  readonly methods: ReadonlyArray<string>;
  /** The method a sign-in asks for first. */
  readonly preferredMethod: string | null;
}
