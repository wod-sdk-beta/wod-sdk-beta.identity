<script lang="ts">
/** Defines props for the password change page. */
export interface ChangePasswordPageProps {
  /** The one-time token from the link's fragment, or `null` without one. */
  readonly token: string | null;

  /** Where the person continues once signed in, from the link's `returnUrl`; `/` without one. */
  readonly returnUrl: string;

  /** Clears the fragment, so the token leaves the address bar and the history. */
  readonly onTokenRead: () => void;
}
</script>
<script setup lang="ts">
import { HostedPageRouteConstants } from '@wod-sdk-beta/fe-identity/contracts';
import { ChangePasswordForm } from '@wod-sdk-beta/fe-identity/kit';
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { AlertSimple } from '@wod-sdk-beta/fe/presentation/feedback';
import { onMounted } from 'vue';
import { hostedHref, useHostedOptions } from '../../../application/account';
import HostedPage from '../../common/layout/HostedPage.vue';

/** Spends a password change link: its token comes from the URL fragment, which the page clears once read. */
defineOptions({ name: 'ChangePasswordPage' });

const props = defineProps<ChangePasswordPageProps>();

/** Kept from the first render: clearing the fragment re-decodes the route without it. */
const token = props.token;
const { options } = useHostedOptions();
const signInHref = hostedHref(HostedPageRouteConstants.signIn, props.returnUrl);

onMounted(() => {
  if (token) props.onTokenRead();
});
</script>

<template>
  <HostedPage title="Change your password">
    <ChangePasswordForm v-if="token" :token="token" :password-rules="options?.passwordRules" />
    <AlertSimple v-else :severity="Severity.Danger">
      This link is incomplete. Open the link from the message again.
    </AlertSimple>
    <template #footer>
      <a :href="signInHref" class="font-medium text-primary underline-offset-4 hover:underline">Sign in</a>
    </template>
  </HostedPage>
</template>
