# FEAT-011 Code Review

Status: Closed

## Rounds

| Round | Date | Range (base..head) | Mode | Findings | Fix commits |
| :-- | :-- | :-- | :-- | :-- | :-- |
| R1 | 2026-12-15 | ba9b2e6..ae4516c | full | CR-1..CR-5 | f13a457, 6f71fdf |
| R2 | 2026-12-15 | ae4516c..6f71fdf | delta | CR-6..CR-9 | 1dd1132, cb47b03 |

## Findings

| ID | Axis | Sev | Location | Summary | Verdict | Reason / commit |
| :-- | :-- | :-- | :-- | :-- | :-- | :-- |
| CR-1 | correctness, design | medium | services/search-ai/src/search_ai/features/keyword_search/router.py:61 | `shopId` with `q` and `categoryId`, or with a malformed price, gives two details; TAC-011-3 asks for one `{shopId, search.shop_with_filter}` | Fix | f13a457 |
| CR-2 | correctness | low | services/identity/src/Identity.Api/Endpoints/ShopEndpoints.cs:39 | `Guid.TryParse` accepts the no-dash, braced and parenthesised forms, so Identity answers 200 where Search-AI answers 404 and the page shows a shop with a list that can never load | Fix | 6f71fdf |
| CR-3 | correctness | high | scripts/auto-pipeline-claim.sh:33 | Claim replaces every PR label with `pipeline:running` | Reject | pre-existing, out of scope: on main (#72 and earlier), not in this feature's diff |
| CR-4 | correctness | high | scripts/guard_auto_pipeline.py:73 | `drop_redirections` hides a command substitution inside a quoted redirection target | Reject | pre-existing, out of scope: on main (#72), not in this feature's diff |
| CR-5 | correctness | low | .claude/skills/auto-pipeline/SKILL.md:32 | Open-PR listing reads only the first 100 PRs | Reject | pre-existing, out of scope: on main, not in this feature's diff |
| CR-6 | correctness, design | medium | services/search-ai/src/search_ai/features/keyword_search/router.py:55 | CR-1's fix still adds a second detail next to `shop_with_filter` for a too-long `q`, a wrong `currency` or `sort=relevance` without `q` (TAC-011-3: one detail) | Fix | 1dd1132 |
| CR-7 | correctness | low | services/identity/src/Identity.Api/Endpoints/ShopEndpoints.cs:40 | `TryParseExact(..., "D")` trims surrounding whitespace, so `" <id>"` or `"<id>\n"` is still 200 in Identity and 404 in Search-AI | Fix | cb47b03 |
| CR-8 | correctness | low | services/search-ai/src/search_ai/features/keyword_search/router.py:59 | A blank `categoryId=`, `minPrice=` or `maxPrice=` next to `shopId` counts as a filter, a blank `q=` does not | Reject | a blank `categoryId`/`minPrice` is already a value elsewhere (404 / `search.price_invalid`) and only `q` is trimmed by design (FEAT-018); the storefront never sends a blank parameter (`undefined` is dropped) |
| CR-9 | correctness | low | services/search-ai/tests/integration/test_search.py:463 | The `{minPrice: 9, maxPrice: 1}` case passed before CR-1's fix, so it does not prove that fix | Reject | it is real TAC-011-3 coverage (a reversed range next to `shopId` must not become `search.price_range_invalid`), kept on purpose; the cases that do fail are added under CR-6 |

## Notes

- R1 base: the local `main` was stale (`dd243b7`), so `/code-review` ran over `dd243b7..ae4516c`, which also held main's own commits merged into this branch. The feature's real range is `origin/main` (`ba9b2e6`)..`ae4516c`. CR-3..CR-5 came from that extra range; they are real enough to look at on main, but not this feature's to fix.
- R1 reviewer 2 (rules and design conformance) ran in the review-feature context itself: this unattended run had no tool to spawn a fresh subagent. It checked AGENTS.md boundary rules, dev-standards, repo-structure §4, technical-design §3–§5 and ui-design over the feature range and found nothing beyond CR-1 (also a TAC-011-3 design mismatch).
- R2 (delta over the two R1 fix commits): `/code-review high`; reviewer 2 again in this context, nothing new. CR-6 and CR-7 show the R1 fixes were incomplete; both are fixed in this round's single fix pass, with no third review round (skill bound).
- After R2's fixes: Search-AI pytest (67), Identity integration (232) and unit (226) tests, and the full `tests/contract` run (306 scenarios) pass; ruff, mypy and lint-imports clean. The R2 fix commits were not reviewed a third time (skill bound); they touch only `router.py` `parse` and the `getShop` id check.
- Worth a look on main, outside this feature: CR-3 (claim script replaces all PR labels) and CR-4 (guard can miss a command substitution in a quoted redirection target).
