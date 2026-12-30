import { createFakeFetch, type FakeAnswer } from '@wod-sdk-beta/fe/testing';
import { vi } from 'vitest';
import { createOrganizationClient } from '../src/admin';
import { serviceUrl } from './FakeAccountApi';

export const organizationId = '0f8fad5b-d9cb-469f-a165-70867728950e';

/** Answers each `METHOD /path` under `/api/organizations/{organizationId}`; anything else is a 404. */
export function fakeOrganizationApi(answers: Record<string, FakeAnswer>) {
  const api = createFakeFetch(answers, { basePath: `/api/organizations/${organizationId}` });
  const fetch = vi.fn(api.fetch);
  return { fetch, received: api.requests, client: createOrganizationClient({ baseUrl: serviceUrl, fetch }) };
}

export const member = (userId: string, role: string, extra: Record<string, unknown> = {}) => ({
  userId,
  displayName: null,
  userName: null,
  email: null,
  phoneNumber: null,
  role,
  joinedAt: '2026-10-20T08:00:00+00:00',
  hasPendingTelegramChange: false,
  isPhoneConfirmed: false,
  trustedContacts: [],
  ...extra,
});

export const invitation = (id: string, role: string, extra: Record<string, unknown> = {}) => ({
  id,
  role,
  status: 'pending',
  phoneNumber: null,
  email: null,
  createdAt: '2026-11-01T08:00:00+00:00',
  expiresAt: '2026-11-08T08:00:00+00:00',
  acceptedAt: null,
  acceptedByUserId: null,
  ...extra,
});
