# wod-sdk-beta.identity — Contract

*Last updated: 2026-11-20*

> One broker per capability, the same in every form. Rules: wod-ws/conventions/development/capability-forms.md
> § Contract. Target shape: [integration modes](../research/identity-analysis-2026-10/t4-integration-modes.md) (T4)
> § Contract; package cut: [library architecture](../research/identity-analysis-2026-10/t7-library-architecture.md) (T7).

## Status

- 🔄 Brokers: `IAppNoticeBroker` (app notices, below) and `IMemberBroker`'s first operation, `ListAsync` (organization
  members, below), ship in every form; the rest of the T4 contract (`IMemberBroker`'s other operations and five more
  brokers, `ActorModel`, 7 `IEvent` records) is not built, and the code moved from the be sdk exposes services and store
  ports, not brokers.
- ✅ Contract package: `Abstractions` holds what the moved code already shared across forms — the error catalogue and
  the organization claims — referencing the kernel only.
- 🔄 Conformance: `AppNoticeBrokerConformance` and `MemberBrokerConformance` (`packages/Testing`) run in
  `Identity.Tests.Conformance` against the Module over PostgreSQL, the Client against the service in process, and the
  fakes (`FakeAppNoticeBroker`, `FakeMemberBroker`); the other T4 brokers' suites wait for them.
- ✅ OIDC wire: the Server package makes the service an OpenID Connect provider (code + PKCE, rotating refresh,
  client credentials, token exchange, discovery, JWKS, userinfo, end-session) whose tokens carry the claims below; Forms
  2/3 sign in against it, and services call each other with its tokens ([service tokens](../../product/features/service-tokens.md)).

## Abstractions — the contract as moved

### Error catalogue

| Type | Holds |
|---|---|
| `IdentityErrorCodeConstants` | 44 stable codes the slices return as `IdentityError.Code`: user name and email, password rules and breach check, tokens, lockout, roles, external accounts, two-factor and recovery codes, phone codes, sign-in, refresh tokens, passkeys, email sign-in, organizations, sign-up |
| `IdentityErrorTextConstants.Messages` | culture (`ru`, `uz`) → code → template; `{Name}` placeholders fill from the error's `Params` |

- Failures travel as Module's `IdentityResult` of `IdentityError { Code, Description, Params }`;
  `IdentityResult.ToValidationError()` turns them into core `FieldError`s that error translation matches by code.
- `AddUserAccounts` contributes the texts through core's `AddErrorTexts(culture, messages)`; the host catalog
  (`Validation:Translation:Messages`) still wins over them.
- Codes only the account API raises sit beside the catalogue in the Module (`AccountApiErrorCodeConstants`,
  `PasswordChangeErrorCodeConstants`, `PhoneSignInErrorCodeConstants`); a problem carries them in its `identityCode`
  extension next to the message key; `IdentityErrors` (Module `Core/`) builds every coded error (`Of`) and every validation
  problem (`Validation`, the first field error's code also in `identityCode`).
- T4 moves failures to `Result` / `AppError` from an Identity catalogue; the codes stay, the carrier changes.

### Organization claims

| Member | Contract |
|---|---|
| `OrganizationClaimTypeConstants.Id` = `org_id` | the active organization's id; an OIDC token carries one active organization |
| `OrganizationClaimTypeConstants.Name` = `org_name` · `.Slug` = `org_slug` | the active organization's display name and handle, beside `org_id` |
| `OrganizationClaimTypeConstants.Role` = `org_role` | one claim per membership, valued `{organizationId}:{role}` |
| `OrganizationClaimTypeConstants.Permission` = `org_permission` | one claim per granted permission, valued `{organizationId}:{permission}` |
| `ClaimsPrincipal.GetOrganizationRole(organizationId, claimType)` | the role in that organization, or `null` |
| `ClaimsPrincipal.HasOrganizationPermission(organizationId, permission, claimType)` | whether the permission is granted there |

- Module's `IdentityClaimOptions` may rename `org_role` and `org_permission`; the readers take the type as a parameter.
  OIDC tokens always use the names above.

### Authentication methods

| Member | Contract |
|---|---|
| `AuthenticationMethodConstants.ClaimType` = `amr` | how the session signed in (RFC 8176), one claim per method in a principal, a JSON array in a token |
| `Password` `pwd` · `HardwareKey` `hwk` · `OneTimePassword` `otp` · `MultipleFactors` `mfa` | the values the Module's `SignInService` records: a password, a passkey, a one-time code (authenticator, delivered code, recovery code, email link) and a second factor |

- An app asks for step-up (such as `max_age=0` and a fresh `hwk`) by reading `amr` and `auth_time` from the ID token.

### Token claims (Server)

| Claim | ID token | Access token |
|---|---|---|
| `sub` (user id) · `sid` (sign-in session) · `amr` · `org_id` · `org_name` · `org_slug` · `org_role` · `org_permission` | ✓ | ✓ |
| `name`, `picture` (with `profile`) · `email`, `email_verified` (with `email`) · `phone_number`, `phone_number_verified` (with `phone`) | ✓ | ✓ |
| `auth_time` | ✓ | — |

- One active organization per token: the one the grant carries while the person still belongs to it, else the
  earliest membership. `org_role` is `{org}:{role}`; `org_permission` holds `{org}:{app}:{permission}` values of that
  role, kept to the client's permission namespace.
- Each client's access tokens carry its own `aud`; people are identified by `iss` + `sub`. Userinfo answers the same
  profile and organization claims, without `amr`, `auth_time` and `sid`.
- `sid` (`SessionClaimTypeConstants.SessionId`, Abstractions) is the id of the Identity sign-in session the grant came
  from, a uuid in `D` form, the same in the ID and access token and kept by refreshes. Revoking that session (the
  person's session list, sign-out, end-session, a stamp rotation) ends the grant: refresh answers `invalid_grant` and
  userinfo `invalid_token`; access tokens already issued live out their 10 minutes. A relying party keys its own
  session on `sid` to match a later back-channel sign-out (`flows/flows.md`).

## Seams by form, as moved

Namespaces are unchanged from the be sdk. Entities are not generic: one `IdentityUser`, one `IdentityRole`, uuid v7 keys.

| Form | Package | Entry | Public seams a host binds or calls |
|---|---|---|---|
| kernel | core | — | `ICurrentUserService` (`Id`, `Kind`), `UserKind` — read by core's Audit, SoftDelete and Idempotency |
| edge | Auth | `AddCookieAuthentication`, `AddApiKeyAuthentication`, `AddPrincipalAllowlist`, `AddDefaultDenyAuthorization`, `AddGuestSession`, `AddCurrentUser`, `AddJwtBearerAuthentication`, `AddJwtTokenIssuance` | `IApiKeyRepository`, `IGuestSessionService`, `ITokenIssuer`; `CookieCurrentUserService` implements the kernel's `ICurrentUserService` |
| 1 | Module | `AddUserAccounts(configure, configureDatabase)` → `IdentityBuilder`; `IdentityDbContext`; the `identity` migration set | store ports `IUserRepository`, `IRoleRepository`, `IUserRoleRepository`, `IUserClaimRepository`, `IExternalAccountRepository`, `IUserTokenRepository`, `IRefreshTokenRepository`, `IUserPasskeyRepository`, `IOrganizationRepository`, `IUserSessionRepository`, `ISignInLogRepository`, `ITelegramLinkRepository` (EF defaults ship); hooks `IUserPasswordValidator`, `IUserVerifiedChannelSource`, `IAccountDeletionHandler`, `IPersonalDataExporter`, `IPwnedPasswordsClient`, `ISessionRevocationHandler`, `ITelegramLinkCompletionHandler` |
| 1 | Module | OTP: `AddOtpService`, `Add{Email,Sms,Telegram,TelegramGateway,WhatsApp}OtpDelivery`; `AddTotp`; `AddFido2WebAuthn` | `IOtpService`, `IOtpRepository`, `IOtpCodeGenerator`, `IOtpMessageFormatter`, `IOtpDeliveryHandler` (keyed by `OtpChannelNameConstants`), `IOtpDeliveryHandlerFactory`, `ITotpService` |
| 2/3 | Client | `AddIdentityBff(IdentityBffOptions)`; `AddIdentityBffStore(connectionString, applicationName)` before it on a deployed host | none: a BFF's OIDC sign-in with server-side tokens and session routes; `AddIdentityBffStore` keeps the sessions (distributed cache) and the Data Protection key ring that encrypts them in one PostgreSQL database, with no volume (the first deploy on it signs every BFF session out once: key files of an earlier deploy are not imported; the application name is the same on every replica of a product and differs between products on one database), and a deployed host that skips it refuses to boot; brokers over the management API land here |
| service | Server | `AddOidcServer(configure)` and `AddDataProtectionRing(configure)` on the Module's builder; `MapOidcServerEndpoints()`; `Identity:Server` (issuer, sign-in path, lifetimes, keys, clients); `Identity:DataProtection` (ring certificates) | `ISigningKeySource` (the settings by default: inline PEM or file paths); `SigningCertificateGenerator` and the service's `keys generate` |
| providers | Providers | `Add{Provider}Authentication` × 17, `AddGoogleIdTokenAuthenticator`, `AddClaimNormalization` | `IGoogleIdTokenAuthenticator`; the normalized `wod:*` claim set (`NormalizedClaimTypeConstants`) |

### Form 1 services

| Slice (builder call) | Service |
|---|---|
| core | `UserAccountService`, `UserClaimsPrincipalFactory` |
| `AddArgon2Passwords` · `AddBreachedPasswordCheck` | `UserPasswordService`, `PasswordRulesValidator`, `BreachedPasswordValidator` |
| `AddPasswordChange` | `UserPasswordChangeService` |
| `AddUserTokens` | `UserTokenIssuer` |
| `AddEmailConfirmation` | `UserEmailService` |
| `AddSmtpEmail` | the SMTP `IEmailBroker` (`Identity:Email`) |
| `AddLockout` | `UserLockoutService` |
| `AddSecurityStampValidation` | `SecurityStampValidator` |
| `AddRoles` | `RoleService`, `UserRoleService` |
| `AddUserClaims` | `UserClaimService` |
| `AddExternalAccounts` | `ExternalAccountService` |
| `AddTwoFactor` | `UserTwoFactorService`, `UserTwoFactorMethodService` |
| `AddPhoneNumbers` | `UserPhoneService`, `PhoneNumberPolicy` |
| `AddPhoneSignIn` (+ `AddTelegramLinks`) | `UserPhoneSignInService`, `TelegramLinkService` |
| `AddAppNotices` | `AppNoticeService`, `IAppNoticeBroker` (`TelegramAppNoticeBroker`) |
| `AddOrganizations` | `OrganizationService`, `IMemberBroker` (`IdentityCoreMemberBroker`) |
| `AddRefreshTokens` | `RefreshTokenService` |
| `AddSessions` | `UserSessionService` |
| `AddSignInLog` | `SignInLogService` |
| `AddPasskeys` | `UserPasskeyService` |
| `AddOrganizations` | `OrganizationService` |
| `AddEmailSignIn` | `UserEmailSignInService` |
| `AddPersonalData` | `UserPersonalDataService` |
| `AddSignIn` | `SignInService` |
| `AddAccountEndpoints` + `MapUserAccountEndpoints()` | the account HTTP API below |

### Account HTTP API (Module)

Mounted by the host on a group such as `/account`; routes beyond the first ten appear only when their slice is
registered. Sign-in by phone maps apart, with `MapPhoneSignInEndpoints`.

| Slice | Routes |
|---|---|
| always | `POST sign-up` · `POST sign-in` · `POST refresh` · `POST sign-out` · `POST confirm-email` · `GET confirm-email` (deprecated) · `POST resend-confirmation-email` · `POST forgot-password` · `POST reset-password` · `GET manage/info` |
| password change | `POST manage/password/confirmation` · `POST manage/password` · `POST password/change` |
| phone sign-in | `POST phone-sign-in/send` · `POST phone-sign-in` |
| two-factor | `GET manage/2fa` · `POST manage/2fa/{authenticator,enable,disable,recovery-codes,preferred}` · `POST manage/2fa/methods/{method}/{send,enable}` · `POST sign-in/two-factor` |
| personal data | `GET manage/personal-data` · `POST manage/delete-account` |
| email sign-in | `POST email-sign-in/send` · `POST email-sign-in` |
| passkeys | `POST passkeys/sign-in/options` · `POST passkeys/sign-in` · `GET manage/passkeys` · `POST manage/passkeys/options` · `POST manage/passkeys` · `DELETE manage/passkeys/{id}` |
| sessions | `GET manage/sessions` · `DELETE manage/sessions/{id}` · `DELETE manage/sessions[?keepCurrent=true]` |

- Sign-in answers a bearer session (JWT through `ITokenIssuer`, plus a refresh token when registered) or, with
  `?useCookies=true`, a cookie carrying a new session's `sid` when sessions are registered; every sign-in route takes an
  optional `?clientId=` for the sign-in log; failures are problem details, translated when error translation is on.
- A password sign-in whose password matches but breaks the current rules answers `200` with `isPasswordChangeRequired` and
  a ticket instead of a session; the ticket opens the password change routes only.
- A host without `ITokenIssuer` (or refresh tokens) is cookie-only: bearer sign-in and `refresh` answer `400`
  (`BearerSignInUnsupported`) before any credential is checked.
- The confirmation and reset links `service/Identity.Api` emails carry the token in the fragment (`/confirm-email?userId=…#token=…`, `/reset-password?email=…#token=…`), so no server or proxy log sees it; the pages read the fragment first and also accept the old query form for links already sent (that page change ships with I5 P4, in the same image as these links). The page confirms with `POST confirm-email` and `{ userId, token }` in the JSON body; `GET confirm-email?userId&token` is deprecated (its token lands in service and proxy logs), kept for one release for older fe-identity clients, to be removed after the next deploy. A route whose principal is gone answers `401` with `identityCode` `AccountNotFound` for a session-less principal (a cookie with a `sid` gets the session check's plain `401`).
- `service/Identity.Api` hosts `AddUserAccounts` over its own PostgreSQL context with Argon2 passwords, the password
  change, sign-in, lockout, stamps, sessions, the sign-in log, organizations, SMTP email and phone sign-in, and maps the
  account API at `/api/account` for cookie sessions (the sign-in the OIDC authorize endpoint reads). It registers no
  `ITokenIssuer`: its tokens come from the OIDC server, so bearer sign-in answers `400` and the routes of unregistered
  slices are not served.

### Service account deletion

`DELETE /api/service/people/{personId}` accepts a person UUID. The route is enabled by `Identity:AccountDeletion:Audience` and
one entry per deletion client under `Identity:AccountDeletion:Clients:{deletionClientId}:ProductClientIds`, the sign-in
clients its product owns; a boot with an audience and no entry, an entry with a blank product client, or entries without an
audience refuses to start. Register each deletion client as a confidential client for client credentials with the dedicated
HTTPS resource as its audience and the `accounts.delete` scope. The route checks the issuer, the audience (it must be
`Identity:AccountDeletion:Audience`), the scope, and the exact client identity (a service token: the token's `sub` is its
`client_id`, with no `sid` or `act`); a client not listed under `Clients` answers `403`.

A deletion client reaches only its own product's people, so a leaked deletion secret erases no other product's person:

| # | The person | Answer |
|---|---|---|
| 1 | never authorized any of the caller's `ProductClientIds` | `404` problem, `identityCode` `PersonNotFound` (a missing person answers alike) |
| 2 | holds an organization role or a console permission (an instance role) | `409` problem, `identityCode` `PersonHoldsAccess` |
| 3 | also holds authorizations for clients outside the caller's product | the caller's authorizations and tokens are revoked, the person stays: `200` `{"erased":false}` |
| 4 | otherwise | the person's sessions end and the personal-data deletion service erases the account: `204` |

Authorizations of every status count, so a retry after a lost response meets the same answer: an erased person's retry is
`204` again, a kept person's is `200` again. Every call writes one `identity_sign_in_log` row: `method` `service_account_deletion`,
`client_id` the caller, `user_id` the person, `result` `erased`, `kept`, `not_found` or `blocked`, and `reason`
`other_products`, `not_product_person`, `organization_role` or `console_permission` where one applies; the rows stay for the log's retention.

### App notices

An app's message to one person through the instance's own Telegram bot, to the chat the person's confirmed phone is linked
to. Apps never talk to the bot. Groups and channels are out of scope.

| Form | Entry | Sends as |
|---|---|---|
| 1 | `AddAppNotices(o => o.LocalClientId = "desk")` on the identity builder; `IAppNoticeBroker` is `TelegramAppNoticeBroker` | `Identity:Notices:LocalClientId` |
| 2/3 | `services.AddIdentityAppNotices(new Uri("https://id.example/")).AddOAuth2ClientCredentials(o => { …; o.Resource = audience; })`; `IAppNoticeBroker` is `IdentityServiceNoticeBroker` | the token's `client_id` |
| tests | `FakeAppNoticeBroker` (`Testing`): `Link(sub)`, `Mute(sub)`, `FailNext(error)`, `Sent` | — |

```http
POST /api/identity/v1/notices
Authorization: Bearer <client-credentials token: aud = Identity:Notices:Audience, scope identity.notices.send>

{ "sub": "<person uuid>", "text": "<b>Fashion week</b> opens Monday", "buttons": [ { "text": "Open", "url": "https://…" } ],
  "idempotencyKey": "digest-42:<person uuid>", "culture": "uz-Latn" }
```

| Answer | Body | Broker reads | Caller records |
|---|---|---|---|
| `202` | `{ "data": { "id": "<ledger id>", "status": "sent" } }` | `Ok`, `Status` `sent`, `Id` | `sent` |
| `200` | `{ "data": { "id": null, "status": "muted" } }` | `Ok`, `Status` `muted` | `muted` |
| `404` | problem, `identityCode` `NoticeNotLinked`, `status` `not_linked` | `Ok`, `Status` `not_linked` | `not_linked` |
| `400` · `409` · `429` · `502` · `503` | problem, `identityCode` `NoticeInvalid` · `IdempotencyKeyReused` or `NoticeInProgress` · `NoticeRateLimited` · `NoticeRefused` (with `reason`) · `NoticeUnavailable`; `Retry-After` where a retry may pass | `Fail`, the code in `identityCode` metadata, the wait in `retryAfter` | `failed` |
| `401` · `403` | no token · a token without the scope, a person's token, or one acting for a person | `Fail`, `identityCode` `http_401` / `http_403` | `failed` |

- Setup at the instance: `Identity:Notices:Audience` names an `Identity:Server:Resources` entry listing
  `identity.notices.send`; each sending client gets `client_credentials`, that resource and the scope. No audience, no route.
  Resource scopes take `{service}.{action}` or `{service}.{area}.{action}`.
- Body rules: `sub` a uuid; `text` in Telegram's HTML subset (checked before sending), at most 4,096 characters as sent; at
  most 8 link buttons, each `https` or `http`, labels at most 64; no callback buttons of the app's own; `idempotencyKey`
  1–128 printable ASCII; `culture` at most 16 characters, for the bot's own words on the notice.
- One key sends at most once per app for `Identity:Notices:IdempotencyWindow` (7 days): a repeat answers the first
  outcome (`sent` with the same id, or `muted`), another body under it `409`. A `not_linked` or failed send gives the key
  back, so a retry may send. A send cut off before its outcome is recorded leaves the key pending for a minute; a retry
  after that sends again.
- Pace: `Identity:Notices:PermitLimit` per `Window` per app (600 a minute), then 25 notices a second for the bot and one a
  second per chat, waiting up to `MaxPaceWait` (5 s) for a turn, else `429`; Telegram's own `429` passes on. Per instance.
- Opt-out: each notice carries a mute button that mutes that app's notices for the person; `/stop` to the bot mutes every
  app's; a bare `/start` lifts the person's mutes. Codes and the bot's security notices never read a mute.
- An app notice stays in the chat (no cleanup) and replaces no earlier one; pressing its mute button drops its buttons, the
  links included. Deleting the account drops its keys, mutes and the notices' ledger rows.

### Organization members

A service's read of who belongs to an organization, in which role, and whether the instance's Telegram bot reaches them,
so it can address people by role at run time (WoD Events' digests, `role:member`). Built as the first operation of the
T4 `IMemberBroker`; the others wait.

| Form | Entry | Reads as |
|---|---|---|
| 1 | `AddOrganizations()` on the identity builder; `IMemberBroker` is `IdentityCoreMemberBroker` | the host |
| 2/3 | `services.AddIdentityMembers(new Uri("https://id.example/")).AddOAuth2ClientCredentials(o => { …; o.Resource = audience; o.Scope = "identity.members.read"; })`; `IMemberBroker` is `IdentityServiceMemberBroker` | the token's `client_id` |
| tests | `FakeMemberBroker` (`Testing`): `AddOrganization(id)`, `AddMember(id, sub, role, hasTelegramLink)`, `FailNext(error)`, `Asked` | — |

```http
GET /api/identity/v1/organizations/{organizationId}/members?role=editor
Authorization: Bearer <client-credentials token: aud = Identity:Members:Audience, scope identity.members.read>
```

| Answer | Body | Broker reads |
|---|---|---|
| `200` | `{ "data": [ { "sub": "<person uuid>", "role": "owner", "hasTelegramLink": true }, … ] }`, earliest joined first | `Ok`, the list |
| `400` | problem, `identityCode` `UnknownOrganizationRole`: `role` outside the catalog | `Fail`, the code in `identityCode` metadata |
| `404` | problem, `identityCode` `OrganizationNotFound`: no such organization, or a client bound to another (its token's `org_id`) | `Fail`, the code in `identityCode` metadata |
| `401` · `403` | no token · a token without the scope, a person's token, or one acting for a person | `Fail`, `identityCode` `http_401` / `http_403` |
| none | the instance cannot be reached | `Fail`, `identityCode` `MembersUnavailable` |

- Setup at the instance: `Identity:Members:Audience` names an `Identity:Server:Resources` entry listing
  `identity.members.read`; each reading client gets `client_credentials`, that resource and the scope. No audience, no
  route. The app notice resource may list both scopes and serve as both audiences.
- `role` is optional: a catalog role (`owner`, `admin`, `editor`, `viewer`, `billing`) in any case; none lists everyone.
- A member carries only `sub`, `role` and `hasTelegramLink` — no name, phone, email or chat. `hasTelegramLink` is the check
  an app notice makes (a confirmed phone linked to the bot's chat), so a member reading false answers a notice
  `not_linked`; a mute does not show.
- Not paged, as the management API's member list isn't.
- A token holds every scope its client is granted on the resource, whichever it asked for (service tokens), so a client
  granted both scopes reaches both routes with one token; asking for a scope the client lacks fails the token request.

## Forms map

| Form | Implementation today | Wire |
|---|---|---|
| 1 | Module services over the consumer's `DbContext` | in process |
| 2/3 | Client: OIDC sign-in against an instance; `IdentityServiceNoticeBroker`, `IdentityServiceMemberBroker` | OIDC (`/connect/authorize`, `/connect/token`, `/connect/userinfo`, `/connect/endsession`, discovery, JWKS) served by Server; `POST /api/identity/v1/notices`; `GET /api/identity/v1/organizations/{organizationId}/members` |
| fe | `@wod-sdk-beta/fe/auth` strategies in the fe sdk (default paths `/api/identity/*`); `fe-identity` holds the account client and the sign-in and password components the hosted pages render | the host's session routes |
