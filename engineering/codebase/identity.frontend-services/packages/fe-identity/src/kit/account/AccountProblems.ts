import { HttpStatus, ProblemDetailsExtensions } from '@wod-sdk-beta/fe/foundation/http';
import type { AppError } from '@wod-sdk-beta/fe/foundation/results';
import { IdentityErrorCodeConstants, type TwoFactorChallengeDto } from '../../contracts';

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

/** Whether a refused call's `identityCode` is `code`, in its `PascalCase` or `snake_case` spelling. */
export function isIdentityCode(failure: AppError | null | undefined, code: string): boolean {
  const found = readIdentityCode(failure);
  return found !== null && foldCode(found) === foldCode(code);
}

/** Reads the second-factor challenge of a refused sign-in; `null` for any other failure. */
export function readTwoFactorChallenge(failure: AppError | null | undefined): TwoFactorChallengeDto | null {
  const problem = ProblemDetailsExtensions.of(failure);
  if (problem?.status !== HttpStatus.Unauthorized) return null;
  if (filledText(problem.identityCode) !== IdentityErrorCodeConstants.twoFactorRequired) return null;
  const userId = filledText(problem.userId);
  const twoFactorTicket = filledText(problem.twoFactorTicket);
  if (!userId || !twoFactorTicket) return null;
  const listed = Array.isArray(problem.twoFactorMethods) ? problem.twoFactorMethods : [];
  const twoFactorMethods = listed.flatMap((method: unknown) => filledText(method) ?? []);
  return { twoFactorMethod: filledText(problem.twoFactorMethod), twoFactorMethods, userId, twoFactorTicket };
}

/** Whether a refused call asks for proof it did not carry (`ReauthenticationRequired`). */
export function isReauthenticationRequired(failure: AppError | null | undefined): boolean {
  return isIdentityCode(failure, IdentityErrorCodeConstants.reauthenticationRequired);
}
