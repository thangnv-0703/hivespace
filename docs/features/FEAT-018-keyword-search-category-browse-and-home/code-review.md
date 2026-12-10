# FEAT-018 Code Review

Status: Closed

## Rounds

| Round | Date | Range (base..head) | Mode | Findings | Fix commits |
| :-- | :-- | :-- | :-- | :-- | :-- |
| R1 | 2026-12-11 | 67e2127..7084239 | full | CR-1..CR-11 | e571304, e8c3507, c1d81b8, 9e8bd87 |
| R2 | 2026-12-11 | 7084239..9e8bd87 | delta | none | — |

## Findings

| ID | Axis | Sev | Location | Summary | Verdict | Reason / commit |
| :-- | :-- | :-- | :-- | :-- | :-- | :-- |
| CR-1 | correctness | medium | services/search-ai/src/search_ai/features/keyword_search/router.py:105 | The count and the page are two statements in one READ COMMITTED transaction, so an indexing commit between them makes `total` disagree with the items (wrong "Load more") | Fix | c1d81b8: `SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY` in `read()`. The race can't be reproduced reliably in a test; the 45 search-ai tests pass, including the timeout-503 one |
| CR-2 | correctness | low | services/search-ai/src/search_ai/features/indexing/category_tree.py:39 | A product whose category leaves the tree keeps its old `category_path` | Reject | Catalog refuses a reload that removes a stored category (FEAT-014 `category.removed`, BR-014-7), so a category never leaves the tree |
| CR-3 | correctness | low | web/apps/storefront/src/features/search/SearchResultsPage.vue:51 | A server `search.price_range_invalid` shows the generic error alert, not the *price range invalid* state | Reject | Unreachable from this client: `parseSearch` drops min > max from a link and `PriceFilter` refuses it before any request (ui-design: "only reachable if the client check is bypassed") |
| CR-4 | correctness | low | web/apps/storefront/src/features/search/searchQuery.ts:47 | `parseCategoryId` accepts at most 9 digits; the API and the proto accept any int32, so a 10-digit id shows "not found" | Fix | e571304 (failing test first in search-query.spec.ts) |
| CR-5 | correctness | low | services/search-ai/src/search_ai/features/keyword_search/router.py:155 | An empty category tree answers 503 forever | Reject | As designed: technical-design §3.2 "503 covers both a failed database and a tree that has not been loaded yet" |
| CR-6 | correctness | low | services/search-ai/src/search_ai/features/indexing/sync.py:33 | The start-up tree load retries every exception, including programming errors | Reject | Retry-on-anything is the intended resilience (TAC-018-5), and every failure is logged with its traceback |
| CR-7 | correctness | low | libs/go/eventbus/publisher.go:52 | An event larger than a batch blocks the outbox relay forever | Reject | Not reachable: StockChanged is a few hundred bytes against a 256 KB limit; no producer of this publisher sends large events |
| CR-8 | rules | low | services/search-ai/src/search_ai/features/indexing/products.py:38 | Prices are stored and filtered as bare amounts; the stored currency is the first variant's | Reject | One platform currency (FEAT-018 D-12); the API refuses any other filter currency. Multi-currency would be a design change, not a fix here |
| CR-9 | design | low | web/apps/storefront/src/features/search/api.ts:2 | Deeper sub-category levels call Catalog's generated client from the search feature, with a second client config; technical-design §5.5 routes them through `features/catalog`'s `index.ts` | Fix | e8c3507: the design text was wrong, not the code. Sheriff forbids feature-to-feature imports (`'feature:*': []`), so §5.5 and ui-design now describe what is built |
| CR-10 | design | low | contracts/proto/hivespace/catalog/v1/catalog.proto:16 | The streamed message is `ListCategoryTreeResponse`; technical-design §3.3 still names it `CategoryNode` | Fix | e8c3507: design text follows the contract (buf STANDARD lint, RPC_RESPONSE_STANDARD_NAME); no contract change |
| CR-11 | rules | low | web/apps/storefront/src/features/search/SearchResultsPage.vue:181 | The 260 px filter panel is a raw arbitrary value; design.md §7 forbids them, and there is no storefront panel token | Fix | Escalated, then approved by the user: 9e8bd87 adds `size.panel-stf` (260px) to tokens.json and design.md, regenerates theme.css, and uses it in the panel column |

## Notes

- **R2 (delta) was reviewed inline**, not with `/code-review` plus the subagent. The fix commits change about 20 lines of code: two in `router.py`, one bounded regex and its test in `searchQuery.ts`, and one token and its use for CR-11. Nothing new was found. This is a deviation from review-feature Phase 5.
- **Repo inconsistency seen (out of scope):** AGENTS.md says "Web: features import each other only through `index.ts`", but `web/apps/storefront/sheriff.config.ts` forbids feature-to-feature imports entirely. One of them should change.

- **CR-11 escalation (to ui-design / design.md), resolved in 9e8bd87:** design.md §4.7 and ui-design SCR-STF-002 specify the storefront filter panel as 260 px, but `tokens.json` has only `--size-sidebar-sel` (the seller-centre sidebar). Proposed change: add a storefront panel width token (for example `size.panel-stf` = 260px) to `docs/tokens.json`, `docs/design.md` and `web/packages/ui/src/theme.css`, then use `lg:grid-cols-[var(--size-panel-stf)_minmax(0,1fr)]`. Touches no AC; no behavioural effect.
