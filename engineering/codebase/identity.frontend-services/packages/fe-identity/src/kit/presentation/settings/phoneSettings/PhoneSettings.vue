<script lang="ts">
import type { AccountClient } from '../../../account';

/** Defines props for the phone settings. */
export interface PhoneSettingsProps {
  /** The account API to call; built from `baseUrl` when omitted. */
  readonly client?: AccountClient;

  /** The service's origin; the consumer's own origin when omitted. */
  readonly baseUrl?: string;
}
</script>
<script setup lang="ts">
import { useAbortableRequest } from '@wod-sdk-beta/fe/foundation/async';
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import type { ApiFailure } from '@wod-sdk-beta/fe/foundation/http';
import type { Poller } from '@wod-sdk-beta/fe/foundation/net';
import { AppErrorType, type AppError, type Result } from '@wod-sdk-beta/fe/foundation/results';
import { Severity, Size, Tone } from '@wod-sdk-beta/fe/foundation/styles';
import { Button, ButtonVariant } from '@wod-sdk-beta/fe/presentation/actions';
import { AlertSimple, FailureAlert, InlineSpinner, SpinnerTone } from '@wod-sdk-beta/fe/presentation/feedback';
import { computed, onMounted, onScopeDispose, shallowRef } from 'vue';
import { IdentityErrorCodeConstants, type AccountPhoneDto } from '../../../../contracts';
import { isIdentityCode } from '../../../account/AccountProblems';
import { useAccountClient, useAccountText } from '../../../account/hooks';
import { startSignInWait } from '../../forms/SignInWait';

/** Renders the account's own phone, and adds or changes it through the Telegram bot. */
defineOptions({ name: 'PhoneSettings' });

const props = withDefaults(defineProps<PhoneSettingsProps>(), { client: undefined, baseUrl: undefined });

const emit = defineEmits<{
  /** Fires once the account's phone is saved, with the phone as the service now shows it. */
  changed: [phone: AccountPhoneDto];
  /** Fires once the session ended during the wait, as a changed number ends it. */
  signedOut: [];
}>();

/** How long the block waits between two polls of the phone. */
const pollIntervalMs = 2000;
/** How long the block waits for the contact, counted from the link, which carries no end of its own. */
const pollWindowMs = 5 * 60 * 1000;

const client = useAccountClient(props);
const t = useAccountText();
const { value: readPhone, failure: loadFailure, run: load } = useAbortableRequest((signal) => client.getPhone(signal));
/** The phone the wait saw arrive, which stands over the one first read. */
const savedPhone = shallowRef<AccountPhoneDto | null>(null);
const phone = computed(() => savedPhone.value ?? readPhone.value);
/** A service without the route (`404`) is no failure: the block renders nothing. */
const isAbsent = computed(() => loadFailure.value?.type === AppErrorType.NotFound);
const failure = computed(() => (isAbsent.value ? null : loadFailure.value));
const isStarting = shallowRef(false);
const startFailure = shallowRef<AppError | null>(null);
/** The bot link while the block waits for the contact. */
const link = shallowRef<string | null>(null);
const isSaved = shallowRef(false);
const isTimedOut = shallowRef(false);
const isSignedOut = shallowRef(false);
let poller: Poller | null = null;
let isDisposed = false;

onMounted(() => void load());

/** Stops the wait: ends the poll and cancels the request in flight. */
function stopWaiting() {
  poller?.stop();
  poller = null;
  link.value = null;
}

/** Opens the bot in a new tab where the browser allows it; the waiting state's link opens it anyway. */
function openTelegram(url: string) {
  try {
    window.open(url, '_blank', 'noopener,noreferrer');
  } catch {
    // A blocked or missing window.open leaves the link to the person.
  }
}

/** Starts the add or the change: opens the bot link, then waits for the number to show. */
async function start() {
  if (isStarting.value) return;
  isStarting.value = true;
  startFailure.value = null;
  isSaved.value = false;
  isTimedOut.value = false;
  const result = await client.createPhoneTelegramLink();
  isStarting.value = false;
  if (isDisposed) return;
  if (!result.ok) {
    startFailure.value = result.failure;
    return;
  }
  const before = phone.value;
  stopWaiting();
  link.value = result.value.telegramLinkUrl;
  openTelegram(result.value.telegramLinkUrl);
  poller = startSignInWait({
    intervalMs: pollIntervalMs,
    ask: (signal) => client.getPhone(signal),
    settle: (answer) => settle(before, answer),
    cap: {
      ms: pollWindowMs,
      onReached: () => {
        stopWaiting();
        isTimedOut.value = true;
      },
    },
  });
}

/** Whether `now` shows a number that is not the one `before` showed: a first phone, or another number. */
function isNewPhone(before: AccountPhoneDto | null, now: AccountPhoneDto): boolean {
  return now.isConfirmed && (!before?.isConfirmed || now.phoneHint !== before.phoneHint);
}

/** Applies one answer of the wait; `true` once it ended the wait, `false` while the number has not changed. */
function settle(before: AccountPhoneDto | null, result: Result<AccountPhoneDto, ApiFailure>): boolean {
  if (isDisposed) return true;
  if (result.ok && isNewPhone(before, result.value)) {
    stopWaiting();
    savedPhone.value = result.value;
    isSaved.value = true;
    emit('changed', result.value);
    return true;
  }
  if (!result.ok && result.failure.type === AppErrorType.Unauthorized) {
    stopWaiting();
    isSignedOut.value = true;
    emit('signedOut');
    return true;
  }
  return false;
}

function cancel() {
  stopWaiting();
}

onScopeDispose(() => {
  isDisposed = true;
  stopWaiting();
});
</script>

<template>
  <section v-if="!isAbsent" class="flex flex-col gap-3" :aria-label="t('PhoneSettings.title', 'Phone')">
    <h2 class="text-lg font-semibold">{{ t('PhoneSettings.title', 'Phone') }}</h2>
    <FailureAlert :failure="failure" />
    <template v-if="phone">
      <p class="text-sm text-muted-foreground">
        <template v-if="phone.isConfirmed">
          {{ t('PhoneSettings.current', 'Your phone: {phone}', { phone: phone.phoneHint ?? '' }) }}
        </template>
        <template v-else>
          {{ t('PhoneSettings.none', 'You have no phone of your own yet.') }}
        </template>
      </p>
      <AlertSimple v-if="isSaved" :severity="Severity.Success">
        {{ t('PhoneSettings.saved', 'Your phone is saved.') }}
      </AlertSimple>
      <AlertSimple v-if="isTimedOut" :severity="Severity.Warning">
        {{ t('PhoneSettings.timedOut', 'We did not get your contact in time. Try again.') }}
      </AlertSimple>
      <AlertSimple v-if="isSignedOut" :severity="Severity.Warning">
        {{ t('PhoneSettings.signedOut', 'A changed phone ends every session. Sign in again with your phone.') }}
      </AlertSimple>
      <div v-if="link" class="flex flex-col gap-3">
        <p class="text-sm text-muted-foreground">
          {{
            t(
              'PhoneSettings.telegramIntro',
              'In Telegram, press Start and share your contact with the bot. This page updates once it has your number.',
            )
          }}
        </p>
        <Button as-child is-full-width>
          <a :href="link" target="_blank" rel="noopener noreferrer">
            {{ t('PhoneSettings.openTelegram', 'Open Telegram') }}
          </a>
        </Button>
        <InlineSpinner :size="Size.Sm" :tone="SpinnerTone.Muted" class="flex justify-center">
          {{ t('PhoneSettings.waiting', 'Waiting for your contact…') }}
        </InlineSpinner>
        <Button :type="ButtonType.Button" :variant="ButtonVariant.Ghost" :tone="Tone.Neutral" @click="cancel">
          {{ t('PhoneSettings.cancel', 'Cancel') }}
        </Button>
      </div>
      <template v-else-if="!isSignedOut">
        <div v-if="phone.canChange">
          <Button
            :type="ButtonType.Button"
            :variant="ButtonVariant.Outline"
            :tone="Tone.Neutral"
            :is-loading="isStarting"
            @click="start"
          >
            {{ phone.isConfirmed ? t('PhoneSettings.change', 'Change phone') : t('PhoneSettings.add', 'Add a phone') }}
          </Button>
        </div>
        <p v-else class="text-sm text-muted-foreground">
          {{ t('PhoneSettings.cannotChange', 'To change your phone, sign in with the phone you have now.') }}
        </p>
      </template>
      <AlertSimple
        v-if="isIdentityCode(startFailure, IdentityErrorCodeConstants.mainPhoneRequired)"
        :severity="Severity.Warning"
      >
        {{ t('PhoneSettings.mainPhoneRequired', 'To change your phone, sign in with the phone you have now.') }}
      </AlertSimple>
      <FailureAlert v-else :failure="startFailure" />
    </template>
  </section>
</template>
