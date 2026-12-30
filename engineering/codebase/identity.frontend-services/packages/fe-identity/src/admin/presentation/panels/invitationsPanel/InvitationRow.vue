<script lang="ts">
import type { InvitationDto } from '../../../../contracts';
import type { OrganizationClient } from '../../../organizations';

/** Defines props for one invitation row. */
export interface InvitationRowProps {
  /** The invitation the row shows. */
  readonly invitation: InvitationDto;

  /** The organization the invitation is into. */
  readonly organizationId: string;

  /** The organization API to call. */
  readonly client: OrganizationClient;
}
</script>
<script setup lang="ts">
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import type { AppError } from '@wod-sdk-beta/fe/foundation/results';
import { useLocaleFormatters } from '@wod-sdk-beta/fe/foundation/i18n';
import { Tone } from '@wod-sdk-beta/fe/foundation/styles';
import { Button, ButtonVariant } from '@wod-sdk-beta/fe/presentation/actions';
import { InertPill, InertPillVariant } from '@wod-sdk-beta/fe/presentation/display';
import { FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { computed, shallowRef } from 'vue';
import { InvitationStatus } from '../../../../contracts';
import { useAccountText } from '../../../../kit/account/hooks';
import { invitationStatusLabel, roleLabel } from '../../../organizations/OrganizationLabels';

/** One invitation of the invitations panel: its role, who may redeem it and where it stands; revokes a pending one. */
defineOptions({ name: 'InvitationRow' });

const props = defineProps<InvitationRowProps>();

const emit = defineEmits<{
  /** Fires once the invitation is withdrawn. */
  revoked: [];
}>();

const statusVariants: Readonly<Record<InvitationStatus, InertPillVariant>> = {
  [InvitationStatus.Pending]: InertPillVariant.Info,
  [InvitationStatus.Accepted]: InertPillVariant.Success,
  [InvitationStatus.Expired]: InertPillVariant.Neutral,
  [InvitationStatus.Revoked]: InertPillVariant.Neutral,
};

const t = useAccountText();
const formatters = useLocaleFormatters();
const isRevoking = shallowRef(false);
const failure = shallowRef<AppError | null>(null);

const date = (value: string | null) => {
  const at = value ? Date.parse(value) : Number.NaN;
  return Number.isNaN(at) ? '' : formatters.value.date(at, { dateStyle: 'medium' });
};
const recipient = computed(
  () => props.invitation.phoneNumber || props.invitation.email || t('InvitationsPanel.anyone', 'Anyone with the link'),
);
const when = computed(() => {
  const { status, expiresAt, acceptedAt } = props.invitation;
  if (status === InvitationStatus.Pending && date(expiresAt)) {
    return t('InvitationsPanel.expires', 'Expires {date}', { date: date(expiresAt) });
  }
  if (status === InvitationStatus.Accepted && date(acceptedAt)) {
    return t('InvitationsPanel.accepted', 'Accepted {date}', { date: date(acceptedAt) });
  }
  return '';
});

async function revoke() {
  if (isRevoking.value) return;
  isRevoking.value = true;
  failure.value = null;
  const result = await props.client.revokeInvitation(props.organizationId, props.invitation.id);
  isRevoking.value = false;
  if (result.ok) emit('revoked');
  else failure.value = result.failure;
}
</script>

<template>
  <li class="flex flex-col gap-2 py-3">
    <div class="flex flex-wrap items-center gap-3">
      <div class="min-w-0 flex-1">
        <p class="truncate font-medium">{{ recipient }}</p>
        <p class="truncate text-sm text-muted-foreground">
          {{ roleLabel(t, invitation.role) }}<template v-if="when"> · {{ when }}</template>
        </p>
      </div>
      <InertPill :variant="statusVariants[invitation.status]">
        {{ invitationStatusLabel(t, invitation.status) }}
      </InertPill>
      <Button
        v-if="invitation.status === InvitationStatus.Pending"
        :type="ButtonType.Button"
        :variant="ButtonVariant.Ghost"
        :tone="Tone.Danger"
        :is-loading="isRevoking"
        @click="revoke"
      >
        {{ t('InvitationsPanel.revoke', 'Revoke') }}
      </Button>
    </div>
    <FailureAlert :failure="failure" />
  </li>
</template>
