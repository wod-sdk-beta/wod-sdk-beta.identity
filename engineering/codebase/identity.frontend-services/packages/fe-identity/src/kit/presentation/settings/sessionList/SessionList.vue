<script lang="ts">
import type { AccountClient } from '../../../account';

/** Defines props for the session list. */
export interface SessionListProps {
  /** The account API to call; built from `baseUrl` when omitted. */
  readonly client?: AccountClient;

  /** The service's origin; the consumer's own origin when omitted. */
  readonly baseUrl?: string;
}
</script>
<script setup lang="ts">
import { useAbortableRequest } from '@wod-sdk-beta/fe/foundation/async';
import { AppErrorType } from '@wod-sdk-beta/fe/foundation/results';
import { useLocaleFormatters } from '@wod-sdk-beta/fe/foundation/i18n';
import { InertPill } from '@wod-sdk-beta/fe/presentation/display';
import { FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { computed, onMounted } from 'vue';
import type { SessionDto } from '../../../../contracts';
import { useAccountClient, useAccountText } from '../../../account/hooks';

/** Renders the account's live sessions, read-only; nothing while there is none or no route (`404`). */
defineOptions({ name: 'SessionList' });

const props = withDefaults(defineProps<SessionListProps>(), { client: undefined, baseUrl: undefined });

const client = useAccountClient(props);
const t = useAccountText();
const formatters = useLocaleFormatters();
const { value: loaded, failure: loadFailure, run: load } = useAbortableRequest((signal) => client.getSessions(signal));
const sessions = computed<ReadonlyArray<SessionDto>>(() => loaded.value ?? []);
/** A service without the route (`404`) is no failure: the block renders nothing. */
const failure = computed(() => (loadFailure.value?.type === AppErrorType.NotFound ? null : loadFailure.value));

const isShown = computed(() => failure.value !== null || sessions.value.length > 0);

onMounted(() => void load());

const when = (value: string) => {
  const at = Date.parse(value);
  return Number.isNaN(at) ? '' : formatters.value.date(at, { dateStyle: 'medium', timeStyle: 'short' });
};

/** The session's places and times beside each other: the network, when it signed in and when it was last used. */
function details(session: SessionDto): string {
  return [
    session.ipMasked,
    when(session.createdAt) ? t('Sessions.signedIn', 'Signed in {date}', { date: when(session.createdAt) }) : '',
    when(session.lastSeenAt) ? t('Sessions.lastSeen', 'Last seen {date}', { date: when(session.lastSeenAt) }) : '',
  ]
    .filter((part) => !!part)
    .join(' · ');
}
</script>

<template>
  <section v-if="isShown" class="flex flex-col gap-3" :aria-label="t('Sessions.title', 'Sessions')">
    <h2 class="text-lg font-semibold">{{ t('Sessions.title', 'Sessions') }}</h2>
    <FailureAlert :failure="failure" />
    <ul v-if="sessions.length" class="divide-y divide-border" :aria-label="t('Sessions.title', 'Sessions')">
      <li v-for="session in sessions" :key="session.id" class="flex flex-col gap-1 py-3">
        <div class="flex flex-wrap items-center gap-2">
          <p class="min-w-0 flex-1 truncate font-medium">
            {{ session.userAgent ?? t('Sessions.unknownDevice', 'Unknown device') }}
          </p>
          <InertPill v-if="session.isCurrent">{{ t('Sessions.current', 'This session') }}</InertPill>
        </div>
        <p class="truncate text-sm text-muted-foreground">{{ details(session) }}</p>
        <p v-if="session.trustedContactDisplayName" class="text-sm text-muted-foreground">
          {{
            t('Sessions.throughContact', 'Signed in through {contact}', { contact: session.trustedContactDisplayName })
          }}
        </p>
      </li>
    </ul>
  </section>
</template>
