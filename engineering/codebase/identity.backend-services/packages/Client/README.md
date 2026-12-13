# WoD.Sdk.Beta.Be.Identity.Client

Forms 2 and 3 of Identity: a product signs in against a running Identity instance. Today it holds the BFF sign-in: an
API and its SPA on one origin sign people in by the OpenID Connect code flow with PKCE, keep the tokens server-side and
give the SPA session routes.

```bash
dotnet add package WoD.Sdk.Beta.Be.Identity.Client --prerelease
```

```csharp
builder.Services.AddIdentityBff();                      // Identity:Client — Authority, ClientId, ClientSecret, …

app.UseIdentityBff();                                   // authentication, the X-Csrf-Token check, authorization
app.MapIdentityBffEndpoints();                          // GET /api/identity/session · GET /api/identity/sign-in · POST /api/identity/sign-out
app.MapGroup("/api/orgs/{organizationId:guid}/desks")
    .RequireRouteOrganization()                         // 404 for another organization
    .RequirePermission("desk:edit");                    // 403 without org_permission desk:edit
```

- Settings: `Identity:Client` — `Authority`, `ClientId`, `ClientSecret`, `Scopes` (default `openid profile email phone
  offline_access`), `RoutePrefix` (`/api/identity`), `ApiPathPrefixes` (`/api`), `PostSignOutRedirectPath` (`/`),
  `SessionLifetime` (12 h, only while the instance names no end), `AccessTokenRefreshMargin` (1 min), `CookieName`,
  `Environment`, `SignalUrl` (none); code configuration wins.
- Session end: the BFF session ends with the instance's sign-in session, whose end each token response names
  (`refresh_token_expires_in`); a sliding instance session moves it, and the cookie is reissued to follow.
- Add the client at the instance with the redirect URI `{origin}/api/identity/callback` and the post-sign-out URI
  `{origin}/` (`Identity:Server:Clients:N:RedirectUris` and `PostSignOutRedirectUris`).
- The session routes sit under the API prefix: `session` and `sign-out` answer as API calls (`sign-out` needs
  `X-Csrf-Token`), while `sign-in` and `callback` redirect, as a browser navigates to them.
- The cookie carries only the session reference; the tokens and claims live in `IBffSessionRepository` (the
  distributed cache by default), keyed on the instance's `sid`, encrypted with Data Protection. Several instances
  share a distributed cache and a Data Protection key ring.
- Accepting tokens beside the session: `AddJwtBearerAuthentication` leaves the session cookie the default scheme, whichever
  registers first; an endpoint taking a token names `JwtBearerDefaults.AuthenticationScheme` in its policy.
- Calling another service for the person: `AddHttpClient("files").AddOAuth2TokenExchange(…)` takes its subject token from the
  session, with no bearer header needed ([service tokens](../../../../../product/features/service-tokens.md)).
- A sign-in callback that fails lands back at `returnUrl` with `signInError=callback_failed`; for 10 s after it the
  sign-in route and page redirects answer a 401 problem (`code` `SignInFailed`) instead of starting the sign-in again,
  so a misconfigured client ends at an error rather than in a redirect loop.

## App notices

```csharp
builder.Services.AddIdentityAppNotices(new Uri("https://id.example.com/"))     // IAppNoticeBroker over the instance
    .AddOAuth2ClientCredentials(o =>
    {
        o.TokenEndpoint = new Uri("https://id.example.com/connect/token");
        o.ClientId = "ocharo-events";                                            // granted identity.notices.send
        o.ClientSecret = secret;
        o.Resource = "https://id.example.com/api/identity/";                     // the instance's Identity:Notices:Audience
    });

var result = await notices.SendNoticeAsync(new AppNotice { Subject = sub, Text = "<b>…</b>", IdempotencyKey = key });
var status = result.Match(delivery => delivery.Status, _ => AppNoticeStatusConstants.Failed);   // sent | muted | not_linked | failed
```

- `IdentityServiceNoticeBroker` posts to `POST /api/identity/v1/notices`; `202` and `200` read the body's status, `404`
  `NoticeNotLinked` reads `not_linked`, anything else fails with the problem's `identityCode`, `reason` and `Retry-After`.
- The route, rules and pace: [contract](../../../../architecture/contract.md#app-notices).

## Organization members

```csharp
builder.Services.AddIdentityMembers(new Uri("https://id.example.com/"))         // IMemberBroker over the instance
    .AddOAuth2ClientCredentials(o =>
    {
        o.TokenEndpoint = new Uri("https://id.example.com/connect/token");
        o.ClientId = "ocharo-events";                                            // granted identity.members.read
        o.ClientSecret = secret;
        o.Resource = "https://id.example.com/api/identity/";                     // the instance's Identity:Members:Audience
        o.Scope = MemberConstants.Scope;
    });

var members = await broker.ListAsync(organizationId);                            // or ListAsync(organizationId, "editor")
// [{ Subject = "<uuid>", Role = "owner", HasTelegramLink = true }, …], earliest joined first
```

- `IdentityServiceMemberBroker` reads `GET /api/identity/v1/organizations/{organizationId}/members[?role=]`; `200` reads the
  body's `data`, anything else fails with the problem's `identityCode` (`OrganizationNotFound`, `UnknownOrganizationRole`,
  `http_{status}`), and no answer with `MembersUnavailable`.
- Its own typed client asks its own scope, so a client the instance has not granted `identity.members.read` yet loses only
  this call, not its app notices. The route and rules: [contract](../../../../architecture/contract.md#organization-members).

## Revocation signals

```jsonc
"Identity": { "Client": { "SignalUrl": "https://desk.example.com/api/identity/signal" } }   // the client's SignalUrl at the instance
```

- `SignalUrl` set maps `POST {RoutePrefix}/signal`, verified through the JWKS of `Authority` with `SignalUrl` as the only `aud` it
  adds; null maps no route. The route stays out of the antiforgery check: its signature is the check, and no browser sends it.
  Contract: [revocation signals](../../../../../product/features/revocation-signals.md).
- A session's end ends the BFF session under that `sid`. A changed access records a marker per person in `IDistributedCache`
  for `SessionLifetime`, since the session store has no index by person, and the person's next request refreshes first, once, so it
  carries fresh claims. Each request reads this one more cache key.
- A refresh the instance refuses still ends the session. A session with no refresh token keeps its tokens until they run out, since
  a role change signs nobody out.
- A refresh under way undoes neither signal: a session ended meanwhile stays ended, and a change heard meanwhile refreshes once more.
- A sign-in's claims date from before its code exchange, so a change heard during it refreshes too. A session's end heard during it finds
  no session yet; the first refresh, refused, ends it.
- Only `Authority`'s own signals reach a session: a `sid` or `sub` from another issuer the host trusts as a resource doesn't.
- `AddIdentityBff` registers the receiver and an in-memory event bus either way, because `SignalUrl` may come from configuration.
  A broker registers before it, or it is silently ignored ([signals](../Auth/Signals/signals.md#the-bus)).

## Deployed hosts: persist the sessions and the key ring

The defaults (`AddDistributedMemoryCache`, `AddDataProtection` with no key store) hold for a local run only: every
restart or deploy forgets the sessions and the keys, so every cookie, CSRF token and sign-in in flight stops working
and everyone signs in again. A deployed host registers both before `AddIdentityBff`:

```csharp
builder.Services.AddStackExchangeRedisCache(o => o.Configuration = redisConnection);   // or any shared IDistributedCache
builder.Services.AddDataProtection()
    .SetApplicationName("ocharo")                                                     // one name across instances
    .PersistKeysToDbContext<AppDbContext>();                                          // or PersistKeysToStackExchangeRedis, a volume
builder.Services.AddIdentityBff();
```

Or, with PostgreSQL for both the sessions and the ring, one call and one database, no volume:

```csharp
builder.Services.AddIdentityBffStore(connectionString, "ocharo");   // before AddIdentityBff
builder.Services.AddIdentityBff();
```

`AddIdentityBffStore` registers the be sdk PostgreSQL distributed cache, the Data Protection application name and the be sdk
PostgreSQL key store (`AddPostgresDistributedCache`, `AddPersistentDataProtection`, `AddPostgresDataProtectionKeys`), all on
`connectionString`. Their tables come from two be sdk migration sets, `distributed_cache` and `data_protection_keys`, so
run the host's migrate step on deploy. Every replica of the product shares the sessions and the ring, so a cookie signed in
on one works on another; for another ring store use the manual form above.

- A key file ring of an earlier deploy is not imported: the first deploy on this store signs every BFF session out once.
- The application name must be the same on every replica of one product, and differ between products that share a database: the
  key table and the cache table are shared whatever the name, and the name is what makes a cookie readable only by the hosts that
  carry it. A replica with another name answers a cookie from the others as signed out (it does not fail), so a typo in one
  replica's name looks like a sign-out on every request that lands on it.
- The ring is stored unencrypted in `data_protection.data_protection_keys`: restrict access to that table, or protect it at rest (`ProtectKeysWithCertificate`).
- Sessions are keyed by client id (`identity-bff:{ClientId}:session:{sid}`), so two BFF products on one shared cache keep their own
  sessions although the instance hands both the same `sid`; a deploy of this version signs everyone in again once.
- A boot that is not a local run (any environment but `Development`, or `DEPLOY_ENVIRONMENT` set) with either one still on its default refuses to start, naming `AddIdentityBffStore`; set
  `Identity:Client:AllowSingleInstanceBffStore` to `true` to say the host runs one replica, and it boots with a warning for each (a restart still
  signs everyone out).
- API requests answer 401, 403 and 404 RFC 7807 problems with a `code`; page requests are redirected to sign in.

Namespaces: `WoD.Sdk.Beta.Be.Identity.Bff`, `WoD.Sdk.Beta.Be.Identity.Notices`.
