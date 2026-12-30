# Sign-in forms

What the forms share.

## Waits

- `startSignInWait` asks every `intervalMs`, one ask at a time, and rests while the tab is hidden or the browser offline.
- A dropped connection, a timeout, an uncoded `429`, or a `408`, `500`, `502`, `503` or `504` is outlived: the next ask
  backs off, doubling from twice the interval up to 30 s, and the wait never ends on it. A `501` ends it.
- Any other answer goes to `settle`, and the wait stops once that returns `true`. A `429` with an `identityCode`, such as
  `LockedOut`, is the service's own refusal: asking again only deepens it.
- The caller stops the returned poller when it leaves.

## Step focus

- The fe sdk's `useStepFocus` moves focus only when the step changes, after the new step rendered (`flush: 'post'`).
- The first render takes no focus, and a re-render of the same step, such as a refused submit's alert, leaves it put.
- A step's heading is a `tabindex="-1"` element, which a script can focus and Tab never stops at. A step with no heading
  takes none.

## Second factor

- `SecondFactorForm` sends nothing itself: the form that met the challenge sends the factor, so the step is the same
  after every first factor.
