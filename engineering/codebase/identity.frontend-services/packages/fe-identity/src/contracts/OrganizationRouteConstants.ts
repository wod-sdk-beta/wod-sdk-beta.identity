/** Mirrors the organization API's routes, each below `/{organizationId}`, for its owners and admins. */
export const OrganizationRouteConstants = {
  /** The organization API's mount point. */
  base: '/api/organizations',
  /** `GET`: the members; `PUT /members/{userId}` re-roles one; `DELETE /members/{userId}` removes one. */
  members: '/members',
  /** Below `/members/{userId}`: `POST /telegram-change/approve` or `/deny` settles a pending phone link. */
  telegramChange: '/telegram-change',
  /** Below `telegramChange`: approves the pending change. */
  approve: '/approve',
  /** Below `telegramChange`: denies the pending change. */
  deny: '/deny',
  /** `POST`: makes an invitation; `GET`: lists them newest first; `DELETE /{invitationId}` revokes one. */
  invitations: '/invitations',
} as const;
