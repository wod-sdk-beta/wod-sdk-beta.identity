# research/

*Last updated: 2026-11-02*

> Identity's technical research: spikes, comparisons, vendor evaluations; one doc per investigation, an analysis
> batch with its decision queue in `{slug}-analysis-{yyyy-mm}/`.

| Folder | Holds |
|---|---|
| [identity-analysis-2026-10/](identity-analysis-2026-10/identity-analysis-2026-10.md) | the pre-build analysis: integrations, benchmark, code and consumers, integration modes, hosting and security, library architecture, schema (T1–T4, T6, T7, T10) and the decision queue |
| [ocharo-shortlist-2026-10/](ocharo-shortlist-2026-10/ocharo-shortlist-2026-10.md) | the Ocharo slice: the minimum Identity must build for Desk to sign in through Ocharo's instance, every gap against today's code, cut candidates, external gates, Desk swap notes and the decision points |
| [sign-in-config-2026-10/](sign-in-config-2026-10/sign-in-config-2026-10.md) | sign-in configuration: methods and policies from settings, reactions when settings change under existing accounts, where settings live, the role catalog, console sign-in through Wheelhouse, the declaration and the kit, boolean names, and points C1–C8 |
| [bug-sweep-2026-11/](bug-sweep-2026-11/bug-sweep-2026-11.md) | the read-only sweep before Ocharo's end-to-end sign-in: 19 findings and the local test's 20th, each with its outcome |
| `identity/` | the slice log I1–I22 and the architecture notes, moved from the be sdk |

- T5 (SDK split), T8 (domain repo template) and T9 (release automation) stay in the hub:
  `wod-ws/ideas/identity-analysis-2026-10/`.
