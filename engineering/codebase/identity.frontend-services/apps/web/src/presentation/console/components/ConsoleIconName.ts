/** Defines the console's glyphs: the navigation's places and the top bar's menu toggle. */
export const ConsoleIconName = {
  /** Refers to the top bar's drawer toggle. */
  Menu: 'menu',
  /** Refers to the console's front page. */
  Overview: 'overview',
  /** Refers to an organization. */
  Organization: 'organization',
  /** Refers to an organization's members. */
  Members: 'members',
  /** Refers to an organization's invitations. */
  Invitations: 'invitations',
  /** Refers to creating an organization. */
  Create: 'create',
} as const;

export type ConsoleIconName = (typeof ConsoleIconName)[keyof typeof ConsoleIconName];
