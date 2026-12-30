<script lang="ts">
import type { ConfirmEmailApiRequest } from '@wod-sdk-beta/fe-identity/contracts';

/** Defines props for the email confirmation page. */
export interface ConfirmEmailPageProps {
  /** The account and token the link carried, or `null` for an incomplete link. */
  readonly request: ConfirmEmailApiRequest | null;

  /** Where the person continues once signed in, from the link's `returnUrl`; `/` without one. */
  readonly returnUrl: string;

  /** Clears the token from the address bar and the history, whichever part of the URL carried it. */
  readonly onTokenRead: () => void;
}
</script>
<script setup lang="ts">
import { HostedPageRouteConstants } from '@wod-sdk-beta/fe-identity/contracts';
import { ApiFailureExtensions } from '@wod-sdk-beta/fe/foundation/http';
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { Button } from '@wod-sdk-beta/fe/presentation/actions';
import { AlertSimple, Spinner } from '@wod-sdk-beta/fe/presentation/feedback';
import { onMounted } from 'vue';
import { hostedHref, useEmailConfirmation } from '../../../application/account';
import HostedPage from '../../common/layout/HostedPage.vue';

/** Renders the confirmation of an emailed link's email, then offers sign-in to its return URL. */
defineOptions({ name: 'ConfirmEmailPage' });

const props = defineProps<ConfirmEmailPageProps>();

/** Kept from the first render: clearing the token re-decodes the route without it. */
const request = props.request;
const { isConfirming, isConfirmed, failure } = useEmailConfirmation(request);
const signInHref = hostedHref(HostedPageRouteConstants.signIn, props.returnUrl);

onMounted(() => props.onTokenRead());
</script>

<template>
  <HostedPage title="Confirm your email">
    <AlertSimple v-if="!request" :severity="Severity.Danger">
      This link is incomplete. Open the link from the email again.
    </AlertSimple>
    <p v-else-if="isConfirming" class="flex items-center gap-2 text-muted-foreground">
      <Spinner /> Confirming your email…
    </p>
    <template v-else-if="isConfirmed">
      <AlertSimple :severity="Severity.Success">Your email is confirmed.</AlertSimple>
      <Button as-child is-full-width><a :href="signInHref">Sign in</a></Button>
    </template>
    <AlertSimple v-else :severity="Severity.Danger">
      {{ ApiFailureExtensions.reason(failure, { fallback: 'This link is invalid or has expired.' }) }}
    </AlertSimple>
  </HostedPage>
</template>
