<script lang="ts">
import type { AppError, Result } from '@wod-sdk-beta/fe/foundation/results';
import type { TwoFactorChallengeDto } from '../../../../contracts';
import type { SecondFactor } from './SecondFactor';

/** Defines props for the second-factor step. */
export interface SecondFactorFormProps {
  /** The challenge the first factor answered with. */
  readonly challenge: TwoFactorChallengeDto;

  /** Completes the sign-in with the entered factor; a failure shows above the button. */
  readonly complete: (factor: SecondFactor, signal: AbortSignal) => Promise<Result<unknown, AppError>>;
}
</script>
<script setup lang="ts">
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import { Tone } from '@wod-sdk-beta/fe/foundation/styles';
import { object } from '@wod-sdk-beta/fe/foundation/validators';
import { Button, ButtonVariant } from '@wod-sdk-beta/fe/presentation/actions';
import { FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { Field, RadioField, RadioGroup, TextInput } from '@wod-sdk-beta/fe/presentation/forms';
import { computed, onScopeDispose, shallowRef } from 'vue';
import { readTwoFactorChallenge } from '../../../account/AccountProblems';
import { useAccountForm, useAccountText } from '../../../account/hooks';
import { requiredText } from '../../../account/validation';

/** Renders the second-factor step of a sign-in: a code of a listed method, or a recovery code. */
defineOptions({ name: 'SecondFactorForm' });

const props = defineProps<SecondFactorFormProps>();

const emit = defineEmits<{
  /** Fires when the person starts the sign-in again. */
  restart: [];
}>();

const t = useAccountText();
const authenticatorMethod = 'authenticator';
const isRecoveryCode = shallowRef(false);
/** The method the code is entered for: the challenge's own until the person picks another. */
const method = shallowRef<string | null>(props.challenge.twoFactorMethod);
/** The delivered method whose code is out; picking any other delivered method asks the service to send its code. */
const sentMethod = shallowRef<string | null>(props.challenge.twoFactorMethod);
const isPicking = shallowRef(false);
const pickFailure = shallowRef<AppError | null>(null);
const controller = new AbortController();
const isAuthenticator = computed(() => isAuthenticatorName(method.value));
const offeredMethods = computed(() => props.challenge.twoFactorMethods);
const isChoiceOffered = computed(() => offeredMethods.value.length > 1);

function isAuthenticatorName(name: string | null) {
  return !name || name.toLowerCase() === authenticatorMethod;
}

/** Names a method for the choice: the authenticator app, or the method's own name capitalised. */
function methodText(name: string) {
  if (isAuthenticatorName(name)) return t('SecondFactorForm.methodAuthenticator', 'Authenticator app');
  return t(`SecondFactorForm.method.${name}`, name.charAt(0).toUpperCase() + name.slice(1));
}

const form = useAccountForm({
  defaultValues: { code: '' },
  schema: object({ code: requiredText() }),
  onSubmit: (values, { signal }) => {
    const code = values.code.trim();
    if (isRecoveryCode.value) return props.complete({ recoveryCode: code }, signal);
    const chosen = isChoiceOffered.value && method.value ? { twoFactorMethod: method.value } : {};
    return props.complete({ twoFactorCode: code, ...chosen }, signal);
  },
});

/** Switches the code to the method picked; a delivered method not yet sent is asked to send its code first. */
async function pickMethod(value: string | null) {
  if (!value || value === method.value || isPicking.value) return;
  pickFailure.value = null;
  if (isAuthenticatorName(value) || value === sentMethod.value) {
    method.value = value;
    form.reset();
    return;
  }
  isPicking.value = true;
  const sent = await props.complete({ twoFactorMethod: value }, controller.signal);
  isPicking.value = false;
  if (controller.signal.aborted) return;
  // The service answers the challenge again, with the code on its way: that is the success of a send.
  const challenge = sent.ok ? null : readTwoFactorChallenge(sent.failure);
  if (challenge) {
    method.value = value;
    sentMethod.value = challenge.twoFactorMethod ?? value;
    form.reset();
  } else if (!sent.ok) {
    pickFailure.value = sent.failure;
  }
}

onScopeDispose(() => controller.abort());

function toggleRecoveryCode() {
  isRecoveryCode.value = !isRecoveryCode.value;
  form.reset();
}
</script>

<template>
  <form class="flex flex-col gap-4" novalidate @submit="form.handleSubmit">
    <p class="text-sm text-muted-foreground">
      <template v-if="isRecoveryCode">
        {{ t('SecondFactorForm.recoveryIntro', 'Enter one of the recovery codes you saved. Each code works once.') }}
      </template>
      <template v-else-if="isAuthenticator">
        {{ t('SecondFactorForm.authenticatorIntro', 'Enter the code from your authenticator app.') }}
      </template>
      <template v-else>{{ t('SecondFactorForm.sentIntro', 'Enter the code we sent you.') }}</template>
    </p>
    <RadioGroup
      v-if="isChoiceOffered && !isRecoveryCode"
      name="twoFactorMethod"
      :model-value="method"
      :label="t('SecondFactorForm.method', 'How do you want to confirm?')"
      @update:model-value="pickMethod"
    >
      <RadioField v-for="name in offeredMethods" :key="name" :value="name" :label="methodText(name)" />
    </RadioGroup>
    <FailureAlert :failure="pickFailure" />
    <Field
      v-slot="{ field }"
      :field="form.field('code')"
      is-required
      :label="isRecoveryCode ? t('SecondFactorForm.recoveryCode', 'Recovery code') : t('SecondFactorForm.code', 'Code')"
    >
      <TextInput
        v-model="field.value"
        :name="isRecoveryCode ? 'recoveryCode' : 'twoFactorCode'"
        :inputmode="isRecoveryCode ? 'text' : 'numeric'"
        autocomplete="one-time-code"
        @blur="field.onBlur"
      />
    </Field>
    <FailureAlert :failure="form.state.submitError" />
    <Button :type="ButtonType.Submit" is-full-width :is-loading="form.state.isSubmitting">
      {{ t('SecondFactorForm.submit', 'Sign in') }}
    </Button>
    <div class="flex flex-wrap justify-between gap-2">
      <Button :type="ButtonType.Button" :variant="ButtonVariant.Ghost" :tone="Tone.Neutral" @click="toggleRecoveryCode">
        <template v-if="isRecoveryCode">{{ t('SecondFactorForm.useCode', 'Use a code instead') }}</template>
        <template v-else>{{ t('SecondFactorForm.useRecoveryCode', 'Use a recovery code') }}</template>
      </Button>
      <Button :type="ButtonType.Button" :variant="ButtonVariant.Ghost" :tone="Tone.Neutral" @click="emit('restart')">
        {{ t('SecondFactorForm.restart', 'Start again') }}
      </Button>
    </div>
  </form>
</template>
