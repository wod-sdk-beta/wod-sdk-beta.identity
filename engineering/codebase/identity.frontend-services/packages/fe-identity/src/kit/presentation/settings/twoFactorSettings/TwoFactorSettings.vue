<script lang="ts">
import type { AccountClient } from '../../../account';

/** Defines props for the two-factor settings. */
export interface TwoFactorSettingsProps {
  /** The account API to call; built from `baseUrl` when omitted. */
  readonly client?: AccountClient;

  /** The service's origin; the consumer's own origin when omitted. */
  readonly baseUrl?: string;
}
</script>
<script setup lang="ts">
import { useAbortableRequest } from '@wod-sdk-beta/fe/foundation/async';
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import { AppErrorType, type AppError, type Result } from '@wod-sdk-beta/fe/foundation/results';
import { Severity, Tone } from '@wod-sdk-beta/fe/foundation/styles';
import { object } from '@wod-sdk-beta/fe/foundation/validators';
import { Button, ButtonVariant } from '@wod-sdk-beta/fe/presentation/actions';
import { AlertSimple, FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { Field, PasswordInput, TextInput } from '@wod-sdk-beta/fe/presentation/forms';
import { computed, onMounted, onScopeDispose, shallowRef } from 'vue';
import {
  IdentityErrorCodeConstants,
  type AuthenticatorSetupDto,
  type TwoFactorProofApiRequest,
  type TwoFactorStatusDto,
} from '../../../../contracts';
import { isIdentityCode, isReauthenticationRequired } from '../../../account/AccountProblems';
import { useAccountClient, useAccountForm, useAccountText } from '../../../account/hooks';
import { requiredText } from '../../../account/validation';
import { TwoFactorAction, TwoFactorStage } from './TwoFactorStage';

/** Renders two-factor settings: turn on, replace the authenticator, new recovery codes, turn off. */
defineOptions({ name: 'TwoFactorSettings' });

const props = withDefaults(defineProps<TwoFactorSettingsProps>(), { client: undefined, baseUrl: undefined });

const emit = defineEmits<{
  /** Fires once two-factor is turned on or off, or its authenticator replaced, with the new state. */
  changed: [status: TwoFactorStatusDto];
  /** Fires when an account with no password must sign in again before two-factor can be turned on. */
  signInRequired: [];
}>();

const client = useAccountClient(props);
const t = useAccountText();
/** The state last read, read again after each change; beside a failed read the block states nothing from it. */
const { value: status, failure: loadFailure, run: load } = useAbortableRequest((signal) => client.getTwoFactor(signal));
/** A service without the route (`404`) is no failure: the block renders nothing. */
const isAbsent = computed(() => loadFailure.value?.type === AppErrorType.NotFound);
const stage = shallowRef<TwoFactorStage>(TwoFactorStage.Idle);
/** The change the proof form guards. */
const action = shallowRef<TwoFactorAction>(TwoFactorAction.Replace);
const isRecoveryCode = shallowRef(false);
/** Whether the proof form opened because the service asked for a proof the block did not know it needed. */
const isProofSurprise = shallowRef(false);
const isStarting = shallowRef(false);
const startFailure = shallowRef<AppError | null>(null);
const isTurnedOff = shallowRef(false);
/** The current password, asked with the first code while two-factor is off. */
const password = shallowRef('');
/** The pending key, while the verify form waits for a code from it. */
const setup = shallowRef<AuthenticatorSetupDto | null>(null);
const recoveryCodes = shallowRef<ReadonlyArray<string>>([]);
const controller = new AbortController();

/** Whether the last accepted change left two-factor on; `null` once a read has told the host of it. */
const isConfirmedEnabled = shallowRef<boolean | null>(null);
const isEnabled = computed(() => isConfirmedEnabled.value ?? status.value?.isEnabled === true);

onMounted(() => void read());
onScopeDispose(() => controller.abort());

/** Explains a refused proof or code in words; `null` leaves the failure's own text to the alert. */
function explain(failure: AppError | null, wrongCode: string): string | null {
  if (!failure) return null;
  if (isReauthenticationRequired(failure)) {
    return t(
      'TwoFactorSettings.reauthenticationRequired',
      'Confirm it is you first: enter a code from your authenticator app, or a recovery code.',
    );
  }
  if (isIdentityCode(failure, IdentityErrorCodeConstants.passwordMismatch)) {
    return t(
      'TwoFactorSettings.passwordMismatch',
      'That password is wrong. Enter the current password of this account.',
    );
  }
  if (isIdentityCode(failure, IdentityErrorCodeConstants.invalidAuthenticatorCode)) return wrongCode;
  if (isIdentityCode(failure, IdentityErrorCodeConstants.invalidRecoveryCode)) {
    return t('TwoFactorSettings.invalidRecoveryCode', 'That recovery code is wrong or was already used.');
  }
  if (isIdentityCode(failure, IdentityErrorCodeConstants.lockedOut)) {
    return t(
      'TwoFactorSettings.lockedOut',
      'Too many wrong codes. The account is locked for a while; try again later.',
    );
  }
  return null;
}

const proofForm = useAccountForm({
  defaultValues: { code: '' },
  schema: object({ code: requiredText() }),
  onSubmit: async (values, { signal }) => {
    const code = values.code.trim();
    return await guarded({ ...(isRecoveryCode.value ? { recoveryCode: code } : { code }) }, signal);
  },
});

const verifyForm = useAccountForm({
  defaultValues: { code: '' },
  schema: object({ code: requiredText() }),
  onSubmit: async (values, { signal }) => {
    const result = await client.enableTwoFactor(
      { code: values.code, ...(isEnabled.value ? {} : { password: password.value }) },
      signal,
    );
    if (result.ok) {
      password.value = '';
      recoveryCodes.value = result.value.recoveryCodes;
      setup.value = null;
      stage.value = TwoFactorStage.Codes;
      isConfirmedEnabled.value = true;
      await read();
    }
    return result;
  },
});

const proofMessage = computed(() =>
  explain(
    proofForm.state.submitError,
    t(
      'TwoFactorSettings.invalidCode',
      'That code is wrong or was already used. Wait for the next code in your authenticator app and try again.',
    ),
  ),
);
/** Whether the service wants a fresh sign-in: two-factor is off and the account has no password to ask. */
const isSignInNeeded = computed(
  () => !isEnabled.value && isReauthenticationRequired(verifyForm.state.submitError ?? null),
);
const verifyMessage = computed(() =>
  isSignInNeeded.value
    ? t(
        'TwoFactorSettings.signInAgain',
        'This account has no password. Sign in again to prove it is you, then turn two-factor on.',
      )
    : explain(
        verifyForm.state.submitError,
        t(
          'TwoFactorSettings.invalidNewCode',
          'That code does not match the new key. Check the code your authenticator app shows for it and try again.',
        ),
      ),
);

/** Reads the state; the first read that succeeds after an accepted change tells the host what it answered. */
async function read() {
  const next = await load();
  if (!next || isConfirmedEnabled.value === null) return;
  isConfirmedEnabled.value = null;
  emit('changed', next);
}

/** Sends the change the proof form guards with `proof`; a proof the service accepts moves the block on. */
async function guarded(proof: TwoFactorProofApiRequest, signal: AbortSignal): Promise<Result<unknown, AppError>> {
  if (action.value === TwoFactorAction.Replace) {
    const result = await client.resetAuthenticator(proof, signal);
    if (result.ok) openSetup(result.value);
    return result;
  }
  if (action.value === TwoFactorAction.Disable) {
    const result = await client.disableTwoFactor(proof, signal);
    if (result.ok) {
      stage.value = TwoFactorStage.Idle;
      isTurnedOff.value = true;
      isConfirmedEnabled.value = false;
      await read();
    }
    return result;
  }
  const result = await client.regenerateRecoveryCodes(proof, signal);
  if (result.ok) {
    recoveryCodes.value = result.value.recoveryCodes;
    stage.value = TwoFactorStage.Codes;
    isConfirmedEnabled.value = true;
    await read();
  }
  return result;
}

function openProof(next: TwoFactorAction, isSurprise = false) {
  action.value = next;
  isRecoveryCode.value = false;
  isProofSurprise.value = isSurprise;
  proofForm.reset();
  stage.value = TwoFactorStage.Proof;
}

function openSetup(next: AuthenticatorSetupDto) {
  setup.value = next;
  password.value = '';
  verifyForm.reset();
  stage.value = TwoFactorStage.Setup;
}

function toggleRecoveryCode() {
  isRecoveryCode.value = !isRecoveryCode.value;
  proofForm.reset();
}

/** Turns two-factor on; a service that asks for a proof anyway sends the person to the proof form. */
async function startSetup() {
  if (isStarting.value) return;
  isStarting.value = true;
  startFailure.value = null;
  isTurnedOff.value = false;
  const result = await client.resetAuthenticator(undefined, controller.signal);
  if (controller.signal.aborted) return;
  if (result.ok) {
    isStarting.value = false;
    openSetup(result.value);
    return;
  }
  if (isReauthenticationRequired(result.failure)) {
    await read();
    isStarting.value = false;
    if (isEnabled.value) {
      openProof(TwoFactorAction.Replace, true);
      return;
    }
  }
  isStarting.value = false;
  startFailure.value = result.failure;
}

function cancel() {
  setup.value = null;
  stage.value = TwoFactorStage.Idle;
}

function finish() {
  recoveryCodes.value = [];
  stage.value = TwoFactorStage.Idle;
}
</script>

<template>
  <section
    v-if="!isAbsent"
    class="flex flex-col gap-3"
    :aria-label="t('TwoFactorSettings.title', 'Two-factor authentication')"
  >
    <h2 class="text-lg font-semibold">{{ t('TwoFactorSettings.title', 'Two-factor authentication') }}</h2>
    <FailureAlert :failure="loadFailure" />
    <template v-if="status">
      <div v-if="stage === TwoFactorStage.Codes" class="flex flex-col gap-3">
        <AlertSimple :severity="Severity.Success">
          {{
            t(
              'TwoFactorSettings.codesIntro',
              'Save these recovery codes somewhere safe. Each works once, and they are shown only now.',
            )
          }}
        </AlertSimple>
        <ul
          class="grid grid-cols-2 gap-2 font-mono text-sm"
          :aria-label="t('TwoFactorSettings.codes', 'Recovery codes')"
        >
          <li v-for="code in recoveryCodes" :key="code">{{ code }}</li>
        </ul>
        <div>
          <Button :type="ButtonType.Button" :variant="ButtonVariant.Outline" :tone="Tone.Neutral" @click="finish">
            {{ t('TwoFactorSettings.saved', 'I saved the codes') }}
          </Button>
        </div>
      </div>

      <form
        v-else-if="stage === TwoFactorStage.Setup && setup"
        class="flex flex-col gap-3"
        novalidate
        @submit="verifyForm.handleSubmit"
      >
        <AlertSimple v-if="isEnabled" :severity="Severity.Info">
          {{
            t(
              'TwoFactorSettings.pendingKey',
              'Your current authenticator keeps working until you enter a code from the new key below.',
            )
          }}
        </AlertSimple>
        <p class="text-sm text-muted-foreground">
          {{
            t(
              'TwoFactorSettings.setupIntro',
              'Add this key to your authenticator app, then enter the code the app shows for it.',
            )
          }}
        </p>
        <p class="flex flex-col gap-1 text-sm">
          <span class="text-muted-foreground">{{ t('TwoFactorSettings.key', 'Key') }}</span>
          <code class="break-all font-mono">{{ setup.sharedKey }}</code>
        </p>
        <p class="text-sm">
          <a class="underline" :href="setup.authenticatorUri">
            {{ t('TwoFactorSettings.openApp', 'Open in your authenticator app') }}
          </a>
        </p>
        <Field
          v-slot="{ field }"
          :field="verifyForm.field('code')"
          is-required
          :label="t('TwoFactorSettings.newCode', 'Code from the new key')"
        >
          <TextInput
            v-model="field.value"
            name="code"
            inputmode="numeric"
            autocomplete="one-time-code"
            @blur="field.onBlur"
          />
        </Field>
        <Field v-if="!isEnabled" :label="t('TwoFactorSettings.password', 'Current password')">
          <PasswordInput v-model="password" name="password" autocomplete="current-password" />
        </Field>
        <AlertSimple v-if="verifyMessage" :severity="Severity.Warning">{{ verifyMessage }}</AlertSimple>
        <FailureAlert v-else :failure="verifyForm.state.submitError" />
        <div class="flex flex-wrap gap-2">
          <Button v-if="isSignInNeeded" :type="ButtonType.Button" @click="emit('signInRequired')">
            {{ t('TwoFactorSettings.signIn', 'Sign in again') }}
          </Button>
          <Button v-else :type="ButtonType.Submit" :is-loading="verifyForm.state.isSubmitting">
            {{ t('TwoFactorSettings.verify', 'Verify and turn on') }}
          </Button>
          <Button :type="ButtonType.Button" :variant="ButtonVariant.Ghost" :tone="Tone.Neutral" @click="cancel">
            {{ t('TwoFactorSettings.cancel', 'Cancel') }}
          </Button>
        </div>
      </form>

      <form
        v-else-if="stage === TwoFactorStage.Proof"
        class="flex flex-col gap-3"
        novalidate
        @submit="proofForm.handleSubmit"
      >
        <AlertSimple v-if="isProofSurprise" :severity="Severity.Info">
          {{
            t(
              'TwoFactorSettings.alreadyOn',
              'Two-factor authentication is already on for this account. Confirm it is you to continue.',
            )
          }}
        </AlertSimple>
        <p class="text-sm text-muted-foreground">
          <template v-if="isRecoveryCode">
            {{ t('TwoFactorSettings.proofRecoveryIntro', 'Enter one of your recovery codes. Each code works once.') }}
          </template>
          <template v-else>
            {{ t('TwoFactorSettings.proofIntro', 'Enter the code from your authenticator app to continue.') }}
          </template>
        </p>
        <Field
          v-slot="{ field }"
          :field="proofForm.field('code')"
          is-required
          :label="
            isRecoveryCode ? t('TwoFactorSettings.recoveryCode', 'Recovery code') : t('TwoFactorSettings.code', 'Code')
          "
        >
          <TextInput
            v-model="field.value"
            :name="isRecoveryCode ? 'recoveryCode' : 'code'"
            :inputmode="isRecoveryCode ? 'text' : 'numeric'"
            autocomplete="one-time-code"
            @blur="field.onBlur"
          />
        </Field>
        <AlertSimple v-if="proofMessage" :severity="Severity.Warning">{{ proofMessage }}</AlertSimple>
        <FailureAlert v-else :failure="proofForm.state.submitError" />
        <div class="flex flex-wrap gap-2">
          <Button :type="ButtonType.Submit" :is-loading="proofForm.state.isSubmitting">
            {{ t('TwoFactorSettings.confirm', 'Confirm') }}
          </Button>
          <Button
            :type="ButtonType.Button"
            :variant="ButtonVariant.Ghost"
            :tone="Tone.Neutral"
            @click="toggleRecoveryCode"
          >
            <template v-if="isRecoveryCode">{{ t('TwoFactorSettings.useCode', 'Use a code instead') }}</template>
            <template v-else>{{ t('TwoFactorSettings.useRecoveryCode', 'Use a recovery code') }}</template>
          </Button>
          <Button :type="ButtonType.Button" :variant="ButtonVariant.Ghost" :tone="Tone.Neutral" @click="cancel">
            {{ t('TwoFactorSettings.cancel', 'Cancel') }}
          </Button>
        </div>
      </form>

      <template v-else>
        <AlertSimple v-if="isTurnedOff" :severity="Severity.Success">
          {{ t('TwoFactorSettings.turnedOff', 'Two-factor authentication is off.') }}
        </AlertSimple>
        <template v-if="isEnabled">
          <p v-if="!loadFailure && status.isEnabled" class="text-sm text-muted-foreground">
            {{
              t('TwoFactorSettings.on', 'Two-factor authentication is on. Recovery codes left: {count}', {
                count: status.recoveryCodesLeft,
              })
            }}
          </p>
          <div class="flex flex-wrap gap-2">
            <Button
              :type="ButtonType.Button"
              :variant="ButtonVariant.Outline"
              :tone="Tone.Neutral"
              @click="openProof(TwoFactorAction.Replace)"
            >
              {{ t('TwoFactorSettings.replace', 'Replace the authenticator') }}
            </Button>
            <Button
              :type="ButtonType.Button"
              :variant="ButtonVariant.Outline"
              :tone="Tone.Neutral"
              @click="openProof(TwoFactorAction.Regenerate)"
            >
              {{ t('TwoFactorSettings.regenerate', 'New recovery codes') }}
            </Button>
            <Button
              :type="ButtonType.Button"
              :variant="ButtonVariant.Outline"
              :tone="Tone.Danger"
              @click="openProof(TwoFactorAction.Disable)"
            >
              {{ t('TwoFactorSettings.disable', 'Turn off') }}
            </Button>
          </div>
        </template>
        <template v-else>
          <p v-if="!loadFailure" class="text-sm text-muted-foreground">
            {{
              t(
                'TwoFactorSettings.off',
                'Add a second step to sign-in: a code from an authenticator app, asked after your password.',
              )
            }}
          </p>
          <FailureAlert :failure="startFailure" />
          <div>
            <Button
              :type="ButtonType.Button"
              :variant="ButtonVariant.Outline"
              :tone="Tone.Neutral"
              :is-loading="isStarting"
              @click="startSetup"
            >
              {{ t('TwoFactorSettings.setup', 'Set up an authenticator') }}
            </Button>
          </div>
        </template>
      </template>
    </template>
  </section>
</template>
