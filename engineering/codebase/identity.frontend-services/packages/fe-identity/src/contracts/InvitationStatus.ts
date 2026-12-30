/** Defines where an invitation stands; only a pending one redeems. */
export const InvitationStatus = {
  /** Refers to an invitation that can still be redeemed. */
  Pending: 'pending',
  /** Refers to an invitation past its end. */
  Expired: 'expired',
  /** Refers to an invitation a person redeemed. */
  Accepted: 'accepted',
  /** Refers to an invitation its organization withdrew. */
  Revoked: 'revoked',
} as const;

export type InvitationStatus = (typeof InvitationStatus)[keyof typeof InvitationStatus];
