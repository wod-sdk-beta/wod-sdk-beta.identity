<script lang="ts">
import type { OrganizationClient } from '../../../organizations';

/** Defines props for the invitations panel. */
export interface InvitationsPanelProps {
  /** The organization whose invitations the panel manages. */
  readonly organizationId: string;

  /** The organization API to call; built from `baseUrl` when omitted. */
  readonly client?: OrganizationClient;

  /** The service's origin; the consumer's own origin when omitted. */
  readonly baseUrl?: string;

  /** The ISO codes of the countries an invited phone may come from, in display order; every country when omitted. */
  readonly countries?: ReadonlyArray<string>;

  /** The ISO code the phone field selects first; the first allowed country when omitted. */
  readonly defaultCountry?: string;

  /** The signed-in person's id, who may name themselves the invited person's trusted contact ("Me"). */
  readonly currentUserId?: string | null;
}
</script>
<script setup lang="ts">
import { useAbortableResource } from '@wod-sdk-beta/fe/foundation/async';
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import { Severity, Size, Tone } from '@wod-sdk-beta/fe/foundation/styles';
import { Button, ButtonVariant, CopyButton } from '@wod-sdk-beta/fe/presentation/actions';
import { Card } from '@wod-sdk-beta/fe/presentation/display';
import { AlertSimple, FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { computed, shallowRef, watch } from 'vue';
import { InvitationStatus, type InvitationCreatedDto, type InvitationDto } from '../../../../contracts';
import { useAccountText } from '../../../../kit/account/hooks';
import { useOrganizationClient } from '../../../organizations/hooks';
import InvitationForm from './InvitationForm.vue';
import InvitationRow from './InvitationRow.vue';

/** Renders an organization's invitations: makes a link, shows it once, and revokes a pending one. */
defineOptions({ name: 'InvitationsPanel' });

const props = withDefaults(defineProps<InvitationsPanelProps>(), {
  client: undefined,
  baseUrl: undefined,
  countries: undefined,
  defaultCountry: undefined,
  currentUserId: null,
});

const emit = defineEmits<{
  /** Fires with a new invitation and its link. */
  created: [created: InvitationCreatedDto];
  /** Fires once an invitation is withdrawn. */
  revoked: [invitationId: string];
}>();

const client = useOrganizationClient(props);
const t = useAccountText();
const {
  value: listed,
  failure,
  isPending: isLoading,
  reload,
} = useAbortableResource(null, (_source, signal) => client.listInvitations(props.organizationId, signal));
/** The list as the panel edits it: a read replaces it, a failed one empties it. */
const invitations = shallowRef<ReadonlyArray<InvitationDto>>([]);
/** The link or token of the invitation made last; it shows until dismissed, since no later answer carries it. */
const created = shallowRef<InvitationCreatedDto | null>(null);
const shared = computed(() => created.value?.link ?? created.value?.token ?? '');
const sharedNote = computed(() =>
  created.value?.link
    ? t('InvitationsPanel.linkOnce', 'Send this link to the person you invite. It shows only this once.')
    : t('InvitationsPanel.tokenOnce', 'Send this invitation token to the person you invite. It shows only this once.'),
);

watch([listed, failure], ([next, failed]) => {
  invitations.value = failed ? [] : (next ?? []);
});
watch(
  () => props.organizationId,
  () => {
    created.value = null;
    void reload();
  },
);

function add(value: InvitationCreatedDto) {
  created.value = value;
  invitations.value = [value.invitation, ...invitations.value.filter(({ id }) => id !== value.invitation.id)];
  emit('created', value);
}

function revoked(invitationId: string) {
  invitations.value = invitations.value.map((invitation) =>
    invitation.id === invitationId ? { ...invitation, status: InvitationStatus.Revoked } : invitation,
  );
  emit('revoked', invitationId);
}

defineExpose({
  /** Loads the invitations again. */
  reload,
});
</script>

<template>
  <Card class="flex flex-col gap-4 p-6">
    <div class="flex flex-wrap items-center justify-between gap-3">
      <h2 class="text-base font-semibold">{{ t('InvitationsPanel.title', 'Invitations') }}</h2>
      <Button
        :type="ButtonType.Button"
        :variant="ButtonVariant.Outline"
        :tone="Tone.Neutral"
        :size="Size.Sm"
        :is-loading="isLoading"
        @click="reload"
      >
        {{ t('InvitationsPanel.reload', 'Reload') }}
      </Button>
    </div>

    <InvitationForm
      :organization-id="organizationId"
      :client="client"
      :countries="countries"
      :default-country="defaultCountry"
      :current-user-id="currentUserId"
      @created="add"
    />

    <AlertSimple v-if="created" :severity="Severity.Success">
      <div class="flex flex-col gap-2">
        <p>{{ sharedNote }}</p>
        <div class="flex items-center gap-2">
          <code class="min-w-0 flex-1 break-all rounded bg-muted px-2 py-1 text-xs">{{ shared }}</code>
          <CopyButton
            :text="shared"
            :aria-label="t('InvitationsPanel.copy', 'Copy')"
            :copied-label="t('InvitationsPanel.copied', 'Copied')"
          />
        </div>
        <div>
          <Button
            :type="ButtonType.Button"
            :variant="ButtonVariant.Ghost"
            :tone="Tone.Neutral"
            :size="Size.Sm"
            @click="created = null"
          >
            {{ t('InvitationsPanel.done', 'Done') }}
          </Button>
        </div>
      </div>
    </AlertSimple>

    <FailureAlert :failure="failure" />
    <ul
      v-if="invitations.length"
      class="divide-y divide-border"
      :aria-label="t('InvitationsPanel.title', 'Invitations')"
    >
      <InvitationRow
        v-for="invitation in invitations"
        :key="invitation.id"
        :invitation="invitation"
        :organization-id="organizationId"
        :client="client"
        @revoked="revoked(invitation.id)"
      />
    </ul>
    <p v-else-if="!isLoading && !failure" class="text-sm text-muted-foreground">
      {{ t('InvitationsPanel.empty', 'No invitations yet.') }}
    </p>
  </Card>
</template>
