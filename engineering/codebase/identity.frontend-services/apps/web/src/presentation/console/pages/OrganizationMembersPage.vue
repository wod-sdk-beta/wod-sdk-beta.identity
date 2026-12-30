<script lang="ts">
/** Defines props for the organization members page. */
export interface OrganizationMembersPageProps {
  /** The organization the route names. */
  readonly organizationId: string;
}
</script>
<script setup lang="ts">
import { MembersPanel } from '@wod-sdk-beta/fe-identity/admin';
import { Card } from '@wod-sdk-beta/fe/presentation/display';
import OrganizationFrame from '../components/OrganizationFrame.vue';
import { OrganizationSection } from '../components/OrganizationSection';

/** Manages an organization's members for its owners and admins: roles and removal, through fe-identity's panel. */
defineOptions({ name: 'OrganizationMembersPage' });

const props = defineProps<OrganizationMembersPageProps>();
</script>

<template>
  <OrganizationFrame
    v-slot="{ organization }"
    :organization-id="props.organizationId"
    :section="OrganizationSection.Members"
  >
    <Card class="p-6">
      <MembersPanel :key="organization.id" :organization-id="organization.id" />
    </Card>
  </OrganizationFrame>
</template>
