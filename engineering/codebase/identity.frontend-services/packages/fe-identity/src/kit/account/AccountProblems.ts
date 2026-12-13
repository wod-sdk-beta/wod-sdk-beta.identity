import { ProblemDetailsExtensions, type ApiFailure } from '@wod-sdk-beta/fe/foundation/http';
import type { AppError } from '@wod-sdk-beta/fe/foundation/results';
import { IdentityErrorCodeConstants, type TwoFactorChallengeDto } from '../../contracts';

/** The header that names the wait, matched by lowercase name: a browser lowercases header names, other hosts keep them. */
const RetryAfterHeader = 'retry-after';
/** A whole number of seconds, the form the service writes `Retry-After` in. */
const WholeSecondsRegex = /^\d+$/;

function filledText(value: unknown): string | null {
  return typeof value === 'string' && value !== '' ? value : null;
}

/** Reads the `identityCode` a refused account call's problem carries; `null` without one. */
export function readIdentityCode(failure: AppError | null | undefined): string | null {
  return filledText(ProblemDetailsExtensions.of(failure)?.identityCode);
}

/** Folds a code to lowercase letters and digits, so `main_phone_required` and `MainPhoneRequired` read alike. */
function foldCode(code: string): string {
  return code.replace(/[^a-z0-9]/gi, '').toLowerCase();
}

/**
 * Whether a refused call's `identityCode` is `code`, whichever spelling the service uses: the `PascalCase` of the other
 * codes or the `snake_case` the slice 1 API table writes for `main_phone_required` and `last_trusted_contact`.
 */
export function isIdentityCode(failure: AppError | null | undefined, code: string): boolean {
  const found = readIdentityCode(failure);
  return found !== null && foldCode(found) === foldCode(code);
}

/**
 * Reads the second-factor challenge of a refused sign-in: a `401` problem whose `identityCode` is `TwoFactorRequired`
 * and that carries the `userId` and `twoFactorTicket` completing it, with the `twoFactorMethods` it lists; `null` for
 * any other failure, a method or a ticket without that code included.
 */
export function readTwoFactorChallenge(failure: AppError | null | undefined): TwoFactorChallengeDto | null {
  const problem = ProblemDetailsExtensions.of(failure);
  if (problem?.status !== 401) return null;
  if (filledText(problem.identityCode) !== IdentityErrorCodeConstants.twoFactorRequired) return null;
  const userId = filledText(problem.userId);
  const twoFactorTicket = filledText(problem.twoFactorTicket);
  if (!userId || !twoFactorTicket) return null;
  const listed = Array.isArray(problem.twoFactorMethods) ? problem.twoFactorMethods : [];
  const twoFactorMethods = listed.flatMap((method: unknown) => filledText(method) ?? []);
  return { twoFactorMethod: filledText(problem.twoFactorMethod), twoFactorMethods, userId, twoFactorTicket };
}

/**
 * Reads the seconds a refused call's `Retry-After` header asks to wait, such as the `5` a `PasswordChecksBusy` `429`
 * carries; `null` without a whole number of seconds.
 */
export function readRetryAfterSeconds(failure: ApiFailure | null | undefined): number | null {
  const header = Object.entries(failure?.headers ?? {}).find(([name]) => name.toLowerCase() === RetryAfterHeader);
  const seconds = header?.[1].trim();
  return seconds !== undefined && WholeSecondsRegex.test(seconds) ? Number(seconds) : null;
}

/**
 * Whether a refused call asks for proof it did not carry: a second-factor change without a code, or a delete-account that
 * needs a code or a fresh sign-in (`ReauthenticationRequired`).
 */
export function isReauthenticationRequired(failure: AppError | null | undefined): boolean {
  return isIdentityCode(failure, IdentityErrorCodeConstants.reauthenticationRequired);
}
