import { useAbortableRequest } from '@wod-sdk-beta/fe/foundation/async';
import { onMounted, shallowRef } from 'vue';
import { accountApi } from '../../integration/account';
import { isFreshSignInRequested } from './ReadAccountRequests';

/** Sends a person already signed in on to the return URL, unless it asks for a fresh sign-in. */
export function useSignedInGate(returnUrl: string, onSignedIn: () => void) {
  const isChecking = shallowRef(!isFreshSignInRequested(returnUrl));
  const { run } = useAbortableRequest((signal) => accountApi.getAccountInfo(signal));

  onMounted(async () => {
    if (!isChecking.value) return;
    if (await run()) onSignedIn();
    else isChecking.value = false;
  });

  return { isChecking };
}
