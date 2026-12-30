import { useAbortableRequest } from '@wod-sdk-beta/fe/foundation/async';
import { onMounted, toValue, watch, type MaybeRefOrGetter } from 'vue';
import { signInOptionsApi } from '../../integration/account';

/** Loads the sign-in declaration for this component's lifetime, again when `clientId` changes. */
export function useSignInOptions(clientId: MaybeRefOrGetter<string | null>) {
  const {
    value: options,
    failure,
    run,
  } = useAbortableRequest((signal) => signInOptionsApi.get(toValue(clientId), signal));

  onMounted(() => void run());
  watch(
    () => toValue(clientId),
    () => void run(),
  );

  return { options, failure };
}
