<script lang="ts">
import type { SignInRuleDto } from '../../../../contracts';
import type { AccountClient } from '../../../account';

/** Defines props for the password reset form. */
export interface ResetPasswordFormProps {
  /** The account API to call; built from `baseUrl` when omitted. */
  readonly client?: AccountClient;

  /** The service's origin; the consumer's own origin when omitted. */
  readonly baseUrl?: string;

  /** The account email the reset link named. */
  readonly email: string;

  /** The reset token the link carried. */
  readonly token: string;

  /** Where the person signs in once the password is set; no link when omitted. */
  readonly signInHref?: string;

  /** The rules a new password meets, the declaration's `passwordRules`; with none, the password is only required. */
  readonly passwordRules?: ReadonlyArray<SignInRuleDto>;
}
</script>
<script setup lang="ts">
import { ValidateOn } from '@wod-sdk-beta/fe/forms-engine';
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { object } from '@wod-sdk-beta/fe/foundation/validators';
import { Button } from '@wod-sdk-beta/fe/presentation/actions';
import { AlertSimple, FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { Field, PasswordInput } from '@wod-sdk-beta/fe/presentation/forms';
import { computed, shallowRef } from 'vue';
import { useAccountClient, useAccountForm, useAccountText } from '../../../account/hooks';
import { passwordRule, passwordRuleMessages } from '../../../account/validation';

/** Sets a new password with the token a reset email carried; one that breaks `passwordRules` shows under its field. */
defineOptions({ name: 'ResetPasswordForm' });

const props = withDefaults(defineProps<ResetPasswordFormProps>(), {
  client: undefined,
  baseUrl: undefined,
  signInHref: undefined,
  passwordRules: undefined,
});

const emit = defineEmits<{
  /** Fires once the new password is set. */
  reset: [];
}>();

const client = useAccountClient(props);
const t = useAccountText();
const isReset = shallowRef(false);

/** Follows `passwordRules`, which the page may load after the form shows. */
const schema = computed(() => object({ newPassword: passwordRule(props.passwordRules, { email: props.email }) }));

const form = useAccountForm(() => ({
  defaultValues: { newPassword: '' },
  schema: schema.value,
  validateOn: ValidateOn.Blur,
  messages: passwordRuleMessages,
  onSubmit: async (values, { signal }) => {
    const result = await client.resetPassword(
      { email: props.email, resetToken: props.token, newPassword: values.newPassword },
      signal,
    );
    if (result.ok) {
      isReset.value = true;
      emit('reset');
    }
    return result;
  },
}));
</script>

<template>
  <div v-if="isReset" class="flex flex-col gap-4">
    <AlertSimple :severity="Severity.Success">
      {{ t('ResetPasswordForm.done', 'Your password is changed.') }}
    </AlertSimple>
    <Button v-if="signInHref" as-child is-full-width>
      <a :href="signInHref">{{ t('ResetPasswordForm.signIn', 'Sign in') }}</a>
    </Button>
  </div>
  <form v-else class="flex flex-col gap-4" novalidate @submit="form.handleSubmit">
    <p class="text-sm text-muted-foreground">
      {{ t('ResetPasswordForm.intro', 'Choose a new password for {email}.', { email }) }}
    </p>
    <Field
      v-slot="{ field }"
      :field="form.field('newPassword')"
      is-required
      :label="t('ResetPasswordForm.newPassword', 'New password')"
    >
      <PasswordInput v-model="field.value" name="newPassword" autocomplete="new-password" @blur="field.onBlur" />
    </Field>
    <FailureAlert :failure="form.state.submitError" />
    <Button :type="ButtonType.Submit" is-full-width :is-loading="form.state.isSubmitting">
      {{ t('ResetPasswordForm.submit', 'Set the password') }}
    </Button>
  </form>
</template>
