# FEAT-011 Code Review

Status: Open

## Rounds

| Round | Date | Range (base..head) | Mode | Findings | Fix commits |
| :-- | :-- | :-- | :-- | :-- | :-- |
| R1 | 2026-12-15 | ba9b2e6..ae4516c | full | CR-1..CR-5 | |

## Findings

| ID | Axis | Sev | Location | Summary | Verdict | Reason / commit |
| :-- | :-- | :-- | :-- | :-- | :-- | :-- |
| CR-1 | correctness, design | medium | services/search-ai/src/search_ai/features/keyword_search/router.py:61 | `shopId` with `q` and `categoryId`, or with a malformed price, gives two details; TAC-011-3 asks for one `{shopId, search.shop_with_filter}` | Fix | failing cases added to `test_tac_011_3_a_shop_with_a_filter_is_one_search_shop_with_filter_detail` |
| CR-2 | correctness | low | services/identity/src/Identity.Api/Endpoints/ShopEndpoints.cs:39 | `Guid.TryParse` accepts the no-dash, braced and parenthesised forms, so Identity answers 200 where Search-AI answers 404 and the page shows a shop with a list that can never load | Fix | failing theory `A_real_shop_id_written_other_than_with_dashes_is_malformed_like_in_search` |
| CR-3 | correctness | high | scripts/auto-pipeline-claim.sh:33 | Claim replaces every PR label with `pipeline:running` | Reject | pre-existing, out of scope: on main (#72 and earlier), not in this feature's diff |
| CR-4 | correctness | high | scripts/guard_auto_pipeline.py:73 | `drop_redirections` hides a command substitution inside a quoted redirection target | Reject | pre-existing, out of scope: on main (#72), not in this feature's diff |
| CR-5 | correctness | low | .claude/skills/auto-pipeline/SKILL.md:32 | Open-PR listing reads only the first 100 PRs | Reject | pre-existing, out of scope: on main, not in this feature's diff |

## Notes

- R1 base: the local `main` was stale (`dd243b7`), so `/code-review` ran over `dd243b7..ae4516c`, which also held main's own commits merged into this branch. The feature's real range is `origin/main` (`ba9b2e6`)..`ae4516c`. CR-3..CR-5 came from that extra range; they are real enough to look at on main, but not this feature's to fix.
- R1 reviewer 2 (rules and design conformance) ran in the review-feature context itself: this unattended run had no tool to spawn a fresh subagent. It checked AGENTS.md boundary rules, dev-standards, repo-structure §4, technical-design §3–§5 and ui-design over the feature range and found nothing beyond CR-1 (also a TAC-011-3 design mismatch).
