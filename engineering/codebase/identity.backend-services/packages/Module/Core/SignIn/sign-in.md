# Identity.Core.SignIn

`SignInService` orchestrates lockout → password → preconditions → second factor → principal. The result carries a
`ClaimsPrincipal`; the host chooses the session shape.

## Quick start

```csharp
identity.AddArgon2Passwords().AddLockout().AddUserTokens(o => o.SigningKey = key).AddTwoFactor()
        .AddPasswordChange()                                       // optional: forces a change when a stored password breaks the rules
        .AddSignIn();

var result = await signIn.PasswordSignInAsync(request.Identifier, request.Password);
switch (result.Status)
{
    case SignInStatus.Succeeded:
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, result.Principal!);   // cookie
        // or: tokenIssuer.Issue(result.Principal!.Claims)                                             // JWT
        break;
    case SignInStatus.RequiresTwoFactor:
        return new { result.UserId, result.TwoFactorTicket };      // client returns both with the code
    case SignInStatus.PasswordChangeRequired:
        return new { result.PasswordChangeTicket };                // no session: the ticket opens the change routes only
}

await signIn.TwoFactorSignInAsync(userId, ticket, code);          // or RecoveryCodeSignInAsync
```

## Notes

- Unknown identifiers spend one hash verification, so response time does not reveal which accounts exist; an account
  without a password (a phone or passkey person) answers the same way and counts no failed attempt (log reason `no_password`).
- Wrong passwords and wrong second factors both count toward lockout; the failure count resets only on success.
- `RenewAsync` (refresh) re-checks the preconditions but not a lockout, which guards new credential attempts only.
- A `NotAllowed` result names its precondition in `UnmetPrecondition` (`unconfirmed_email`, `unconfirmed_phone`); an
  account with no email but a confirmed phone meets `IsConfirmedEmailRequired` through its phone, and one with
  neither email nor phone (a trusted contact's sign-up) through the contact who signs it in.
- A user with `IsTwoFactorEnabled` always gets `RequiresTwoFactor`, even when the two-factor slice is absent.
- The two-factor ticket is a purpose token (5 minutes by default) bound to the user and stamp.
- `SignInAsync(user)` completes external-account and passwordless flows with the same lockout and precondition checks;
  `SignInAsync(user, methods)` also records how (an emailed code passes `otp`).
- The principal carries `amr` claims (`AuthenticationMethodConstants`): `pwd` after a password, `hwk` after a passkey,
  `otp` and `mfa` after a second factor; a renewal records none. The OIDC server copies them into tokens.
- `PasskeySignInAsync(state, assertionJson)` verifies a passkey, then applies lockout and preconditions; no second factor.
- Preconditions: `IdentityCoreOptions.SignIn` (`IsConfirmedEmailRequired`, `IsConfirmedPhoneNumberRequired`, `IsEmailIdentifierAllowed`),
  set in code or in the host section `Identity:SignIn`, which is applied last.
- With `.AddPasswordChange()`, a password that matches its hash is then checked against the current structured rules (never
  the breach check); one that fails them ends as `PasswordChangeRequired` with `PasswordChangeTicket`, no principal, and
  the sign-in log reason `PasswordBreaksRules`. The old hash stays until the person changes it (`../Passwords/passwords.md`).
- A person with a second factor who also needs the change gets `RequiresTwoFactor` with `IsPasswordChangeRequired` set;
  the first factor's ticket then carries the change (purpose `TwoFactorSignIn:PasswordChange`), so the completed second factor answers `PasswordChangeRequired` on `sign-in` and on `sign-in/two-factor` alike.
  A host without `.AddPasswordChange()` that receives such a ticket (mixed registration across hosts within its life) answers `Failed` (`invalid_ticket`) before the factor is spent: it never opens a session on a ticket that demands the change.
- Every method that logs (`PasswordSignInAsync`, `SignInAsync(user, methods, logMethod)`, `PasskeySignInAsync`, `TwoFactorSignInAsync`, `RecoveryCodeSignInAsync`) takes an optional `SignInContext` before the cancellation token: `ClientId` (the hosted pages' `?clientId=`) and `TrustedContactUserId` (the contact whose code signs the person in). They are recorded with each attempt and never kept between calls; a positional token must now follow the context or be named.
- With `.AddSignInLog()`, every attempt it judges leaves a sign-in log row (`../SignInLog/sign-in-log.md`) and the result
  carries its id (`SignInLogEntryId`); `SignInAsync(user, methods, logMethod)` names the step the row records.
- A cookie sign-in through the account API starts a session (`../Sessions/sessions.md`); the principal then carries `sid`.
- The account API finishes a result through `SignInCompletion` (`Completion/completion.md`): one place starts the session, builds the challenge and refuses.

## Reauthentication (audit I1)

`ReauthenticationService` judges the proofs of sensitive changes: `CheckPasswordAsync`, `CheckSecondFactorAsync` (authenticator code or recovery code) and `IsFreshSessionAsync` (a session younger than 10 minutes, `FreshSessionWindow`, a constant). Every wrong proof counts toward the lockout, is written to the sign-in log (method `password` or `2fa:*`), and a locked account answers `LockedOut`. Delete-account, password change, the three 2FA management routes and both enable routes (`CheckEnrollmentAsync` while two-factor is off, `EnableTwoFactorAsync` while it is on) use it.
