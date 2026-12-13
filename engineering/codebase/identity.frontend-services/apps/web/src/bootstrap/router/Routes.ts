import { createAppRouter, lazyPage, RouterHistoryMode, type RouteConfig } from '@wod-sdk-beta/fe/router';
import { HostedPageRouteConstants } from '@wod-sdk-beta/fe-identity/contracts';
import type { RouteLocationNormalizedLoaded, Router } from 'vue-router';
import {
  hostedHref,
  hostedNavigation,
  readConfirmEmailRequest,
  readFragmentToken,
  readInvitationToken,
  readResetPasswordRequest,
  readSignInRequest,
  withoutLinkToken,
} from '../../application/account';
import { ConsolePaths } from '../../application/console';

const pages = HostedPageRouteConstants;

/** Reads a path parameter as text: the value itself, or the first of a repeated one. */
function param(value: string | string[] | undefined): string {
  return (Array.isArray(value) ? value[0] : value) ?? '';
}

/**
 * Builds the callback a link page calls once it holds the link's one-time token: it replaces the address with the same
 * page and query minus the token, and no fragment, so the token leaves the address bar and the history entry.
 */
function tokenReader(route: RouteLocationNormalizedLoaded, router: Router): () => void {
  return () => void router.replace({ path: route.path, query: withoutLinkToken(route.query), hash: '' });
}

/**
 * Holds the route table: the console at the root, its pages as children of one layout route that keeps the app bar and
 * navigation mounted, then the hosted pages as children of another, which keeps the instance's background, brand and
 * card mounted while people move between them.
 */
export const routes: RouteConfig = [
  {
    path: '/',
    id: 'console',
    lazy: lazyPage(
      () => import('../../presentation/console/layout/ConsoleLayout.vue'),
      (route, router) => ({
        path: route.path,
        onSignInRequired: () => void router.replace(hostedHref(pages.signIn, route.fullPath)),
        onSignedOut: () => void router.replace(hostedHref(pages.signIn, ConsolePaths.overview())),
        onNavigate: (path: string) => void router.push(path),
      }),
    ),
    children: [
      {
        index: true,
        id: 'console-overview',
        handle: { title: 'Console' },
        lazy: lazyPage(
          () => import('../../presentation/console/pages/ConsoleOverviewPage.vue'),
          () => ({}),
        ),
      },
      {
        path: ConsolePaths.createOrganization.pattern,
        id: 'create-organization',
        handle: { title: 'Create organization' },
        lazy: lazyPage(
          () => import('../../presentation/console/pages/CreateOrganizationPage.vue'),
          (_route, router) => ({
            onCreated: (organizationId: string) => void router.push(ConsolePaths.members({ organizationId })),
          }),
        ),
      },
      {
        path: ConsolePaths.members.pattern,
        id: 'organization-members',
        handle: { title: 'Members' },
        lazy: lazyPage(
          () => import('../../presentation/console/pages/OrganizationMembersPage.vue'),
          (route) => ({ organizationId: param(route.params['organizationId']) }),
        ),
      },
      {
        path: ConsolePaths.invitations.pattern,
        id: 'organization-invitations',
        handle: { title: 'Invitations' },
        lazy: lazyPage(
          () => import('../../presentation/console/pages/OrganizationInvitationsPage.vue'),
          (route) => ({ organizationId: param(route.params['organizationId']) }),
        ),
      },
    ],
  },
  {
    id: 'hosted',
    lazy: lazyPage(
      () => import('../../presentation/common/layout/HostedLayout.vue'),
      (route, router) => ({
        request: readSignInRequest(route.query),
        onNavigate: (path: string) => void router.push(path),
      }),
    ),
    children: [
      {
        path: pages.signIn,
        id: 'sign-in',
        handle: { title: 'Sign in' },
        lazy: lazyPage(
          () => import('../../presentation/account/pages/SignInPage.vue'),
          (route) => ({
            request: readSignInRequest(route.query),
            onContinue: (url: string) => hostedNavigation.assign(url),
          }),
        ),
      },
      {
        path: pages.signUp,
        id: 'sign-up',
        handle: { title: 'Sign up' },
        lazy: lazyPage(
          () => import('../../presentation/account/pages/SignUpPage.vue'),
          (route, router) => ({
            request: readSignInRequest(route.query),
            invitationToken: readInvitationToken(route.query),
            selfHref: route.fullPath,
            onContinue: (url: string) => hostedNavigation.assign(url),
            onNavigate: (path: string) => void router.push(path),
          }),
        ),
      },
      {
        path: pages.confirmEmail,
        id: 'confirm-email',
        handle: { title: 'Confirm your email' },
        lazy: lazyPage(
          () => import('../../presentation/account/pages/ConfirmEmailPage.vue'),
          (route, router) => ({
            request: readConfirmEmailRequest(route.query, route.hash),
            returnUrl: readSignInRequest(route.query).returnUrl,
            onTokenRead: tokenReader(route, router),
          }),
        ),
      },
      {
        path: pages.forgotPassword,
        id: 'forgot-password',
        handle: { title: 'Reset your password' },
        lazy: lazyPage(
          () => import('../../presentation/account/pages/ForgotPasswordPage.vue'),
          (route) => ({ request: readSignInRequest(route.query) }),
        ),
      },
      {
        path: pages.resetPassword,
        id: 'reset-password',
        handle: { title: 'Choose a new password' },
        lazy: lazyPage(
          () => import('../../presentation/account/pages/ResetPasswordPage.vue'),
          (route, router) => ({
            request: readResetPasswordRequest(route.query, route.hash),
            returnUrl: readSignInRequest(route.query).returnUrl,
            onTokenRead: tokenReader(route, router),
          }),
        ),
      },
      {
        path: pages.changePassword,
        id: 'change-password',
        handle: { title: 'Change your password' },
        lazy: lazyPage(
          () => import('../../presentation/account/pages/ChangePasswordPage.vue'),
          (route, router) => ({
            token: readFragmentToken(route.hash),
            returnUrl: readSignInRequest(route.query).returnUrl,
            onTokenRead: tokenReader(route, router),
          }),
        ),
      },
      {
        path: pages.accountSecurity,
        id: 'account-security',
        handle: { title: 'Security' },
        lazy: lazyPage(
          () => import('../../presentation/account/pages/AccountSecurityPage.vue'),
          (route, router) => ({
            onSignInRequired: () => void router.replace(hostedHref(pages.signIn, route.fullPath)),
            onFreshSignInRequired: () =>
              void router.replace(hostedHref(pages.signIn, `${route.path}?${pages.freshSignInParameter}=1`)),
          }),
        ),
      },
    ],
  },
];

/** Creates the app's router over `history`: the browser's in the app, memory in tests. */
export function createWebRouter(history: RouterHistoryMode = RouterHistoryMode.Browser) {
  return createAppRouter(routes, { titleSuffix: 'Identity', history });
}
