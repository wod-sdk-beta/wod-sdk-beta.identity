# wod-sdk-beta.identity — Backend Development Guidelines

Defer to wod-ws/conventions/development/backend/ and the domain repo shape in
wod-ws/conventions/development/repo/structure/domain-structure.md. Repo deltas:

- `packages/*` are the NuGet family: packable, XML docs, warnings as errors, a `README.md` beside each csproj (all set
  by path in `Directory.Build.props`). `service/` and `tests/` are not packable.
- A new package is a `packages/{Layer}/WoD.Sdk.Beta.Be.Identity.{Layer}.csproj`; its id drops `.Two` (`WoD.…`), its
  namespaces root at `WoD.Sdk.Beta.Be.Identity`, and its row joins `engineering/architecture/package-registry.md`.
- The contract (`Abstractions`) holds no DI registration, options binding or I/O; a new broker member gets a
  conformance case in `packages/Testing` that every implementation passes.
- Store: the Module's `IdentityDbContext` over `Identity:Database`, PostgreSQL only (the service reads
  `DatabaseSettings:ConnectionString`, `DB_CONNECTION` wins). Tables carry the `identity_` prefix inside the `identity`
  schema, since a Form 1 consumer applies them beside its own. A schema change is a new
  `packages/Module/Migrations/Postgres/NNN-name/{Apply,Rollback}.sql` pair plus the model change;
  `Identity.Tests.Migrations` checks they agree. Never edit an applied pair.
- `dotnet test Identity.BackendServices.slnx` runs every tier; the backend build needs Node and pnpm for the pages, and
  the Integration, E2E and Migrations tiers need Docker: one PostgreSQL container per tier, a database per test host
  (`PostgresTestServer`), so tests stay isolated and parallel.
- Secrets and keys: never print a setting's value in a message or log; name the setting. Tests make throwaway
  certificates in memory or in temp files.
