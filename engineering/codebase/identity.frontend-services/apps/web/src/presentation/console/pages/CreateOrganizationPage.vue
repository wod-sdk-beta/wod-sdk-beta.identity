<script lang="ts">
/** Defines props for the organization creation page. */
export interface CreateOrganizationPageProps {
  /** Opens the new organization's members. */
  readonly onCreated: (organizationId: string) => void;
}
</script>
<script setup lang="ts">
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { Card } from '@wod-sdk-beta/fe/presentation/display';
import { AlertSimple } from '@wod-sdk-beta/fe/presentation/feedback';
import { computed } from 'vue';
import { useConsoleContext } from '../../../application/console';
import { isInstanceAdmin, type ConsoleOrganization } from '../../../domain/console/ConsoleSession';
import CreateOrganizationForm from '../components/CreateOrganizationForm.vue';

/** Renders organization creation for an instance admin, then opens its members; others see a notice. */
defineOptions({ name: 'CreateOrganizationPage' });

const props = defineProps<CreateOrganizationPageProps>();

const { session, createOrganization } = useConsoleContext();
const isAdmin = computed(() => (session.value ? isInstanceAdmin(session.value) : false));

function created(organization: ConsoleOrganization) {
  props.onCreated(organization.id);
}
</script>

<template>
  <div class="flex max-w-2xl flex-col gap-6">
    <h1 class="text-2xl font-semibold">Create organization</h1>
    <Card v-if="isAdmin" class="p-6">
      <CreateOrganizationForm :create="createOrganization" @created="created" />
    </Card>
    <AlertSimple v-else :severity="Severity.Warning">Only an instance admin creates organizations.</AlertSimple>
  </div>
</template>
