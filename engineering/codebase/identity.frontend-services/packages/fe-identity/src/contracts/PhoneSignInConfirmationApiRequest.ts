/** Mirrors `PhoneSignInConfirmationApiRequest` of the be contract: asks where a new device's confirmation stands. */
export interface PhoneSignInConfirmationApiRequest {
  /** The `token` of the device confirmation. */
  readonly token: string;
  /** Whether to stay signed in; ignored where `SignInOptionsDto.isPersistenceOffered` is false. */
  readonly isPersistent?: boolean;
}
