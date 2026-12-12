# wod-sdk-beta.identity — Package registry

*Last updated: 2026-11-17*

> Every package this repo publishes, one version line per registry. Layer rules:
> wod-ws/conventions/development/repo/structure/domain-structure.md § Layers; the cut and its reasons:
> [library architecture](../research/identity-analysis-2026-10/t7-library-architecture.md) (T7).

## Packages

All NuGet packages share the line `10.y.z-beta` (tag `be-v*`); their floor on core is the `BackendSdkVersion` pin. Each
folder under a package is a namespace below `WoD.Sdk.Beta.Be.Identity`, kept from the be sdk.

| Package | Layer | Holds | References | Heavy deps | Forms |
|---|---|---|---|---|---|
| `WoD.Sdk.Beta.Be.Identity.Abstractions` | contract | `Core/`: `IdentityErrorCodeConstants` (72 codes and `ProblemCodeKey`), `IdentityErrorTextConstants` (their ru/uz texts), `AuthenticationMethodConstants` (`amr`), `SessionClaimTypeConstants` (`sid`); `Core/Organizations/`: `OrganizationClaimTypeConstants` (`org_id`, `org_name`, `org_slug`, `org_role`, `org_permission`), `OrganizationClaimsPrincipalExtensions`; `Notices/`: `IAppNoticeBroker`, `AppNotice`, `AppNoticeDelivery`, statuses, codes and limits; `Members/`: `IMemberBroker`, `MemberModel`, `MemberConstants` (route, scope, codes) | the kernel `WoD.Sdk.Beta.Be.Abstractions` only; no framework reference | none | all |
| `WoD.Sdk.Beta.Be.Identity.Auth` | edge | `Cookies/`, `ApiKeys/`, `Authorization/` (allowlist, default deny, scope and audience policies), `Guest/`, `CurrentUser/` (`CookieCurrentUserService`), `CurrentPrincipal/` (`ClaimsPrincipalNormalizer`, `HttpCurrentPrincipal`), `Jwt/` (bearer validation with several trusted issuers, HMAC `ITokenIssuer`), `Signals/` (the signal receiver, the token deny list, the job bridge, the live check) | Abstractions, core | `Microsoft.AspNetCore.Authentication.JwtBearer`, `Microsoft.IdentityModel.JsonWebTokens`, `.Tokens` | all |
| `WoD.Sdk.Beta.Be.Identity.Module` | forms | `Core/` (`AddUserAccounts`, entities with the four OIDC entities, sessions, sign-in log, ring keys, one-time codes and Telegram links, `IdentityDbContext`, EF stores, 19 slices plus the password change, SMTP email (core's MailKit broker), database code store and phone sign-in, account endpoints), `Migrations/Postgres/` (the `identity` set: `001-accounts`, `002-oidc`, `003-spine`, `004-phone-sign-in`, `005-display-name`), `Otp/` (service + 5 channels, keyed code digests), `Telegram/` (the instance's bot: links, start links, webhook), `Notices/` (app notices through the bot: `AddAppNotices`, `TelegramAppNoticeBroker`, keys and mutes), `Members/` (`IdentityCoreMemberBroker`, registered by `AddOrganizations`), `AccountDeletion/` (the service account deletion: `AddServiceAccountDeletion`, `ServiceAccountDeletionService`, `AccountDeletionSettings`), `Mfa/` (TOTP, WebAuthn), `PasswordHashing/` (Argon2) | Auth, core | `Fido2.AspNet`, `Otp.NET`, `Konscious.Security.Cryptography.Argon2`, `Telegram.Bot`; `OpenIddict.EntityFrameworkCore.Models` (entity classes only, no dependencies), `OpenIddict.Abstractions` (the grant managers the account deletion uses) | 1 |
| `WoD.Sdk.Beta.Be.Identity.Client` | forms | `Bff/` (`AddIdentityBff`, `UseIdentityBff`, `MapIdentityBffEndpoints`: code + PKCE, server-side tokens keyed on `sid`, `/api/identity/{session,sign-in,sign-out,callback,signal}`, `RequirePermission`, `RequireRouteOrganization`; settings `Identity:Client`), `Notices/` (`AddIdentityAppNotices`, `IdentityServiceNoticeBroker`), `Members/` (`AddIdentityMembers`, `IdentityServiceMemberBroker`) | Auth, core | `Microsoft.AspNetCore.Authentication.OpenIdConnect` | 2, 3 |
| `WoD.Sdk.Beta.Be.Identity.Providers` | extension | `OAuth/` (the generic `AddOAuthProvider`, `AddUpstreamProviders` and the GitHub, Google, Microsoft and Apple wrappers, Google ID-token authenticator, sign-in · me · sign-out endpoints), `Claims/` (claim normalizer, `NormalizedClaimTypeConstants`) | core | `AspNet.Security.OAuth.{Apple,GitHub}`, `Microsoft.AspNetCore.Authentication.{Google,MicrosoftAccount}`, `Google.Apis.Auth` | 1, M0 |
| `WoD.Sdk.Beta.Be.Identity.Server` | extension | `OidcServer/` (`AddOidcServer`, `MapOidcServerEndpoints`, options, claim mapping, client seeding), `Keys/` (`ISigningKeySource`, settings source for inline PEM or file paths, boot check, per-token key pick, certificate generator, `keys generate`), `DataProtection/` (`AddDataProtectionRing`: the ring in the identity database, certificate-wrapped), the session revocation handler, service tokens (client credentials, token exchange, the resource registry), `Signals/` (key-signed revocation signals), introspection | Module, core | `OpenIddict.AspNetCore`, `OpenIddict.EntityFrameworkCore` 7.7.2 | service only |
| `WoD.Sdk.Beta.Be.Identity.Testing` | test kit | `Tokens/` (`FakeTokenIssuer`: Identity's token shapes and a fake token endpoint, no Identity running); `Notices/` (`FakeAppNoticeBroker`, `AppNoticeBrokerConformance`); `Members/` (`FakeMemberBroker`, `MemberBrokerConformance`); personas land with the T4 brokers | Abstractions, Auth, `WoD.Sdk.Beta.Be.Testing` | xunit (via be Testing) | all |
| `@wod-sdk-beta/fe-identity` | fe | `./contracts` (the account API's shapes and routes, the hosted page paths) and `./kit` (`createAccountClient`, `PasswordSignIn`, `PhoneCodeSignIn`, `SignUpForm`, `ForgotPasswordForm`, `ResetPasswordForm`, `ChangePasswordForm`) | peers `@wod-sdk-beta/fe` `>=0.0.n <0.1.0`, `vue` | none | all |

| Package | Files | LOC |
|---|---|---|
| Abstractions | 5 `.cs` | ~310 |
| Auth | 39 `.cs` · 11 docs | ~1.4k |
| Module | 273 `.cs` · 30 docs | ~12.7k |
| Client | 2 `.cs` · 1 doc | ~70 |
| Providers | 31 `.cs` · 10 docs | ~1.2k |
| Server | 20 `.cs` · 2 docs | ~1.3k |
| Testing | 0 | 0 |

- Only Abstractions is new code beyond the move: `IdentityErrorTextConstants` carries the texts core held in
  `Web/ErrorTranslation/FieldCodeMessageConstants.cs`; `AddUserAccounts` contributes them through core's `AddErrorTexts`.
- OpenIddict 7.7.2 needs EF Core 10.0.11 or later, which the core pin carries from `10.0.86-beta`. The Module takes only
  OpenIddict's dependency-free entity classes, for the OIDC tables its schema carries, and its abstractions, for the
  service account deletion's grant managers; a Form 1 product maps the OIDC tables without the server, and a Form 3
  product pulls no OpenIddict package.

## Consumers

| Consumer | Takes | Arrives transitively | `using` edits |
|---|---|---|---|
| Form 1 product (pilots ×10, Haven, Ocharo Desk) | Module (+ Providers) | Auth, Abstractions | 0 |
| Form 3 product (ForeverPin at its move, Ocharo apps) | Client | Auth, Abstractions | 0 |
| M0 product (Wheelhouse, TranscriptForge), ForeverPin today | Auth (+ Providers) | Abstractions | 0 |
| API resource (File Storage, Events, Harvest services) | Auth | Abstractions | — |
| product `Domain` / `Application` projects, other domains' packages | Abstractions | the kernel | 0 |
| `service/Identity.Api` | Module, Server by `ProjectReference` | — | — |
| test projects | + Testing | — | — |

- Products pin the family with one `IdentitySdkVersion` beside `BackendSdkVersion`; core `≤ 10.0.81-beta` plus any
  Identity package defines the same types twice (CS0433), so the first Identity release floors core at the breaking release.

## Provenance

Moved from the be sdk `wod-sdk-beta.be` at commit `6f55cfee507f8e20c1bf0aafaeccdf716e0889b7` (`10.0.81-beta`),
paths relative to its `engineering/codebase/wod-sdk-beta-be/src/`. Code and docs copied unchanged except the notes
below.

| From | To |
|---|---|
| `Identity/Core/IdentityErrorCodeConstants.cs`, `Identity/Core/Organizations/OrganizationClaim{TypeConstants,sPrincipalExtensions}.cs` | `packages/Abstractions/Core/…` |
| `Web/ErrorTranslation/FieldCodeMessageConstants.cs` (texts) | `packages/Abstractions/Core/IdentityErrorTextConstants.cs` |
| `Identity/{Cookies,ApiKeys,Authorization,Guest,Jwt,CurrentUser}/` | `packages/Auth/…` |
| `Identity/Core/` (the rest), `Identity/{Otp,Mfa,PasswordHashing}/` | `packages/Module/…` |
| `Identity/Oidc/` | `packages/Client/Oidc/` |
| `Identity/{OAuth,Claims}/` | `packages/Providers/…` |
| `Identity.Tests/{Accounts/,UserAccountServiceTests.cs}` | `tests/Identity.Tests.Integration/` |
| `Identity.Tests/{ApiKeys/,Otp/,ConfiguredRegistrationTests.cs,GoogleIdTokenAuthenticatorTests.cs,GuestCapabilityTests.cs,JwtRegistrationTests.cs}` | `tests/Identity.Tests.Unit/` |
| `Foundation.Tests/Comms/SmsBrokerTests.cs` (2 OTP tests) | `tests/Identity.Tests.Unit/Otp/SmsOtpDeliveryTests.cs` |
| `Web.Tests/ErrorTranslation/ErrorTranslationTests.cs` (1 identity test) | `tests/Identity.Tests.Unit/ErrorTranslation/IdentityErrorTextTests.cs` |
| `engineering/research/identity/` (3 files) | `engineering/research/identity/` |

- Edits beyond the copy: four doc `cref`s in the contract that pointed into Module became `<c>` text; `AddUserAccounts`
  registers the texts; the identity test registers them through `AddUserAccounts` and is renamed for that; two links
  and three be sdk paths in the moved docs re-pointed.
- Tests: 116 cases (113 from `Identity.Tests`, 2 from `Foundation.Tests`, 1 from `Web.Tests`), all passing against a
  local core built without Identity.
