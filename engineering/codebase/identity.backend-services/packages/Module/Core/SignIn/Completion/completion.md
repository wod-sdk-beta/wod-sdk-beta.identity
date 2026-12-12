# Identity.Core.SignIn.Completion

`SignInCompletion` finishes every sign-in the same way. An entry (a password, an email link or code, a passkey, a
second-factor code) checks its own first factor through `SignInService`, then hands the `SignInResult` over; the
completion owns what comes after: the bearer-mode check, the session, the challenge, the required password change and
every refusal. It returns a typed `SignInCompletionOutcome`; `ToResult(http)` maps it to the account JSON API, and an entry
that needs only "signed in or not" reads the outcome instead.

## Quick start

```csharp
identity.AddSignIn();                                              // registers SignInService and SignInCompletion

var mode = SignInCompletion.ModeOf(useCookies);
completion.RequireMode(mode);                                      // before any credential is checked
var result = await signIn.PasswordSignInAsync(identifier, password, context, ct);
var outcome = await completion.CompleteAsync(http, new SignInCompletionRequest
{
    Result = result, Mode = mode, IsPersistent = isPersistent, Context = context,
    FailedError = wrongPasswordError,                              // the entry's own refusal of a failed result
}, ct);
return outcome.ToResult(http);
```

## What it owns

| Step | What it does |
|---|---|
| `RequireMode` | a bearer sign-in on a host without `ITokenIssuer` answers `400 BearerSignInUnsupported`, before the credential is spent |
| session, cookie | with the sessions slice starts a session (its `sid` in the cookie, its expiry on the cookie); the log row names it |
| session, bearer | the access token, and a refresh token when the host registers them |
| challenge | the methods, the automatic send of a delivered method's code, and the ticket, in one shape for every entry |
| password change | a rule-breaking password answers the change's confirmation and ticket, `no-store`, and no session |
| refusal | `LockedOut` `429`, `NotAllowed` `403`, a failed result the entry's own error |
| `ReissueCookieAsync` | the cookie of a session a password change kept: a fresh principal, the presented `amr`, the same `sid` and expiry |

First-factor checks (codes, links, passkeys, device confirmation) stay with each entry. The entry's `FailedError`
names what a failed result means for it: a wrong password, a passkey that did not verify, a wrong second-factor code
(`InvalidTwoFactorCode`, `InvalidRecoveryCode`); none answers `401 SignInFailed` ("The sign-in could not be completed; start again.").

## Outcome

| `Status` | Carries | `ToResult` answers |
|---|---|---|
| `SessionStarted` | `SessionId` (cookie, with sessions) or `BearerTokens` | `204` with the cookie, or `200` with the bearer pair |
| `TwoFactorRequired` | `Challenge` | `401 TwoFactorRequired` with the challenge fields |
| `PasswordChangeRequired` | `PasswordChange` | `200`, `Cache-Control: no-store`, `{ isPasswordChangeRequired, confirmation, ticket }` |
| `Refused` | `Error` | the coded error |

`CompleteAsync` never throws for a refusal; `ToResult` throws the coded error of a challenge or a refusal, as the
exception handler turns every account refusal into a problem.

## The challenge

Every challenge carries the same problem extensions, whichever entry started it: `twoFactorMethod`, `twoFactorMethods`
(with the methods slice), `userId`, `twoFactorTicket` and, when a send was tried, `isCodeSent` and `codeExpiresAt`. The
ticket is exposed on every route, so a client finishes on `sign-in/two-factor` and never repeats the first factor.

A delivered method's code is sent when the client named the method (`ChosenTwoFactorMethod`) or
`TwoFactorOptions.IsCodeSentAutomatically` is on; a rate-limited send reports `isCodeSent: false`, any other failure
refuses with `TwoFactorMethodUnavailable`.

## Handlers

An `ISignInCompletionHandler` acts on a succeeded sign-in before its session starts, in registration order; a slice
registers one for its own entries with `TryAddEnumerable`, so the core completion references no slice.
`SignInCompletedContext` carries the request, the person, the mode and the `SignInContext`.

`AddTrustedContacts` registers `TrustedContactSignInCompletionHandler`: for a sign-in through a trusted contact
(`SignInContext.TrustedContactUserId` set) it sends the account's own chat the notice and, for a cookie sign-in with new-device
confirmation on, makes the browser known through that contact. The phone entries and the invite sign-up's `verify` reach it
through the completion; an account without its own phone gets no notice.
