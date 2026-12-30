/** Defines a role of the organization catalog, mirroring the be `OrganizationRoleConstants`: apps add no roles. */
export const OrganizationRole = {
  /** Refers to an owner: manages members and invitations, as an admin does. */
  Owner: 'owner',
  /** Refers to an admin: manages members and invitations, owners included, as an owner does. */
  Admin: 'admin',
  /** Refers to an editor: works on the organization's content. */
  Editor: 'editor',
  /** Refers to a viewer: reads the organization's content. */
  Viewer: 'viewer',
  /** Refers to a billing role: handles the organization's billing. */
  Billing: 'billing',
} as const;

export type OrganizationRole = (typeof OrganizationRole)[keyof typeof OrganizationRole];

/** Every role in the catalog, owner first. */
export const organizationRoles: ReadonlyArray<OrganizationRole> = Object.values(OrganizationRole);
