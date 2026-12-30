<script lang="ts">
import type { OrganizationClient } from '../../../organizations';

/** Defines props for the members panel. */
export interface MembersPanelProps {
  /** The organization whose members the panel manages. */
  readonly organizationId: string;

  /** The organization API to call; built from `baseUrl` when omitted. */
  readonly client?: OrganizationClient;

  /** The service's origin; the consumer's own origin when omitted. */
  readonly baseUrl?: string;
}
</script>
<script setup lang="ts">
import { useAbortableResource } from '@wod-sdk-beta/fe/foundation/async';
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import { Size, Tone } from '@wod-sdk-beta/fe/foundation/styles';
import { Button, ButtonVariant } from '@wod-sdk-beta/fe/presentation/actions';
import { Card } from '@wod-sdk-beta/fe/presentation/display';
import { FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { shallowRef, watch } from 'vue';
import type { OrganizationMemberDto } from '../../../../contracts';
import { useAccountText } from '../../../../kit/account/hooks';
import { useOrganizationClient } from '../../../organizations/hooks';
import MemberRow from './MemberRow.vue';

/** Renders an organization's members: re-roles, removes and settles pending Telegram changes. */
defineOptions({ name: 'MembersPanel' });

const props = withDefaults(defineProps<MembersPanelProps>(), { client: undefined, baseUrl: undefined });

const emit = defineEmits<{
  /** Fires once a member holds a new role. */
  roleChanged: [member: OrganizationMemberDto];
  /** Fires once a member is out of the organization. */
  removed: [userId: string];
  /** Fires once a member's pending Telegram account change is approved (`true`) or denied (`false`). */
  telegramChangeResolved: [userId: string, isApproved: boolean];
}>();

const client = useOrganizationClient(props);
const t = useAccountText();
const {
  value: listed,
  failure,
  isPending: isLoading,
  reload,
} = useAbortableResource(null, (_source, signal) => client.listMembers(props.organizationId, signal));
/** The list as the panel edits it: a read replaces it, a failed one empties it. */
const members = shallowRef<ReadonlyArray<OrganizationMemberDto>>([]);

watch([listed, failure], ([next, failed]) => {
  members.value = failed ? [] : (next ?? []);
});
watch(
  () => props.organizationId,
  () => void reload(),
);

function changed(userId: string, role: string) {
  members.value = members.value.map((member) => (member.userId === userId ? { ...member, role } : member));
  const member = members.value.find((candidate) => candidate.userId === userId);
  if (member) emit('roleChanged', member);
}

function telegramChangeResolved(userId: string, isApproved: boolean) {
  members.value = members.value.map((member) =>
    member.userId === userId ? { ...member, hasPendingTelegramChange: false } : member,
  );
  emit('telegramChangeResolved', userId, isApproved);
}

function removed(userId: string) {
  members.value = members.value.filter((member) => member.userId !== userId);
  emit('removed', userId);
}

defineExpose({
  /** Loads the members again. */
  reload,
});
</script>

<template>
  <Card class="flex flex-col gap-3 p-6">
    <div class="flex flex-wrap items-center justify-between gap-3">
      <h2 class="text-base font-semibold">{{ t('MembersPanel.title', 'Members') }}</h2>
      <Button
        :type="ButtonType.Button"
        :variant="ButtonVariant.Outline"
        :tone="Tone.Neutral"
        :size="Size.Sm"
        :is-loading="isLoading"
        @click="reload"
      >
        {{ t('MembersPanel.reload', 'Reload') }}
      </Button>
    </div>
    <FailureAlert :failure="failure" />
    <ul v-if="members.length" class="divide-y divide-border" :aria-label="t('MembersPanel.title', 'Members')">
      <MemberRow
        v-for="member in members"
        :key="member.userId"
        :member="member"
        :organization-id="organizationId"
        :client="client"
        @role-changed="changed(member.userId, $event)"
        @removed="removed(member.userId)"
        @telegram-change-resolved="telegramChangeResolved(member.userId, $event)"
      />
    </ul>
    <p v-else-if="!isLoading && !failure" class="text-sm text-muted-foreground">
      {{ t('MembersPanel.empty', 'No members yet.') }}
    </p>
  </Card>
</template>
