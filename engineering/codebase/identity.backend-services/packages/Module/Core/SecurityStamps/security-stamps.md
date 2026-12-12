# Identity.Core.SecurityStamps

Revocation through the security stamp: a principal whose stamp claim differs from the stored user's is rejected.
Password, email and explicit rotations (`UserAccountService.RotateSecurityStampAsync`) end every session: cookies and
bearer tokens here, sign-in session rows (`../Sessions/sessions.md`) and the OIDC server's refresh chains.

## Quick start

```csharp
identity.AddSecurityStampValidation(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

services.AddCookieAuthentication();              // OnValidatePrincipal → RejectPrincipal + sign-out
services.AddJwtBearerAuthentication(o => …);     // OnTokenValidated → Fail
```

## Notes

- Hooks every cookie and bearer scheme through `PostConfigureAll`; existing event handlers still run first.
- Claim types come from `IdentityCoreOptions.Claims` (`UserIdClaimType`, `SecurityStampClaimType`).
- The stored stamp is cached per host for `ValidationInterval`; revocation reaches other hosts within that interval.
  Zero reads the user on every request.
- A stamp the cache holds passes without a read. One it does not hold (a new rotation, or an old cookie) is judged
  against one fresh read of the stored stamp, which refreshes the cache, so a cookie issued after any rotation (two-factor
  enabled, a passkey added) is accepted at once and an old one is refused. `Forget(userId)` drops the cached stamp so
  the old stamp is refused on this host at once.
- A principal without a user id (API key, guest) passes; one with an id but no stamp passes unless
  `IsStamplessPrincipalRejected` is set.
