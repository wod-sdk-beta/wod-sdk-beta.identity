<script lang="ts">
/** @internal The sidebar's width, which the brand above it shares. */
const SidebarWidth = '248px';

/** Defines props for the console layout. */
export interface ConsoleLayoutProps {
  /** The current path: marks the current place and reloads the session when it changes. */
  readonly path: string;

  /** Leaves for the sign-in page, which comes back here. */
  readonly onSignInRequired: () => void;

  /** Leaves for the sign-in page once the person signed out. */
  readonly onSignedOut: () => void;

  /** Opens another page of the app, such as the account security page. */
  readonly onNavigate: (path: string) => void;
}
</script>
<script setup lang="ts">
import { HostedPageRouteConstants } from '@wod-sdk-beta/fe-identity/contracts';
import { Breakpoint } from '@wod-sdk-beta/fe/foundation/device';
import { Padding, Severity, Shape, Size, Tone } from '@wod-sdk-beta/fe/foundation/styles';
import { useSystemStatus } from '@wod-sdk-beta/fe/foundation/system';
import { Button, ButtonVariant } from '@wod-sdk-beta/fe/presentation/actions';
import { InertPill } from '@wod-sdk-beta/fe/presentation/display';
import { AlertSimple, Spinner } from '@wod-sdk-beta/fe/presentation/feedback';
import {
  AppShell,
  AppShellContent,
  AppShellHeader,
  AppShellHeaderHeight,
  AppShellMain,
  AppShellSidebar,
  ContainerLayoutSize,
  NavbarVariant,
} from '@wod-sdk-beta/fe/presentation/layout';
import { AccountMenu, MenuItem, type AccountMenuVersion } from '@wod-sdk-beta/fe/presentation/nav';
import { computed, shallowRef, watch } from 'vue';
import { RouterLink, RouterView } from 'vue-router';
import { useSignInOptions } from '../../../application/account';
import { ConsolePaths, provideConsoleContext, useConsoleSession } from '../../../application/console';
import ConsoleBrand from '../components/ConsoleBrand.vue';
import ConsoleIcon from '../components/ConsoleIcon.vue';
import { ConsoleIconName } from '../components/ConsoleIconName';
import ConsoleNav from '../components/ConsoleNav.vue';

/** Renders the console's shell once the session resolves, or its loading, denied and failure states. */
defineOptions({ name: 'ConsoleLayout' });

const props = defineProps<ConsoleLayoutProps>();

const appVersion = __APP_VERSION__;
const { session, isLoading, isDenied, failure, refresh, createOrganization, signOut, isSigningOut, signOutFailure } =
  useConsoleSession({
    onSignInRequired: () => props.onSignInRequired(),
    onSignedOut: () => props.onSignedOut(),
  });
const { status } = useSystemStatus();
const { options } = useSignInOptions(null);
provideConsoleContext({ session, options, status, createOrganization });

/** Whether the navigation drawer is open, below `lg`. */
const isNavOpen = shallowRef(false);

watch(
  () => props.path,
  () => {
    isNavOpen.value = false;
    void refresh();
  },
);

/** Opens the hosted account security page: password, sessions and linked sign-ins. */
function openAccountSecurity() {
  props.onNavigate(HostedPageRouteConstants.accountSecurity);
}

const brandName = computed(() => options.value?.brandName || 'Identity');

/** The account menu's second line: the person's instance roles, when they hold any. */
const rolesLine = computed(() => session.value?.roles.join(', ') || undefined);

/** The console's and the service's versions, the service's build commit apart. */
const versions = computed<ReadonlyArray<AccountMenuVersion>>(() => {
  const [api, commit] = (status.value?.version ?? '…').split('+');
  return [
    { label: 'Console', version: appVersion },
    { label: 'API', version: api || '…', ...(commit ? { commit } : {}) },
  ];
});
</script>

<template>
  <div v-if="isLoading" class="grid min-h-dvh place-items-center px-4 font-sans text-foreground">
    <p class="flex items-center gap-2 text-muted-foreground"><Spinner /> Loading the console…</p>
  </div>
  <main
    v-else-if="isDenied"
    class="mx-auto flex min-h-dvh w-full max-w-md flex-col justify-center gap-4 px-4 py-10 font-sans text-foreground"
  >
    <AlertSimple :severity="Severity.Warning">
      This account has no console access. Sign in with an account that holds an instance role or manages an
      organization.
    </AlertSimple>
    <AlertSimple v-if="signOutFailure" :severity="Severity.Danger">We could not sign you out. Try again.</AlertSimple>
    <Button :variant="ButtonVariant.Outline" :tone="Tone.Neutral" :is-loading="isSigningOut" @click="signOut">
      Sign out
    </Button>
  </main>
  <main v-else-if="failure" class="mx-auto flex min-h-dvh w-full max-w-md flex-col justify-center px-4 font-sans">
    <AlertSimple :severity="Severity.Danger">We could not load the console. Reload the page to try again.</AlertSimple>
  </main>
  <AppShell
    v-else-if="session"
    class="surface-ambient font-sans"
    :sidebar-breakpoint="Breakpoint.Lg"
    :sidebar-width="SidebarWidth"
    :sidebar-open="isNavOpen"
    @update:sidebar-open="isNavOpen = $event"
  >
    <AppShellHeader :height="AppShellHeaderHeight.Auto" :variant="NavbarVariant.Glass" class="p-0">
      <div class="flex w-full min-w-0 items-stretch">
        <!-- From `lg` up, the brand sits above the sidebar, as wide as it. -->
        <div class="hidden shrink-0 items-center border-r border-border px-4 lg:flex" :style="{ width: SidebarWidth }">
          <RouterLink :to="ConsolePaths.overview()" class="min-w-0" aria-label="Console overview">
            <ConsoleBrand :brand-name="brandName" />
          </RouterLink>
        </div>
        <div class="flex min-h-14 min-w-0 flex-1 items-center gap-2 px-4 py-2 lg:px-6">
          <Button
            :variant="ButtonVariant.Ghost"
            :tone="Tone.Neutral"
            :size="Size.Md"
            :shape="Shape.Square"
            class="shrink-0 lg:hidden"
            aria-label="Open navigation"
            :aria-expanded="isNavOpen"
            @click="isNavOpen = true"
          >
            <ConsoleIcon :name="ConsoleIconName.Menu" :size="18" />
          </Button>
          <RouterLink :to="ConsolePaths.overview()" class="min-w-0 lg:hidden" aria-label="Console overview">
            <ConsoleBrand :brand-name="brandName" />
          </RouterLink>
          <div class="ms-auto flex min-w-0 items-center gap-3">
            <div class="hidden min-w-0 flex-col items-end gap-0.5 sm:flex" aria-label="Signed in">
              <span class="max-w-56 truncate text-sm font-medium text-foreground">{{ session.name }}</span>
              <span v-if="session.roles.length" class="flex gap-1" aria-label="Instance roles">
                <InertPill v-for="role in session.roles" :key="role" :size="Size.Sm">{{ role }}</InertPill>
              </span>
            </div>
            <AccountMenu
              :name="session.name"
              :description="rolesLine"
              :versions="versions"
              :is-loading="isSigningOut"
              @sign-out="signOut"
            >
              <template #items>
                <MenuItem @select="openAccountSecurity"> Account security </MenuItem>
              </template>
            </AccountMenu>
          </div>
        </div>
      </div>
    </AppShellHeader>
    <AppShellSidebar :variant="NavbarVariant.Glass">
      <ConsoleNav :session="session" :path="props.path" @navigate="isNavOpen = false" />
    </AppShellSidebar>
    <AppShellMain>
      <AppShellContent :gutter="Padding.Lg" :max-width="ContainerLayoutSize.Xl">
        <AlertSimple v-if="signOutFailure" :severity="Severity.Danger" class="mb-6">
          We could not sign you out. Try again.
        </AlertSimple>
        <RouterView />
      </AppShellContent>
    </AppShellMain>
  </AppShell>
</template>
