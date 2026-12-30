import { ApiFailureExtensions, HttpStatus, type ApiFailure } from '@wod-sdk-beta/fe/foundation/http';
import { createPoller, type Poller } from '@wod-sdk-beta/fe/foundation/net';
import { BackoffStrategy } from '@wod-sdk-beta/fe/foundation/resilience';
import type { Result } from '@wod-sdk-beta/fe/foundation/results';
import { readIdentityCode } from '../../account/AccountProblems';

/** The longest gap between two asks while the service fails: a wait is never left to a slower beat than this. */
const longestGapMs = 30_000;

/** Defines one sign-in wait: what it asks, how an answer settles it, and the runaway cap it may carry. */
export interface SignInWaitOptions<T> {
  /** The gap between the end of one ask and the start of the next, in milliseconds. */
  readonly intervalMs: number;
  /** Asks once where the wait stands; `signal` aborts when the wait stops. */
  readonly ask: (signal: AbortSignal) => Promise<Result<T, ApiFailure>>;
  /** Takes an answer that is not a transient failure; `true` once it ended the wait, `false` to ask again. */
  readonly settle: (answer: Result<T, ApiFailure>) => boolean;
  /** The local budget of the wait, counted from its start; `onReached` runs once when it ends the wait. */
  readonly cap?: { readonly ms: number; readonly onReached: () => void };
}

/** Whether the wait outlives a failure: no connection, a timeout, an uncoded `429`, `408`, `500` or `502` to `504`. */
function isOutlived(failure: ApiFailure): boolean {
  if (failure.status === HttpStatus.TooManyRequests && readIdentityCode(failure) !== null) return false;
  return ApiFailureExtensions.isTransient(failure);
}

/** Marks an answer the wait outlives, so the poller stretches the next gap. */
class TransientAnswer extends Error {}

/** Starts a wait on the fe sdk poller: one ask at a time, backing off on a transient failure. */
export function startSignInWait<T>({ intervalMs, ask, settle, cap }: SignInWaitOptions<T>): Poller {
  return createPoller(
    async (signal) => {
      const answer = await ask(signal);
      if (signal.aborted) return false;
      if (!answer.ok && isOutlived(answer.failure)) {
        throw new TransientAnswer('The service did not answer; asking again.');
      }
      return settle(answer);
    },
    {
      intervalMs,
      until: (settled) => settled === true,
      backoff: {
        maxRetries: Number.POSITIVE_INFINITY,
        backoff: BackoffStrategy.Exponential,
        baseDelayMs: intervalMs * 2,
        maxDelayMs: longestGapMs,
      },
      ...(cap ? { deadlineMs: cap.ms, onDeadline: cap.onReached } : {}),
    },
  );
}
