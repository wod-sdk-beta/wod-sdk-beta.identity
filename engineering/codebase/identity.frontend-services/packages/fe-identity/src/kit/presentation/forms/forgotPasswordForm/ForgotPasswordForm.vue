<script lang="ts">
import type { AccountClient } from '../../../account';

/** Defines props for the forgot-password form. */
export interface ForgotPasswordFormProps {
  /** The account API to call; built from `baseUrl` when omitted. */
  readonly client?: AccountClient;

  /** The service's origin; the consumer's own origin when omitted. */
  readonly baseUrl?: string;

  /** The email the field starts with. */
  readonly initialEmail?: string;

  /** The local path the reset link continues to once the person signs in; the service drops anything else. */
  readonly returnUrl?: string | null;
}
</script>
<script setup lang="ts">
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { Button } from '@wod-sdk-beta/fe/presentation/actions';
import { AlertSimple, FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { EmailInput, Field } from '@wod-sdk-beta/fe/presentation/forms';
import { shallowRef } from 'vue';
import { useAccountClient, useAccountForm, useAccountText } from '../../../account/hooks';

/** Sends a password reset link to an email; it says the same whether or not an account uses it. */
defineOptions({ name: 'ForgotPasswordForm' });

const props = withDefaults(defineProps<ForgotPasswordFormProps>(), {
  client: undefined,
  baseUrl: undefined,
  initialEmail: '',
  returnUrl: null,
});

const emit = defineEmits<{
  /** Fires once the reset email is requested. */
  sent: [email: string];
}>();

const client = useAccountClient(props);
const t = useAccountText();
const sentTo = shallowRef<string | null>(null);

const form = useAccountForm({
  defaultValues: { email: props.initialEmail },
  onSubmit: async (values, { signal }) => {
    const result = await client.forgotPassword(
      { ...values, ...(props.returnUrl ? { returnUrl: props.returnUrl } : {}) },
      signal,
    );
    if (result.ok) {
      sentTo.value = values.email;
      emit('sent', values.email);
    }
    return result;
  },
});
</script>

<template>
  <AlertSimple v-if="sentTo" :severity="Severity.Success">
    {{
      t('ForgotPasswordForm.sent', 'If an account uses {email}, we sent it a link to reset the password.', {
        email: sentTo,
      })
    }}
  </AlertSimple>
  <form v-else class="flex flex-col gap-4" novalidate @submit="form.handleSubmit">
    <Field v-slot="{ field }" :field="form.field('email')" is-required :label="t('ForgotPasswordForm.email', 'Email')">
      <EmailInput v-model="field.value" name="email" autocomplete="email" @blur="field.onBlur" />
    </Field>
    <FailureAlert :failure="form.state.submitError" />
    <Button :type="ButtonType.Submit" is-full-width :is-loading="form.state.isSubmitting">
      {{ t('ForgotPasswordForm.submit', 'Send the reset link') }}
    </Button>
  </form>
</template>
