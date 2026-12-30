import { definePath } from '@wod-sdk-beta/fe/router';

/** Holds the console's pages: each builds its link and carries its route template as `.pattern`. */
export const ConsolePaths = {
  overview: definePath('/'),
  createOrganization: definePath('/organizations/new'),
  members: definePath('/organizations/:organizationId/members'),
  invitations: definePath('/organizations/:organizationId/invitations'),
} as const;
