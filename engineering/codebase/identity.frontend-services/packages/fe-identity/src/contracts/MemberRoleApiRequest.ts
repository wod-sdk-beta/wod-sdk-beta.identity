/** Mirrors `MemberRoleApiRequest` of the be contract: gives a member another role. */
export interface MemberRoleApiRequest {
  /** The role, one of `OrganizationRole`, `owner` included. */
  readonly role: string;
}
