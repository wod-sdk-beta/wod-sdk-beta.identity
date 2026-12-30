import type { InviteSignUpStatus } from './InviteSignUpStatus';

/** Mirrors `InviteSignUpStatusDto` of the be contract: one poll of the invitation sign-up this browser started. */
export interface InviteSignUpStatusDto {
  /** Where the attempt stands. */
  readonly status: InviteSignUpStatus;
  /** Why a `failed` attempt was refused, as an identity code; `null` otherwise. */
  readonly failureCode: string | null;
  /** Whether this answer set the session cookie, as the first `completed` one may. */
  readonly isSignedIn: boolean;
}
