<script lang="ts">
/** Defines props for the role select. */
export interface RoleSelectProps {
  /** The selected role. */
  readonly modelValue: string;

  /** The accessible name of the trigger. */
  readonly label: string;

  /** The hidden input's name, for a native form. */
  readonly name?: string;

  /** Blocks a change, while a request runs. */
  readonly isDisabled?: boolean;
}
</script>
<script setup lang="ts">
import {
  SelectPicker,
  SelectPickerContent,
  SelectPickerItem,
  SelectPickerTrigger,
  SelectPickerValue,
  type PickerOption,
} from '@wod-sdk-beta/fe/presentation/forms';
import { computed } from 'vue';
import { organizationRoles } from '../../../contracts';
import { useAccountText } from '../../../kit/account/hooks';
import { roleLabel } from '../../organizations/OrganizationLabels';

/** Picks one role of the organization catalog; a role outside it still shows, so a stray value reads as itself. */
defineOptions({ name: 'RoleSelect' });

const props = withDefaults(defineProps<RoleSelectProps>(), { name: undefined, isDisabled: false });

const emit = defineEmits<{
  /** Fires with the role picked. */
  'update:modelValue': [role: string];
}>();

const t = useAccountText();
const options = computed<ReadonlyArray<PickerOption<string>>>(() =>
  (organizationRoles.some((role) => role === props.modelValue)
    ? organizationRoles
    : [...organizationRoles, props.modelValue]
  ).map((role) => ({ value: role, label: roleLabel(t, role) })),
);

function pick(role: string | null) {
  if (role !== null && role !== props.modelValue) emit('update:modelValue', role);
}
</script>

<template>
  <SelectPicker
    :model-value="modelValue"
    :options="options"
    :name="name"
    :is-disabled="isDisabled"
    @update:model-value="pick"
  >
    <SelectPickerTrigger :aria-label="label"><SelectPickerValue /></SelectPickerTrigger>
    <SelectPickerContent>
      <SelectPickerItem v-for="option in options" :key="option.value" v-bind="option" />
    </SelectPickerContent>
  </SelectPicker>
</template>
