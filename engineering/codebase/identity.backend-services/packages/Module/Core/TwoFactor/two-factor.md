# Identity.Core.TwoFactor

Second factors: the authenticator app (TOTP), single-use recovery codes, and delivered codes over any registered OTP
channel (SMS, WhatsApp, Telegram, email). Keys, codes and the preferred method live in `identity_user_tokens` under
ASP.NET Identity's provider name, so migrated authenticator keys keep working.

## Authenticator

```csharp
identity.AddTwoFactor(o => o.Issuer = "Acme");

var key = await twoFactor.ResetAuthenticatorKeyAsync(user);        // show key / QR of GetAuthenticatorUriAsync
await twoFactor.EnableAsync(user, codeFromApp);                     // proves the app holds the key
var codes = await twoFactor.GenerateRecoveryCodesAsync(user);       // show once
```

## Delivered methods

A method is a name the user picks, bound to a channel, a broker of that channel and a code shape. The host
configuration alone can add, reroute or reshape one:

```jsonc
"Identity": {
  "TwoFactor": {
    "Issuer": "Acme",
    "IsCodeSentAutomatically": true,
    "Methods": {
      "sms":      { "Channel": "sms", "Broker": "eskiz" },
      "whatsapp": { "Channel": "whatsapp", "Broker": "meta" },
      "telegram": { "Channel": "telegram-gateway" },
      "email":    { "Channel": "email", "Code": { "Kind": "Alphanumeric", "Length": 8, "Lifetime": "00:10:00" } }
    }
  }
}
```

```csharp
builder.Services.AddSmsBrokers(builder.Configuration).AddSmsOtpDelivery().AddEmailOtpDelivery();   // channels

var available = await methods.GetAvailableMethodsAsync(user);        // ["authenticator", "sms"] — confirmed addresses only
await methods.SendCodeAsync(user, "sms");                            // worded per culture, sent through eskiz
await methods.EnableAsync(user, "sms", code);                        // enables two-factor, makes sms preferred
```

- Addresses: phone for SMS, WhatsApp and Telegram Gateway; email for email; the linked `Telegram` external account for the bot channel.
  Override with `Address` and `ExternalProvider`. A method without a registered channel or confirmed address is not offered.
- Codes live in `IOtpService` under `identity.two-factor.{method}` with the method's own spec; wording comes from
  `IOtpMessageFormatter` with the purpose `two-factor` (template keys such as `two-factor.sms`).
- `SignInService`: a `RequiresTwoFactor` result names `TwoFactorMethod`; `SendTwoFactorCodeAsync(userId, ticket)` sends it
  and `TwoFactorSignInAsync(userId, ticket, method, code)` completes the sign-in.

## Notes

- Recovery codes are stored as SHA-256 digests; redemption ignores case and the dash.
- Enabling, disabling and resetting the key rotate the security stamp; disabling forgets the key, codes and preference.
- Two-factor sign-in also needs `.AddUserTokens(...)` for the ticket between the two steps.

## Proof and replay (audit I1)

- `ResetAuthenticatorKeyAsync` stages a `PendingAuthenticatorKey`; the live key, the 2FA flag and the security stamp stay until `EnableAsync` verifies a code from the pending key, so an unverified reset locks nobody out.
- A pending key lives `UserTwoFactorService.PendingKeyLifetime` (15 minutes, a constant); past it `EnableAsync` drops it and refuses any code from it (`AuthenticatorNotConfigured` when no live key stands behind it).
- Turning two-factor on while it is off asks the current password, or for a passwordless account a session younger than `ReauthenticationService.FreshSessionWindow`: `ReauthenticationService.CheckEnrollmentAsync`, a wrong password counts toward the lockout. With it already on, `ReauthenticationService.EnableTwoFactorAsync` judges the code from the pending key like any second-factor proof, so wrong codes count toward the lockout. `POST manage/2fa/methods/{method}/enable` takes the same body and runs the same two paths (`ReauthenticationService.EnableTwoFactorAsync` takes the method name), so no route turns two-factor on without that proof, and both enable routes and `…/send` are credential-limited.
- Reset, disable and recovery-code regeneration need a proof when 2FA is on: an authenticator `code` or a `recoveryCode` (`ReauthenticationService.CheckSecondFactorAsync`). A missing proof is 403 `ReauthenticationRequired`, a wrong one `InvalidAuthenticatorCode` / `InvalidRecoveryCode`, a locked account 429; wrong proofs count toward the lockout.
- An accepted authenticator step is recorded in the token row (`AuthenticatorLastStep`, compare-and-set), so a code verifies once; a recovery code is spent by a compare-and-set on the single row (3 tries), so parallel redemptions spend it once.
