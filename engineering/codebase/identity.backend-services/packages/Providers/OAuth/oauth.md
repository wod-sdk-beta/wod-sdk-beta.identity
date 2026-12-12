# WoD.Sdk.Beta.Be.Identity.OAuth

> Provider-baseline standard. Every OAuth provider wrapper conforms to one shape, applies one baseline, and stamps the originating scheme so downstream claim normalization is provider-agnostic.

## One registration

`AddOAuthProvider<TOptions, THandler>(scheme, clientId, clientSecret, configure, scopes)` (`Upstream/`) is the only place that
applies the baseline; a provider is its options and handler types plus a default scheme:

```csharp
auth.AddOAuthProvider<GitHubAuthenticationOptions, GitHubAuthenticationHandler>("GitHub", clientId, clientSecret, configure, scopes);
```

- `clientId` / `clientSecret` guarded by `ArgumentException.ThrowIfNullOrWhiteSpace`; `auth` by `ArgumentNullException.ThrowIfNull`.
- The named wrappers (`AddGitHubAuthentication`, `AddGoogleAuthentication`, `AddMicrosoftAuthentication`) are one line over it and keep the old signature.
- Apple is the only departure: it carries required extras, `AddAppleAuthentication(auth, clientId, teamId, keyId, privateKeyPath, configure, scopes)`, and registers through its package's `AddApple`.
- `AddUpstreamProviders(configuration, section = "Identity:Providers")` registers each of GitHub, Google, Microsoft and Apple whose `{Name}:ClientId` is set (`ClientSecret`, `Scopes`; Apple `TeamId`, `KeyId`, `PrivateKeyPath`), and nothing else: an unset client id leaves the provider out, a set one without its other keys or under an unknown name refuses at startup, naming the key.
- Whether the instance itself offers upstream sign-in through the Module's external accounts is not decided here (batch I3); the instance host calls neither.

## Baseline contract (`OAuthBaseline`)

Applied inside `AddOAuthProvider`'s options delegate, operating on base `OAuthOptions`. Order is fixed:

```csharp
auth.Add{X}(o =>
{
    o.ClientId = clientId; o.ClientSecret = clientSecret;   // (or AppId/AppSecret)
    OAuthBaseline.ApplyBaseline(o, scopes);                 // 1. SaveTokens + merge scopes
    configure?.Invoke(o);                                   // 2. host customization
    OAuthBaseline.StampProvider(o);                         // 3. stamp LAST — uncroppable
});
```

1. **`SaveTokens = true`** — access/refresh tokens persisted into the auth properties.
2. **Scopes** — each passed scope merged into `o.Scope` (deduped; blank scopes skipped).
3. **Provider stamp** — `OnCreatingTicket` is wrapped *after* `configure` so the `wod:provider` claim runs after any host-supplied handler and **cannot be dropped**. The stamp chains the pre-existing handler, then adds `new Claim("wod:provider", context.Scheme.Name)` to `context.Identity`.

We do **not** add any `ClaimActions` / claim mapping here. Claim normalization is owned by the `Identity/Claims` leaf, which reads the `wod:provider` stamp via `NormalizedClaimTypeConstants.Provider` (`"wod:provider"`).

## Adding a provider

A provider a consumer uses registers through `AddOAuthProvider<TOptions, THandler>` with its own aspnet-contrib package. To ship it here, add a folder `packages/Providers/OAuth/{Provider}/` with one wrapper (and a `{provider}.md`), the package line in `Directory.Packages.props` § Providers and the Providers csproj, a row below, and a case in `UpstreamProviderExtensions`. Providers no consumer under the workspace used (Amazon, Discord, Facebook, GitLab, LinkedIn, Notion, Reddit, Slack, Spotify, Twitch, Twitter, Vkontakte, Yandex) were removed on 2026-12-12; git history keeps them.

## Providers

| Provider | Scheme | NuGet package | Default scopes | Quirk |
|---|---|---|---|---|
| GitHub | `GitHub` | `AspNet.Security.OAuth.GitHub` | — | `user:email` needed for verified email |
| Google | `Google` | `Microsoft.AspNetCore.Authentication.Google` | — | built-in `GoogleOptions` |
| Microsoft | `Microsoft` | `Microsoft.AspNetCore.Authentication.MicrosoftAccount` | — | tenant endpoints via `configure`; for full Entra/Graph use `Microsoft.Identity.Web` |
| Apple | `Apple` | `AspNet.Security.OAuth.Apple` | — | `.p8` private key; `form_post` response mode; extra `teamId`/`keyId`/`privateKeyPath` args |

## See also

- [`Endpoints/endpoints.md`](Endpoints/endpoints.md) — `MapOAuthSignInEndpoints`: sign-in, me and sign-out over any provider scheme.
- `Identity/Claims` — the normalized-claim contract; consumes the `wod:provider` stamp via `NormalizedClaimTypeConstants.Provider`.
- `Identity/Cookies` — pair `AddCookieAuthentication` with any provider for the sign-in cookie.
- Underlying libs: [aspnet-contrib OAuth providers](https://github.com/aspnet-contrib/AspNet.Security.OAuth.Providers).
