/** Defines the decision on a member's pending Telegram account change. */
export const MemberChangeDecision = {
  /** Refers to moving the number's link to the new Telegram account. */
  Approve: 'approve',
  /** Refers to dropping the request and keeping the link. */
  Deny: 'deny',
} as const;

export type MemberChangeDecision = (typeof MemberChangeDecision)[keyof typeof MemberChangeDecision];
