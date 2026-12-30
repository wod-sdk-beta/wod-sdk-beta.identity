<script lang="ts">
import type { AccountClient } from '../../../account';

/** Defines props for the password sign-in. */
export interface PasswordSignInProps {
  /** The account API to call; built from `baseUrl` when omitted. */
  readonly client?: AccountClient;

  /** The service's origin; the consumer's own origin when omitted. */
  readonly baseUrl?: string;

  /** The OIDC client the sign-in serves, recorded by the sign-in log. */
  readonly clientId?: string | null;

  /** Where "Forgot your password?" leads; no link when omitted. */
  readonly forgotPasswordHref?: string;

  /** The identifier the field starts with. */
  readonly initialIdentifier?: string;

  /** Whether to offer "Keep me signed in", as the declaration's `isPersistenceOffered` says. */
  readonly isPersistenceOffered?: boolean;

  /** The local path a resent confirmation link continues to; the service drops anything else. */
  readonly returnUrl?: string | null;
}
</script>
<script setup lang="ts">
import { ButtonType, useStepFocus } from '@wod-sdk-beta/fe/foundation/dom';
import type { ApiFailure } from '@wod-sdk-beta/fe/foundation/http';
import { AppErrorType, ResultExtensions } from '@wod-sdk-beta/fe/foundation/results';
import { Severity, Tone } from '@wod-sdk-beta/fe/foundation/styles';
import { Button, ButtonVariant } from '@wod-sdk-beta/fe/presentation/actions';
import { AlertSimple, FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { CheckboxField, Field, PasswordInput, TextInput } from '@wod-sdk-beta/fe/presentation/forms';
import { computed, shallowRef, useTemplateRef } from 'vue';
import {
  IdentityErrorCodeConstants,
  type PasswordChangeRequiredDto,
  type TwoFactorChallengeDto,
} from '../../../../contracts';
import { readIdentityCode, readTwoFactorChallenge } from '../../../account/AccountProblems';
import { useAccountClient, useAccountForm, useAccountText } from '../../../account/hooks';
import { SecondFactorForm, type SecondFactor } from '../secondFactorForm';

/** Renders password sign-in by cookie session, with a second-factor step where the account has one. */
defineOptions({ name: 'PasswordSignIn' });

const props = withDefaults(defineProps<PasswordSignInProps>(), {
  client: undefined,
  baseUrl: undefined,
  clientId: null,
  forgotPasswordHref: undefined,
  initialIdentifier: '',
  isPersistenceOffered: false,
  returnUrl: null,
});

const emit = defineEmits<{
  /** Fires once the session cookie is set. */
  signedIn: [];
  /** Fires when the password matched but breaks the current rules: no session, only the change's ticket. */
  passwordChangeRequired: [required: PasswordChangeRequiredDto];
}>();

const client = useAccountClient(props);
const t = useAccountText();
/** The email of an account that must confirm it before signing in, when the identifier was one. */
const unconfirmedEmail = shallowRef<string | null>(null);
const isResent = shallowRef(false);
const isResending = shallowRef(false);
/** The sign-in a second factor completes: the challenge's ticket and the stay-signed-in choice, never the password. */
const pending = shallowRef<{ challenge: TwoFactorChallengeDto; isPersistent: boolean } | null>(null);

const headings = {
  signIn: useTemplateRef<HTMLElement>('signInHeading'),
  secondFactor: useTemplateRef<HTMLElement>('secondFactorHeading'),
};
/** Where the sign-in stands, for the focus: the first factor's form, or the second factor's step. */
const step = computed((): keyof typeof headings => (pending.value ? 'secondFactor' : 'signIn'));
useStepFocus(step, (current) => headings[current].value);

function signedIn(answer: PasswordChangeRequiredDto | null) {
  if (answer) emit('passwordChangeRequired', answer);
  else emit('signedIn');
}

/** Reads whether a refusal is the `403` of an unconfirmed email, which only an email identifier can resend to. */
function isUnconfirmedEmail(failure: ApiFailure, identifier: string) {
  return (
    failure.type === AppErrorType.Forbidden &&
    readIdentityCode(failure) === IdentityErrorCodeConstants.emailConfirmationRequired &&
    identifier.includes('@')
  );
}

const form = useAccountForm({
  defaultValues: { identifier: props.initialIdentifier, password: '', isPersistent: false },
  onSubmit: async (values, { signal }) => {
    unconfirmedEmail.value = null;
    isResent.value = false;
    const isPersistent = props.isPersistenceOffered && values.isPersistent;
    const result = await client.signIn({ ...values, isPersistent }, { clientId: props.clientId, signal });
    if (result.ok) {
      signedIn(result.value);
      return result;
    }
    const challenge = readTwoFactorChallenge(result.failure);
    if (challenge) {
      pending.value = { challenge, isPersistent };
      return ResultExtensions.ok(null);
    }
    if (isUnconfirmedEmail(result.failure, values.identifier)) unconfirmedEmail.value = values.identifier;
    return result;
  },
});

/** Completes the sign-in with the second factor, keeping the first request's `isPersistent`. */
async function completeSecondFactor(factor: SecondFactor, signal: AbortSignal) {
  const current = pending.value;
  if (!current) return ResultExtensions.ok(null);
  const { challenge, isPersistent } = current;
  const method = challenge.twoFactorMethod ? { twoFactorMethod: challenge.twoFactorMethod } : {};
  const completed = await client.signInWithSecondFactor(
    { userId: challenge.userId, ticket: challenge.twoFactorTicket, ...method, ...factor, isPersistent },
    { clientId: props.clientId, signal },
  );
  if (completed.ok) signedIn(completed.value);
  return completed;
}

async function resendConfirmation() {
  if (!unconfirmedEmail.value) return;
  isResending.value = true;
  const result = await client.resendConfirmationEmail({
    email: unconfirmedEmail.value,
    ...(props.returnUrl ? { returnUrl: props.returnUrl } : {}),
  });
  isResending.value = false;
  isResent.value = result.ok;
}
</script>

<template>
  <div v-if="pending" class="flex flex-col gap-4">
    <h2 ref="secondFactorHeading" tabindex="-1" class="sr-only">
      {{ t('PasswordSignIn.secondFactorTitle', 'Two-factor sign-in') }}
    </h2>
    <SecondFactorForm :challenge="pending.challenge" :complete="completeSecondFactor" @restart="pending = null" />
  </div>
  <form v-else class="flex flex-col gap-4" novalidate @submit="form.handleSubmit">
    <h2 ref="signInHeading" tabindex="-1" class="sr-only">{{ t('PasswordSignIn.title', 'Sign in') }}</h2>
    <Field
      v-slot="{ field }"
      :field="form.field('identifier')"
      is-required
      :label="t('PasswordSignIn.identifier', 'Email or user name')"
    >
      <TextInput v-model="field.value" name="identifier" autocomplete="username" @blur="field.onBlur" />
    </Field>
    <Field
      v-slot="{ field }"
      :field="form.field('password')"
      is-required
      :label="t('PasswordSignIn.password', 'Password')"
    >
      <PasswordInput v-model="field.value" name="password" autocomplete="current-password" @blur="field.onBlur" />
    </Field>
    <div
      v-if="isPersistenceOffered || forgotPasswordHref"
      class="-mt-1 flex flex-wrap items-center justify-between gap-x-4 gap-y-2"
    >
      <Field v-if="isPersistenceOffered" v-slot="{ field }" :field="form.field('isPersistent')">
        <CheckboxField
          v-model="field.value"
          :label="t('PasswordSignIn.keepSignedIn', 'Keep me signed in')"
          @blur="field.onBlur"
        />
      </Field>
      <a
        v-if="forgotPasswordHref"
        :href="forgotPasswordHref"
        class="ms-auto text-sm text-primary underline-offset-4 hover:underline"
      >
        {{ t('PasswordSignIn.forgotPassword', 'Forgot your password?') }}
      </a>
    </div>
    <FailureAlert :failure="form.state.submitError" />
    <template v-if="unconfirmedEmail">
      <AlertSimple v-if="isResent" :severity="Severity.Success">
        {{
          t('PasswordSignIn.confirmationResent', 'We sent the confirmation link to {email} again.', {
            email: unconfirmedEmail,
          })
        }}
      </AlertSimple>
      <Button
        v-else
        :type="ButtonType.Button"
        :variant="ButtonVariant.Outline"
        :tone="Tone.Neutral"
        :is-loading="isResending"
        @click="resendConfirmation"
      >
        {{ t('PasswordSignIn.resendConfirmation', 'Send the confirmation email again') }}
      </Button>
    </template>
    <Button :type="ButtonType.Submit" is-full-width :is-loading="form.state.isSubmitting">
      {{ t('PasswordSignIn.submit', 'Sign in') }}
    </Button>
  </form>
</template>
