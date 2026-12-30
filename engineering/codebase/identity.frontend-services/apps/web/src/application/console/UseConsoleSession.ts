import { useAbortableRequest } from '@wod-sdk-beta/fe/foundation/async';
import type { ApiFailure } from '@wod-sdk-beta/fe/foundation/http';
import { AppErrorType } from '@wod-sdk-beta/fe/foundation/results';
import { computed, onMounted, shallowRef, watch } from 'vue';
import type { ConsoleSession, NewConsoleOrganization } from '../../domain/console/ConsoleSession';
import { accountApi } from '../../integration/account';
import { consoleApi } from '../../integration/console';

/** Holds what the console does when the session ends or is missing. */
export interface ConsoleSessionHandlers {
  /** Runs when nobody is signed in: leaves for the sign-in page, which comes back. */
  readonly onSignInRequired: () => void;
  /** Runs once the person signed out: leaves for the sign-in page. */
  readonly onSignedOut: () => void;
}

/** Loads the console's session for this component's lifetime, with organization creation and sign-out. */
export function useConsoleSession(handlers: ConsoleSessionHandlers) {
  const session = shallowRef<ConsoleSession | null>(null);
  const isDenied = shallowRef(false);
  const failure = shallowRef<ApiFailure | null>(null);
  const isLoading = computed(() => session.value === null && !isDenied.value && failure.value === null);
  const isSigningOut = shallowRef(false);
  const signOutFailure = shallowRef<ApiFailure | null>(null);
  const read = useAbortableRequest((signal) => consoleApi.getSession(signal));

  watch(read.value, (next) => {
    session.value = next;
    isDenied.value = false;
    failure.value = null;
  });
  // A failure other than signed out or denied keeps the session on screen.
  watch(read.failure, (next) => {
    if (next?.type === AppErrorType.Unauthorized) handlers.onSignInRequired();
    else if (next?.type === AppErrorType.Forbidden) {
      session.value = null;
      isDenied.value = true;
    } else if (next && session.value === null) failure.value = next;
  });

  onMounted(() => void refresh());

  /** Reads the session again. */
  async function refresh() {
    await read.run();
  }

  async function createOrganization(request: NewConsoleOrganization, signal?: AbortSignal) {
    const result = await consoleApi.createOrganization(request, signal);
    if (result.ok && session.value)
      session.value = { ...session.value, organizations: [...session.value.organizations, result.value] };
    return result;
  }

  /** Signs out; already signed out counts as done. Any other failure stays on screen. */
  async function signOut() {
    if (isSigningOut.value) return;
    isSigningOut.value = true;
    signOutFailure.value = null;
    const result = await accountApi.signOut();
    isSigningOut.value = false;
    if (result.ok || result.failure.type === AppErrorType.Unauthorized) handlers.onSignedOut();
    else signOutFailure.value = result.failure;
  }

  return { session, isLoading, isDenied, failure, refresh, createOrganization, signOut, isSigningOut, signOutFailure };
}
