<script lang="ts">
import type { SignInRequest } from '../../../domain/account';

/** Defines props for the forgot-password page. */
export interface ForgotPasswordPageProps {
  /** Where the person continues once signed in, decoded from the route. */
  readonly request: SignInRequest;
}
</script>
<script setup lang="ts">
import { HostedPageRouteConstants } from '@wod-sdk-beta/fe-identity/contracts';
import { ForgotPasswordForm } from '@wod-sdk-beta/fe-identity/kit';
import { emailedReturnUrl, hostedHref } from '../../../application/account';
import HostedPage from '../../common/layout/HostedPage.vue';

/** Sends a password reset link. */
defineOptions({ name: 'ForgotPasswordPage' });

const props = defineProps<ForgotPasswordPageProps>();

const signInHref = hostedHref(HostedPageRouteConstants.signIn, props.request.returnUrl);
const returnUrl = emailedReturnUrl(props.request.returnUrl);
</script>

<template>
  <HostedPage title="Reset your password">
    <ForgotPasswordForm :return-url="returnUrl" />
    <template #footer>
      <a :href="signInHref" class="font-medium text-primary underline-offset-4 hover:underline">Back to sign-in</a>
    </template>
  </HostedPage>
</template>
