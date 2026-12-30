/** Defines an organization's console pages. */
export const OrganizationSection = {
  /** Refers to the members page. */
  Members: 'members',
  /** Refers to the invitations page. */
  Invitations: 'invitations',
} as const;

export type OrganizationSection = (typeof OrganizationSection)[keyof typeof OrganizationSection];
