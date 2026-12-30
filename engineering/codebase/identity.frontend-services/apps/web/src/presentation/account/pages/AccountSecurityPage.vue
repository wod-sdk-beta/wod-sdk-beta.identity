<script lang="ts">
/** Defines props for the account security page. */
export interface AccountSecurityPageProps {
  /** Sends a signed-out person to the sign-in, coming back here. */
  readonly onSignInRequired: () => void;

  /** Sends the person to a sign-in that must not reuse the standing session, coming back here. */
  readonly onFreshSignInRequired: () => void;
}
</script>
<script setup lang="ts">
import { SignInMethodIdConstants } from '@wod-sdk-beta/fe-identity/contracts';
import {
  ChangePasswordForm,
  PhoneSettings,
  SessionList,
  TrustedByList,
  TrustedContactsList,
  TwoFactorSettings,
} from '@wod-sdk-beta/fe-identity/kit';
import { ApiFailureExtensions } from '@wod-sdk-beta/fe/foundation/http';
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { AlertSimple, Spinner } from '@wod-sdk-beta/fe/presentation/feedback';
import { computed } from 'vue';
import { useAccountInfo, useHostedOptions } from '../../../application/account';
import HostedPage from '../../common/layout/HostedPage.vue';

/** Renders the signed-in person's security settings, one block for each feature the service offers. */
defineOptions({ name: 'AccountSecurityPage' });

const props = defineProps<AccountSecurityPageProps>();

const { options } = useHostedOptions();
const { account, failure } = useAccountInfo(() => props.onSignInRequired());
const isPasswordOn = computed(
  () => options.value?.methods.some((method) => method.id === SignInMethodIdConstants.password) ?? true,
);
</script>

<template>
  <HostedPage title="Security">
    <AlertSimple v-if="failure" :severity="Severity.Danger">{{ ApiFailureExtensions.reason(failure) }}</AlertSimple>
    <p v-else-if="!account" class="flex items-center gap-2 text-muted-foreground"><Spinner /> Loading your account…</p>
    <template v-else>
      <p class="text-sm text-muted-foreground">
        Signed in as <span class="font-medium text-foreground">{{ account.email ?? account.userName }}</span>
      </p>
      <section v-if="isPasswordOn" class="flex flex-col gap-3" aria-labelledby="password-heading">
        <h2 id="password-heading" class="text-lg font-semibold">Password</h2>
        <ChangePasswordForm :password-rules="options?.passwordRules" />
      </section>
      <p v-else class="text-sm text-muted-foreground">
        You sign in with your phone number; there is no password to change.
      </p>
      <TwoFactorSettings @sign-in-required="onFreshSignInRequired()" />
      <PhoneSettings @signed-out="onSignInRequired()" />
      <TrustedContactsList :show-empty="options?.isTrustedContactSignInEnabled === true" />
      <TrustedByList />
      <SessionList />
    </template>
  </HostedPage>
</template>
