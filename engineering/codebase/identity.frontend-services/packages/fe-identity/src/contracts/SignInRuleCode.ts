/** Defines a rule code of the sign-in declaration, mirroring the be `SignInRuleCodeConstants`. */
export const SignInRuleCode = {
  /** Refers to a value that must be present. */
  Required: 'required',
  /** Refers to at least `min` of `unit`. */
  Min: 'min',
  /** Refers to at most `max` of `unit`. */
  Max: 'max',
  /** Refers to exactly `length` of `unit`. */
  Length: 'length',
  /** Refers to a value holding a match of `pattern`, a JavaScript regular expression with the `u` flag. */
  Pattern: 'pattern',
  /** Refers to a value differing from each field of `fields`, ignoring case when `isCaseIgnored`. */
  NotEqual: 'notEqual',
  /** Refers to a rule with no code of its own, named by `rule`. */
  Custom: 'custom',
} as const;

export type SignInRuleCode = (typeof SignInRuleCode)[keyof typeof SignInRuleCode];
