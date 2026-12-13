# WoD.Sdk.Beta.Be.Identity.PasswordHashing.Argon2

> Argon2id password hasher — drops into ASP.NET Core Identity as `IPasswordHasher<TUser>`. Replaces PBKDF2.

OWASP 2024 baseline parameters: m=19MiB, t=4, p=1.

Each hash holds its 19 MiB while it runs, so one `PasswordHashGate` (a singleton per process) admits at most four at
once (`DefaultMaxConcurrentHashes`). A caller beyond the slots waits for one without holding a thread
(`await gate.EnterAsync(ct)`), at most 64 of them (`DefaultMaxQueuedHashes`), at most 5 s (`DefaultQueueTimeout`); a full
queue or a wait that runs out is refused with a `429` application error whose problem carries the `identityCode`
`PasswordChecksBusy` and `retryAfter` 5, so a burst of sign-ins neither runs a small container out of memory nor parks
pool threads. Size the container for four hashes beside the runtime; the limits are constants (`new PasswordHashGate(slots,
queued, timeout)` sets others in a test).

The hasher's own contract is synchronous, so it keeps a fallback over the same slots for a direct `IPasswordHasher` caller
(`UseArgon2PasswordHasher<TUser>` in a product's own ASP.NET Identity): it takes a slot and blocks its own thread up to the
timeout, with the same refusals. A flow that already holds a slot (`EnterAsync` marks it) is not asked for a second:
identity's password flows (`UserPasswordService`, the sign-in decoy) enter the gate asynchronously and then hash.
`new Argon2PasswordHasher<T>(maxConcurrentHashes, queueTimeout)` builds a gate of its own; `new Argon2PasswordHasher<T>(gate)`
shares one (DI does).

The decoy hash that an unknown identifier is verified against (`PasswordDecoy`) is made on a pool thread when the host has
started (`PasswordDecoyWarmup` awaits `PasswordDecoy.WarmAsync`), so the first such request pays one verification like a
known account. One lock order holds everywhere: a gate slot first, the decoy's lock second. The warm-up therefore takes a
slot like a request does (the hasher, seeing the held slot, asks for no second one), and cold-start requests that hold
every slot while they wait for the decoy cannot stall it until the queue timeout. A warm-up the gate refuses (a `429`) is
not remembered: the next unknown identifier makes the hash.

## Install

```
dotnet add package WoD.Sdk.Beta.Be.Identity.PasswordHashing.Argon2
```

## Usage

```csharp
builder.Services.AddIdentityCore<IdentityUserEntity>().AddEntityFrameworkStores<AppDb>();
builder.Services.UseArgon2PasswordHasher<IdentityUserEntity>();   // must run AFTER AddIdentityCore
```

## Hash format

```
$argon2id$v=19$m=19456,t=4,p=1$<base64-salt>$<base64-hash>
```

## See also

- [Konscious.Security.Cryptography](https://github.com/kmaragon/Konscious.Security.Cryptography)
- [OWASP password storage cheat sheet](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html)
