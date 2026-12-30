/** Mirrors `PhoneSignInChooseApiRequest` of the be contract: the account a trusted contact signs in as. */
export interface PhoneSignInChooseApiRequest {
  /** The `token` of the account choice. */
  readonly token: string;
  /** The picked account. */
  readonly userId: string;
  /** Whether to stay signed in; ignored where `SignInOptionsDto.isPersistenceOffered` is false. */
  readonly isPersistent?: boolean;
}
