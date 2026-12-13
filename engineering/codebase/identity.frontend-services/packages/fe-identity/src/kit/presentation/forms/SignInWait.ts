import { ApiFailureExtensions, type ApiFailure } from '@wod-sdk-beta/fe/foundation/http';
import { createPoller, type Poller } from '@wod-sdk-beta/fe/foundation/net';
import { BackoffStrategy } from '@wod-sdk-beta/fe/foundation/resilience';
import type { Result } from '@wod-sdk-beta/fe/foundation/results';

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

/** Marks an answer the wait outlives, so the poller stretches the next gap. */
class TransientAnswer extends Error {}

/**
 * Starts a wait on the fe sdk poller, the one behaviour of the sign-in forms: it asks every `intervalMs`, one ask at a
 * time, suspended while the tab is hidden or the browser offline; a transient failure (a dropped connection, a 429 or a
 * 5xx) backs the next ask off, doubling from twice the interval up to 30 s, and never ends the wait. Any other answer
 * goes to `settle`, and the wait stops once it returns `true`. The caller stops the returned poller when it leaves.
 */
export function startSignInWait<T>({ intervalMs, ask, settle, cap }: SignInWaitOptions<T>): Poller {
  return createPoller(
    async (signal) => {
      const answer = await ask(signal);
      if (signal.aborted) return false;
      if (!answer.ok && ApiFailureExtensions.isTransient(answer.failure)) {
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
