<script lang="ts">
import type { OrganizationClient } from '../../../organizations';

/** Defines props for the invitation form. */
export interface InvitationFormProps {
  /** The organization the invitation is into. */
  readonly organizationId: string;

  /** The organization API to call. */
  readonly client: OrganizationClient;

  /** The ISO codes of the countries the phone may come from, in display order; every country when omitted. */
  readonly countries?: ReadonlyArray<string>;

  /** The ISO code selected first; the first allowed country when omitted. */
  readonly defaultCountry?: string;

  /** The signed-in person's id, offered as "Me" while their phone is confirmed; no "Me" without it. */
  readonly currentUserId?: string | null;
}
</script>
<script setup lang="ts">
import { ValidateOn } from '@wod-sdk-beta/fe/forms-engine';
import { useAbortableRequest } from '@wod-sdk-beta/fe/foundation/async';
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { object, oneOf, phone as phoneRule } from '@wod-sdk-beta/fe/foundation/validators';
import { Button } from '@wod-sdk-beta/fe/presentation/actions';
import { AlertSimple, FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { Field, PhoneInput, type PickerOption } from '@wod-sdk-beta/fe/presentation/forms';
import { computed, onMounted, shallowRef } from 'vue';
import {
  OrganizationRole,
  organizationRoles,
  type InvitationCreatedDto,
  type OrganizationMemberDto,
} from '../../../../contracts';
import { useAccountForm, useAccountText } from '../../../../kit/account/hooks';
import { memberName } from '../../../organizations/OrganizationLabels';
import { RoleSelect } from '../../roleSelect';
import { TrustedContactSelect } from '../../trustedContactSelect';

/** Renders the invitation form: a role, an optional phone number and an optional trusted contact. */
defineOptions({ name: 'InvitationForm' });

const props = withDefaults(defineProps<InvitationFormProps>(), {
  countries: undefined,
  defaultCountry: undefined,
  currentUserId: null,
});

const emit = defineEmits<{
  /** Fires with the new invitation and its link, which no later answer carries. */
  created: [created: InvitationCreatedDto];
}>();

const t = useAccountText();
/** The picker's value for no trusted contact. */
const noContact = '__none__';
/** The members, read once to offer as contacts; a failure leaves the picker with what it already knows. */
const { value: listed, run: readMembers } = useAbortableRequest((signal) =>
  props.client.listMembers(props.organizationId, signal),
);
const trustedContact = shallowRef(noContact);

const members = computed<ReadonlyArray<OrganizationMemberDto>>(() => listed.value ?? []);
onMounted(() => void readMembers());

/** The picker's choices: none, "Me" with a confirmed phone, then the other members with one. */
const contactOptions = computed<ReadonlyArray<PickerOption<string>>>(() => {
  const current = props.currentUserId;
  const own = current ? members.value.find((member) => member.userId === current) : undefined;
  const choices: Array<PickerOption<string>> = [];
  if (current && (!own || own.isPhoneConfirmed))
    choices.push({ value: current, label: t('InvitationsPanel.trustedMe', 'Me') });
  for (const member of members.value) {
    if (member.isPhoneConfirmed && member.userId !== current) {
      choices.push({ value: member.userId, label: memberName(member) });
    }
  }
  return choices.length > 0
    ? [{ value: noContact, label: t('InvitationsPanel.trustedNone', 'No trusted contact') }, ...choices]
    : [];
});
const isContactPicked = computed(() => trustedContact.value !== noContact);

const form = useAccountForm({
  defaultValues: { role: OrganizationRole.Viewer as string, phoneNumber: '' },
  validateOn: ValidateOn.Blur,
  schema: object({
    role: oneOf(organizationRoles),
    phoneNumber: phoneRule({ countries: props.countries, isOptional: true }),
  }),
  onSubmit: async (values, { signal }) => {
    const result = await props.client.createInvitation(
      props.organizationId,
      {
        role: values.role,
        ...(values.phoneNumber ? { phoneNumber: values.phoneNumber } : {}),
        ...(isContactPicked.value ? { trustedContactUserId: trustedContact.value } : {}),
      },
      signal,
    );
    if (result.ok) {
      form.reset();
      trustedContact.value = noContact;
      emit('created', result.value);
    }
    return result;
  },
});
</script>

<template>
  <form class="flex flex-col gap-4" novalidate @submit="form.handleSubmit">
    <div class="grid gap-4 sm:grid-cols-[10rem_1fr]">
      <Field v-slot="{ field }" :field="form.field('role')" is-required :label="t('InvitationsPanel.role', 'Role')">
        <RoleSelect
          v-model="field.value"
          name="role"
          :label="t('InvitationsPanel.role', 'Role')"
          :is-disabled="form.state.isSubmitting"
        />
      </Field>
      <Field
        v-slot="{ field }"
        :field="form.field('phoneNumber')"
        :label="t('InvitationsPanel.phone', 'Phone number')"
        :helper="t('InvitationsPanel.phoneHelper', 'Optional: only this number may redeem the link.')"
      >
        <PhoneInput
          v-model="field.value"
          name="phoneNumber"
          class="w-full [&>span]:shrink-0 [&>span]:whitespace-nowrap"
          :countries="countries"
          :default-country="defaultCountry"
          @blur="field.onBlur"
        />
      </Field>
    </div>
    <Field
      v-if="contactOptions.length"
      :label="t('InvitationsPanel.trustedContact', 'Trusted contact')"
      :helper="
        t(
          'InvitationsPanel.trustedContactHelper',
          'Optional: receives the invited person’s sign-in codes while they have no phone of their own.',
        )
      "
    >
      <TrustedContactSelect
        v-model="trustedContact"
        name="trustedContactUserId"
        :options="contactOptions"
        :label="t('InvitationsPanel.trustedContact', 'Trusted contact')"
        :is-disabled="form.state.isSubmitting"
      />
    </Field>
    <AlertSimple v-if="isContactPicked" :severity="Severity.Warning">
      {{
        t(
          'InvitationsPanel.trustedContactWarning',
          'A trusted contact receives this account’s sign-in codes. That gives them full access to the account, the same as its own phone.',
        )
      }}
    </AlertSimple>
    <FailureAlert :failure="form.state.submitError" />
    <Button :type="ButtonType.Submit" :is-loading="form.state.isSubmitting">
      {{ t('InvitationsPanel.create', 'Create the link') }}
    </Button>
  </form>
</template>
