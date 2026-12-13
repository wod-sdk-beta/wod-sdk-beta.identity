<script setup lang="ts">
import type { Poller } from '@wod-sdk-beta/fe/foundation/net';
import { AppErrorFactory, ResultExtensions, type AppError, type Result } from '@wod-sdk-beta/fe/foundation/results';
import { Button } from '@wod-sdk-beta/fe/presentation/actions';
import { Avatar, InertPill } from '@wod-sdk-beta/fe/presentation/display';
import { AlertSimple } from '@wod-sdk-beta/fe/presentation/feedback';
import { boolean, object, phone as phoneRule } from '@wod-sdk-beta/fe/foundation/validators';
import {
  CheckboxField,
  Field,
  PhoneInput,
  RadioField,
  RadioGroup,
  TextInput,
} from '@wod-sdk-beta/fe/presentation/forms';
import { computed, onBeforeUnmount, shallowRef, useTemplateRef, type ShallowRef } from 'vue';
import type { ApiFailure } from '@wod-sdk-beta/fe/foundation/http';
import type {
  DeviceConfirmationDto,
  PhoneSignInAccountChoiceDto,
  PhoneSignInAccountDto,
  PhoneSignInTargetDto,
  SignInRuleDto,
  TwoFactorChallengeDto,
} from '../../../../contracts';
import type { AccountClient } from '../../../account';
import { readTwoFactorChallenge } from '../../../account/AccountProblems';
import { useAccountClient, useAccountForm, useAccountText } from '../../../account/hooks';
import { codeRule, passwordRuleMessages } from '../../../account/validation';
import { FailureAlert } from '../../feedback/failureAlert';
import { useStepFocus } from '../UseStepFocus';
import { SecondFactorForm, type SecondFactor } from '../secondFactorForm';
import { startSignInWait } from '../SignInWait';
import { PhoneSignInStep } from './PhoneSignInStep';

/**
 * Signs a person in by a code sent to their phone: the phone first, then the code. A phone with no linked Telegram
 * chat first opens the bot, where sharing the contact links it and brings the code. A code that breaks `codeRules`
 * shows under its field and spends no attempt; an account with a second factor continues to a code or recovery code
 * step before `signedIn` fires.
 *
 * With `isTrustedContactSignInEnabled`, the phone is followed by a check of its trusted contacts: a phone that has some
 * first offers "My Telegram" (the default) or each contact's masked label as the place the code goes. A phone whose
 * person is another's trusted contact continues, after the code, to a choice of the account to sign in as.
 *
 * A browser new to the account first waits for a trusted contact's press in Telegram, after the code or the account
 * choice: the page polls the confirmation every 3 seconds until a contact approves, then fires `signedIn` or continues
 * to the second factor; a denial or the end of the request shows why and offers to start again. The service's answer alone
 * ends the wait, never the browser's clock. The poll is the fe sdk's: it rests while the tab is hidden or the browser
 * offline, and while the service is busy or can't be reached it keeps asking at a growing gap.
 */
defineOptions({ name: 'PhoneCodeSignIn' });

const props = withDefaults(
  defineProps<{
    /** The account API to call; built from `baseUrl` when omitted. */
    client?: AccountClient;
    /** The service's origin; the consumer's own origin when omitted. */
    baseUrl?: string;
    /** The OIDC client the sign-in serves, recorded by the sign-in log. */
    clientId?: string | null;
    /** The ISO codes of the countries a phone may come from, in display order; every country when omitted. */
    countries?: ReadonlyArray<string>;
    /** The ISO code selected first; the first allowed country when omitted. */
    defaultCountry?: string;
    /** The rules the code meets, the declared `code` field's `rules`, such as its length; with none, it is only required. */
    codeRules?: ReadonlyArray<SignInRuleDto>;
    /** Whether to offer "Keep me signed in", as the declaration's `isPersistenceOffered` says. */
    isPersistenceOffered?: boolean;
    /** Whether to offer the phone's trusted contacts as the code's destination, as the declaration's `isTrustedContactSignInEnabled` says. */
    isTrustedContactSignInEnabled?: boolean;
    /**
     * The token of an invitation link: the person joins its organization with its role, and a first sign-in creates them
     * even while sign-up is by invitation only.
     */
    invitationToken?: string | null;
  }>(),
  {
    client: undefined,
    baseUrl: undefined,
    clientId: null,
    countries: undefined,
    defaultCountry: undefined,
    codeRules: undefined,
    isPersistenceOffered: false,
    isTrustedContactSignInEnabled: false,
    invitationToken: null,
  },
);

const emit = defineEmits<{
  /** Fires once the session cookie is set. */
  signedIn: [];
}>();

const client = useAccountClient(props);
const t = useAccountText();
const step = shallowRef<PhoneSignInStep>(PhoneSignInStep.Phone);
const headings: Record<PhoneSignInStep, Readonly<ShallowRef<HTMLElement | null>>> = {
  [PhoneSignInStep.Phone]: useTemplateRef<HTMLElement>('phoneHeading'),
  [PhoneSignInStep.Target]: useTemplateRef<HTMLElement>('targetHeading'),
  [PhoneSignInStep.Telegram]: useTemplateRef<HTMLElement>('telegramHeading'),
  [PhoneSignInStep.Code]: useTemplateRef<HTMLElement>('codeHeading'),
  [PhoneSignInStep.SecondFactor]: useTemplateRef<HTMLElement>('secondFactorHeading'),
  [PhoneSignInStep.Account]: useTemplateRef<HTMLElement>('accountHeading'),
  [PhoneSignInStep.DeviceConfirmation]: useTemplateRef<HTMLElement>('deviceHeading'),
};
useStepFocus(
  () => step.value,
  (current) => headings[current].value,
);
/** The phone the current code was sent to. */
const phone = shallowRef('');
const telegramLinkUrl = shallowRef<string | null>(null);
const isResending = shallowRef(false);
const isResent = shallowRef(false);
const resendFailure = shallowRef<AppError | null>(null);
/** The second factor's challenge and whether the code step asked to stay signed in, once the code checked out. */
const pending = shallowRef<{ challenge: TwoFactorChallengeDto; isPersistent: boolean } | null>(null);
/** The destination value of the phone's own Telegram; a contact's is `contact:{id}`, which no opaque id can equal. */
const ownDestination = 'own';
const contactPrefix = 'contact:';
/** The phone's trusted contacts the code may go to instead, once the phone was checked. */
const targets = shallowRef<ReadonlyArray<PhoneSignInTargetDto>>([]);
const destination = shallowRef(ownDestination);
/** The label of the contact the last code went to; `null` while it went to the phone's own Telegram. */
const sentToLabel = shallowRef<string | null>(null);
const isSendingToDestination = shallowRef(false);
const destinationFailure = shallowRef<AppError | null>(null);
/** The account choice of a trusted contact and whether the code step asked to stay signed in. */
const choice = shallowRef<(PhoneSignInAccountChoiceDto & { isPersistent: boolean }) | null>(null);
/** The account being signed in as, while its request runs. */
const choosing = shallowRef<string | null>(null);
const chooseFailure = shallowRef<AppError | null>(null);
/** How often a new device's confirmation is asked for, in milliseconds. */
const pollIntervalMs = 3000;
/** The device confirmation being waited for and whether the earlier step asked to stay signed in. */
type WaitingDevice = DeviceConfirmationDto & { isPersistent: boolean };
const waiting = shallowRef<WaitingDevice | null>(null);
/** Why the wait ended without a sign-in: a contact's denial, or the end of the request. */
const waitFailure = shallowRef<AppError | null>(null);
const isStartingAgain = shallowRef(false);
let poller: Poller | null = null;

/** The id of the contact the picked destination names; none for the phone's own Telegram. */
const targetId = computed(() =>
  destination.value.startsWith(contactPrefix) ? destination.value.slice(contactPrefix.length) : undefined,
);

const notSent = () =>
  ResultExtensions.fail({
    ...AppErrorFactory.unavailable(),
    message: t('PhoneCodeSignIn.notSent', 'We could not send a code. Try again in a minute.'),
  });

const waitingContacts = computed(
  () => waiting.value?.contacts.join(', ') || t('PhoneCodeSignIn.contactsFallback', 'your trusted contacts'),
);

/** Stops asking: ends the poll and cancels the request in flight. */
function stopWaiting() {
  poller?.stop();
  poller = null;
}

onBeforeUnmount(stopWaiting);

/** Applies one answer of the confirmation; `true` once it ended the wait, `false` while the contact has not pressed. */
function settleWait(current: WaitingDevice, result: Result<boolean, ApiFailure>) {
  if (waiting.value !== current) return true;
  if (result.ok) {
    if (!result.value) return false;
    emit('signedIn');
    return true;
  }
  const challenge = readTwoFactorChallenge(result.failure);
  if (challenge) {
    pending.value = { challenge, isPersistent: current.isPersistent };
    step.value = PhoneSignInStep.SecondFactor;
    return true;
  }
  waitFailure.value = result.failure;
  return true;
}

/** Waits for a trusted contact to confirm the new device, asking from now every `pollIntervalMs` until the service answers. */
function waitForDevice(confirmation: DeviceConfirmationDto, isPersistent: boolean) {
  stopWaiting();
  const current = { ...confirmation, isPersistent };
  waiting.value = current;
  waitFailure.value = null;
  step.value = PhoneSignInStep.DeviceConfirmation;
  poller = startSignInWait({
    intervalMs: pollIntervalMs,
    ask: (signal) =>
      client.confirmPhoneSignIn(
        { token: current.token, isPersistent: current.isPersistent },
        { clientId: props.clientId, signal },
      ),
    settle: (result) => settleWait(current, result),
  });
}

/** Sends a code to the phone's own Telegram, or to the trusted contact `target` names. */
async function send(value: string, signal?: AbortSignal, target?: string) {
  const result = await client.sendPhoneSignInCode({ phone: value, ...(target ? { targetId: target } : {}) }, signal);
  if (!result.ok) return result;
  if (!result.value.isCodeSent && !result.value.telegramLinkUrl) return notSent();
  phone.value = value;
  telegramLinkUrl.value = result.value.telegramLinkUrl;
  sentToLabel.value = target ? (targets.value.find((candidate) => candidate.id === target)?.label ?? null) : null;
  return result;
}

const phoneForm = useAccountForm({
  defaultValues: { phone: '' },
  schema: object({ phone: phoneRule({ countries: props.countries }) }),
  onSubmit: async (values, { signal }) => {
    targets.value = [];
    destination.value = ownDestination;
    if (props.isTrustedContactSignInEnabled) {
      const found = await client.getPhoneSignInTargets({ phone: values.phone }, signal);
      if (!found.ok) return found;
      if (found.value.trustedContacts.length > 0) {
        phone.value = values.phone;
        targets.value = found.value.trustedContacts;
        destinationFailure.value = null;
        step.value = PhoneSignInStep.Target;
        return found;
      }
    }
    const result = await send(values.phone, signal);
    if (result.ok) {
      codeForm.reset();
      isResent.value = false;
      resendFailure.value = null;
      step.value = telegramLinkUrl.value ? PhoneSignInStep.Telegram : PhoneSignInStep.Code;
    }
    return result;
  },
});

/** Follows `codeRules`, which the page may load after the form shows. */
const codeSchema = computed(() => object({ code: codeRule(props.codeRules), isPersistent: boolean() }));

const codeForm = useAccountForm(() => ({
  defaultValues: { code: '', isPersistent: false },
  schema: codeSchema.value,
  messages: passwordRuleMessages,
  onSubmit: async (values, { signal }) => {
    const isPersistent = props.isPersistenceOffered && values.isPersistent;
    const result = await client.signInWithPhone(
      {
        phone: phone.value,
        code: values.code.trim(),
        isPersistent,
        ...(props.invitationToken ? { invitationToken: props.invitationToken } : {}),
      },
      { clientId: props.clientId, signal },
    );
    if (result.ok) {
      if (result.value && 'contacts' in result.value) {
        // A new device: no session yet, a trusted contact's press comes first.
        waitForDevice(result.value, isPersistent);
        return ResultExtensions.ok(undefined);
      }
      if (result.value) {
        // A trusted contact: no session yet, the account to sign in as comes first.
        choice.value = { ...result.value, isPersistent };
        chooseFailure.value = null;
        step.value = PhoneSignInStep.Account;
        return ResultExtensions.ok(undefined);
      }
      emit('signedIn');
      return result;
    }
    // The code is spent once it checked out, so only a challenge with its ticket can finish the sign-in.
    const challenge = readTwoFactorChallenge(result.failure);
    if (challenge) {
      pending.value = { challenge, isPersistent };
      step.value = PhoneSignInStep.SecondFactor;
      return ResultExtensions.ok(undefined);
    }
    return result;
  },
}));

function pickDestination(value: string | null) {
  if (value) destination.value = value;
}

/** Sends the code to the destination the person picked: their own Telegram or one of the phone's trusted contacts. */
async function sendToDestination() {
  if (isSendingToDestination.value) return;
  isSendingToDestination.value = true;
  destinationFailure.value = null;
  const result = await send(phone.value, undefined, targetId.value);
  isSendingToDestination.value = false;
  if (!result.ok) {
    destinationFailure.value = result.failure;
    return;
  }
  codeForm.reset();
  isResent.value = false;
  resendFailure.value = null;
  step.value = telegramLinkUrl.value ? PhoneSignInStep.Telegram : PhoneSignInStep.Code;
}

/** Signs in as the account picked from the trusted contact's choice; a second factor of that account continues as at the code. */
async function chooseAccount(account: PhoneSignInAccountDto) {
  const current = choice.value;
  if (!current || choosing.value) return;
  choosing.value = account.userId;
  chooseFailure.value = null;
  const result = await client.choosePhoneSignInAccount(
    { token: current.token, userId: account.userId, isPersistent: current.isPersistent },
    { clientId: props.clientId },
  );
  choosing.value = null;
  if (result.ok) {
    if (result.value) waitForDevice(result.value, current.isPersistent);
    else emit('signedIn');
    return;
  }
  const challenge = readTwoFactorChallenge(result.failure);
  if (challenge) {
    pending.value = { challenge, isPersistent: current.isPersistent };
    step.value = PhoneSignInStep.SecondFactor;
    return;
  }
  chooseFailure.value = result.failure;
}

/** Completes the sign-in with the second factor and the challenge's ticket, keeping the code step's `isPersistent`. */
async function completeSecondFactor(factor: SecondFactor, signal: AbortSignal) {
  const current = pending.value;
  if (!current) return ResultExtensions.ok(undefined);
  const { userId, twoFactorTicket, twoFactorMethod } = current.challenge;
  const result = await client.signInWithSecondFactor(
    {
      userId,
      ticket: twoFactorTicket,
      ...(twoFactorMethod ? { twoFactorMethod } : {}),
      ...factor,
      isPersistent: current.isPersistent,
    },
    { clientId: props.clientId, signal },
  );
  if (result.ok) emit('signedIn');
  return result;
}

/** Sends a new code; a phone whose chat is no longer linked goes back to the Telegram step, which brings the code. */
async function resend() {
  isResending.value = true;
  isResent.value = false;
  resendFailure.value = null;
  const result = await send(phone.value, undefined, targetId.value);
  isResending.value = false;
  if (!result.ok) resendFailure.value = result.failure;
  else if (result.value.isCodeSent) isResent.value = true;
  else step.value = PhoneSignInStep.Telegram;
}

/** Sends a new code to the phone and destination the failed wait began with, which the code step then takes. */
async function startAgain() {
  if (isStartingAgain.value) return;
  isStartingAgain.value = true;
  const result = await send(phone.value, undefined, targetId.value);
  isStartingAgain.value = false;
  if (!result.ok) {
    waitFailure.value = result.failure;
    return;
  }
  waiting.value = null;
  waitFailure.value = null;
  codeForm.reset();
  isResent.value = false;
  resendFailure.value = null;
  step.value = telegramLinkUrl.value ? PhoneSignInStep.Telegram : PhoneSignInStep.Code;
}

function useAnotherPhone() {
  stopWaiting();
  waiting.value = null;
  waitFailure.value = null;
  step.value = PhoneSignInStep.Phone;
  telegramLinkUrl.value = null;
  pending.value = null;
  choice.value = null;
  targets.value = [];
  destination.value = ownDestination;
  sentToLabel.value = null;
}
</script>

<template>
  <form v-if="step === PhoneSignInStep.Phone" class="flex flex-col gap-4" novalidate @submit="phoneForm.handleSubmit">
    <h2 ref="phoneHeading" tabindex="-1" class="sr-only">
      {{ t('PhoneCodeSignIn.phoneTitle', 'Sign in with your phone') }}
    </h2>
    <Field
      v-slot="{ field }"
      :field="phoneForm.field('phone')"
      is-required
      :label="t('PhoneCodeSignIn.phone', 'Phone number')"
    >
      <PhoneInput
        v-model="field.value"
        name="phone"
        class="w-full [&>span]:shrink-0 [&>span]:whitespace-nowrap"
        :countries="countries"
        :default-country="defaultCountry"
        @blur="field.onBlur"
      />
    </Field>
    <FailureAlert :failure="phoneForm.state.submitError" />
    <Button type="submit" is-full-width :is-loading="phoneForm.state.isSubmitting">
      {{ t('PhoneCodeSignIn.send', 'Send a code') }}
    </Button>
  </form>

  <form
    v-else-if="step === PhoneSignInStep.Target"
    class="flex flex-col gap-4"
    novalidate
    @submit.prevent="sendToDestination"
  >
    <h2 ref="targetHeading" tabindex="-1" class="sr-only">
      {{ t('PhoneCodeSignIn.targetTitle', 'Choose where to send the code') }}
    </h2>
    <RadioGroup
      name="destination"
      :model-value="destination"
      :legend="t('PhoneCodeSignIn.destination', 'Where should we send the code for {phone}?', { phone })"
      @update:model-value="pickDestination"
    >
      <RadioField :value="ownDestination" :label="t('PhoneCodeSignIn.ownTelegram', 'My Telegram')" />
      <RadioField
        v-for="target in targets"
        :key="target.id"
        :value="`${contactPrefix}${target.id}`"
        :label="target.label"
        :description="t('PhoneCodeSignIn.contactTelegram', 'Trusted contact: they get the code and tell it to you.')"
      />
    </RadioGroup>
    <FailureAlert :failure="destinationFailure" />
    <Button type="submit" is-full-width :is-loading="isSendingToDestination">
      {{ t('PhoneCodeSignIn.send', 'Send a code') }}
    </Button>
    <Button type="button" variant="ghost" tone="neutral" @click="useAnotherPhone">
      {{ t('PhoneCodeSignIn.otherPhone', 'Use another number') }}
    </Button>
  </form>

  <div v-else-if="step === PhoneSignInStep.Telegram" class="flex flex-col gap-4">
    <h2 ref="telegramHeading" tabindex="-1" class="sr-only">
      {{ t('PhoneCodeSignIn.telegramTitle', 'Open the Telegram bot') }}
    </h2>
    <p class="text-sm text-muted-foreground">
      {{
        t(
          'PhoneCodeSignIn.telegramIntro',
          'Open our Telegram bot, press Start and share your contact. The bot then sends your code for {phone}.',
          { phone },
        )
      }}
    </p>
    <Button as-child is-full-width>
      <a
        :href="telegramLinkUrl ?? undefined"
        target="_blank"
        rel="noopener noreferrer"
        @click="step = PhoneSignInStep.Code"
      >
        {{ t('PhoneCodeSignIn.openTelegram', 'Open Telegram') }}
      </a>
    </Button>
    <Button type="button" variant="outline" tone="neutral" is-full-width @click="step = PhoneSignInStep.Code">
      {{ t('PhoneCodeSignIn.haveCode', 'I have the code') }}
    </Button>
    <Button type="button" variant="ghost" tone="neutral" @click="useAnotherPhone">
      {{ t('PhoneCodeSignIn.otherPhone', 'Use another number') }}
    </Button>
  </div>

  <div v-else-if="step === PhoneSignInStep.SecondFactor && pending" class="flex flex-col gap-4">
    <h2 ref="secondFactorHeading" tabindex="-1" class="sr-only">
      {{ t('PhoneCodeSignIn.secondFactorTitle', 'Two-factor sign-in') }}
    </h2>
    <SecondFactorForm :challenge="pending.challenge" :complete="completeSecondFactor" @restart="useAnotherPhone" />
  </div>

  <div v-else-if="step === PhoneSignInStep.Account && choice" class="flex flex-col gap-4">
    <h2 ref="accountHeading" tabindex="-1" class="sr-only">
      {{ t('PhoneCodeSignIn.accountTitle', 'Choose an account') }}
    </h2>
    <p class="text-sm text-muted-foreground">
      {{ t('PhoneCodeSignIn.chooseAccount', 'Choose the account to sign in to.') }}
    </p>
    <ul class="flex flex-col gap-2" :aria-label="t('PhoneCodeSignIn.accounts', 'Accounts')">
      <li v-for="account in choice.accounts" :key="account.userId">
        <Button
          type="button"
          variant="outline"
          tone="neutral"
          is-full-width
          class="h-auto justify-start gap-3 py-3"
          :is-loading="choosing === account.userId"
          :is-disabled="choosing !== null && choosing !== account.userId"
          @click="chooseAccount(account)"
        >
          <Avatar
            :src="account.pictureUrl ?? undefined"
            :name="account.displayName ?? undefined"
            :alt="account.displayName ?? ''"
            shape="circle"
            size="md"
            class="shrink-0"
          />
          <span class="min-w-0 flex-1 truncate text-left font-medium">
            {{ account.displayName || t('PhoneCodeSignIn.unnamedAccount', 'Unnamed account') }}
          </span>
          <InertPill v-if="account.isSelf">{{ t('PhoneCodeSignIn.you', 'You') }}</InertPill>
        </Button>
      </li>
    </ul>
    <FailureAlert :failure="chooseFailure" />
    <Button type="button" variant="ghost" tone="neutral" @click="useAnotherPhone">
      {{ t('PhoneCodeSignIn.otherPhone', 'Use another number') }}
    </Button>
  </div>

  <div v-else-if="step === PhoneSignInStep.DeviceConfirmation && waiting" class="flex flex-col gap-4">
    <h2 ref="deviceHeading" tabindex="-1" class="sr-only">
      {{ t('PhoneCodeSignIn.deviceTitle', 'Confirm this device') }}
    </h2>
    <p v-if="!waitFailure" class="text-sm text-muted-foreground" role="status">
      {{
        t(
          'PhoneCodeSignIn.newDevice',
          'This is a new device. We asked {contacts} to confirm it’s you in Telegram. This page continues on its own.',
          { contacts: waitingContacts },
        )
      }}
    </p>
    <FailureAlert :failure="waitFailure" />
    <Button v-if="waitFailure" type="button" is-full-width :is-loading="isStartingAgain" @click="startAgain">
      {{ t('PhoneCodeSignIn.startAgain', 'Start again') }}
    </Button>
    <Button type="button" variant="ghost" tone="neutral" @click="useAnotherPhone">
      {{ t('PhoneCodeSignIn.otherPhone', 'Use another number') }}
    </Button>
  </div>

  <form v-else class="flex flex-col gap-4" novalidate @submit="codeForm.handleSubmit">
    <h2 ref="codeHeading" tabindex="-1" class="sr-only">{{ t('PhoneCodeSignIn.codeTitle', 'Enter the code') }}</h2>
    <p class="text-sm text-muted-foreground">
      <template v-if="telegramLinkUrl">
        {{ t('PhoneCodeSignIn.codeFromTelegram', 'Enter the code the bot sent you in Telegram.') }}
        <a
          :href="telegramLinkUrl"
          target="_blank"
          rel="noopener noreferrer"
          class="text-primary underline-offset-4 hover:underline"
        >
          {{ t('PhoneCodeSignIn.openTelegramAgain', 'Open Telegram') }}
        </a>
      </template>
      <template v-else-if="sentToLabel">
        {{
          t('PhoneCodeSignIn.codeSentToContact', 'We sent a code to {contact} in Telegram. Ask them for it.', {
            contact: sentToLabel,
          })
        }}
      </template>
      <template v-else>{{ t('PhoneCodeSignIn.codeSent', 'We sent a code to {phone}.', { phone }) }}</template>
    </p>
    <Field v-slot="{ field }" :field="codeForm.field('code')" is-required :label="t('PhoneCodeSignIn.code', 'Code')">
      <TextInput
        v-model="field.value"
        name="code"
        inputmode="numeric"
        autocomplete="one-time-code"
        @blur="field.onBlur"
      />
    </Field>
    <Field v-if="isPersistenceOffered" v-slot="{ field }" :field="codeForm.field('isPersistent')">
      <CheckboxField
        v-model="field.value"
        :label="t('PhoneCodeSignIn.keepSignedIn', 'Keep me signed in')"
        @blur="field.onBlur"
      />
    </Field>
    <FailureAlert :failure="codeForm.state.submitError" />
    <FailureAlert :failure="resendFailure" />
    <AlertSimple v-if="isResent" severity="success">
      {{ t('PhoneCodeSignIn.resent', 'We sent a new code.') }}
    </AlertSimple>
    <Button type="submit" is-full-width :is-loading="codeForm.state.isSubmitting">
      {{ t('PhoneCodeSignIn.submit', 'Sign in') }}
    </Button>
    <div class="flex flex-wrap justify-between gap-2">
      <Button type="button" variant="ghost" tone="neutral" :is-loading="isResending" @click="resend">
        {{ t('PhoneCodeSignIn.resend', 'Send a new code') }}
      </Button>
      <Button type="button" variant="ghost" tone="neutral" @click="useAnotherPhone">
        {{ t('PhoneCodeSignIn.otherPhone', 'Use another number') }}
      </Button>
    </div>
  </form>
</template>
