# development/

Repository-specific development guidance:

- [Frontend](frontend-guidelines.md): pnpm workspace, Vue app, verification, and host-copy commands.
- [Backend](backend-guidelines.md): .NET guidance.
- [Iterations](iteration-guide.md): planning and acceptance workflow.
- [Rules](rules.md): working rules for agents in this repo.

Rules: wod-ws/conventions/development/

## Repository

- created 2026-10-26 by the hub's `create-library` skill, from `wod-sdk-beta.domain-template`.
- GitHub settings: public; issues, wiki, projects and discussions off; workflow token read-only; the `main-guard`
  ruleset blocks deleting `main` and force-pushing to it.
- rollout state, run from the hub: `python3 -I scripts/release/library.py plan wod-sdk-beta.identity`
  (`wod-ws/scripts/release/library.py`).
- hand steps left: the nuget.org trusted-publishing policy for the mirror job, Wheelhouse registration, the instance's
  secrets, DNS. Nothing is left for the packages themselves: the NuGet family and `@wod-sdk-beta/fe-identity` publish to
  GitHub Packages with the workflow's `GITHUB_TOKEN` (the first fe-identity version creates the package), and restores read
  the org secret `WOD_PACKAGES_TOKEN`.
