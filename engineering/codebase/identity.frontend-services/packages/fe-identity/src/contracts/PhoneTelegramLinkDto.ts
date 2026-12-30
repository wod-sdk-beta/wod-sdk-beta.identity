/** Mirrors the be `PhoneTelegramLinkDto`: the bot link that adds or changes the account's phone. */
export interface PhoneTelegramLinkDto {
  /** The bot's `add-phone` start link: sharing the contact there confirms the number and links the chat. */
  readonly telegramLinkUrl: string;
}
