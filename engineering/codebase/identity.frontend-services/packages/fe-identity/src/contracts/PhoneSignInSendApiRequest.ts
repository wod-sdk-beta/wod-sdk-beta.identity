/** Mirrors `PhoneSignInSendApiRequest` of the be contract: the phone a code goes to. */
export interface PhoneSignInSendApiRequest {
  /** The phone in E.164 form. */
  readonly phone: string;
  /** The `id` of a trusted contact who receives the code in place of the phone's own Telegram. */
  readonly targetId?: string;
}
