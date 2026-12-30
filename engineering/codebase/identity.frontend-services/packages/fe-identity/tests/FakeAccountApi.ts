import { createFakeFetch, problemResponse, type FakeAnswer } from '@wod-sdk-beta/fe/testing';
import { vi } from 'vitest';
import { createAccountClient } from '../src/kit';

export const serviceUrl = 'https://identity.example.test';

/** A problem-details answer as the account API writes one; `headers` ride beside the content type. */
export function problem(
  status: number,
  detail: string,
  extra: Record<string, unknown> = {},
  headers: Record<string, string> = {},
) {
  return problemResponse(status, detail, { members: { type: 'urn:wod:error', code: 'Failed', ...extra }, headers });
}

/** Answers each `METHOD /path` (path below `/api/account`) with its handler; anything else is a 404 problem. */
export function fakeAccountApi(answers: Record<string, FakeAnswer>) {
  const api = createFakeFetch(answers, { basePath: '/api/account' });
  const fetch = vi.fn(api.fetch);
  return { fetch, received: api.requests, client: createAccountClient({ baseUrl: serviceUrl, fetch }) };
}

export const noContent = () => new Response(null, { status: 204 });
