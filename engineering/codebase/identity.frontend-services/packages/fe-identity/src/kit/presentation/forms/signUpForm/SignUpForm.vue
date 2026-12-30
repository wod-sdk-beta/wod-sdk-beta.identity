<script lang="ts">
import type { SignInRuleDto } from '../../../../contracts';
import type { AccountClient } from '../../../account';

/** Defines props for the sign-up form. */
export interface SignUpFormProps {
  /** The account API to call; built from `baseUrl` when omitted. */
  readonly client?: AccountClient;

  /** The service's origin; the consumer's own origin when omitted. */
  readonly baseUrl?: string;

  /** Where the person signs in once the account exists; no link when omitted. */
  readonly signInHref?: string;

  /** The rules a new password meets, the declaration's `passwordRules`; with none, the password is only required. */
  readonly passwordRules?: ReadonlyArray<SignInRuleDto>;

  /** The token of an invitation link: the account joins its organization, also while sign-up is invite-only. */
  readonly invitationToken?: string | null;

  /** The local path the confirmation link continues to once the person signs in; the service drops anything else. */
  readonly returnUrl?: string | null;
}
</script>
<script setup lang="ts">
import { ValidateOn } from '@wod-sdk-beta/fe/forms-engine';
import { ButtonType } from '@wod-sdk-beta/fe/foundation/dom';
import { Severity } from '@wod-sdk-beta/fe/foundation/styles';
import { Button } from '@wod-sdk-beta/fe/presentation/actions';
import { AlertSimple, FailureAlert } from '@wod-sdk-beta/fe/presentation/feedback';
import { EmailInput, Field, PasswordInput } from '@wod-sdk-beta/fe/presentation/forms';
import { computed, shallowRef } from 'vue';
import type { SignedUpAccountDto } from '../../../../contracts';
import { useAccountClient, useAccountForm, useAccountText } from '../../../account/hooks';
import { passwordRuleMessages } from '../../../account/validation';
import { signUpSchema } from './SignUpSchema';

/** Renders email and password sign-up, open or by an invitation token, then says what comes next. */
defineOptions({ name: 'SignUpForm' });

const props = withDefaults(defineProps<SignUpFormProps>(), {
  client: undefined,
  baseUrl: undefined,
  signInHref: undefined,
  passwordRules: undefined,
  invitationToken: null,
  returnUrl: null,
});

const emit = defineEmits<{
  /** Fires with the account a sign-up created. */
  signedUp: [account: SignedUpAccountDto];
}>();

const client = useAccountClient(props);
const t = useAccountText();
const created = shallowRef<{ account: SignedUpAccountDto; email: string } | null>(null);

/** Follows `passwordRules`, which the page may load after the form shows. */
const schema = computed(() => signUpSchema(props.passwordRules));

const form = useAccountForm(() => ({
  defaultValues: { email: '', password: '' },
  schema: schema.value,
  validateOn: ValidateOn.Blur,
  messages: passwordRuleMessages,
  onSubmit: async (values, { signal }) => {
    const request = {
      ...values,
      ...(props.invitationToken ? { invitationToken: props.invitationToken } : {}),
      ...(props.returnUrl ? { returnUrl: props.returnUrl } : {}),
    };
    const result = await client.signUp(request, signal);
    if (result.ok) {
      created.value = { account: result.value, email: values.email };
      emit('signedUp', result.value);
    }
    return result;
  },
}));
</script>

<template>
  <div v-if="created" class="flex flex-col gap-4">
    <AlertSimple :severity="Severity.Success">
      <template v-if="created.account.isConfirmationSent">
        {{
          t('SignUpForm.confirmationSent', 'Check your inbox: we sent a link to {email} to confirm the address.', {
            email: created.email,
          })
        }}
      </template>
      <template v-else>{{ t('SignUpForm.created', 'Your account is ready.') }}</template>
    </AlertSimple>
    <Button v-if="signInHref" as-child is-full-width>
      <a :href="signInHref">{{ t('SignUpForm.signIn', 'Sign in') }}</a>
    </Button>
  </div>
  <form v-else class="flex flex-col gap-4" novalidate @submit="form.handleSubmit">
    <Field v-slot="{ field }" :field="form.field('email')" is-required :label="t('SignUpForm.email', 'Email')">
      <EmailInput v-model="field.value" name="email" autocomplete="email" @blur="field.onBlur" />
    </Field>
    <Field v-slot="{ field }" :field="form.field('password')" is-required :label="t('SignUpForm.password', 'Password')">
      <PasswordInput v-model="field.value" name="password" autocomplete="new-password" @blur="field.onBlur" />
    </Field>
    <FailureAlert :failure="form.state.submitError" />
    <Button :type="ButtonType.Submit" is-full-width :is-loading="form.state.isSubmitting">
      {{ t('SignUpForm.submit', 'Create the account') }}
    </Button>
  </form>
</template>
