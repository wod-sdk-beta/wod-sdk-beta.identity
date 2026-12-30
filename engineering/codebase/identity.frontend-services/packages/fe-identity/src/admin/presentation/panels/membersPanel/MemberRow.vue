<script lang="ts">
import type { OrganizationMemberDto } from '../../../../contracts';
import type { OrganizationClient } from '../../../organizations';

/** Defines props for one member row. */
export interface MemberRowProps {
  /** The member the row shows. */
  readonly member: OrganizationMemberDto;

  /** The organization the member belongs to. */
  readonly organizationId: string;

  /** The organization API to call. */
  readonly client: OrganizationClient;
}
</script>
<script setup lang="ts">
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import type { AppError } from '@wod-sdk-beta/fe/foundation/results';
import { useLocaleFormatters } from '@wod-sdk-beta/fe/foundation/i18n';
import { Size, Tone } from '@wod-sdk-beta/fe/foundation/styles';
import { Button, ButtonVariant } from '@wod-sdk-beta/fe/presentation/actions';
import { FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { computed, shallowRef } from 'vue';
import { useAccountText } from '../../../../kit/account/hooks';
import { memberName } from '../../../organizations/OrganizationLabels';
import { RoleSelect } from '../../roleSelect';
import { MemberChangeDecision } from './MemberChangeDecision';

/** Renders one member: phone state, role select, removal and a pending Telegram account change. */
defineOptions({ name: 'MemberRow' });

const props = defineProps<MemberRowProps>();

const emit = defineEmits<{
  /** Fires once the member holds `role`. */
  roleChanged: [role: string];
  /** Fires once the member is out of the organization. */
  removed: [];
  /** Fires once the member's pending Telegram account change is approved (`true`) or denied (`false`). */
  telegramChangeResolved: [isApproved: boolean];
}>();

const t = useAccountText();
const formatters = useLocaleFormatters();
/** The role asked for while its change runs; the select shows it until the answer. */
const requestedRole = shallowRef<string | null>(null);
const isRemoving = shallowRef(false);
const isConfirming = shallowRef(false);
/** The Telegram change decision running: approve, deny, or none. */
const resolving = shallowRef<MemberChangeDecision | null>(null);
const failure = shallowRef<AppError | null>(null);

const name = computed(() => memberName(props.member));
/** The member's contacts beside their name, then when they joined. */
const details = computed(() => {
  const at = Date.parse(props.member.joinedAt);
  const joined = Number.isNaN(at)
    ? []
    : [t('MembersPanel.joined', 'Joined {date}', { date: formatters.value.date(at, { dateStyle: 'medium' }) })];
  const contacts = [props.member.email, props.member.phoneNumber].filter(
    (contact): contact is string => !!contact && contact !== name.value,
  );
  return [...contacts, ...joined].join(' · ');
});
/** Whether the member's phone is confirmed, then the members who receive their sign-in codes, if any. */
const phoneDetails = computed(() => {
  const phone = props.member.isPhoneConfirmed
    ? t('MembersPanel.phoneConfirmed', 'Phone confirmed')
    : t('MembersPanel.phoneNotConfirmed', 'No confirmed phone');
  const contacts = props.member.trustedContacts.map(
    (contact) => contact.displayName || t('MembersPanel.unnamed', 'Unnamed member'),
  );
  return contacts.length > 0
    ? `${phone} · ${t('MembersPanel.trustedContacts', 'Trusted contacts: {names}', { names: contacts.join(', ') })}`
    : phone;
});
const isBusy = computed(() => requestedRole.value !== null || isRemoving.value || resolving.value !== null);

async function changeRole(role: string) {
  if (isBusy.value) return;
  requestedRole.value = role;
  isConfirming.value = false;
  failure.value = null;
  const result = await props.client.changeMemberRole(props.organizationId, props.member.userId, { role });
  requestedRole.value = null;
  if (result.ok) emit('roleChanged', role);
  else failure.value = result.failure;
}

function askToRemove() {
  failure.value = null;
  isConfirming.value = true;
}

async function resolveTelegramChange(decision: MemberChangeDecision) {
  if (isBusy.value) return;
  resolving.value = decision;
  failure.value = null;
  const result =
    decision === MemberChangeDecision.Approve
      ? await props.client.approveTelegramChange(props.organizationId, props.member.userId)
      : await props.client.denyTelegramChange(props.organizationId, props.member.userId);
  resolving.value = null;
  if (result.ok) emit('telegramChangeResolved', decision === MemberChangeDecision.Approve);
  else failure.value = result.failure;
}

async function remove() {
  if (isBusy.value) return;
  isRemoving.value = true;
  failure.value = null;
  const result = await props.client.removeMember(props.organizationId, props.member.userId);
  isRemoving.value = false;
  isConfirming.value = false;
  if (result.ok) emit('removed');
  else failure.value = result.failure;
}
</script>

<template>
  <li class="flex flex-col gap-2 py-3">
    <div class="flex flex-wrap items-center gap-3">
      <div class="min-w-0 flex-1">
        <p class="truncate font-medium">{{ name }}</p>
        <p class="truncate text-sm text-muted-foreground">
          {{ details }}
        </p>
        <p
          class="text-sm text-muted-foreground"
          :aria-label="t('MembersPanel.phoneState', 'Phone and trusted contacts')"
        >
          {{ phoneDetails }}
        </p>
      </div>
      <div class="w-36">
        <RoleSelect
          :model-value="requestedRole ?? member.role"
          :label="t('MembersPanel.role', 'Role of {name}', { name })"
          :is-disabled="isBusy"
          @update:model-value="changeRole"
        />
      </div>
      <Button
        v-if="!isConfirming"
        :type="ButtonType.Button"
        :variant="ButtonVariant.Ghost"
        :tone="Tone.Danger"
        :is-disabled="isBusy"
        @click="askToRemove"
      >
        {{ t('MembersPanel.remove', 'Remove') }}
      </Button>
    </div>
    <div
      v-if="member.hasPendingTelegramChange"
      class="flex flex-wrap items-center gap-2 rounded-md bg-muted p-3 text-sm"
      role="group"
      :aria-label="t('MembersPanel.telegramChangePending', 'Telegram account change pending')"
    >
      <div class="min-w-0 flex-1">
        <p class="font-medium">{{ t('MembersPanel.telegramChangePending', 'Telegram account change pending') }}</p>
        <p class="text-muted-foreground">
          {{
            t(
              'MembersPanel.telegramChangeHint',
              'Another Telegram account shared {name}’s phone number. Approve only if {name} changed accounts.',
              { name },
            )
          }}
        </p>
      </div>
      <Button
        :type="ButtonType.Button"
        :size="Size.Sm"
        :is-loading="resolving === MemberChangeDecision.Approve"
        :is-disabled="isBusy && resolving !== MemberChangeDecision.Approve"
        @click="resolveTelegramChange(MemberChangeDecision.Approve)"
      >
        {{ t('MembersPanel.approveTelegramChange', 'Approve') }}
      </Button>
      <Button
        :type="ButtonType.Button"
        :size="Size.Sm"
        :variant="ButtonVariant.Ghost"
        :tone="Tone.Danger"
        :is-loading="resolving === MemberChangeDecision.Deny"
        :is-disabled="isBusy && resolving !== MemberChangeDecision.Deny"
        @click="resolveTelegramChange(MemberChangeDecision.Deny)"
      >
        {{ t('MembersPanel.denyTelegramChange', 'Deny') }}
      </Button>
    </div>
    <div v-if="isConfirming" class="flex flex-wrap items-center gap-2 rounded-md bg-muted p-3 text-sm" role="group">
      <p class="flex-1">
        {{
          t('MembersPanel.confirmRemove', 'Remove {name} from the organization? Their sessions end at once.', { name })
        }}
      </p>
      <Button :type="ButtonType.Button" :tone="Tone.Danger" :is-loading="isRemoving" @click="remove">
        {{ t('MembersPanel.removeConfirmed', 'Yes, remove') }}
      </Button>
      <Button
        :type="ButtonType.Button"
        :variant="ButtonVariant.Ghost"
        :tone="Tone.Neutral"
        :is-disabled="isRemoving"
        @click="isConfirming = false"
      >
        {{ t('MembersPanel.cancel', 'Cancel') }}
      </Button>
    </div>
    <FailureAlert :failure="failure" />
  </li>
</template>
