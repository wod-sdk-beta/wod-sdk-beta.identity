<script lang="ts">
/** Defines props for the console brand. */
export interface ConsoleBrandProps {
  /** The instance's brand name, from its sign-in declaration. */
  readonly brandName?: string;

  /** Shows the mark alone where the name does not fit. */
  readonly isCompact?: boolean;
}
</script>
<script setup lang="ts">
import { computed } from 'vue';
import brandMarkDark from '../assets/brand-mark-dark.svg?no-inline';
import brandMarkLight from '../assets/brand-mark-light.svg?no-inline';

/** Renders the console's name and mark: Keyway for the default Identity brand, else a monogram. */
defineOptions({ name: 'ConsoleBrand' });
const props = withDefaults(defineProps<ConsoleBrandProps>(), { brandName: 'Identity', isCompact: false });

const initial = computed(() => props.brandName.trim().charAt(0).toUpperCase() || 'I');
</script>

<template>
  <span class="inline-flex min-w-0 items-center gap-2.5">
    <span v-if="props.brandName.trim().toLowerCase() === 'identity'" aria-hidden="true" class="size-7 shrink-0">
      <img :src="brandMarkLight" alt="" width="28" height="28" class="block size-full dark:hidden" />
      <img :src="brandMarkDark" alt="" width="28" height="28" class="hidden size-full dark:block" />
    </span>
    <span
      v-else
      aria-hidden="true"
      class="grid size-7 shrink-0 place-items-center rounded-lg bg-primary text-sm font-semibold text-primary-foreground"
    >
      {{ initial }}
    </span>
    <span :class="props.isCompact ? 'sr-only' : 'truncate text-sm font-semibold text-foreground'">
      {{ props.brandName }}
    </span>
    <span
      v-if="!props.isCompact"
      class="shrink-0 rounded-md bg-muted px-1.5 py-0.5 text-xs font-medium text-muted-foreground"
    >
      Console
    </span>
  </span>
</template>
