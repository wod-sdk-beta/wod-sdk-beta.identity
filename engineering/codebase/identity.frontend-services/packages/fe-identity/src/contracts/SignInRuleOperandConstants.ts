/** Mirrors the fixed operand values of the be `SignInRuleCodeConstants`; a newer service may send others. */
export const SignInRuleOperandConstants = {
  /** The `unit` operand of a size rule counted in characters. */
  charactersUnit: 'characters',
  /** The `rule` operand of a `custom` rule needing at least `min` different characters. */
  distinctCharactersRule: 'distinctCharacters',
} as const;
