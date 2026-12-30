/** Mirrors the be `TrustedByDto`: an account whose sign-in codes the signed-in person receives. */
export interface TrustedByDto {
  /** The account's id. */
  readonly userId: string;
  /** The name the account's person goes by; `null` when they set none. */
  readonly displayName: string | null;
  /** When the person made this one their contact, ISO 8601. */
  readonly createdAt: string;
  /** Whether the person may leave: the last contact of an account with no phone of its own may not. */
  readonly canLeave: boolean;
}
