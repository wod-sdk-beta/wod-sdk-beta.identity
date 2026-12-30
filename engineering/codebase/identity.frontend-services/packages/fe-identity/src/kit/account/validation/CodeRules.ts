import { StringValidator } from '@wod-sdk-beta/fe/foundation/validators';
import type { SignInRuleDto } from '../../../contracts';
import { declaredRule } from './PasswordRules';

/** Maps a one-time code's declared rules onto fe sdk validators, checking the code trimmed, as sent. */
export function codeRule(rules: ReadonlyArray<SignInRuleDto> | null | undefined): StringValidator {
  const inner = declaredRule(rules, {}, 'code');
  return new StringValidator('code', (value, path) =>
    inner.parseAt(typeof value === 'string' ? value.trim() : value, path),
  );
}
