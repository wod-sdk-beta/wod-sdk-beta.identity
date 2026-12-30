<script lang="ts">
/** Defines props for an organization page's frame. */
export interface OrganizationFrameProps {
  /** The organization the route names. */
  readonly organizationId: string;

  /** The page on screen. */
  readonly section: OrganizationSection;
}
</script>
<script setup lang="ts">
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { InertPill } from '@wod-sdk-beta/fe/presentation/display';
import { AlertSimple } from '@wod-sdk-beta/fe/presentation/feedback';
import { computed } from 'vue';
import { RouterLink } from 'vue-router';
import { ConsolePaths, useConsoleContext } from '../../../application/console';
import { findManagedOrganization, type ConsoleOrganization } from '../../../domain/console/ConsoleSession';
import { OrganizationSection } from './OrganizationSection';

/** Renders an organization page's heading and tabs, or a notice when the person does not manage it. */
defineOptions({ name: 'OrganizationFrame' });
const props = defineProps<OrganizationFrameProps>();
defineSlots<{
  /** The page's panel, for the organization the person manages. */
  default(scope: { organization: ConsoleOrganization }): unknown;
}>();

const { session } = useConsoleContext();
const organization = computed(() =>
  session.value ? findManagedOrganization(session.value, props.organizationId) : null,
);
const tabs = computed(() => [
  {
    section: OrganizationSection.Members,
    label: 'Members',
    to: ConsolePaths.members({ organizationId: props.organizationId }),
  },
  {
    section: OrganizationSection.Invitations,
    label: 'Invitations',
    to: ConsolePaths.invitations({ organizationId: props.organizationId }),
  },
]);
</script>

<template>
  <div v-if="organization" class="flex flex-col gap-6">
    <header class="flex flex-col gap-4">
      <div class="flex flex-wrap items-center gap-3">
        <h1 class="text-2xl font-semibold">{{ organization.name }}</h1>
        <InertPill>{{ organization.role }}</InertPill>
        <span class="text-sm text-muted-foreground">{{ organization.slug }}</span>
      </div>
      <nav :aria-label="`${organization.name} pages`" class="flex gap-1 border-b border-border">
        <RouterLink
          v-for="tab in tabs"
          :key="tab.section"
          :to="tab.to"
          :aria-current="tab.section === props.section ? 'page' : undefined"
          :class="[
            '-mb-px border-b-2 px-3 py-2 text-sm font-medium transition-colors',
            tab.section === props.section
              ? 'border-primary text-foreground'
              : 'border-transparent text-muted-foreground hover:text-foreground',
          ]"
        >
          {{ tab.label }}
        </RouterLink>
      </nav>
    </header>
    <slot :organization="organization"></slot>
  </div>
  <AlertSimple v-else :severity="Severity.Warning">
    You do not own or administer this organization.
    <RouterLink :to="ConsolePaths.overview()" class="underline underline-offset-4"> Back to the overview </RouterLink>
  </AlertSimple>
</template>
