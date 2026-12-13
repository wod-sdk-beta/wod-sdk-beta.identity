# Identity.Core.Endpoints

The account HTTP API over the identity slices — the SDK's `MapIdentityApi`, built on our own user model.

## Quick start

```csharp
services.AddUserAccounts()
        .AddArgon2Passwords().AddUserTokens(o => o.SigningKey = key).AddEmailConfirmation()
        .AddLockout().AddRefreshTokens().AddPasswordChange().AddSignIn()
        .AddAccountEndpoints(o => o.IsEnabled = true);       // email links + texts from configuration; sign-up on
services.AddJwtTokenIssuance(…).AddJwtBearerAuthentication(…);

app.MapGroup("/api/account").MapUserAccountEndpoints();
```

```jsonc
"UserAccounts": { "Emails": {
  "ConfirmationLink": "https://app.example/confirm-email?userId={userId}&token={token}",
  "ResetLink": "https://app.example/reset-password?email={email}&token={token}"
} },
"Identity": { "SignUp": { "IsEnabled": true } }  // wins over code; read live
```

| Route | Does |
|---|---|
| `POST sign-up` | creates the account and sends the confirmation email when configured, only while sign-up is on |
| `POST sign-in[?useCookies=true]` | `{ identifier, password }` (the user name or email); bearer `{ accessToken, expiresIn, refreshToken }` or a cookie; `twoFactorCode` / `recoveryCode` / `twoFactorMethod` in the body; `200` with `{ isPasswordChangeRequired, confirmation, ticket }` and no session when the password breaks the current rules; a second factor answers the challenge below |
| `POST refresh` · `POST sign-out` | rotate the refresh token · revoke it, end the cookie's session and clear the cookie |
| `POST confirm-email` | `{ userId, token }`: confirms the email; the token rides the body, so no service or proxy log records it |
| `GET confirm-email?userId&token` | deprecated, the same confirmation with the token in the query (it lands in logs); kept for one release for older fe-identity clients, remove after the next deploy |
| `POST resend-confirmation-email` · `POST forgot-password` | always `204`, so they reveal no accounts |
| `POST reset-password` | sets a new password with the emailed token |
| `POST manage/password/confirmation` · `POST manage/password` | password change: ask how it is confirmed (sends a code or link), then change it; a signed-in person or a `ticket` holder; mapped only with `.AddPasswordChange()` |
| `POST password/change` | changes the password with the token of an emailed link, anonymous; mapped with `.AddPasswordChange()` |
| `GET manage/info` | the signed-in account (authorized) |
| `GET manage/2fa` · `POST manage/2fa/authenticator` · `enable` · `disable` · `recovery-codes` | two-factor setup; mapped only with `.AddTwoFactor()`; `enable` takes `{ code, password }` and is credential-limited: with two-factor off the password (a passwordless account: a session younger than 10 minutes, else 403 `ReauthenticationRequired`) is asked, with it on a wrong code counts toward the lockout |
| `POST manage/2fa/methods/{method}/send` · `…/{method}/enable` · `manage/2fa/preferred` | delivered-code methods: send (credential-limited), enable with the code (the same `{ code, password }` body, proof and limits as `manage/2fa/enable`, for the authenticator too), choose the first method |
| `POST email-sign-in/send` · `POST email-sign-in[?useCookies=true]` | passwordless link or code; mapped only with `.AddEmailSignIn()` |
| `POST sign-in/two-factor[?useCookies=true]` | finishes a first factor that answered with a ticket; mapped with `.AddTwoFactor()` |
| `GET manage/personal-data` · `POST manage/delete-account` | export and erasure; mapped only with `.AddPersonalData()` |
| `POST passkeys/sign-in/options` · `POST passkeys/sign-in[?useCookies=true]` | usernameless passkey sign-in; mapped only with `.AddPasskeys()` |
| `GET manage/passkeys` · `POST manage/passkeys/options` · `POST manage/passkeys` · `DELETE manage/passkeys/{id}` | list, start, finish and remove passkeys |
| `GET manage/sessions` · `DELETE manage/sessions/{id}` · `DELETE manage/sessions[?keepCurrent=true]` | list, revoke one, revoke all sign-in sessions; mapped only with `.AddSessions()` (`../Sessions/sessions.md`) |

- Success bodies use the `ApiResponse<T>` envelope (`{ data }`); failures are problem details with identity codes,
  translated when error translation is enabled.
- With `.AddSessions()`, a cookie sign-in starts a session: the cookie carries its `sid` and expires with it.
- Every sign-in route takes an optional `?clientId=` (the OIDC client the hosted pages serve), which the sign-in log
  records with each attempt (`.AddSignInLog()`, `../SignInLog/sign-in-log.md`).
- Lockout answers `429`, an unconfirmed account `403`, wrong credentials and a missing second factor `401`. The `403`
  names the refused precondition in `identityCode`: `EmailConfirmationRequired` (a new confirmation email helps),
  `PhoneConfirmationRequired`, else `SignInNotAllowed`.
- Every route that checks a credential or sends a code or link (`sign-in`, `sign-in/two-factor`, `sign-up`,
  `resend-confirmation-email`, `forgot-password`, `reset-password`, the password change, email, passkey and phone sign-in
  routes) takes the per-address `identity-credentials` policy: 30 requests a minute, sliding, then `429`. A host tunes it
  under the be sdk's `RateLimits:Policies:identity-credentials`, which replaces the default.
- `sign-up`, `resend-confirmation-email` and `forgot-password` take an optional `returnUrl`; a local path (one leading
  `/`, no `//`, no scheme or backslash) rides in the emailed link as `&returnUrl=`, anything else is dropped.
- `sign-up` refuses an email that is no plain address of at most 320 characters (`InvalidEmail`) and a user name over 256
  (`InvalidUserName`) with `400`, before anything persists.
- `Identity:Methods:Password:IsEnabled` and `Identity:Methods:Email:IsEnabled` (`SignInMethodOptions`, both on by
  default) switch the password and email routes: off, `sign-in`, `sign-up`, `forgot-password`, `reset-password`, the
  password change routes, `confirm-email`, `resend-confirmation-email` and email sign-in answer `404` (`SignInMethodOff`)
  as their method needs, and the declaration drops the password method and answers `isEmailEnabled: false`. A
  phone-only instance turns both off.
- Sign-up is by invitation only by default (`SignUpOptions.Mode` `Invite`): `sign-up` answers `403` (message key
  `SignUpClosed`) and creates nothing unless it carries a pending invitation's `invitationToken`; `Open`, in code or in
  the host section `Identity:SignUp`, takes anyone. An admin's code path (`UserAccountService`) still creates accounts,
  and sign-in is unaffected. With invitations registered, `GET invitations/{token}` previews a link and
  `POST invitations/{token}/accept` adds the signed-in person (`../Invitations/invitations.md`).
- Refresh renews without a second factor or a lockout check but re-checks confirmation; a refused renewal revokes the token.
- Without an `IEmailBroker` or a link template, emails are skipped and `isConfirmationSent` is false.
- A host with no JWT issuance (`ITokenIssuer`) or refresh slice is cookie-only: a bearer sign-in (any sign-in route without
  `?useCookies=true`) and `refresh` answer `400` (`BearerSignInUnsupported`) before any credential is checked.
- Every refusal carries `identityCode` in its problem, beside the message key translation uses; a validation problem carries its first field error's code (`errors[]` keeps every code). `IdentityErrors` builds them.

## Route → class

`MapUserAccountEndpoints` (a plain static class holding only the doc and the slice checks) calls one `internal static` class per slice, at the position the slice's routes always had; each has a `Map` method and handlers whose services arrive as `[FromServices]` parameters. A required service binds before the endpoint filters (`RequireMethods`), so a service from an optional slice, or one a method gate should refuse first, is nullable and checked inside the handler with the file's `Registered()` helper. A handler for the signed-in person takes `CurrentUser` (`CurrentUser.cs`), a minimal-API parameter whose `BindAsync` loads the live account once (`401` `AccountNotFound` when none) and carries the cookie session's `sid`; it is the only place the container is read for the person. `ReauthenticationProofs` (`../SignIn/`) holds the password, enrolment and second-factor proofs the sensitive routes ask for.

| Routes | Class | File |
|---|---|---|
| `sign-up` · `sign-in` · `refresh` · `sign-out` · `confirm-email` · `resend-confirmation-email` · `forgot-password` · `reset-password` · `manage/info` | `AccountCoreEndpoints` | `Endpoints/AccountCoreEndpoints.cs` |
| `manage/sessions` (list, revoke one, revoke all) | `SessionEndpoints` | `Sessions/SessionEndpoints.cs` |
| `passkeys/sign-in/options` · `passkeys/sign-in` · `manage/passkeys` (list, options, add, remove) | `PasskeyEndpoints` | `Passkeys/PasskeyEndpoints.cs` |
| `manage/personal-data` · `manage/delete-account` | `PersonalDataEndpoints` | `PersonalData/PersonalDataEndpoints.cs` |
| `manage/2fa` (status, authenticator, enable, disable, recovery-codes, preferred, `methods/{method}/send`, `methods/{method}/enable`) · `sign-in/two-factor` | `TwoFactorEndpoints` | `TwoFactor/TwoFactorEndpoints.cs` |
| `email-sign-in/send` · `email-sign-in` | `EmailSignInEndpoints` | `EmailSignIn/EmailSignInEndpoints.cs` |
| `manage/password/confirmation` · `manage/password` · `password/change` | `PasswordChangeEndpoints` | `Passwords/PasswordChangeEndpoints.cs` |
| `invitations/{token}` · `invitations/{token}/accept` | `InvitationEndpoints` (also `InvitationOfAsync`, the pending invitation a sign-up or phone sign-in names) | `Invitations/InvitationEndpoints.cs` |
| `pictures/{userId}` | `ProfilePictureEndpointRouteBuilderExtensions` | `../ProfilePictures/` |

`AccountRouteMapTests` (Integration) pins the exact method and pattern set, each route's guard and its credential-limit policy, so a move between classes changes none of them.

## Password change

- `manage/password/confirmation` takes `{ ticket? }` and answers `{ confirmation, isSent }` (`None`, `Code` or `Link`);
  `None` sends nothing. `429` `PasswordChangeRateLimited`, `422` `NoVerifiedChannel`, `503` `PasswordChangeDeliveryFailed`.
- `manage/password` takes `{ currentPassword, newPassword, code?, ticket? }` and answers `204`. The ticket replaces the
  current password; without a ticket the person must be signed in (`401` otherwise). `Link` confirmation answers `403`
  `PasswordChangeLinkRequired`; a wrong or spent code is `InvalidPasswordChangeCode`, a weak password the rule codes.
- `password/change` takes `{ token, newPassword }` (the link's `{userId}.{code}` token) and answers `204`;
  `InvalidPasswordChangeLink` for a wrong, spent or expired one.
- A change from a cookie session reissues the cookie with the new stamp and the same `sid`, or clears it when
  `IsSignInAgainRequired`; every other session ends. Rules and confirmation modes: `../Passwords/passwords.md`.
- A sign-in whose password breaks the current rules answers `200` with `Cache-Control: no-store`, never a session; after
  a second factor it answers the same (`FinishPasswordSignInAsync`).

## Sign-in by phone

`MapPhoneSignInEndpoints` (not part of `MapUserAccountEndpoints`) adds `POST phone-sign-in/send` and
`POST phone-sign-in[?useCookies=true]` to the same group: `../PhoneSignIn/phone-sign-in.md`.

## Hosted page links

- `UserAccounts:Emails:{ConfirmationLink,ResetLink}` are the templates the emails carry (`{userId}`, `{email}`, `{token}`).
  `Identity.Api` fills a missing one from the origin of `Identity:Server:Issuer`: `/confirm-email?userId=…#token=…`,
  `/reset-password?email=…#token=…` (the token rides the fragment, which no server or proxy log sees), and the change page
  `/change-password#token=…`; with no issuer there is no link.

## Two-factor sign-in

- A sign-in that needs the second factor answers `401 TwoFactorRequired` with the same extensions on every route (`sign-in`,
  `email-sign-in`, `passkeys/sign-in`, `sign-in/two-factor`): `twoFactorMethod`, `twoFactorMethods`, `userId`, `twoFactorTicket` and, for a delivered
  method, `isCodeSent` / `codeExpiresAt`; `IsCodeSentAutomatically` sends the preferred method's code then (`completion.md`).
- Resend or switch: repeat the sign-in with `twoFactorMethod` and no code, or call `sign-in/two-factor` with `{ userId, ticket, twoFactorMethod }`.
  Complete: repeat it with `twoFactorCode`, or finish on `sign-in/two-factor` with the ticket; the password is not asked again.
- A wrong second-factor code answers `401 InvalidTwoFactorCode`, a wrong recovery code `401 InvalidRecoveryCode`, on `sign-in` and `sign-in/two-factor` alike.

## Passkeys

- `options` holds WebAuthn JSON for `PublicKeyCredential.parseCreationOptionsFromJSON` / `parseRequestOptionsFromJSON`.
- Send back `{ state, credential: credential.toJSON() }`; adding a passkey also takes an optional `name`.
- A failed or replayed passkey sign-in answers `401`; lockout `429` and unconfirmed `403`, as for passwords.

## Proofs for sensitive changes (audit I1)

- `POST /manage/2fa/authenticator`, `/disable` and `/recovery-codes` take `{ code }` or `{ recoveryCode }` in the body when 2FA is on (403 `ReauthenticationRequired` without one, `InvalidAuthenticatorCode` / `InvalidRecoveryCode` for a wrong one, 429 `LockedOut`); all three are `LimitCredentials`.
- `POST /manage/delete-account` takes `password`; a passwordless account sends `code` or `recoveryCode` when 2FA is on, or must hold a session signed in within 10 minutes (else 403 `ReauthenticationRequired`).
- `DELETE /manage/sessions` also revokes the person's refresh-token families, so bearer sign-ins end with the cookie sessions.
