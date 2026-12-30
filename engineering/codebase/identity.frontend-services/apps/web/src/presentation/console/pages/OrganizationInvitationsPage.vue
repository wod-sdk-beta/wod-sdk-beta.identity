<script lang="ts">
/** Defines props for the organization invitations page. */
export interface OrganizationInvitationsPageProps {
  /** The organization the route names. */
  readonly organizationId: string;
}
</script>
<script setup lang="ts">
import { InvitationsPanel } from '@wod-sdk-beta/fe-identity/admin';
import { SignInMethodIdConstants } from '@wod-sdk-beta/fe-identity/contracts';
import { Card } from '@wod-sdk-beta/fe/presentation/display';
import { computed } from 'vue';
import { useConsoleContext } from '../../../application/console';
import OrganizationFrame from '../components/OrganizationFrame.vue';
import { OrganizationSection } from '../components/OrganizationSection';

/** Renders an organization's invitations through fe-identity's panel. */
defineOptions({ name: 'OrganizationInvitationsPage' });

const props = defineProps<OrganizationInvitationsPageProps>();

const { options, session } = useConsoleContext();
/** The countries an invitation's phone may come from, as phone sign-in allows them. */
const countries = computed(() => {
  const phone = options.value?.methods.find((method) => method.id === SignInMethodIdConstants.phoneCode);
  return phone && 'countries' in phone ? [...phone.countries] : undefined;
});
</script>

<template>
  <OrganizationFrame
    v-slot="{ organization }"
    :organization-id="props.organizationId"
    :section="OrganizationSection.Invitations"
  >
    <Card class="p-6">
      <InvitationsPanel
        :key="organization.id"
        :organization-id="organization.id"
        :countries="countries"
        :current-user-id="session?.userId"
      />
    </Card>
  </OrganizationFrame>
</template>
