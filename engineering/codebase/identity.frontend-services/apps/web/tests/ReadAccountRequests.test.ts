import { HostedPageRouteConstants } from '@wod-sdk-beta/fe-identity/contracts';
import { describe, expect, it } from 'vitest';
import {
  emailedReturnUrl,
  hostedHref,
  isFreshSignInRequested,
  readChangePasswordToken,
  readConfirmEmailRequest,
  readHostedPageLink,
  readResetPasswordRequest,
  readSignInRequest,
} from '../src/application/account';

describe('sign-in request', () => {
  it('keeps a local return URL and reads the client it authorizes', () => {
    const returnUrl = '/connect/authorize?client_id=desk&redirect_uri=https%3A%2F%2Fdesk.test%2Fcb&state=x';

    expect(readSignInRequest({ returnUrl })).toEqual({ returnUrl, clientId: 'desk' });
  });

  it('takes the first value of a repeated parameter', () => {
    expect(readSignInRequest({ returnUrl: [null, '/account/security', '/other'] })).toEqual({
      returnUrl: '/account/security',
      clientId: null,
    });
  });

  it.each(['//evil.test/x', 'https://evil.test/x', '/\\evil.test', 'javascript:alert(1)', 'account', '/a\u0000b', ''])(
    'continues to / instead of %j',
    (returnUrl) => {
      expect(readSignInRequest({ returnUrl })).toEqual({ returnUrl: '/', clientId: null });
    },
  );
});

describe('link requests', () => {
  it('reads an email confirmation link and refuses an incomplete one', () => {
    expect(readConfirmEmailRequest({ userId: 'u1', token: 't' })).toEqual({ userId: 'u1', token: 't' });
    expect(readConfirmEmailRequest({ userId: 'u1' })).toBeNull();
  });

  it('reads a reset link and refuses an incomplete one', () => {
    expect(readResetPasswordRequest({ email: 'ann@example.test', token: 't' })).toEqual({
      email: 'ann@example.test',
      token: 't',
    });
    expect(readResetPasswordRequest({ token: 't' })).toBeNull();
  });

  it('reads the change token from the fragment only', () => {
    expect(readChangePasswordToken('#token=abc%2Bdef')).toBe('abc+def');
    expect(readChangePasswordToken('')).toBeNull();
  });

  it('sends an emailed link back to a return URL other than the console', () => {
    expect(emailedReturnUrl('/')).toBeNull();
    expect(emailedReturnUrl('/connect/authorize?client_id=desk')).toBe('/connect/authorize?client_id=desk');
  });

  it('keeps the return URL on links between hosted pages', () => {
    expect(hostedHref('/sign-up', '/')).toBe('/sign-up');
    expect(hostedHref('/sign-up', '/connect/authorize?client_id=desk')).toBe(
      '/sign-up?returnUrl=%2Fconnect%2Fauthorize%3Fclient_id%3Ddesk',
    );
  });
});

describe('hosted page link', () => {
  const origin = 'https://identity.test';

  it('keeps the path, query and fragment of a hosted page on this origin', () => {
    expect(readHostedPageLink('/sign-up?returnUrl=%2Faccount%2Fsecurity', origin)).toBe(
      '/sign-up?returnUrl=%2Faccount%2Fsecurity',
    );
    expect(readHostedPageLink('https://identity.test/change-password#token=t1', origin)).toBe(
      '/change-password#token=t1',
    );
  });

  it.each([
    '/connect/authorize?client_id=desk',
    '/',
    '/api/account/sign-in',
    'https://evil.test/sign-in',
    '//evil.test/sign-in',
    'http://[bad',
  ])('leaves %s to a full load', (href) => {
    expect(readHostedPageLink(href, origin)).toBeNull();
  });
});

describe('fresh sign-in request', () => {
  /**
   * The marker as the server seals it: a Data Protection payload in url-safe base64. The server's `fresh_sign_in`
   * (`OidcServerEndpointRouteBuilderExtensions.FreshSignInParameter`) is pinned by the same literal in its own tests.
   */
  const sealed = 'CfDJ8NVIuVkEo0RHgvvOhS4pTT6_Zq8yKcHwMhuRVSPvqk1eE3d5LZ7Q4GhM-sxQc1nBwYhRrSYtJZ0';

  it('names the marker the server sends', () => {
    expect(HostedPageRouteConstants.freshSignInParameter).toBe('fresh_sign_in');
  });

  it.each([
    // What the server sends to /sign-in for a step-up: the request's own parameters, without `prompt` and `max_age`, then the marker.
    [`/connect/authorize?client_id=desk&response_type=code&state=s1&fresh_sign_in=${sealed}`, true],
    [
      `/connect/authorize?client_id=desk&redirect_uri=https%3A%2F%2Fdesk.test%2Fcb&scope=openid%20profile&code_challenge=abc&fresh_sign_in=${sealed}`,
      true,
    ],
    ['/connect/authorize?client_id=desk&fresh_sign_in=x', true],
    // A host that passes the parameters through.
    ['/connect/authorize?client_id=desk&prompt=login', true],
    ['/connect/authorize?client_id=desk&prompt=consent+login', true],
    ['/connect/authorize?client_id=desk&max_age=300', true],
    // No step-up.
    ['/connect/authorize?client_id=desk&prompt=consent', false],
    ['/connect/authorize?client_id=desk&prompt=none', false],
    ['/connect/authorize?client_id=desk&response_type=code&state=s1', false],
    ['/', false],
  ])('reads %j as %s', (returnUrl, expected) => {
    expect(isFreshSignInRequested(returnUrl)).toBe(expected);
  });

  it('reads the return URL the sign-in page gets from the server, once its query is decoded', () => {
    const returnUrl = `/connect/authorize?client_id=desk&response_type=code&state=s1&fresh_sign_in=${sealed}`;
    const signInUrl = `/sign-in?returnUrl=${encodeURIComponent(returnUrl)}`;

    const request = readSignInRequest(Object.fromEntries(new URL(signInUrl, 'https://identity.invalid').searchParams));

    expect(request).toEqual({ returnUrl, clientId: 'desk' });
    expect(isFreshSignInRequested(request.returnUrl)).toBe(true);
  });
});
