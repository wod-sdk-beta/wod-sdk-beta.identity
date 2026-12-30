<script lang="ts">
import type { SignInRequest } from '../../../domain/account';

/** Defines props for the sign-in page. */
export interface SignInPageProps {
  /** Where to continue and the app the sign-in serves, decoded from the route. */
  readonly request: SignInRequest;

  /** Leaves for the return URL, which may be a server route. */
  readonly onContinue: (url: string) => void;
}
</script>
<script setup lang="ts">
import {
  HostedPageRouteConstants,
  type PasswordChangeRequiredDto,
  SignInMethodIdConstants,
  SignUpMode,
} from '@wod-sdk-beta/fe-identity/contracts';
import { ChangePasswordForm, PasswordSignIn, PhoneCodeSignIn } from '@wod-sdk-beta/fe-identity/kit';
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { AlertSimple, Spinner } from '@wod-sdk-beta/fe/presentation/feedback';
import { DividerLayout } from '@wod-sdk-beta/fe/presentation/layout';
import { shallowRef } from 'vue';
import { emailedReturnUrl, hostedHref, useHostedOptions, useSignedInGate } from '../../../application/account';
import HostedPage from '../../common/layout/HostedPage.vue';

/** Renders every enabled sign-in method in the declared order, then continues to the return URL. */
defineOptions({ name: 'SignInPage' });

const props = defineProps<SignInPageProps>();

const { options, failure } = useHostedOptions();
/** The required change in progress: the sign-in set no session, only this ticket. */
const required = shallowRef<PasswordChangeRequiredDto | null>(null);
const isPasswordChanged = shallowRef(false);
const forgotPasswordHref = hostedHref(HostedPageRouteConstants.forgotPassword, props.request.returnUrl);
const signUpHref = hostedHref(HostedPageRouteConstants.signUp, props.request.returnUrl);
const returnUrl = emailedReturnUrl(props.request.returnUrl);

function continueToReturnUrl() {
  props.onContinue(props.request.returnUrl);
}

const { isChecking } = useSignedInGate(props.request.returnUrl, continueToReturnUrl);

function changeRequired(change: PasswordChangeRequiredDto) {
  isPasswordChanged.value = false;
  required.value = change;
}

function passwordChanged() {
  required.value = null;
  isPasswordChanged.value = true;
}
</script>

<template>
  <p v-if="isChecking" class="flex items-center gap-2 text-muted-foreground"><Spinner /> Checking your sign-in…</p>
  <HostedPage v-else :title="required ? 'Change your password' : 'Sign in'">
    <ChangePasswordForm
      v-if="required"
      :ticket="required.ticket"
      :confirmation="required.confirmation"
      :password-rules="options?.passwordRules"
      @changed="passwordChanged"
    />
    <AlertSimple v-else-if="failure" :severity="Severity.Danger">
      We could not load the ways to sign in. Reload the page to try again.
    </AlertSimple>
    <template v-else-if="options">
      <AlertSimple v-if="isPasswordChanged" :severity="Severity.Success">
        Your password is changed. Sign in with the new one.
      </AlertSimple>
      <template v-for="(method, index) in options.methods" :key="method.id">
        <DividerLayout v-if="index > 0" label="or" />
        <section :aria-label="method.id === SignInMethodIdConstants.password ? 'Password' : 'Phone'">
          <PasswordSignIn
            v-if="method.id === SignInMethodIdConstants.password"
            :client-id="request.clientId"
            :forgot-password-href="options.isEmailEnabled ? forgotPasswordHref : undefined"
            :is-persistence-offered="options.isPersistenceOffered"
            :return-url="returnUrl"
            @signed-in="continueToReturnUrl"
            @password-change-required="changeRequired"
          />
          <PhoneCodeSignIn
            v-else-if="method.id === SignInMethodIdConstants.phoneCode"
            :client-id="request.clientId"
            :countries="method.countries"
            :code-rules="method.codeRules"
            :is-persistence-offered="options.isPersistenceOffered"
            :is-trusted-contact-sign-in-enabled="options.isTrustedContactSignInEnabled"
            @signed-in="continueToReturnUrl"
          />
        </section>
      </template>
    </template>
    <template v-if="options?.signUpMode === SignUpMode.Open && !required" #footer>
      <p class="text-muted-foreground">
        New here?
        <a :href="signUpHref" class="font-medium text-primary underline-offset-4 hover:underline">Sign up</a>
      </p>
    </template>
  </HostedPage>
</template>
