# Identity.Core.SignInLog

The sign-in log (I16): every sign-in attempt, successful or not, in `identity_sign_in_log`, kept for a configured
retention. It answers "who tried to sign in as whom, how, from where, and how did it end".

## Quick start

```csharp
identity.AddArgon2Passwords().AddLockout().AddSignIn().AddSignInLog(o => o.RetentionDays = 180);
```

```jsonc
"Identity": {
  "SignInLog": {
    "RetentionDays": 180,                // rows older than this are deleted
    "CleanupInterval": "01:00:00"        // the periodic job identity-sign-in-log-cleanup runs at startup, then this often (fixed rate)
  }
}
```

## What a row holds

| Column | Holds |
|---|---|
| `occurred_at` | when (UTC) |
| `user_id` | the account the attempt named; null for an unknown identifier |
| `subject_masked` | the typed identifier as a hint: `a***@example.com`, `+998*******45`, `al***` |
| `method` | `password`, `passkey`, `email_link`, `email_code`, `phone_code`, `phone_contact`, `trusted_contact_code`, `external`, or `2fa:{method}` (`2fa:authenticator`, `2fa:sms`, `2fa:recovery_code`) |
| `client_id` | the OIDC client the sign-in serves, when the hosted pages pass `?clientId=`; kept to 100 characters |
| `result` · `reason` | `succeeded`, `failed`, `locked_out`, `not_allowed`, `two_factor_required` · `unknown_account`, `wrong_password`, `no_password`, `wrong_code`, `device_denied`, `invalid_passkey`, `invalid_ticket`, `invalid_link_or_code`, `locked_out`, `lockout_started`, `unconfirmed_email`, `unconfirmed_phone` |
| `ip_masked` · `user_agent` | the network (IPv4 /24, IPv6 /48) · the user agent, cut to 256 characters |
| `session_id` | the session a successful cookie sign-in started |
| `trusted_contact_user_id` | the trusted contact a `trusted_contact_code` sign-in went through (`010-trusted-contacts`) |
| `trace_id` | the request's W3C trace id |

## Notes

- `SignInService` records every attempt it judges, whatever the outcome, and returns the row's id
  (`SignInResult.SignInLogEntryId`); the account API records the ones it refuses first (a spent email link, a missing
  two-factor ticket) and ties a cookie sign-in's row to its session.
- The client and the contact reach a row as the attempt's own `ClientId` and `TrustedContactUserId`: `SignInService` takes them as a `SignInContext` and puts them on each attempt it records, so an attempt that names neither leaves both null (nothing carries over from an earlier attempt of the request or scope).
- A two-factor sign-in is two rows: the first factor (`two_factor_required`), then the second (`2fa:…`).
- A contact's denial of a new device (`device_denied`) is recorded at the press, with the network and device the waiting request
  kept, and no client: the press comes through Telegram, not from the browser that asked.
- A failed write is logged and swallowed: the log never blocks a sign-in.
- The cleanup is the periodic job `identity-sign-in-log-cleanup` (the hosted loop is gone): batches of `DELETE … WHERE id IN (SELECT id … WHERE occurred_at < cut-off ORDER BY id LIMIT n)`, idempotent, so every replica may run it, or one when the host registered an `ISingleRunnerLease`. Events `7302` (rows deleted) and `7303` (a failed pass) are kept; see `Core/Retention/retention.md`.
- A plain table for now; monthly partitions (T10 row 21) wait until the volume asks for them. `country` waits for a
  geo source, `organization_id` for a sign-in that picks one.
- Account deletion leaves the rows to their retention; the personal-data export lists them.
- Trusted contacts read the row tied to a session to tell an own-phone session (`phone_code` or `phone_contact`, through no
  contact) from any other, so a session older than the retention loses that mark.
