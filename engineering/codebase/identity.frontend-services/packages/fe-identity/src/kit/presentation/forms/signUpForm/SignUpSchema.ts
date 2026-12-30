import { email, object, Validator } from '@wod-sdk-beta/fe/foundation/validators';
import type { SignInRuleDto } from '../../../../contracts';
import { passwordRule } from '../../../account/validation';

/** Holds what the sign-up form collects. */
interface SignUpValues {
  readonly email: string;
  readonly password: string;
}

function emailOf(value: unknown): string | null {
  const email = typeof value === 'object' && value !== null ? (value as { email?: unknown }).email : undefined;
  return typeof email === 'string' ? email : null;
}

/** Builds the sign-up validator: an email-shaped email and a password that meets `passwordRules`. */
export function signUpSchema(passwordRules: ReadonlyArray<SignInRuleDto> | undefined): Validator<SignUpValues> {
  return new Validator<SignUpValues>('sign-up', (value, path) => {
    const address = emailOf(value);
    return object({
      email: email().required(),
      password: passwordRule(passwordRules, { userName: address, email: address }),
    }).parseAt(value, path);
  });
}
