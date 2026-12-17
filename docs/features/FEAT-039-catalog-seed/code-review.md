# FEAT-039 Code Review

Status: Open

## Rounds

| Round | Date | Range (base..head) | Mode | Findings | Fix commits |
| :-- | :-- | :-- | :-- | :-- | :-- |
| R1 | 2026-12-17 | 87d3b73..03ad49a | full | CR-1..CR-4 | — |

## Findings

| ID | Axis | Sev | Location | Summary | Verdict | Reason / commit |
| :-- | :-- | :-- | :-- | :-- | :-- | :-- |
| CR-1 | correctness | high | docs/features/FEAT-039-catalog-seed/tasks.md:96, seed-run.md | T10 is checked on "Run 2 (passed)", but run 2 did not start on empty databases: Postgres keeps `hivespace-postgres` (`WithDataVolume`, `ContainerLifetime.Persistent`, Infrastructure.cs:30-31). In that volume (created 05:06:50 UTC) all 990 products were created 05:08:42–05:09:01 and all 2,350 stock rows 05:08:42–05:13:06, which is run 1. Run 2 re-ran on them: products step 7.6 s instead of 26.3 s, last stock row 0.003 s | Fix | pending: reset the data, re-run `CatalogSeedFullSizeTests` on empty databases, record that run, check T10 only if it passes |
| CR-2 | correctness | medium | tests/system/HiveSpace.SystemTests/CatalogSeedFullSizeTests.cs:35 | The test says it "wants empty databases" but never checks: the stock wait counts all of `stock`, and the product count and planted-skip check also pass on an idempotent re-run, so a re-run on seeded databases passes and reports re-run numbers as a seed (how CR-1 happened) | Fix | 19428d9: the test now refuses to start when the dataset's products or any stock row are already there. On the seeded volume it failed in 79 ms with "The dataset's products are already seeded"; on reset data it got past the check |
| CR-3 | correctness | high | docs/features/FEAT-039-catalog-seed/seed-run.md:15 | seed-run.md explains run 1's 512 MB peak as the sampler reading a `dotnet run` host that compiled the project. The run's own log says otherwise: `seed-4-products` was started as `Cmd = services/catalog/src/Catalog.Api/bin/Debug/net10.0/Catalog.Api, Args = ["seed-products", …]` (Aspire.Hosting.Dotnet 17.0.1 builds in a separate coordinated build resource, then launches the built output). So 512 MB is the seed process's own peak on the only run that seeded, and TAC-039-3 (< 500 MB) was not met | Fix | Confirmed on reset data (empty volumes, 05:35 UTC): every product and stock row arrived, but the test failed with "seed-4-products peaked at 516 MB". A /proc sampler on the process whose command line is `…/Catalog.Api seed-products --source …` saw VmHWM 528,648 kB, its RSS rising from 98 MB to 516 MB over the step. TAC-039-3 stays as written; the fix is in the seed process |
| CR-4 | design | low | docs/features/FEAT-039-catalog-seed/tasks.md:106, :122 | T10 is checked but keeps its 2026-12-02 and 2026-12-06 "not done" notes, and T11 still says T10 was skipped with AC-039-1.2 and TAC-039-1 unverified | Fix | pending: update with the CR-1 re-run |

## Notes

- **Scope of R1.** The range is the branch diff (`git merge-base main HEAD`..HEAD): T10's reduced-size run, its doc amendments (feature-spec Q26, technical-design, tasks, a no-screens ui-design.md) and one comment in `CatalogSeedFullSizeTests.cs`. FEAT-039's production code (Identity and Catalog seed commands, handlers, readers, `Resources/Seed.cs`, `tools/datagen`, `check_seed_sample.py`) reached `main` in #19 (7eeecad, 2026-12-04) and #23 (cd93e96, 2026-12-07), before review-feature existed (2026-12-11), so it was never through this stage and is outside this round's range. The user may want a separate review of that code.
- **Reviewer 2 ran inline.** No subagent tool was available in this run, so the rules and design-conformance pass (review-guide reviewer 2) was done in this context, not in a fresh one. The range's only code change is a doc comment; the pass found CR-4. This is a deviation from review-feature Phase 2.
- CR-1 and CR-3 were checked against the sandbox's own `hivespace-postgres` volume and `.local/seed-1k/test.log` (run 1's log), not only against seed-run.md.
