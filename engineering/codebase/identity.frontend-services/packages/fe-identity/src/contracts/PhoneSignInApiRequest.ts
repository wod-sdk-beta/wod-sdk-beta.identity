/** Mirrors `PhoneSignInApiRequest` of the be contract: the phone and the code sent to it. */
export interface PhoneSignInApiRequest {
  /** The phone in E.164 form. */
  readonly phone: string;
  /** The one-time code. */
  readonly code: string;
  /** Whether to stay signed in; ignored where `SignInOptionsDto.isPersistenceOffered` is false. */
  readonly isPersistent?: boolean;
  /** The token of an invitation link: the person joins its organization with its role. */
  readonly invitationToken?: string;
}
