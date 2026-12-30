import {
  invalid,
  string,
  StringValidator,
  type ValidationIssue,
  type ValidationMessageCatalogue,
} from '@wod-sdk-beta/fe/foundation/validators';
import { SignInRuleCode, SignInRuleOperandConstants, type SignInRuleDto } from '../../../contracts';
import { requiredText } from './FieldRules';

type RuleParams = Readonly<Record<string, unknown>> | null;

/** Holds the account values a `notEqual` rule compares a password with, under the field names the declaration uses. */
export type PasswordAccount = Readonly<Partial<Record<'userName' | 'email', string | null>>>;

/** Renders every rule the declaration carries from its own message, which is in the request's locale. */
export const passwordRuleMessages: ValidationMessageCatalogue = Object.freeze({
  required: (context) => context.message,
  min: (context) => context.message,
  max: (context) => context.message,
  length: (context) => context.message,
  notEqual: (context) => context.message,
});

const operand = (params: RuleParams, name: string): number | null => {
  const value = params?.[name];
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
};

/** Reads whether a size rule counts characters, as the server does; an operand-less unit counts them too. */
const isCounted = (params: RuleParams): boolean =>
  params?.unit === undefined || params.unit === SignInRuleOperandConstants.charactersUnit;

/** Leaves the fe sdk's own message in place for a rule whose message came empty. */
const declaredMessage = (rule: SignInRuleDto): string | undefined => (rule.message === '' ? undefined : rule.message);

function accountValue(account: PasswordAccount, field: string): string | null {
  if (!Object.hasOwn(account, field)) return null;
  const value = (account as Readonly<Record<string, string | null | undefined>>)[field];
  return value ? value : null;
}

/** Maps a `notEqual` rule onto the account values at hand; `null` when it names none of them. */
function toAccountCheck(rule: SignInRuleDto, account: PasswordAccount): StringValidator | null {
  const fields = rule.params?.fields;
  if (!Array.isArray(fields)) return null;
  const names = fields.filter((field): field is string => typeof field === 'string');
  const values = names.flatMap((name) => {
    const value = accountValue(account, name);
    return value === null ? [] : [value];
  });
  if (values.length === 0) return null;
  const fold = rule.params?.isCaseIgnored === true ? (text: string) => text.toLowerCase() : (text: string) => text;
  return string().refine(
    (password) => values.every((value) => fold(value) !== fold(password)),
    declaredMessage(rule) ?? 'must differ from the user name and email',
    SignInRuleCode.NotEqual,
    { fields: names },
  );
}

/** Maps one declared rule onto an fe sdk validator; `null` for a code or operands it does not know. */
function toCheck(rule: SignInRuleDto, account: PasswordAccount): StringValidator | null {
  const { code, params } = rule;
  const message = declaredMessage(rule);
  switch (code) {
    case SignInRuleCode.Min: {
      const limit = operand(params, 'min');
      return limit !== null && isCounted(params) ? string().min(limit, message) : null;
    }
    case SignInRuleCode.Max: {
      const limit = operand(params, 'max');
      return limit !== null && isCounted(params) ? string().max(limit, message) : null;
    }
    case SignInRuleCode.Length: {
      const exact = operand(params, 'length');
      return exact !== null && isCounted(params) ? string().length(exact, message) : null;
    }
    case SignInRuleCode.Pattern: {
      const source = params?.pattern;
      if (typeof source !== 'string') return null;
      try {
        return string().pattern(new RegExp(source, 'u'), message);
      } catch {
        return null;
      }
    }
    case SignInRuleCode.Custom: {
      const limit = operand(params, 'min');
      if (params?.rule !== SignInRuleOperandConstants.distinctCharactersRule || limit === null) return null;
      // Counted by UTF-16 code unit, as the server counts, so the browser never refuses what the server accepts.
      return string().refine(
        (password) => new Set(password.split('')).size >= limit,
        message ?? `must use at least ${limit} different characters`,
        SignInRuleCode.Custom,
        { rule: SignInRuleOperandConstants.distinctCharactersRule, min: limit },
      );
    }
    case SignInRuleCode.NotEqual:
      return toAccountCheck(rule, account);
    default:
      return null;
  }
}

/** Maps one field's declared rules onto fe sdk validators; `typeName` names the validator. */
export function declaredRule(
  rules: ReadonlyArray<SignInRuleDto> | null | undefined,
  account: PasswordAccount,
  typeName: string,
): StringValidator {
  const declared = rules ?? [];
  const checks = declared.flatMap((rule) => {
    const check = toCheck(rule, account);
    return check ? [check] : [];
  });
  const required = declared.find((rule) => rule.code === SignInRuleCode.Required);
  const text = string();
  const all = new StringValidator(typeName, (value, path) => {
    const parsed = text.parseAt(value, path);
    if (!parsed.ok) return parsed;
    const issues: Array<ValidationIssue> = [];
    for (const check of checks) {
      const result = check.parseAt(parsed.value, path);
      if (!result.ok) issues.push(...result.failure.issues);
    }
    return issues.length === 0 ? parsed : invalid(issues);
  });
  return requiredText(all, required ? declaredMessage(required) : undefined);
}

/** Maps a new password's declared rules onto fe sdk validators; unknown codes are left to the server. */
export function passwordRule(
  rules: ReadonlyArray<SignInRuleDto> | null | undefined,
  account: PasswordAccount = {},
): StringValidator {
  return declaredRule(rules, account, 'password');
}
