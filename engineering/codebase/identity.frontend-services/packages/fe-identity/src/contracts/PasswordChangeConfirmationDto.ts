import type { PasswordChangeConfirmationType } from './PasswordChangeConfirmationType';

/** Mirrors the be `PasswordChangeConfirmationDto`: how a change is confirmed and whether one went out. */
export interface PasswordChangeConfirmationDto {
  /** How the change is confirmed. */
  readonly confirmation: PasswordChangeConfirmationType;
  /** Whether a code or link was sent; always `false` under `None`. */
  readonly isSent: boolean;
}
