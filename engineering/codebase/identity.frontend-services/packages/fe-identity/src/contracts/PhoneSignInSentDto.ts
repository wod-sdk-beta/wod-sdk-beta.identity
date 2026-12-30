/** Mirrors `PhoneSignInSentDto` of the be contract: what a phone sign-in send answers. */
export interface PhoneSignInSentDto {
  /** Whether a code went out. */
  readonly isCodeSent: boolean;
  /** The bot's start link when the phone has no linked chat: sharing the contact brings the code. */
  readonly telegramLinkUrl: string | null;
}
