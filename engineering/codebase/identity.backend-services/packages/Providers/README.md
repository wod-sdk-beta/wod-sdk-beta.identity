# WoD.Sdk.Beta.Be.Identity.Providers

Upstream social sign-in, kept out of Auth and Module for its provider packages:

- one generic registration, `AddOAuthProvider<TOptions, THandler>`, the config-driven `AddUpstreamProviders` over
  `Identity:Providers:{Name}`, and the named wrappers for GitHub, Google, Microsoft and Apple; any other aspnet-contrib
  provider registers through the generic one with its own package
- the Google ID-token authenticator
- the browser sign-in endpoints over any provider: sign-in, me and sign-out (`MapOAuthSignInEndpoints`)
- the claim normalizer and `NormalizedClaimTypeConstants`

```bash
dotnet add package WoD.Sdk.Beta.Be.Identity.Providers --prerelease
```

Namespaces are unchanged from the be sdk: `WoD.Sdk.Beta.Be.Identity.{OAuth,Claims}`.
