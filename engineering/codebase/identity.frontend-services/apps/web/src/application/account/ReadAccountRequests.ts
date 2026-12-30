import { ReturnUrlExtensions } from '@wod-sdk-beta/fe/foundation/http';
import { HostedPageRouteConstants } from '@wod-sdk-beta/fe-identity/contracts';
import type { SignInRequest } from '../../domain/account';

type RouteQuery = Readonly<Record<string, unknown>>;

/** Returns a query value as text: the value itself, or the first text of a repeated parameter. */
function text(value: unknown): string | null {
  if (typeof value === 'string') return value;
  return Array.isArray(value) ? (value.find((item): item is string => typeof item === 'string') ?? null) : null;
}

/** Reads a query parameter as non-blank text. */
function filled(query: RouteQuery, name: string): string | null {
  const value = text(query[name])?.trim();
  return value ? value : null;
}

/** Keeps a path the fe sdk's return-URL rule accepts as local; anything else is `null`. */
export function readLocalPath(value: string | null): string | null {
  return value !== null && ReturnUrlExtensions.isLocal(value) ? value : null;
}

/** Reads where a hosted page continues to and, when that is an authorization request, the app it serves. */
export function readSignInRequest(query: RouteQuery): SignInRequest {
  const returnUrl = readLocalPath(text(query[HostedPageRouteConstants.returnUrlParameter]));
  if (!returnUrl) return { returnUrl: '/', clientId: null };
  const clientId = new URL(returnUrl, 'https://identity.invalid').searchParams.get(
    HostedPageRouteConstants.clientIdParameter,
  );
  return { returnUrl, clientId: clientId || null };
}

/** Names the OIDC authorization parameters that ask for a fresh sign-in, whatever session stands. */
const FreshSignInParameter = { prompt: 'prompt', maxAge: 'max_age' } as const;

/** Whether the return URL asks for a fresh sign-in: the server's sealed marker, `prompt=login` or `max_age`. */
export function isFreshSignInRequested(returnUrl: string): boolean {
  const query = new URL(returnUrl, 'https://identity.invalid').searchParams;
  return (
    query.has(HostedPageRouteConstants.freshSignInParameter) ||
    query.getAll(FreshSignInParameter.prompt).some((prompt) => prompt.split(' ').includes('login')) ||
    query.has(FreshSignInParameter.maxAge)
  );
}

/** Reads the token an invitation link carries (`?invitation=`); `null` without one. */
export function readInvitationToken(query: RouteQuery): string | null {
  return filled(query, HostedPageRouteConstants.invitationParameter);
}

/** Reads an emailed link's one-time token: in its fragment, else in the query of an older link. */
function readLinkToken(query: RouteQuery, hash: string): string | null {
  return readFragmentToken(hash) ?? filled(query, HostedPageRouteConstants.tokenParameter);
}

/** Reads the account and token an email confirmation link carries; `null` when either is missing. */
export function readConfirmEmailRequest(query: RouteQuery, hash: string) {
  const userId = filled(query, HostedPageRouteConstants.userIdParameter);
  const token = readLinkToken(query, hash);
  return userId && token ? { userId, token } : null;
}

/** Reads the email and token a password reset link carries; `null` when either is missing. */
export function readResetPasswordRequest(query: RouteQuery, hash: string) {
  const email = filled(query, HostedPageRouteConstants.emailParameter);
  const token = readLinkToken(query, hash);
  return email && token ? { email, token } : null;
}

/** Reads the fragment's `#token=` as the router decoded it, so `+` stays; `null` without one. */
export function readFragmentToken(hash: string): string | null {
  const prefix = `${HostedPageRouteConstants.tokenParameter}=`;
  const entry = hash
    .replace(/^#/, '')
    .split('&')
    .find((part) => part.startsWith(prefix));
  const token = entry?.slice(prefix.length).trim();
  return token ? token : null;
}

/** Returns a query without the one-time token, for the route that replaces a link's address once the token is read. */
export function withoutLinkToken<Value>(query: Readonly<Record<string, Value>>): Record<string, Value> {
  return Object.fromEntries(Object.entries(query).filter(([name]) => name !== HostedPageRouteConstants.tokenParameter));
}

/** Returns the return URL an emailed link carries back: none for `/`, where the pages continue anyway. */
export function emailedReturnUrl(returnUrl: string): string | null {
  return returnUrl === '/' ? null : returnUrl;
}

/** Builds a hosted page's link that keeps the return URL, which `/` needs no parameter for. */
export function hostedHref(path: string, returnUrl: string): string {
  return returnUrl === '/'
    ? path
    : `${path}?${new URLSearchParams({ [HostedPageRouteConstants.returnUrlParameter]: returnUrl })}`;
}
