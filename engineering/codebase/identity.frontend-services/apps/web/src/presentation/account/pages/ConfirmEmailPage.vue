<script setup lang="ts">
import { HostedPageRouteConstants, type ConfirmEmailApiRequest } from '@wod-sdk-beta/fe-identity/contracts';
import { ApiFailureExtensions } from '@wod-sdk-beta/fe/foundation/http';
import { Button } from '@wod-sdk-beta/fe/presentation/actions';
import { AlertSimple, Spinner } from '@wod-sdk-beta/fe/presentation/feedback';
import { onMounted } from 'vue';
import { hostedHref, useEmailConfirmation } from '../../../application/account';
import HostedPage from '../../common/layout/HostedPage.vue';

/**
 * Confirms the email an emailed link names, then offers the sign-in, which continues to the link's return URL. The token
 * comes from the URL fragment, or the query of a link sent before; the page clears it once read.
 */
defineOptions({ name: 'ConfirmEmailPage' });

const props = defineProps<{
  /** The account and token the link carried, or `null` for an incomplete link. */
  request: ConfirmEmailApiRequest | null;
  /** Where the person continues once signed in, from the link's `returnUrl`; `/` without one. */
  returnUrl: string;
  /** Clears the token from the address bar and the history, whichever part of the URL carried it. */
  onTokenRead: () => void;
}>();

/** Kept from the first render: clearing the token re-decodes the route without it. */
const request = props.request;
const { isConfirming, isConfirmed, failure } = useEmailConfirmation(request);
const signInHref = hostedHref(HostedPageRouteConstants.signIn, props.returnUrl);

onMounted(() => props.onTokenRead());
</script>

<template>
  <HostedPage title="Confirm your email">
    <AlertSimple v-if="!request" severity="danger">
      This link is incomplete. Open the link from the email again.
    </AlertSimple>
    <p v-else-if="isConfirming" class="flex items-center gap-2 text-muted-foreground">
      <Spinner /> Confirming your email…
    </p>
    <template v-else-if="isConfirmed">
      <AlertSimple severity="success">Your email is confirmed.</AlertSimple>
      <Button as-child is-full-width><a :href="signInHref">Sign in</a></Button>
    </template>
    <AlertSimple v-else severity="danger">
      {{ ApiFailureExtensions.reason(failure, { fallback: 'This link is invalid or has expired.' }) }}
    </AlertSimple>
  </HostedPage>
</template>
