# Identity.OidcServer

The OpenID Connect provider over the Form 1 module: one registration (`AddOidcServer`) on the builder
`AddUserAccounts` returns, one endpoint map (`MapOidcServerEndpoints`). OpenIddict 7.7.2 carries the protocol (D1, T1);
our code decides who signs in and what their tokens say. Slices I17–I18.

## Quick start

```csharp
services.AddUserAccounts().AddSignIn().AddSessions().AddOrganizations().AddAccountEndpoints()
    .AddOidcServer(server => server.SignInPath = "/sign-in");   // the host section Identity:Server applies last
services.AddCookieAuthentication();

app.UseAuthentication();
app.MapGroup("/api/account").MapUserAccountEndpoints();
app.MapOidcServerEndpoints();
```

```jsonc
"Identity": {
  "Server": {
    "Issuer": "https://identity.example.com/",   // required on a deployed boot; null derives it per request on a local run
    "SignInPath": "/sign-in",
    "AuthorizationCodeLifetime": "00:01:00",
    "AccessTokenLifetime": "00:10:00",
    "IdentityTokenLifetime": "00:05:00",
    "RefreshTokenLifetime": "12:00:00",           // absolute: rotation never extends it
    "ServiceTokenLifetime": "00:05:00",           // client credentials and token exchange; at most 10 minutes
    "StoreRetention": "14.00:00:00",              // how long used-up tokens and authorizations stay before the prune takes them
    "StorePruneInterval": "01:00:00",             // how often the prune runs; zero turns it off
    "Keys": { "Signing": [ "…" ], "Encryption": [ "…" ] },   // ../Keys/keys.md
    "Clients": [
      {
        "ClientId": "wheelhouse",
        "ClientSecret": "<from the vault>",
        "RedirectUris": [ "https://wheelhouse.example.com/signin-oidc" ],
        "PostSignOutRedirectUris": [ "https://wheelhouse.example.com/signout-callback-oidc" ],
        "Audience": "wheelhouse",                  // null uses the client id
        "PermissionNamespace": "wheelhouse"        // null carries every permission of the role
      }
    ],
    "Resources": []                                // see Service tokens
  }
}
```

## Endpoints

| Path | Served by | Does |
|---|---|---|
| `/.well-known/openid-configuration` · `/.well-known/jwks` | OpenIddict | discovery (code flow, S256, response modes `query` and `fragment`, the claims below) and the signing keys |
| `/connect/authorize` | pass-through | reads the cookie session; none, `prompt=login` or an exceeded `max_age` redirects to `SignInPath?returnUrl=…`, where the return URL trades `prompt` and `max_age` for `fresh_sign_in`, the request's instant sealed with Data Protection: back from the sign-in page, the request passes only for a session signed in after it (a missing or forged marker asks again). `prompt=none` answers `login_required`; ties the grant to the session's `sid` |
| `/connect/token` | pass-through | code and refresh grants re-check the person (exists, same stamp; a grant with no stamp is refused once the account has one) and the session behind the grant, and write fresh claims; a lockout does not end a grant. Client credentials and token exchange issue a service token (below) |
| `/connect/introspect` | OpenIddict, with `OidcLiveTokenCheckHandler` | RFC 7662 for a client with `CanIntrospect`, for an access token only: `active: false` for a refresh token, for an access token that names neither the asking client (as presenter) nor an audience it answers for (its `Audience` or a URI in its `Resources`), once the person is gone, their session ended, or their membership or role in the token's organization differs. A service that introspects names the resource it answers for in its client's `Resources` |
| `/connect/userinfo` | pass-through | the current profile and organization claims for the access token, while its session lives |
| `/connect/endsession` | pass-through | with a valid `id_token_hint`, ends the cookie and its session (when they are the hint's person) and revokes the grants under the hint's `sid` only, so the same person's other devices keep their sessions; a hint without `sid` (issued before sessions) revokes no grants; a `POST` from this origin (`Sec-Fetch-Site: same-origin`, or a matching `Origin`) ends the cookie and its session without a hint; anything else, such as a bare `GET` another site sends, ends nothing; every case returns to the validated `post_logout_redirect_uri` |

## Claims

`OidcClaimMapper` is the one place that writes a person's claims and sends each to its tokens.

| Claim | ID token | Access token | Source |
|---|---|---|---|
| `sub` | ✓ | ✓ | the user id |
| `sid` | ✓ | ✓ | the sign-in session the grant came from (`SessionClaimTypeConstants.SessionId`); set at authorization, kept by refreshes |
| `name` | with `profile` | with `profile` | the user name |
| `picture` | with `profile` | with `profile` | a versioned link to the person's kept picture; none without one |
| `email`, `email_verified` | with `email` | with `email` | the account |
| `amr` | ✓ | ✓ | how the session signed in (`pwd`, `hwk`, `otp`, `mfa`; `AuthenticationMethodConstants`), an array |
| `auth_time` | ✓ | — | when the session signed in: the session row's start, which a sliding reissue of the cookie never moves (the cookie's issue time on a host without sessions) |
| `org_id` | ✓ | ✓ | the active organization |
| `org_name`, `org_slug` | ✓ | ✓ | the active organization's name and slug |
| `org_role` | ✓ | ✓ | `{org}:{role}` in the active organization |
| `org_permission` | ✓ | ✓ | `{org}:{permission}` per permission of that role, kept to the client's namespace, an array |

- Discovery's `claims_supported` is `OidcClaimMapper.IssuedClaimTypes`: every claim the mapper writes, plus `act` from the
  service tokens; a claim added to the mapper reaches discovery through that one list.
- Response modes are `query` and `fragment`: `form_post` is removed, so discovery does not list it and an authorize request
  with `response_mode=form_post` fails `invalid_request`. The default content policy's `form-action 'self'` blocks the
  auto-posted form, and the BFF asks for query mode.
- Active organization: the one the grant already carries while the person still belongs to it, else the earliest
  membership (ties by organization id); a person without memberships gets no organization claims.
- The security stamp rides inside codes and refresh tokens only; a rotated stamp makes the next refresh fail
  `invalid_grant`, and so does a code or refresh token with no stamp once the account has one (`IsStampCurrent`; an
  account with no stamp keeps the pass). Userinfo and token exchange read access tokens, which never hold a stamp, so
  they require none.
- Userinfo answers neither `amr`, `auth_time` nor `sid`.

## Sessions

With the sessions slice (`AddSessions`, `../../Module/Core/Sessions/sessions.md`), every grant hangs off the sign-in
session that made it:

- the authorize endpoint creates an ad-hoc authorization whose `sid` property names the cookie's session, and the
  code, refresh and access tokens are issued under it; both tokens carry `sid`
- the token endpoint refuses a grant whose session ended (`invalid_grant`), userinfo a token whose session ended
  (`invalid_token`)
- revoking a session (the person's session list, the account API's sign-out, end-session, or a stamp rotation when next
  seen) runs `OidcSessionRevocationHandler`: it revokes that session's authorizations and every token under them, so
  its refresh chains end at once
- a grant without `sid` (issued before sessions, or by a host without the slice) passes the session check
- the handler finds a session's authorizations by `subject` and the indexed expression `((properties::jsonb) ->> 'sid')`
  (migration `015-oidc-authorization-session`), not by reading every grant the person ever had; end-session by `id_token_hint`
  revokes through the same handler (`RevokeAsync(subject, sessionIds)`), for the hint's `sid` alone

## Store pruning

OpenIddict keeps every token and authorization: each sign-in writes an authorization and each refresh a token. The periodic
job `identity-oidc-prune` (`OidcStorePruner`, first pass one minute after start, then every `StorePruneInterval`) removes the
used-up ones, those revoked, redeemed, expired or orphaned, once they are older than `StoreRetention`; a live token and a live
authorization stay. Every replica runs it and each pass is idempotent. Service tokens never enter the store
(`OidcServiceTokenEntryHandler`). The boot refuses a `StoreRetention` of zero or less.

## Health

`AddOidcServer` registers the `identity-keys` health check (tag `ready`, `ServerKeysHealthCheck`) over the server's signing and
encryption certificates and, when the host registers the ring (`AddDataProtectionRing`), the Data Protection ring's:

- Unhealthy when a role has no certificate valid now (the next restart then refuses to boot)
- Degraded when the certificate that lasts longest in a role ends within 30 days; add its successor before then
  ([keys](../Keys/keys.md))
- Healthy with ephemeral keys (a local run) and a ring that lists none
- the answer is kept for 5 minutes, so a probe that polls does not read the certificate files each time; the job
  `identity-keys-warning` runs the check once a day and logs a warning while the answer is not Healthy

The Module adds two Degraded-only checks (never Unhealthy, tag `ready`): `identity-email` while no SMTP relay is set
(`Identity:Email:Smtp:Host`, every email is skipped) and `identity-telegram` while a deployed bot in webhook mode could not
register its webhook (no public address, or Telegram refused). Neither reaches out; the second reads what the start's
registration found, and its answer never carries Telegram's error text.

## Service tokens

Spec, claims and refusals: [service tokens](../../../../../../product/features/service-tokens.md). `OidcServiceTokenGrants` serves both grants.

- A route that answers those tokens registers one policy with `AddServiceTokenRoute(section, scope, policy, extend?)`: it binds the section's `Audience`, adds the audience to the accepted ones, and builds the policy from `ServiceTokenRequirement(scope, audience)`, whose audience is required: the scope, the audience, a `client_id` the `sub` repeats, and neither `sid` nor `act` (never a person's token, nor one acting for a person). A section with no `Audience` makes a policy that admits no token. The token validation is registered once for every such route, without entry validation (service tokens get no token entry); `extend` adds the route's own requirements, and `ServiceTokenProblem.Of(status, detail, code)` is the one problem shape (`identityCode`). The instance's notices, members and account deletion routes, and a product's Identity-served route, use it.

- `Identity:Server:Resources` is the registry: a name, the URI that becomes the only `aud`, the `{service}.{action}` scopes (or `{service}.{area}.{action}`, such as `identity.notices.send`)
  and an optional permission namespace. OpenIddict validates `resource` and the client's permission; `aud` comes from here.
- A client names what it may do: `Grants`, `Resources` (as itself), `ExchangeResources` (for a person), `Scopes`, and
  optionally `OrganizationId`. Empty `Grants` means the code flow alone, as every client had before.
- `OidcClientSeeder` writes the grant, `rsrc:` and `scp:` permissions, and the `service_access` property the token endpoint
  reads to tell which grant reaches which resource.
- `OidcServiceTokenEntryHandler` keeps these tokens out of `identity_oidc_tokens`; they end with `ServiceTokenLifetime`.
- A client authenticates with `ClientSecret`, or with `JsonWebKeySet` instead (`private_key_jwt`, public keys only). The
  assertion's `aud` is the issuer and its `typ` is `client-authentication+jwt`, as OpenIddict 7 requires.
- A boot refuses a resource URI not written as `Uri.AbsoluteUri` (`https://files.example/`, with its slash), a scope that
  is not `{service}.{action}` or `{service}.{area}.{action}`, a client whose grants, resources and scopes disagree, and a lifetime above 10 minutes.

## Signals

Spec: [revocation signals](../../../../../../product/features/revocation-signals.md). `../Signals/`:

- `OidcSignalRelay` hears `ISessionRevocationHandler` and `IAccessChangeHandler` and puts `SessionEndedEvent` and
  `AccessChangedEvent` on the local bus, off the request, when a client or resource names a `SignalUrl`.
- `OidcSignalForwarder` carries each event to `IWebhookPublisher`; `OidcSignalSubscriptionRepository` reads the targets from
  this registry, one per URL.
- `OidcSignalSignatureIssuer` signs each delivery with the active token key: a `webhook+jwt` bound to the target URL and the
  hash of the body, under the `key-signed` scheme, so a receiver needs no shared secret.
- A signal URL needs a pinned `Issuer`. Lost after its retries, a signal is logged and dropped; a token's lifetime is the limit.

## Clients

- `Identity:Server:Clients` is seeded at startup by `OidcClientSeeder`: created when new, updated when changed, left
  alone when unchanged (a matching secret keeps its stored hash), and deleted with its grants when it leaves
  configuration. Clients registered another way are never touched.
- `Type: Web` (default) registers a confidential client. Configure one of `ClientSecret` and `JsonWebKeySet` (public keys
  only). Redirects use HTTPS, or HTTP on a loopback host. Secrets are stored as OpenIddict's hash.
- Rotating a `ClientSecret` without a break: the seeder keeps one more hash beside the current one. Rotation steps:
  1. Set `PreviousClientSecret` to the secret now in use and `ClientSecret` to the new one; deploy. The seeder stores the
     previous secret's hash in the application property `wod:previous_secret`, and the token endpoint accepts either secret.
  2. Move every app (each BFF, each replica of an app) onto the new secret.
  3. Remove `PreviousClientSecret` and deploy. The seeder drops the hash on that boot, and the old secret stops working.
  To roll back, swap the two values. The previous secret is stored and compared as a hash, never logged, and applies to a
  `Web` client with a `ClientSecret` (a `JsonWebKeySet` client rotates its keys instead); the boot refuses a
  `PreviousClientSecret` on a `Native` or key-set client, naming it. Replicas that start together seed one
  after the other: a pass runs in one transaction under a PostgreSQL advisory lock, so none races the create.
- `Type: Native` registers a public client. Omit both credential settings. Use an exact HTTPS redirect claimed by the
  app, or a reverse-domain private-use scheme with one slash, such as `com.example.app:/signin`
  ([RFC 8252](https://www.rfc-editor.org/rfc/rfc8252.html)). The same rules apply to post-sign-out redirects.
  Native clients cannot use service grants or introspection.
- First-party clients skip consent. Sign-in clients use the code flow with S256 PKCE, rotating refresh tokens, and
  their own access token audience; the audience defaults to the client id. The boot refuses a duplicate id, an invalid
  credential or callback, or a sign-in client without a redirect URI.

```json
{
  "ClientId": "example-native",
  "Type": "Native",
  "RedirectUris": ["com.example.app:/signin"]
}
```

## Notes

- Codes and refresh tokens are encrypted and stored (`identity_oidc_tokens`), so each redeems once; access tokens are
  unencrypted JWTs.
- OpenIddict stores token types as URNs (`OpenIddictConstants.TokenTypeIdentifiers`), such as
  `urn:ietf:params:oauth:token-type:refresh_token`.
- OpenIddict's `SetClaim(type, string, string)` takes an issuer, not a value type; typed values use the `long` and
  `bool` overloads.
- A request failing before its redirect URI is checked (no `code_challenge`, `plain`) gets its error in the response
  body, not a redirect.
