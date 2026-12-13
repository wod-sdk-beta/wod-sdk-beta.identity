# Identity.Core

Our **own** identity system (not a wrapper over `Microsoft.AspNetCore.Identity`), exposed as orthogonal lego slices —
compose only what an app needs. Core is the mandatory slice: the user entity, the Module's own database, the
normalizer and the `UserAccountService` facade. Entities carry ASP.NET-Identity-shaped columns, keyed by uuid v7.

> Build order: `engineering/research/identity/identity-architecture.md` §9; slice track: `identity-slices.md`.
> Every slice below is opt-in through the builder `AddUserAccounts` returns.

## Quick start

```csharp
// 1. register core: the facade, IdentityDbContext and the `identity` migration set
services.AddUserAccounts(o => o.User.IsUniqueEmailRequired = true);

// 2. apply the schema beside the host's own sets: at a local boot, or in the deploy's migrate step
await app.Services.MigrateBespokeOnStartupAsync(app.Lifetime.ApplicationStopping);

// 3. use the facade
var service = sp.GetRequiredService<UserAccountService>();
var result  = await service.CreateAsync(new IdentityUserEntity { UserName = "alice", Email = "alice@x.io" });   // id: uuid v7
var alice   = await service.FindByNameAsync("ALICE");   // case-insensitive via the normalizer
```

```jsonc
"Identity": {
  "Database": {
    "Schema": "identity",                // PostgreSQL schema, one per instance
    "ConnectionStringName": null         // a ConnectionStrings name; null uses the host's database
  }
}
```

## Schema

- PostgreSQL only: the SQLite dialect retired on 2026-10-27, as products may not run SQLite
  (`wod-ws/conventions/development/backend/dotnet/core/mla/domains/persistence/database/database.md`).
- `IdentityDbContext` maps 11 account tables: `identity_users`, `identity_roles`, `identity_user_roles`,
  `identity_user_claims`, `identity_role_claims`, `identity_user_logins`, `identity_user_tokens`,
  `identity_refresh_tokens`, `identity_passkeys`, `identity_organizations`, `identity_memberships`, all created by
  `001-accounts`. `identity_users` is soft-deleted (`deleted_at`); its user-name (unique) and email indexes cover live
  rows, `WHERE deleted_at IS NULL`. Products never map them into their own context.
- It also maps OpenIddict's four OIDC tables, created by `002-oidc`: `identity_oidc_applications` (clients, hashed
  secrets, URIs, permissions), `identity_oidc_authorizations` (a subject's grant to a client), `identity_oidc_scopes`
  (custom scopes, empty today) and `identity_oidc_tokens` (codes, refresh and other tokens with their status). The
  entities (`IdentityOidcApplicationEntity`, `…Authorization`, `…Scope`, `…Token`) subclass OpenIddict's dependency-free
  `OpenIddict.EntityFrameworkCore.Models` with uuid v7 ids made in code; `subject` holds the user id as text. Every
  form carries the tables, so the schema has one shape; only the Server package (the Identity service) reads or writes
  them, through OpenIddict's EF Core stores.
- `003-spine` adds `identity_sessions` (one row per signed-in browser or device, its id the `sid`; `Sessions/`),
  `identity_sign_in_log` (every attempt, deleted after the retention; `SignInLog/`) and
  `identity_data_protection_keys` (the instance's Data Protection ring, read and written only by the Server package's
  `AddDataProtectionRing`).
- `004-phone-sign-in` adds `identity_otp_codes` (one-time codes as keyed digests, shared by every instance; `OneTimeCodes/`),
  `identity_telegram_links` (a phone number's chat with the instance's bot, unique per bot and number) and
  `identity_telegram_link_requests` (the bot's pending start links); the bot is in `../Telegram/`. None is published to
  products.
- `005-display-name` adds `identity_users.display_name` (nullable, 120), the name the `name` claim takes first; erasure
  scrubs it, and it is not a readable column for products.
- `006-invitations` adds `identity_invitations`; `007-invite-sign-up` adds `identity_sign_up_requests` (sign-ups waiting
  for the bot, `InviteSignUp/`), `identity_profile_pictures` (one WebP per person, `ProfilePictures/`) and a nullable
  number plus `reference_id` on start links; `008-telegram-link-changes` adds `identity_telegram_link_changes` (a known
  number re-shared from another Telegram account, waiting for a manager's approval); `009-telegram-messages` adds
  `identity_telegram_messages` (the bot's sent codes and notices until the sweep cleans them up) and
  `identity_telegram_callbacks` (their inline buttons by token digest; `../Telegram/`); `010-trusted-contacts` adds
  `identity_trusted_contacts` (one row per account and contact) and `trusted_contact_user_id` on invitations, sessions and
  the sign-in log (`TrustedContacts/`); `011-device-confirmations` adds `identity_known_devices` (browsers an account may
  sign in from with no contact's press) and `identity_device_confirmations` (sign-ins waiting for one; `TrustedContacts/`);
  `012-device-confirmation-request` adds what such a sign-in keeps of its request: how the client proves itself, its network and device.
  None is published to products.
- The SQL owns the schema: `../Migrations/Postgres/NNN-name/{Apply,Rollback}.sql`, embedded and run as the be sdk
  migration set `identity` (history `identity_migration_history`, its own advisory lock). EF only maps.
- Names are pinned in the model, whatever the host's naming convention: snake_case columns, `pk_{table}`,
  `ix_{table}_{columns}`. Scripts qualify every table with `{{schema}}`.
- The set claims its schema with an owner kind: `module` (`IdentitySchemaOwnerConstants.Module`, the default) for a
  Form 1 product, `service` for the Identity service (`AddUserAccounts(configureDatabase: o => o.SchemaOwner = …)`). A
  schema one kind claimed refuses the other's migrations.
- Connection: `Identity:Database:ConnectionStringName`, else the host's `DatabaseSettings`, else `DB_CONNECTION`, else
  `DatabaseSettings:ConnectionString`. PostgreSQL gets one pool keyed `identity`, shared by the context and the set.
- Ids: users, roles, passkeys, refresh tokens, organizations, sessions, one-time codes and Telegram links take
  `Guid.CreateVersion7` from the registered `TimeProvider` at creation; claim and sign-in log rows take a `bigint` identity; ring keys are Guid v7 made by the entity. No `TUser` / `TKey` generics: extend through side
  tables keyed by the user id (`sub`) and claims contributors, never by added columns.
- A schema change is a new `NNN-name` pair plus the model change; `Identity.Tests.Migrations` fails when the applied
  schema and the model disagree. Never edit an applied pair.

## Slices

| Builder call | Service | Folder |
|---|---|---|
| `AddUserAccounts()` | `UserAccountService`, `UserClaimsPrincipalFactory`, `IdentityDbContext` | `./` |
| `AddArgon2Passwords()` · `AddBreachedPasswordCheck()` | `UserPasswordService` | `Passwords/` |
| `AddPasswordChange()` | `UserPasswordChangeService` (confirmed change by code or link, the change a sign-in forces) | `Passwords/` |
| `AddUserTokens(o => o.SigningKey = …)` | `UserTokenIssuer` | `Tokens/` |
| `AddEmailConfirmation()` | `UserEmailService` (lists a confirmed email as a verified channel) | `Emails/` |
| `AddSmtpEmail(configuration)` | the `IEmailBroker`: an SMTP relay from `Identity:Email`, else one that skips and logs every send | `Emails/` |
| `AddLockout()` | `UserLockoutService` | `Lockout/` |
| `AddSecurityStampValidation()` | `SecurityStampValidator` + cookie/JWT hooks | `SecurityStamps/` |
| `AddRoles()` | `RoleService`, `UserRoleService`, `InstanceRoleService`, `InstanceAdminService` (the host's `admin create`) | `Roles/`, `Admin/` |
| `AddUserClaims()` | `UserClaimService` | `UserClaims/` |
| `AddExternalAccounts()` | `ExternalAccountService` | `ExternalAccounts/` |
| `AddTwoFactor()` | `UserTwoFactorService` | `TwoFactor/` |
| `AddPhoneNumbers(o => …)` | `UserPhoneService`, `PhoneNumberPolicy` (E.164, `Identity:Phone`) | `Phones/` |
| `AddPhoneSignIn(…)` + `MapPhoneSignInEndpoints()` | `UserPhoneSignInService` (code over the instance's Telegram bot; needs `AddTelegramLinks`, which it registers) | `PhoneSignIn/` |
| `AddRefreshTokens()` | `RefreshTokenService` | `RefreshTokens/` |
| `AddSessions(o => …)` | `UserSessionService` (one session per cookie sign-in, `sid`, list and revoke) + cookie hook | `Sessions/` |
| `AddSignInLog(o => …)` | `SignInLogService` (every attempt, masked) + the retention cleanup job | `SignInLog/` |
| `AddPasskeys(o => …)` | `UserPasskeyService`, `SignInService.PasskeySignInAsync` | `Passkeys/` |
| `AddOrganizations(o => …)` | `OrganizationService` (organizations, memberships, role and permission claims) | `Organizations/` |
| `AddEmailSignIn(o => …)` | `UserEmailSignInService` (single-use link or code over OTP) | `EmailSignIn/` |
| `AddPersonalData()` | `UserPersonalDataService` (export sections, account erasure hooks) | `PersonalData/` |
| `AddInvitations(o => …)` + `MapOrganizationEndpoints()` | `InvitationService` (single-use links carrying a role), the managers' member and invitation routes | `Invitations/`, `Organizations/` |
| `AddTrustedContacts(o => …)` + `MapTrustedContactEndpoints()` | `TrustedContactService` (another person's Telegram receives an account's codes), `OwnPhoneService` (`add-phone`); needs `AddPhoneSignIn` | `TrustedContacts/` |
| `AddAccountEndpoints()` + `MapUserAccountEndpoints()` | account HTTP API; sign-up by invitation only unless `Identity:SignUp:Mode` is `Open` | `Endpoints/` |
| `AddSignIn()` | `SignInService` | `SignIn/` |

The account routes live beside their slice, one `internal static` class each that `MapUserAccountEndpoints` calls when the slice is registered: `AccountCoreEndpoints` (`Endpoints/`), `TwoFactorEndpoints` (`TwoFactor/`), `EmailSignInEndpoints` (`EmailSignIn/`), `PasswordChangeEndpoints` (`Passwords/`), `InvitationEndpoints` (`Invitations/`), `PasskeyEndpoints` (`Passkeys/`), `PersonalDataEndpoints` (`PersonalData/`) and `SessionEndpoints` (`Sessions/`); the route → class table is in `Endpoints/endpoints.md`.

Table-backed slices (`AddRoles`, `AddUserClaims`, `AddExternalAccounts`, `AddTwoFactor`, `AddRefreshTokens`, `AddPasskeys`,
`AddOrganizations`, `AddSessions`, `AddSignInLog`) register their repositories over `IdentityDbContext` with `TryAdd`, so
a repository the host registered first wins.

## Settings

- The rules bind from the host after the code: `Identity:Password` (with `Change:{Confirmation,IsSignInAgainRequired,Lifetime,LinkTemplate,…}`),
  `Identity:SignIn` and `Identity:Lockout`. A value invalid on its own, or a `Change:Confirmation` of `Link` without a
  `LinkTemplate` holding `{token}`, refuses the start.
- `Identity:Email` (`From`, `FromName`, `Smtp:{Host,Port,SecureSocket,AllowInsecureTransport,Username,Password}`) configures `AddSmtpEmail`; with no
  `Smtp:Host` the instance boots and every send fails with a logged `smtp_not_configured`.
- `Identity:Phone:AllowedCountries`, `Identity:Otp:HashKey`, `Identity:Telegram:*`: `PhoneSignIn/phone-sign-in.md`.
- `Identity:TrustedContacts:{IsEnabled,MaxPerPerson}`: `TrustedContacts/trusted-contacts.md`.
- `Identity:Tokens:SigningKey` signs purpose tokens (`Tokens/`); the service reads it as base64 or base64url of 32+ bytes, or a file path.
- Verified channels: each slice that proves a way to reach a person lists it through `IUserVerifiedChannelSource`
  (`Channels/`; a confirmed email is the only source today), so a flow that must reach them names no channel.

## Notes

- Uniqueness is enforced **both** in the facade (`DuplicateUserName`/`DuplicateEmail`) and by the DB unique index, among
  live accounts.
- A capability that isn't registered is **absent** — resolving its service fails at resolution, rather than
  silently no-op'ing. Optional collaborators (lockout inside sign-in, tokens inside passwords) switch steps on or off.
- Credential changes (password, email, role or claim removal, 2FA changes, unlinking) rotate the security stamp, which
  ends every session of the person.
- Deleting a user is one pipeline, `UserPersonalDataService.DeleteAsync` (`AddPersonalData`; `UserAccountService` has no
  delete): the row stays with `deleted_at` set and its personal columns scrubbed, and no lookup, sign-in or token finds it
  again (`IdentityUserEntity` is `IDeletedTimeAuditable`, so the context filters it); its role, claim, external-account, token,
  session, passkey and membership rows go, its user name and email become free, and the access changes are told
  (`personal-data.md`).
- `IdentityDbContext` registers through the SDK context path, so the host's EF interceptors (audit stamps for
  `CreatedAt` / `UpdatedAt`) attach to it as to the host's own context.
- `IdentityResult.ToValidationError()` turns failures into field errors (code + values) that error translation matches.
- Entry point is **`AddUserAccounts`** (not `AddIdentityCore` as the deep-dive drafted) — ASP.NET's own
  `AddIdentityCore<TUser>` extension is always in scope via the shared framework and would collide. `IdentityUserEntity`,
  `IdentityRoleEntity`, `IdentityBuilder`, `IdentityResult` and `IdentityError` share names with `Microsoft.AspNetCore.Identity`
  types; a file importing both namespaces qualifies them.
- User updates preserve the loaded tracked instance. A detached replacement with the same key is rejected while
  the original is tracked; a detached full-state update remains supported in a fresh context.

## See also

- Architecture + build order: [`engineering/research/identity/identity-architecture.md`](../../../../../research/identity/identity-architecture.md)
- Identity's units are the be sdk's `InTransactionAsync` (`Data/EntityFrameworkCore/Transactions/transactions.md`), never a
  hand-begun transaction: invitation redemption (`InvitationService.RedeemWithAsync`), organization deletion, account
  erasure and a code's replace-the-pending write each run as one unit, which joins the caller's transaction as a savepoint
  or begins its own. A unit that owns its transaction refuses a context with unsaved changes (save first). A send inside a
  unit waits for its commit through `OnCommittedAsync` (it runs at once when no unit is open): the bot's replies
  (`TelegramBotReplier`), the phone sign-in code (`UserPhoneSignInService.SendCodeAsync`, which then answers `CodeSent` and
  discards the code after the commit when the chat refuses it) and the principal cache's local eviction
  (`PrincipalCacheInvalidator`). A rolled-back step therefore never sends a code or a reply. A transaction a host begins by
  hand cannot be observed, so those sends throw inside it; open it with `InTransactionAsync` or `IDataSession`.
- `EfUserRepository` saves a user (`CreateAsync`, `UpdateAsync`) one way idle and another inside a unit. Idle it saves and, on
  the user-name or confirmed-phone index refusing it, clears the tracker and throws `DuplicateUserNameException` or
  `DuplicatePhoneException`. Inside a unit it never clears the tracker (that would detach the rows the outer unit tracks) and
  never relies on the host's EF savepoints: it saves through the be sdk's `TrySaveChangesUniqueAsync(user, constraintName: null)`,
  which takes its own savepoint, detaches only the refused user, and on a refusal finds the holder (user name first, then
  confirmed phone) to pick the exception. A host that sets `AutoSavepointsEnabled = false` therefore still reads its winner.
- A Telegram reply slower than the be sdk's 5 s hook budget is cancelled, dropped and logged (event 3306), inside a unit or
  outside it: the reply's send never receives the caller's token and its time is bounded; the budget is not configurable.
- Data layer this persists through: the be sdk `Data/` (`AppDbContextBase`, `AddEntityFrameworkCore`, audit interceptor) and its migrator (`Data/Migrations/Bespoke/bespoke.md` § Migration sets).
