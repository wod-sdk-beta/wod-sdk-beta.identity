# codebase/

The code lives in `identity.backend-services/` (.NET) and `identity.frontend-services/` (Vue).

## Backend

- `Identity.BackendServices.slnx` groups `Packages/`, `Services/` and `Tests/`.
- `packages/` holds the NuGet family `WoD.Sdk.Beta.Be.Identity.*`, moved out of the be sdk with namespaces kept:
  `Abstractions` (the contract), `Auth` (store-less auth), `Module` (Form 1), `Client` (Forms 2/3), `Providers`
  (upstream sign-in), `Server` (the OIDC server: `OidcServer/`, `Keys/` and `DataProtection/`) and `Testing` (the test
  kit: the fake token issuer, and the broker fakes and conformance suites). App notices, the first broker, sit in
  `Notices/` of `Abstractions`, `Module`, `Client` and `Testing`; organization members (`IMemberBroker`) in `Members/`.
  Each folder under a
  package is a namespace below `WoD.Sdk.Beta.Be.Identity`, with its lead doc beside the code
  (`packages/Module/Core/core.md`). Inventory: `engineering/architecture/package-registry.md`.
  `Directory.Build.props` makes them packable by path; the core pin in `Directory.Packages.props` is their floor.
- The Module owns its PostgreSQL schema: `packages/Module/Migrations/Postgres/NNN-name/{Apply,Rollback}.sql`, embedded
  and run as the be sdk migration set `identity` (`001-accounts`, `002-oidc`, `003-spine`, `004-phone-sign-in`,
  `005-display-name`, `006-invitations`, `007-invite-sign-up`, `008-telegram-link-changes`, `009-telegram-messages`, `010-trusted-contacts`,
  `011-device-confirmations`, `012-device-confirmation-request`, `013-app-notices`, `014-confirmed-phone-unique`);
  `IdentityDbContext` (`packages/Module/Core/`) only maps it, OpenIddict's four `identity_oidc_*` tables, the sessions,
  the sign-in log, the Data Protection keys, the one-time codes and the Telegram links included.
- `service/Identity.Api` hosts the module by `ProjectReference`: `AddApiDefaults()` / `UseApiDefaults()`,
  `AddUserAccounts` over the service's PostgreSQL database, claiming the schema as `service`, with password sign-in
  and change, lockout, stamps, sessions, the sign-in log, organizations, SMTP email, phone sign-in by the instance's
  Telegram bot, `AddOidcServer` and `AddDataProtectionRing`; the cookie session on that database ring; the account API
  at `/api/account` (bearer sign-in refused: its tokens come from the OIDC server), the bot's webhook at
  `/api/telegram/webhook`, app notices at `/api/identity/v1/notices` for client-credentials tokens with
  `identity.notices.send`, organization members at `/api/identity/v1/organizations/{id}/members` for tokens with
  `identity.members.read`, and the OIDC endpoints (`/connect/*`, `/.well-known/*`); the console's session and organization creation at `/api/console`, `GET /api/system/status`, all minimal APIs in per-slice folders of `Identity.Api` (the old Application, Infrastructure and Persistence projects are folded in); and the pages in
  `wwwroot/` (filled by the `BuildSpa` target; `-p:BuildSpa=false` skips it). A local boot applies the set; a deployed boot only verifies it;
  `dotnet Identity.Api.dll migrate` applies it as the deploy step and exits `0` applied or current, `1` refused, `2` a
  script failed. `dotnet Identity.Api.dll keys generate --role signing|encryption|data-protection` prints one PEM
  bundle and exits before any host boots. `dotnet Identity.Api.dll admin create --display-name … [--phone …] [--email …]
  [--user-id …]` makes the instance admin (instance role `admin`, no password) on the built host without serving, once
  per instance and idempotent for that person, and prints one `admin-result` line (exit `0` created or present, `1`
  refused, `2` failed). `Program.cs` is the be sdk's `ServiceHost.RunAsync` with the service's verbs from
  `HostConfiguration.AddIdentityVerbs` (`keys` before any host, `admin` on the built host); `migrate` and `config check`
  are built in. `config check` builds the host without serving and prints one
  `config-result` line (exit `0` consistent, `1` refused, `2` failed); `Identity` is the settings root, so a key under it
  that no settings record binds is refused, and a deployed boot runs the same checks. No stranding check is registered yet.
- Tests: `Architecture` (the SDK kit's entity naming rules over the Module's entities and `IdentityDbContext`'s model: every one ends with `Entity`; no database), `Unit` (package logic, no database: keys, the ring's wrapping and boot check, masks, claim mapping, client
  registration among them), `Integration` (the module over PostgreSQL, a database per host, schema from the migrator:
  every slice, sessions and the sign-in log through the account API, client seeding, session revocation through
  OpenIddict's stores, the database ring), `E2E` (the host in process over a database of its own: wire, pages,
  `/health`, the descriptor's dev check, the OIDC code flow against the JWKS, sessions and `sid`, the key rotation
  spikes, the email and password change flows over a recording email broker, phone sign-in with a fake bot, the
  `migrate`, `config check` and `admin create` verbs), `Conformance` (the broker suites, none until the contract has
  brokers), `Migrations` (the module's SQL: apply → rollback → apply, model parity, the registration, the spine and
  phone sign-in tables' round trip). Fakes live in the test projects only: the runtime ships no test mode, fake bot or
  message sink.
  `Integration`, `E2E` and `Migrations` run on PostgreSQL in Testcontainers, one container per tier, so they need Docker; `Architecture` and `Unit` need none.
  Run them with `dotnet test Identity.BackendServices.slnx`.

## Frontend

A pnpm workspace: `packages/fe-identity` (`@wod-sdk-beta/fe-identity`, published to GitHub Packages) and `apps/web` (hosted pages and console,
private). `scripts/deploy.mjs` copies `apps/web/dist/` to `identity.backend-services/service/Identity.Api/wwwroot/`.

- `fe-identity` holds the account API's TypeScript contract (`./contracts`: request and answer shapes, `AccountRouteConstants`,
  `HostedPageRouteConstants`) and the kit (`./kit`: `createAccountClient` and one component per sign-in method and
  password step: `PasswordSignIn`, `PhoneCodeSignIn`, `SignUpForm`, `ForgotPasswordForm`, `ResetPasswordForm`,
  `ChangePasswordForm`). The template's Greeting sample is gone.
- `apps/web` composes the kit into the hosted pages: `/sign-in`, `/sign-up`, `/confirm-email`, `/forgot-password`,
  `/reset-password`, `/change-password` and `/account/security`, each framed by `HostedLayout` in the instance's one look (`Identity:Pages`: brand, fe sdk theme such as `platform` or
  `ocharo`, background); the console stays at `/`. The sign-in methods and the look come from
  `GET /api/account/sign-in-options`; `?clientId=` never changes the look.

Rules: wod-ws/conventions/development/repo/structure/domain-structure.md
