/** Mirrors the be `SignInRuleDto`: one rule of a declared field, with its operands and localized message. */
export interface SignInRuleDto {
  /** The rule code, such as `required`, `min`, `length`, `pattern`, `notEqual` or `custom`. */
  readonly code: string;
  /** The rule's operands under the vocabulary's names, such as `{ min: 15, unit: 'characters' }`; `null` when none. */
  readonly params: Readonly<Record<string, unknown>> | null;
  /** The text a person reads when the value breaks the rule. */
  readonly message: string;
}
