import { invalid, string, StringValidator } from '@wod-sdk-beta/fe/foundation/validators';
import { SignInRuleCode } from '../../../contracts';

/** Fails only the empty string as `required`, before `inner`'s rules; unlike the sdk's `required()`, spaces pass. */
export function requiredText(inner: StringValidator = string(), message?: string): StringValidator {
  return new StringValidator(inner.typeName, (value, path) =>
    value === ''
      ? invalid([{ path, message: message ?? 'is required', code: SignInRuleCode.Required }])
      : inner.parseAt(value, path),
  );
}
