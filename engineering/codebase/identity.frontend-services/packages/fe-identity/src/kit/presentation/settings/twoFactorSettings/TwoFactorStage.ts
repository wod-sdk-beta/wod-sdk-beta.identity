/** Defines where the two-factor settings block stands. */
export const TwoFactorStage = {
  /** Refers to the state and its actions: set up, replace the authenticator, new recovery codes, turn off. */
  Idle: 'idle',
  /** Refers to the proof form: a current code, or a recovery code, asked before a change. */
  Proof: 'proof',
  /** Refers to the pending key and the form that verifies a code from it. */
  Setup: 'setup',
  /** Refers to the fresh recovery codes, shown once. */
  Codes: 'codes',
} as const;
export type TwoFactorStage = (typeof TwoFactorStage)[keyof typeof TwoFactorStage];

/** Names the change the proof form guards. */
export const TwoFactorAction = {
  /** Refers to swapping the authenticator for a new key. */
  Replace: 'replace',
  /** Refers to turning two-factor off. */
  Disable: 'disable',
  /** Refers to replacing the recovery codes. */
  Regenerate: 'regenerate',
} as const;
export type TwoFactorAction = (typeof TwoFactorAction)[keyof typeof TwoFactorAction];
