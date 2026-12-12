/** Mirrors `RecoveryCodesDto` of the be contract: fresh recovery codes, shown once; earlier codes stop working. */
export interface RecoveryCodesDto {
  /** The codes. */
  readonly recoveryCodes: ReadonlyArray<string>;
}
