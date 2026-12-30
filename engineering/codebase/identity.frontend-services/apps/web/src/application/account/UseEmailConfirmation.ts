import { useAbortableRequest } from '@wod-sdk-beta/fe/foundation/async';
import { ResultExtensions } from '@wod-sdk-beta/fe/foundation/results';
import type { ConfirmEmailApiRequest } from '@wod-sdk-beta/fe-identity/contracts';
import { computed, onMounted } from 'vue';
import { accountApi } from '../../integration/account';

/** Confirms the email a link names, once on mount, by a `POST` with the token in the body. */
export function useEmailConfirmation(request: ConfirmEmailApiRequest | null) {
  const {
    value: confirmed,
    failure,
    run,
  } = useAbortableRequest(async (signal, sent: ConfirmEmailApiRequest) => {
    const result = await accountApi.confirmEmail(sent, signal);
    // The route answers with no body, so a success says so itself.
    return result.ok ? ResultExtensions.ok(true) : result;
  });
  const isConfirmed = computed(() => confirmed.value === true);
  const isConfirming = computed(() => request !== null && confirmed.value === null && failure.value === null);

  onMounted(() => {
    if (request) void run(request);
  });

  return { isConfirming, isConfirmed, failure };
}
