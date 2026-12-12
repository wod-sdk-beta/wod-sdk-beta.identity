# Identity.Otp

One-time codes keyed by `(subject, scope)` — the subject is any string auth keys on (phone, email, user id). Every
seam swaps through DI; every option set comes from code, then the host section, which has the last word.

| Seam | Default |
|---|---|
| `IOtpService` | `OtpService` — rate limit → generate → store; verify in fixed time, count attempts, consume on success |
| `IOtpRepository` | `EfOtpRepository`, registered by `AddUserAccounts` (codes in `identity_otp_codes`, shared by every instance; tests register an in-memory store of their own) |
| `IOtpCodeGenerator` | `OtpCodeGenerator` — crypto-random codes to an `OtpCodeSpec` (numeric, alphanumeric, letters) |
| `IOtpMessageFormatter` | `OtpMessageFormatter` — per-culture ICU templates, built-in `en` · `ru` · `uz` |
| `IOtpDeliveryHandlerFactory` | resolves the handler registered for a channel name |

## Channels

| Channel | Registration | Address · notes |
|---|---|---|
| `sms` | `AddSmsOtpDelivery()` + an SMS broker | E.164 · envelope or `Identity:Otp:Sms:Broker` names the broker (`eskiz`, `twilio`, …) |
| `whatsapp` | `AddWhatsAppOtpDelivery()` + a WhatsApp broker | E.164 · approved authentication template, language per culture |
| `telegram` | `AddTelegramOtpDelivery()` + `ITelegramBotClient` (`AddTelegramLinks()` brings both and the link flow) | chat id of a user who started the bot; the instance's bot links a phone to it (`Module/Telegram/`) |
| `telegram-gateway` | `AddTelegramGatewayOtpDelivery()` | E.164 · Telegram Gateway API; numeric codes of 4–8 digits |
| `email` | `AddEmailOtpDelivery()` + an email broker | email address · subject and text from the formatter |

Each registers keyed by its channel name and stays enumerable as `IOtpDeliveryHandler`. A flow that must reach a person names no
channel: it takes the first `VerifiedChannel` that an `IUserVerifiedChannelSource` lists (`Core/Channels`): a confirmed email
first, then the Telegram chat a confirmed phone is linked to.

## Configure

```jsonc
"Identity": {
  "Otp": {
    "CodeLength": 6, "CodeKind": "Numeric", "CodeLifetime": "00:05:00", "RateLimitWindow": "00:00:30",
    "OriginRateLimitWindow": "00:00:05", "MaxAttempts": 5, "MaxSubjectFailures": 10, "SubjectFailureWindow": "01:00:00",
    "Messages": {
      "AppName": "Acme",
      "Templates": { "ru": { "two-factor.sms": "Код {app}: {code}", "subject": "Ваш код {app}" } }
    },
    "Sms": { "Broker": "eskiz" },
    "WhatsApp": { "Broker": "meta", "TemplateName": "auth_code", "TemplateLanguages": { "ru": "ru", "uz": "uz" } },
    "TelegramGateway": { "AccessToken": "…" },
    "Email": { "From": "security@acme.test", "FromName": "Acme" }
  }
}
```

- Template keys, most specific first: `{purpose}.{channel}` → `{purpose}` → `{channel}` → `text` (subjects add `.subject`).
- Placeholders: `{code}` · `{minutes}` · `{app}` · `{purpose}`; plurals as `{minutes, plural, one {# minute} other {# minutes}}`.
- Culture: the requested culture and its parents, then `DefaultCulture`, then `en`; configured templates beat built-in ones.

```csharp
var created = await otp.CreateAsync(user.Id, "phone-confirmation", new OtpCodeSpec { Kind = OtpCodeKind.Alphanumeric, Length = 8 }, ct);
var worded  = formatter.Format("phone-confirmation", OtpChannelNameConstants.Sms, created.Code!, TimeSpan.FromMinutes(5));
await handlers.Create(OtpChannelNameConstants.Sms)!.SendAsync(new OtpDeliveryEnvelopeModel
{
    DeliveryAddress = user.PhoneNumber!, Code = created.Code!, Scope = "phone-confirmation", Text = worded.Text,
}, ct);
var verified = await otp.VerifyAsync(user.Id, typedCode, "phone-confirmation", ct);   // ignores case, spaces, dashes
```

- Creation returns the code; the caller delivers, because only it knows the address behind the subject.
- An envelope without `Text` falls back to the handler's own wording (SMS/Telegram `MessageTemplate`, else the formatter).
- Failure reasons: `RateLimited` · `Expired` · `InvalidCode` · `MaxAttemptsReached`.
- Limits: one code per subject and scope per `RateLimitWindow` (30 s, the resend window), one per origin per
  `OriginRateLimitWindow` (5 s, short because many people share a carrier's address), `MaxAttempts` wrong tries per code,
  and `MaxSubjectFailures` wrong tries per subject across all its codes within `SubjectFailureWindow`: past that budget no
  code is issued or verified, so asking for a new code buys no fresh guesses.
- Bound codes: `CreateBoundAsync(subject, scope, spec, origin, binding)` and `VerifyBoundAsync(subject, code, scope, binding)`
  add the binding to the code's digest, so a bound code verifies only for its own target; the limits stay keyed by the
  subject, so a caller that wants a code per target gives each its own subject. `VerifyBoundAsync(..., failureCapSubject)`
  also counts every wrong try (made against a pending code) toward the failure budget of `(failureCapSubject, scope)` and
  refuses with `MaxAttemptsReached` once that is spent: one cap over several subjects. `IsPastFailureBudgetAsync(subject, scope)`
  reads that budget alone.
- A send retires the older codes and saves the new one as one step (`SaveReplacingPendingAsync`: a transaction-scoped
  advisory lock per subject and scope in the database store), so parallel sends leave one pending code.
- A new code retires the subject's older ones (their expiry moves to now), so spending it never revives them;
  `DiscardAsync(created.CodeId)` removes a code whose delivery failed.
- Two-factor sign-in over these channels: `Identity/Core/TwoFactor`.
- The runtime ships no fake channel or sink: local runs use a real dev mailbox (or a local mail sink) and a dev bot; fakes live in the test projects.
