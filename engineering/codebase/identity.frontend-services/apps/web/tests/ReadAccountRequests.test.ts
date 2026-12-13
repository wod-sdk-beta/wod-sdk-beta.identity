/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { ReturnUrlExtensions } from '@wod-sdk-beta/fe/foundation/http';
import { HostedPageRouteConstants } from '@wod-sdk-beta/fe-identity/contracts';
import { describe, expect, it, vi } from 'vitest';
import {
  emailedReturnUrl,
  hostedHref,
  isFreshSignInRequested,
  readConfirmEmailRequest,
  readFragmentToken,
  readHostedPageLink,
  readLocalPath,
  readResetPasswordRequest,
  readSignInRequest,
  withoutLinkToken,
} from '../src/application/account';

/** The service host's configuration source, read from the sibling backend workspace. */
const hostConfiguration = readFileSync(
  resolve(
    import.meta.dirname,
    '../../../../identity.backend-services/service/Identity.Api/Configurations/HostConfiguration.Extensions.cs',
  ),
  'utf8',
);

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

  it.each([
    '//evil.test/x',
    'https://evil.test/x',
    '/\\evil.test',
    'javascript:alert(1)',
    'account',
    '/a\u0000b',
    '/a\u007fb',
    '',
  ])('continues to / instead of %j', (returnUrl) => {
    expect(readSignInRequest({ returnUrl })).toEqual({ returnUrl: '/', clientId: null });
  });
});

describe('return URL rule', () => {
  it.each([
    '/',
    '/account/security',
    '/connect/authorize?client_id=desk&state=x',
    '/a b',
    '//evil.test/x',
    '/\\evil.test',
    '\\evil.test',
    '/a\\b',
    '/a\u007fb',
    '/a\u001fb',
    'https://evil.test/x',
    'account',
    '',
  ])('readLocalPath reads %j as the fe sdk rule does', (value) => {
    expect(readLocalPath(value)).toBe(ReturnUrlExtensions.isLocal(value) ? value : null);
  });

  it('readLocalPath refuses DEL and backslash like the fe sdk rule', () => {
    expect(readLocalPath('/a\u007fb')).toBeNull();
    expect(readLocalPath('/a\\b')).toBeNull();
    expect(readLocalPath(null)).toBeNull();
    expect(readLocalPath('/account/security')).toBe('/account/security');
  });

  it("readLocalPath asks the fe sdk's rule, not a copy of it", () => {
    const rule = vi.spyOn(ReturnUrlExtensions, 'isLocal').mockReturnValue(false);

    expect(readLocalPath('/account/security')).toBeNull();
    expect(rule).toHaveBeenCalledWith('/account/security');
  });
});

describe('link requests', () => {
  it('reads an email confirmation link and refuses an incomplete one', () => {
    expect(readConfirmEmailRequest({ userId: 'u1' }, '#token=t')).toEqual({ userId: 'u1', token: 't' });
    expect(readConfirmEmailRequest({ userId: 'u1' }, '')).toBeNull();
    expect(readConfirmEmailRequest({}, '#token=t')).toBeNull();
  });

  it('reads a reset link and refuses an incomplete one', () => {
    expect(readResetPasswordRequest({ email: 'ann@example.test' }, '#token=t')).toEqual({
      email: 'ann@example.test',
      token: 't',
    });
    expect(readResetPasswordRequest({}, '#token=t')).toBeNull();
    expect(readResetPasswordRequest({ email: 'ann@example.test' }, '')).toBeNull();
  });

  it('reads a blank query token or parameter as missing', () => {
    expect(readConfirmEmailRequest({ userId: 'u1', token: '' }, '')).toBeNull();
    expect(readConfirmEmailRequest({ userId: 'u1', token: '   ' }, '')).toBeNull();
    expect(readConfirmEmailRequest({ userId: '  ', token: 't' }, '')).toBeNull();
    expect(readResetPasswordRequest({ email: 'ann@example.test', token: ' ' }, '')).toBeNull();
    expect(readResetPasswordRequest({ email: ' ', token: 't' }, '')).toBeNull();
  });

  it('reads a reset token from the fragment', () => {
    expect(readResetPasswordRequest({ email: 'ann@example.test' }, '#token=r+1')).toEqual({
      email: 'ann@example.test',
      token: 'r+1',
    });
  });

  it('reads a confirmation token from the fragment', () => {
    expect(readConfirmEmailRequest({ userId: 'u1' }, '#token=c+1')).toEqual({ userId: 'u1', token: 'c+1' });
  });

  it('still reads a token from the query of a link sent before the change', () => {
    expect(readConfirmEmailRequest({ userId: 'u1', token: 'c1' }, '')).toEqual({ userId: 'u1', token: 'c1' });
    expect(readResetPasswordRequest({ email: 'ann@example.test', token: 'r1' }, '')).toEqual({
      email: 'ann@example.test',
      token: 'r1',
    });
  });

  it('prefers the fragment token over a query token', () => {
    expect(readConfirmEmailRequest({ userId: 'u1', token: 'old' }, '#token=new')).toEqual({
      userId: 'u1',
      token: 'new',
    });
    expect(readResetPasswordRequest({ email: 'ann@example.test', token: 'old' }, '#token=new')).toEqual({
      email: 'ann@example.test',
      token: 'new',
    });
  });

  it('reads the token of a fragment the router has decoded as it stands, plus signs and padding kept', () => {
    expect(readFragmentToken('#token=abc+def/ghi==')).toBe('abc+def/ghi==');
    expect(readFragmentToken('token=abc')).toBe('abc');
    expect(readFragmentToken('#a=1&token=abc&b=2')).toBe('abc');
  });

  it('decodes nothing: a percent escape in the fragment stays as written, the router having decoded it once already', () => {
    expect(readFragmentToken('#token=a%2Bb')).toBe('a%2Bb');
  });

  it('reads no token from a fragment without one', () => {
    expect(readFragmentToken('#token=')).toBeNull();
    expect(readFragmentToken('#other=1')).toBeNull();
    expect(readFragmentToken('#mytoken=abc')).toBeNull();
    expect(readFragmentToken('')).toBeNull();
  });

  it('drops the token from a query and keeps the rest', () => {
    expect(withoutLinkToken({ email: 'ann@example.test', token: 'r1', returnUrl: '/account/security' })).toEqual({
      email: 'ann@example.test',
      returnUrl: '/account/security',
    });
    expect(withoutLinkToken({ userId: 'u1' })).toEqual({ userId: 'u1' });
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

describe('the service link templates', () => {
  /** The two templates the host configuration gives the emailed links, by setting name, with their placeholders filled. */
  const templates = Object.fromEntries(
    [...hostConfiguration.matchAll(/settings\.(ConfirmationLink|ResetLink) \?\?= origin \+ "([^"]+)"/g)].map(
      ([, setting, template]): [string, URL] => [
        setting!,
        new URL(template!.replace(/\{(\w+)\}/g, '$1-value'), 'https://identity.test'),
      ],
    ),
  );

  it('finds both templates', () => {
    expect(Object.keys(templates).sort()).toEqual(['ConfirmationLink', 'ResetLink']);
  });

  it('use the pages and the parameters the pages read', () => {
    const confirmation = templates['ConfirmationLink']!;
    const reset = templates['ResetLink']!;

    expect(confirmation.pathname).toBe(HostedPageRouteConstants.confirmEmail);
    expect([...confirmation.searchParams.keys()]).toEqual([HostedPageRouteConstants.userIdParameter]);
    expect(reset.pathname).toBe(HostedPageRouteConstants.resetPassword);
    expect([...reset.searchParams.keys()]).toEqual([HostedPageRouteConstants.emailParameter]);
  });

  it('carry the token after the #, never in the query', () => {
    for (const link of Object.values(templates)) {
      expect(link.searchParams.has(HostedPageRouteConstants.tokenParameter)).toBe(false);
      expect(readFragmentToken(link.hash)).toBe('token-value');
    }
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
