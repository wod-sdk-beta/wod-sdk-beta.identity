/** Defines an instance role the console reads. */
export const InstanceRole = {
  /** Refers to an admin, who creates organizations. */
  Admin: 'admin',
  /** Refers to support. */
  Support: 'support',
  /** Refers to an auditor. */
  Auditor: 'auditor',
} as const;

export type InstanceRole = (typeof InstanceRole)[keyof typeof InstanceRole];

/** Represents an organization the console's person manages as an owner or admin. */
export interface ConsoleOrganization {
  readonly id: string;
  readonly name: string;
  readonly slug: string;
  /** `owner` or `admin`. */
  readonly role: string;
}

/** Represents the signed-in console person: an instance role holder, or an organization owner or admin. */
export interface ConsoleSession {
  readonly userId: string;
  /** The name the console shows: the display name, else the phone, else the user name. */
  readonly name: string;
  /** The instance roles the person holds now, in catalog order; empty for an owner or admin without one. */
  readonly roles: ReadonlyArray<string>;
  /** The organizations the person owns or administers, where the console makes invitations and manages members. */
  readonly organizations: ReadonlyArray<ConsoleOrganization>;
}

/** Represents an organization an instance admin creates in the console, becoming its owner. */
export interface NewConsoleOrganization {
  readonly name: string;
  /** The handle: lowercase letters, digits and single hyphens. */
  readonly slug: string;
  /** The id to keep, such as a product's existing key; omitted, the service assigns one. */
  readonly id?: string;
}

/** Whether the session's person holds the instance role `admin`, which creates organizations. */
export function isInstanceAdmin(session: ConsoleSession): boolean {
  return session.roles.includes(InstanceRole.Admin);
}

/** The organization the session's person manages with the id `organizationId`; `null` when they manage none by it. */
export function findManagedOrganization(session: ConsoleSession, organizationId: string): ConsoleOrganization | null {
  return session.organizations.find((organization) => organization.id === organizationId) ?? null;
}
