# WoD.Sdk.Beta.Be.Identity.Module

Form 1 of Identity: user accounts in the consumer's process, over the consumer's database.

- `AddUserAccounts()` and its slices: passwords, tokens, email, lockout, security stamps, roles, claims, external accounts,
  two-factor, phones, refresh tokens, passkeys, organizations, sessions, the sign-in log, email sign-in, personal data,
  the account endpoints
- its own `IdentityDbContext` over the `identity_*` account, session, sign-in log and Data Protection key tables and
  OpenIddict's four `identity_oidc_*` tables (the Identity service's OIDC server uses them), created by embedded
  PostgreSQL SQL that runs as the be sdk migration set `identity`; uuid v7 keys, no generic entities
- OTP with email, SMS, Telegram, Telegram Gateway and WhatsApp channels; TOTP; WebAuthn; Argon2 hashing
- app notices through the instance's Telegram bot (`AddAppNotices`, the in-process `IAppNoticeBroker`; `Notices/notices.md`)
- organization members for services (the in-process `IMemberBroker`, registered by `AddOrganizations`; `Members/members.md`)
- service account deletion for a product's deletion client (`AddServiceAccountDeletion`, `ServiceAccountDeletionService`; `AccountDeletion/account-deletion.md`); it takes `OpenIddict.Abstractions` and needs the Server's stores
- the ru/uz texts of the identity error codes, contributed to error translation by `AddUserAccounts`
- `AdminCommand`, the host verb `admin create`: the instance admin, once per instance, idempotent, one `admin-result`
  line (`Core/Admin/admin.md`)

```bash
dotnet add package WoD.Sdk.Beta.Be.Identity.Module --prerelease
```

```csharp
services.AddUserAccounts();                                  // Identity:Database: Schema, ConnectionStringName (PostgreSQL)
await app.Services.MigrateBespokeOnStartupAsync();           // a local boot applies the set; a deployed boot verifies it
```

Namespaces are unchanged from the be sdk: `WoD.Sdk.Beta.Be.Identity.{Core,Otp,Mfa,PasswordHashing}`; app notices
are `WoD.Sdk.Beta.Be.Identity.Notices`, members `WoD.Sdk.Beta.Be.Identity.Members`.
