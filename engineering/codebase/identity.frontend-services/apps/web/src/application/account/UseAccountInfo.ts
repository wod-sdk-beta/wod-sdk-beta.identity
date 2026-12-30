import { useAbortableRequest } from '@wod-sdk-beta/fe/foundation/async';
import { AppErrorType } from '@wod-sdk-beta/fe/foundation/results';
import { computed, onMounted, watch } from 'vue';
import { accountApi } from '../../integration/account';

/** Loads the signed-in account; `onSignedOut` runs when nobody is signed in. */
export function useAccountInfo(onSignedOut: () => void) {
  const {
    value: account,
    failure: loadFailure,
    run,
  } = useAbortableRequest((signal) => accountApi.getAccountInfo(signal));
  /** A `401` is no failure to show: the person is on their way to sign in. */
  const failure = computed(() => (loadFailure.value?.type === AppErrorType.Unauthorized ? null : loadFailure.value));

  watch(loadFailure, (next) => {
    if (next?.type === AppErrorType.Unauthorized) onSignedOut();
  });
  onMounted(() => void run());

  return { account, failure };
}
