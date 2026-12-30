<script lang="ts">
import type { SignInRequest } from '../../../domain/account';

/** Defines props for the sign-up page. */
export interface SignUpPageProps {
  /** Where the person continues once signed in, decoded from the route. */
  readonly request: SignInRequest;

  /** The token of the invitation link that opened the page; `null` without one. */
  readonly invitationToken: string | null;

  /** This page's own path with its query, where signing in first leads back to. */
  readonly selfHref: string;

  /** Leaves for the return URL, which may be a server route. */
  readonly onContinue: (url: string) => void;

  /** Opens another hosted page in the app. */
  readonly onNavigate: (path: string) => void;
}
</script>
<script setup lang="ts">
import {
  HostedPageRouteConstants,
  InvitationStatus,
  SignInMethodIdConstants,
  SignUpMode,
} from '@wod-sdk-beta/fe-identity/contracts';
import { InviteSignUpForm, PhoneCodeSignIn, SignUpForm } from '@wod-sdk-beta/fe-identity/kit';
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { Button } from '@wod-sdk-beta/fe/presentation/actions';
import { AlertSimple } from '@wod-sdk-beta/fe/presentation/feedback';
import { DividerLayout } from '@wod-sdk-beta/fe/presentation/layout';
import { computed, shallowRef } from 'vue';
import { emailedReturnUrl, hostedHref, useHostedOptions, useInvitation } from '../../../application/account';
import HostedPage from '../../common/layout/HostedPage.vue';

/** Renders account creation: by an invitation link, by open sign-up, or the by-invitation-only notice. */
defineOptions({ name: 'SignUpPage' });

const props = defineProps<SignUpPageProps>();

const { options, failure: optionsFailure } = useHostedOptions();
const { invitation, failure, isSignedIn, isLoading, accept } = useInvitation(props.invitationToken);
const signInHref = hostedHref(HostedPageRouteConstants.signIn, props.request.returnUrl);
const returnUrl = emailedReturnUrl(props.request.returnUrl);
/** Signing in first comes back here, to join with the link. */
const signInToJoinHref = hostedHref(HostedPageRouteConstants.signIn, props.selfHref);
const isJoining = shallowRef(false);
const joinFailure = shallowRef<string | null>(null);

const unavailable: Record<Exclude<InvitationStatus, typeof InvitationStatus.Pending>, string> = {
  [InvitationStatus.Expired]: 'This invitation has expired. Ask for a new link.',
  [InvitationStatus.Accepted]: 'This invitation was already used. Ask for a new link.',
  [InvitationStatus.Revoked]: 'This invitation was withdrawn.',
};

/** Whether the email and password form signs up: the password method is on and the instance takes emails. */
const isEmailSignUpOn = computed(
  () =>
    options.value?.isEmailEnabled === true &&
    options.value.methods.some((method) => method.id === SignInMethodIdConstants.password),
);
/** Offers the form while sign-up is open by email, or while the declaration failed to load. */
const isFormOffered = computed(
  () => (options.value?.signUpMode === SignUpMode.Open && isEmailSignUpOn.value) || optionsFailure.value !== null,
);
/** The phone method an open, phone-only instance signs up with: its first sign-in creates the person. */
const openPhoneMethod = computed(() =>
  options.value?.signUpMode === SignUpMode.Open && !isEmailSignUpOn.value
    ? (options.value.methods.find((method) => method.id === SignInMethodIdConstants.phoneCode) ?? null)
    : null,
);
const isPending = computed(() => invitation.value?.status === InvitationStatus.Pending);
/** What the link offers, and the identifier it is for when it names one. */
const invitationText = computed(() => {
  const offer = invitation.value;
  if (!offer) return '';
  const hint = offer.phoneNumberHint ?? offer.emailHint;
  const invited = `You are invited to join ${offer.organizationName} as ${offer.role}.`;
  return hint ? `${invited} The link is for ${hint}.` : invited;
});
/** Signing in from a pending link comes back here to join; otherwise it continues as sign-in does. */
const footerSignInHref = computed(() =>
  props.invitationToken && isPending.value && !isSignedIn.value ? signInToJoinHref : signInHref,
);
/** Why the link no longer works; `null` while it is pending or not loaded. */
const unavailableMessage = computed(() => {
  const status = invitation.value?.status;
  return status && status !== InvitationStatus.Pending ? unavailable[status] : null;
});

function continueToReturnUrl() {
  props.onContinue(props.request.returnUrl);
}

/** Sends a person who joined but has a second factor to sign in, continuing to the return URL after. */
function signInToContinue() {
  props.onNavigate(signInHref);
}

async function join() {
  if (!props.invitationToken) return;
  isJoining.value = true;
  joinFailure.value = null;
  const result = await accept();
  isJoining.value = false;
  if (result.ok) continueToReturnUrl();
  else joinFailure.value = result.failure.message || 'We could not add you. Try again.';
}
</script>

<template>
  <HostedPage :title="invitationToken ? 'Join' : 'Sign up'">
    <template v-if="invitationToken">
      <p v-if="isLoading" class="text-sm text-muted-foreground">Reading the invitation…</p>
      <AlertSimple v-else-if="failure" :severity="Severity.Danger">
        This invitation link is not valid. Check the link, or ask for a new one.
      </AlertSimple>
      <AlertSimple v-else-if="unavailableMessage" :severity="Severity.Warning">{{ unavailableMessage }}</AlertSimple>
      <template v-else-if="invitation">
        <p class="text-sm">{{ invitationText }}</p>
        <template v-if="isSignedIn">
          <AlertSimple v-if="joinFailure" :severity="Severity.Danger">{{ joinFailure }}</AlertSimple>
          <Button :type="ButtonType.Button" is-full-width :is-loading="isJoining" @click="join">
            Join {{ invitation.organizationName }}
          </Button>
        </template>
        <template v-else-if="options">
          <template v-for="(method, index) in options.methods" :key="method.id">
            <DividerLayout v-if="index > 0" label="or" />
            <section :aria-label="method.id === SignInMethodIdConstants.password ? 'Email' : 'Phone'">
              <SignUpForm
                v-if="method.id === SignInMethodIdConstants.password && options.isEmailEnabled"
                :sign-in-href="signInHref"
                :password-rules="options.passwordRules"
                :invitation-token="invitationToken"
                :return-url="returnUrl"
              />
              <InviteSignUpForm
                v-else-if="method.id === SignInMethodIdConstants.phoneCode"
                :invitation-token="invitationToken"
                :profile="options.signUpProfile"
                :client-id="request.clientId"
                :trusted-contact-hint="invitation.trustedContactHint"
                :code-rules="method.codeRules"
                :is-persistence-offered="options.isPersistenceOffered"
                @signed-up="continueToReturnUrl"
                @sign-in-required="signInToContinue"
              />
            </section>
          </template>
        </template>
      </template>
    </template>
    <SignUpForm
      v-else-if="isFormOffered"
      :sign-in-href="signInHref"
      :password-rules="options?.passwordRules"
      :return-url="returnUrl"
    />
    <PhoneCodeSignIn
      v-else-if="openPhoneMethod?.id === SignInMethodIdConstants.phoneCode"
      :client-id="request.clientId"
      :countries="openPhoneMethod.countries"
      :code-rules="openPhoneMethod.codeRules"
      @signed-in="continueToReturnUrl"
    />
    <AlertSimple v-else-if="options" :severity="Severity.Info">
      Sign-up is by invitation only. Ask an admin of your organization for an invitation link.
    </AlertSimple>
    <template #footer>
      <p class="text-muted-foreground">
        Already have an account?
        <a :href="footerSignInHref" class="font-medium text-primary underline-offset-4 hover:underline">Sign in</a>
      </p>
    </template>
  </HostedPage>
</template>
