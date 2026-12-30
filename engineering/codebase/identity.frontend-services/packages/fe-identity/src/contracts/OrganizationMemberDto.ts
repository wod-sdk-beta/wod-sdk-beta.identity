import type { TrustedContactSummaryDto } from './TrustedContactSummaryDto';

/** Mirrors the be `OrganizationMemberDto`: one organization member, as its owners and admins see them. */
export interface OrganizationMemberDto {
  /** The person's id, the `sub` of their tokens. */
  readonly userId: string;
  /** The name the person goes by; `null` when they set none. */
  readonly displayName: string | null;
  /** The person's user name. */
  readonly userName: string | null;
  /** The person's email; `null` without one. */
  readonly email: string | null;
  /** The person's phone number in E.164; `null` without one. */
  readonly phoneNumber: string | null;
  /** The person's role in the organization, one of `OrganizationRole`. */
  readonly role: string;
  /** When the person joined, ISO 8601. */
  readonly joinedAt: string;
  /** Whether another Telegram account shared their phone number and waits for approval. */
  readonly hasPendingTelegramChange: boolean;
  /** Whether the person's own phone is confirmed, which alone lets them be another's trusted contact. */
  readonly isPhoneConfirmed: boolean;
  /** The members who receive this person's sign-in codes; empty when they have none. */
  readonly trustedContacts: ReadonlyArray<TrustedContactSummaryDto>;
}
