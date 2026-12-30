<script lang="ts">
import type { PickerOption } from '@wod-sdk-beta/fe/presentation/forms';

/** Defines props for the trusted contact select. */
export interface TrustedContactSelectProps {
  /** The picked option's value. */
  readonly modelValue: string;

  /** The choices, none first, then the inviter and the members with a confirmed phone. */
  readonly options: ReadonlyArray<PickerOption<string>>;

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
} from '@wod-sdk-beta/fe/presentation/forms';

/** Renders the pick of who receives an invited person's sign-in codes; the first option is none. */
defineOptions({ name: 'TrustedContactSelect' });

const props = withDefaults(defineProps<TrustedContactSelectProps>(), { name: undefined, isDisabled: false });

const emit = defineEmits<{
  /** Fires with the value picked. */
  'update:modelValue': [value: string];
}>();

function pick(value: string | null) {
  if (value !== null && value !== props.modelValue) emit('update:modelValue', value);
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
