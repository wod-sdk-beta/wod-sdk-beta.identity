# scripts/

Release helpers `publish-packages.yml` calls; each runs from anywhere in the repository.

| Script | Does |
|---|---|
| `next-version.sh be\|fe` | prints the next version: `10.y.z-beta` from the newest `be-v*` tag; `0.0.z` from the higher of the newest `fe-v*` tag and the versions GitHub Packages holds (`npm view`, read with `WOD_PACKAGES_TOKEN`) |
| `test-next-version.sh` | tests the version logic in throwaway repositories (CI: the delivery workflow's release-scripts check) |
| `verify-release-packages.sh <dir> <version> <commit>` | one nupkg and snupkg per `packages/*` project: id, version, MIT, README, commit, assembly; be sdk floor = the `BackendSdkVersion` pin; family at one version |
| `verify-published-packages.sh <version>` | polls GitHub Packages (`gh api` versions, `GH_TOKEN`) until every id shows the version |
| `pack-smoke.sh <dir> <version>` | restores the packed family in a throwaway consumer and compiles both forms and the test kit |
| `unlist-packages.sh <version> \| <id>@<version> …` | unlists a family version, or the named versions, on nuget.org with the trusted-publishing key; skips any never published; the workflow's delete job runs it after deleting from GitHub Packages |

## Releases

| Artifact | Line | Tag | Workflow |
|---|---|---|---|
| NuGet family (GitHub Packages) | `10.y.z-beta` | `be-v{version}` | `publish-packages.yml`, job `be` |
| `@wod-sdk-beta/fe-identity` (GitHub Packages) | `0.0.z` | `fe-v{version}` | `publish-packages.yml`, job `fe` |
| `identity` image | `X.Y.Z` | `vX.Y.Z` | `publish-docker-image.yml` |

- A job runs only when its sources changed since its newest tag; the tag is pushed before the publish.
- Recovery after a failed publish: the failed run's tag burned its number and no source changed since, so `plan` skips
  `be`; dispatch `gh workflow run publish-packages.yml -f force=true` to release the next number from the current
  main. Never rerun the old run's job: a rerun uses that run's own workflow file.
- Mirror: GitHub Packages is the primary source and nuget.org holds the same version. Job `mirror` pushes the family
  to nuget.org after job `be` succeeded, by trusted publishing (`NuGet/login`, no stored token). A failed mirror re-runs
  its own job, never a new version. `gh workflow run publish-packages.yml -f mirror_version=<version>` plans, builds and
  publishes nothing: it downloads that existing version from GitHub Packages and mirrors it (without symbol packages).
- Delete: `gh workflow run publish-packages.yml -f unlist=10.0.3-beta` (the family) or `-f unlist='<id>@<version> …'`;
  it publishes nothing, deletes the named versions from GitHub Packages (it has no unlist) and then unlists them on
  nuget.org: a deleted version cannot be restored, and its number is burned.
- No release commit, no GitHub Release for `be-v` / `fe-v`; the notes are the commit log between tags.
- Arming, once per repo: the repository variable `PUBLISH_PACKAGES=true`; the `be` job pushes to GitHub Packages
  (`https://nuget.pkg.github.com/wod-sdk-beta/index.json`) with the workflow's `GITHUB_TOKEN`, so no policy or secret.
  The `mirror` job needs nuget.org's trusted-publishing policy for the family's ids and `publish-packages.yml`; until it
  exists the mirror fails with 403 and its job re-runs once it does.
  npm: the `fe` job publishes `@wod-sdk-beta/fe-identity` the same way (`packages: write`, the workflow's `GITHUB_TOKEN`, a
  temp `.npmrc` outside the workspace, `publishConfig.registry` and `repository` in package.json; no provenance, no trusted
  publisher, no first version by hand). The package moved from npmjs `@wod-beta/fe-identity` (`0.0.17`) on 2026-12-12; the
  line continues from the newest `fe-v*` tag.
- Restores in these jobs read `WOD_PACKAGES_TOKEN` (org secret, `read:packages`) through `NuGet.config` and `.npmrc`;
  locally export it from the keychain first (CLAUDE.md).
