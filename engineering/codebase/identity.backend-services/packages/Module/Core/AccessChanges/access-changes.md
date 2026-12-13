# Access changes and the cookie principal cache

> What happens when a person's access changes, and how a cookie request gets its claims without rebuilding them.

## Handlers

`IAccessChangeHandler` hears every change of a person's access to an organization (a member added, re-roled or removed, an organization deleted, an account erased) after it is saved. The OIDC server registers one that signals the services holding tokens; the module registers `PrincipalCacheAccessChangeHandler`, which evicts the person's cached principal.

## The cookie principal

`CurrentAccessClaimsTransformation` rebuilds a sign-in cookie's roles, role claims, user claims and organization claims on each request, keeping only `sid` and `amr` from the cookie. Only the cookie is touched.

- the person is the user the request's session check already loaded (`RequestUser`, set from `UserSessionService.FindLiveWithUserAsync`), else one read of the store
- the answer is kept for the request: the authentication service transforms the handler's principal on every authenticate, and an input that is the principal or its answer returns the answer
- the request's abort token reaches the store and the cache

## The cache

Used only where the host registered an `ICacheRepository` (`AddHybridCaching()`); a library imposes none, and without one every request rebuilds as before.

| Part | Value |
|---|---|
| Key | `identity:principal:{userId:N}:{h}`, `h` = first 32 hex of SHA-256 over `SecurityStamp + "|" + ConcurrencyStamp` |
| Value | the claims as `CachedClaim(Type, Value, ValueType)` |
| Tags | `identity:access:user:{userId:N}` and `identity:access:role:{ROLE}` for each held role |
| Lifetime | 10 minutes in every tier, 1 minute in a host's own memory |

- the security stamp makes a sign-out everywhere a miss; the concurrency stamp changes on every update of the user row, so name and email claims are never stale; hashing keeps stamps out of a shared L2, and the cached claims leave the security stamp out: `Assemble` adds the stamp claim from the held user
- the tags are known only after the build, so a miss builds as a transient result and the entry is stored after with its tags (HybridCache takes tags up front)
- an eviction between a build and its store leaves that entry until it expires; the lifetime bounds it
- the organization permissions of a role come from `Identity:Organizations` options; a live change of them reaches cached principals within the lifetime

## What evicts

Each writer evicts after its save through `PrincipalCacheInvalidator`: a notification to the other hosts (`pg_notify`, at commit inside a transaction, at once outside), then this host's cache.

The invalidator is a required constructor parameter of every writer, and `AddUserAccounts` registers it. A host that composes the slices without `AddUserAccounts` cannot resolve a writer: the container throws naming `PrincipalCacheInvalidator` (at build with `ValidateOnBuild`), so an eviction is never skipped in silence.

| Writer | Tag |
|---|---|
| `UserRoleService` add and remove | the person |
| `UserClaimService` add, remove, replace | the person |
| `OrganizationService` create | the creator (it tells no handler) |
| `OrganizationService` add, re-role, remove, delete | the person, through `PrincipalCacheAccessChangeHandler` |
| `UserPersonalDataService.DeleteAsync` | the person |
| `RoleService` add and remove claim, delete | the role |
| `RoleService` rename | the old name's role |

A host that writes these tables behind the services calls the invalidator itself. Another replica hears the notification only where the host registered `AddPostgresCacheInvalidation()` on a database connection; without it that replica's entry ends within the one-minute local lifetime. `Identity.Api` registers `AddHybridCaching()` and `AddPostgresCacheInvalidation()` on the identity database.
