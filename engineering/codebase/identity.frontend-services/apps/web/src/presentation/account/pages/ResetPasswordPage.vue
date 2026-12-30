<script lang="ts">
/** Defines props for the password reset page. */
export interface ResetPasswordPageProps {
  /** The email and token the link carried, or `null` for an incomplete link. */
  readonly request: { readonly email: string; readonly token: string } | null;

  /** Where the person continues once signed in, from the link's `returnUrl`; `/` without one. */
  readonly returnUrl: string;

  /** Clears the token from the address bar and the history, whichever part of the URL carried it. */
  readonly onTokenRead: () => void;
}
</script>
<script setup lang="ts">
import { HostedPageRouteConstants } from '@wod-sdk-beta/fe-identity/contracts';
import { ResetPasswordForm } from '@wod-sdk-beta/fe-identity/kit';
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { AlertSimple } from '@wod-sdk-beta/fe/presentation/feedback';
import { onMounted } from 'vue';
import { hostedHref, useHostedOptions } from '../../../application/account';
import HostedPage from '../../common/layout/HostedPage.vue';

/** Renders the password reset of an emailed link, then offers sign-in to its return URL. */
defineOptions({ name: 'ResetPasswordPage' });

const props = defineProps<ResetPasswordPageProps>();

/** Kept from the first render: clearing the token re-decodes the route without it. */
const request = props.request;
const { options } = useHostedOptions();
const signInHref = hostedHref(HostedPageRouteConstants.signIn, props.returnUrl);
const forgotPasswordHref = hostedHref(HostedPageRouteConstants.forgotPassword, props.returnUrl);

onMounted(() => props.onTokenRead());
</script>

<template>
  <HostedPage title="Choose a new password">
    <ResetPasswordForm
      v-if="request"
      :email="request.email"
      :token="request.token"
      :sign-in-href="signInHref"
      :password-rules="options?.passwordRules"
    />
    <AlertSimple v-else :severity="Severity.Danger">
      This link is incomplete. Open the link from the email again.
    </AlertSimple>
    <template #footer>
      <a :href="forgotPasswordHref" class="font-medium text-primary underline-offset-4 hover:underline">
        Send a new reset link
      </a>
    </template>
  </HostedPage>
</template>
