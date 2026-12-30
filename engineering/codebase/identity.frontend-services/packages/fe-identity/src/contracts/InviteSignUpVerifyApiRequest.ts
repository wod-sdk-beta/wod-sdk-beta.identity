/** Mirrors the be `InviteSignUpVerifyApiRequest`: the code a trusted contact received for a sign-up. */
export interface InviteSignUpVerifyApiRequest {
  /** The one-time code the invitation's trusted contact received in Telegram. */
  readonly code: string;
  /** Whether to stay signed in; ignored where `SignInOptionsDto.isPersistenceOffered` is false. */
  readonly isPersistent?: boolean;
}
