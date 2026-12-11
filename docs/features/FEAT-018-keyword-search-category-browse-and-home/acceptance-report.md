# Acceptance Report: FEAT-018 — Keyword search, category browse and home

> Current verdict: **Accepted** (re-verification 2026-12-11, below). The first verdict, Rework, is kept after it.

## Re-verification — 2026-12-11: Accepted

> Repo state audited: dc49d04 · Standard: unchanged from the first run (feature-spec.md and technical-design.md §6 have not changed since 0f4bb13)

**Verdict summary.** Accepted. dc49d04 fixes the one Rework finding (ruff E501 at `router.py:109`). It splits the comment over two lines, and the diff since 3fd8ee6 touches no other line. I re-ran the gate that was red, plus the rest of Search-AI's checks, and all of them passed. Every criterion's audit and result from the first run still stands. The RTM Test ref is now written.

**What changed.** `git diff 3fd8ee6..dc49d04`: one file, `services/search-ai/src/search_ai/features/keyword_search/router.py`, where one comment line became two. No code, test, contract or config changed.

**Execution** (`services/search-ai`, cold, `-p no:cacheprovider`):

| Check | Command | Result |
| :-- | :-- | :-- |
| Lint (the CI gate that was red) | `uv run ruff check src tests` | All checks passed |
| Format | `uv run ruff format --check src tests` | 30 files already formatted |
| Types | `uv run mypy` | no issues in 23 source files |
| Import boundaries | `uv run lint-imports` | 2 contracts kept |
| Tests | `uv run pytest` | 46 passed, including the three corrected tests |

**Not re-run, and why.** The .NET, Go, web, contract, system and E2E suites have none of their inputs changed by dc49d04. A comment can't change any behaviour they observe, so their results from the first run (below) still apply to this state.

**Findings.** Rework: none, since finding 1 is fixed. Design defect: none. The minor findings from the first run are unchanged and remain open. None of them blocks acceptance.

**RTM.** I appended `features/FEAT-018-keyword-search-category-browse-and-home/acceptance-report.md` to the Test ref column:
- **Full:** FR-SRCH-001, 002, 003, 004, 005, 006, 007, 008, 009, 012, and FR-CAT-018.
- **With `(partial)`:**
  - FR-SRCH-010: images come with FEAT-036, ratings with FEAT-033.
  - FR-SRCH-011: natural-language search comes with FEAT-019.
  - FR-CAT-021: joins FEAT-014's own partial.
  - FR-LOC-007: category names only. Its Plan ref still lacks FEAT-018 (design §8's plan correction). That is not mine to write, since this skill writes only the Test ref column.

---

## First verification — 2026-12-11: Rework

> Verdict: Rework · Date: 2026-12-11
> Standard: feature-spec.md (Agreed 2026-12-07, amended Q18) and technical-design.md §6 @ 0f4bb13 · Sources: srs.md (0.26), use-cases.md (UC-007), rtm.md
> Repo state audited: 0f4bb13, plus test corrections ff077fe, 6750888, 4accb05, 70c5efa

## Verdict summary
Rework, for a single finding. Every business and technical criterion now has a faithful test, and that test passed in this run. Three weak tests were corrected and each one was seen to fail against broken code. The decisive finding is a red CI gate: `ruff check` fails on `services/search-ai/src/search_ai/features/keyword_search/router.py:109`, a 120-character comment added by the CR-1 fix (c1d81b8). CI's `python.yml` runs this check, so the branch cannot pass CI as it stands. The fix is one line of production code, which this skill may not touch, so the feature goes back to feature-implementation. After that fix, a re-run of `ruff check src tests` plus the Search-AI suite is enough to re-verify. No design defect was found, and the RTM was not written.

## Audit table
Key: **Py** = `services/search-ai/tests/integration` (Testcontainers Postgres); **Contract** = `contracts/features/search-ai/*.feature`; **Web** = `web/apps/storefront/src/__tests__/search-screens.spec.ts` / `search-query.spec.ts`; **E2E** = `tests/e2e/features/browse-and-search.feature` (desktop and 360 px); **Go** = `services/inventory/internal/store/postgres`; **GW** = `gateway/tests/Gateway.Tests/RoutingTests.cs`.

| AC | Encodes | Test(s) | Audit | Observed |
| :- | :------ | :------ | :---- | :------- |
| AC-018-1.1 | FR-SRCH-012, FR-SRCH-011, UC-007 alt 1b | Contract (newest 20), Web, E2E (anonymous home), GW (anonymous route) | faithful | green |
| AC-018-1.2 | FR-CAT-021 | Contract (imageUrl / null), Web (image, placeholder, image error) | faithful | green |
| AC-018-1.3 | FR-LOC-007 | Web (en), skeleton E2E (vi/en tiles), App.spec | faithful | green |
| AC-018-1.4 | FR-SRCH-012, FR-SRCH-008 | Py (45 → 20/20/5, total), Web (Load more, no repeats), E2E | faithful | green |
| AC-018-1.5 | FR-SRCH-012 | Contract (empty index), Web | faithful | green |
| AC-018-1.6 | BR-018-13 | Web (scroll and focus), E2E (focus) | faithful | green |
| AC-018-1.7 | FR-SRCH-003 | Web (tile href), E2E (tile → browse) | faithful | green |
| AC-018-2.1 | FR-SRCH-001, UC-007 main | Py, Contract | faithful | green |
| AC-018-2.2 | FR-SRCH-001 | Py (`SAPPHIRE` in description only) | faithful | green |
| AC-018-2.3 | FR-SRCH-002, UC-007 alt 1a | Py, Contract, E2E | faithful | green |
| AC-018-2.4 | FR-SRCH-001, BR-018-2 | Py (route, after `inactive`) | faithful | green |
| AC-018-2.5 | FR-SRCH-006 | Py (title above description; `newest` overrides) | faithful | green |
| AC-018-2.6 | FR-SRCH-008 | Py, Web, E2E (22 → 20 + 2) | faithful | green |
| AC-018-2.7 | BR-018-9 | Web (header box and `keywordLocation`), Contract (`q=%20%20`) | faithful | green |
| AC-018-2.8 | FR-SRCH-004 (reworded), BR-018-7 | Web, Contract (`search.category_with_query`) | faithful | green |
| AC-018-3.1 | FR-SRCH-003, BR-018-4 | Py (grandchild included) | faithful | green |
| AC-018-3.2 | FR-SRCH-006, BR-018-5 | Py, Contract (relevance refused), Web (no relevance option) | faithful | green |
| AC-018-3.3 | UC-007 main 3 | Contract (path), Web (crumbs and links), E2E (breadcrumb press) | faithful | green |
| AC-018-3.4 | FR-SRCH-004 | Contract (children, isLeaf), Web (chips), E2E | faithful | green |
| AC-018-3.5 | FR-SRCH-004, BR-018-18 | Web (lazy expand, retry, leaf has no panel), E2E | faithful | green |
| AC-018-3.6 | FR-SRCH-004, BR-018-7 | Web, **corrected** (deeper level added), E2E (desktop deeper level) | was weak → corrected | green |
| AC-018-3.7 | EIR-UI-003, BR-018-18 | E2E at 360 px (chips, Filters panel, leaf has no button); Web (panel behaviour) | faithful | green |
| AC-018-3.8 | FR-SRCH-009 | Contract (empty category), Web | faithful | green |
| AC-018-4.1..4.3 | removed (Q14, Q16) | — | n/a | — |
| AC-018-4.4 | FR-SRCH-005, BR-018-8 | Py, Contract | faithful | green |
| AC-018-4.5 | FR-SRCH-005 | Py (all above; straddling range) | faithful | green |
| AC-018-4.6 | BR-018-9 | Contract (`search.price_range_invalid`), Py, Web (message, no request, results kept) | faithful | green |
| AC-018-4.7 | FR-SRCH-006 | Py (each order and the `product_id` tiebreak), E2E (price desc) | faithful | green |
| AC-018-4.8 | FR-SRCH-007 | Py (keyword and category, each with price and sort) | faithful | green |
| AC-018-5.1 | FR-SRCH-010 (partial), BR-018-11 | Contract, Web, E2E | faithful | green |
| AC-018-5.2 | FR-SRCH-010, FR-CUR | Contract, Web (range and single, VND) | faithful | green |
| AC-018-5.3 | BR-018-10 | Py (same place), Go (retire/zero → available 0), Web (badge) | faithful | green |
| AC-018-5.4 | UC-007 → UC-009 | Web (href), E2E (opens the product page) | faithful | green |
| AC-018-6.1 | FR-SRCH-009, UC-007 exc 2a | Web, E2E | faithful | green |
| AC-018-6.2 | BR-018-12 | Web (`searchQuery` round-trip, no page), E2E (back and reload keep state) | faithful | green |
| AC-018-7.1 | FR-CAT-018 | E2E (create, rename, deactivate, reactivate, each ≤ 60 s) | faithful | green |
| AC-018-8.1 | BR-018-16 | Web (one line, overflow hidden), App.spec (in the shell), E2E (height, no horizontal scroll) | faithful | green |
| AC-018-8.2 | BR-018-16 | Web (narrower → fewer), E2E at 360 px | faithful | green |
| AC-018-8.3 | FR-SRCH-003 | Web | faithful | green |
| AC-018-8.4 | BR-018-17 | Py (route), Contract | faithful | green |
| AC-018-8.5 | BR-018-17 | Py (route, equal counts keep file order) | faithful | green |
| AC-018-8.6 | BR-018-17 | Py, Contract (last and browses empty) | faithful | green |
| AC-018-8.7 | BR-018-17, FR-CAT-018 | Py, **corrected** (through the route) | was weak → corrected | green |
| TAC-018-1 | NFR-PERF-002 | measured (see Direct verification) | — | pass (indicative) |
| TAC-018-2 | ADR-0002, dev-standards §7 | Catalog `ProductCreateTests`/`ProductManageTests` (createdAt), Go `TestTac0182*`, `publisher_test.go` | faithful | green |
| TAC-018-3 | NFR-REL-005 | Py `test_tac_018_3_*` (duplicate, stale versions, active-after-inactive) | faithful | green |
| TAC-018-4 | FR-CAT-018 | E2E (same as AC-018-7.1) | faithful | green |
| TAC-018-5 | NFR-REL-008 | Web (image error), Py `test_sync.py`, **corrected** (app lifespan and routes) | was weak → corrected | green |
| TAC-018-6 | ADR-0019 | GW (`Tac_018_6_*`), Catalog `CatalogGrpcTests` | faithful | green |
| TAC-018-7 | dev-standards §5, §6 | Py (one detail code per field, VND default) | faithful | green |

**Standard vs sources.** Every FR in the trace has at least one criterion: FR-SRCH-001..012, FR-CAT-018, FR-CAT-021 and FR-LOC-007. UC-007's main flow (1–4), alternates 1a and 1b, and exception 2a are all represented, and NFR-PERF-002 is TAC-018-1. Three FRs are only partly delivered here:
- FR-SRCH-010: image and rating summary are placeholders until FEAT-036 and FEAT-033 (BR-018-11).
- FR-SRCH-011: natural-language search is FEAT-019.
- FR-LOC-007: this feature covers category names only.

No criterion misencodes its FR. BR-018-18 (a leaf category has no price filter) narrows how the filter is offered, not FR-SRCH-005 itself, since a price carried in the link still applies. The user signed off on it in Q18.

## Corrected tests
- **AC-018-8.7** (ff077fe). `test_indexing.py` checked the top-category order with its own copy of the route's SQL, so a broken query in the route would not fail it. It was replaced by a test in `test_search.py` that reads `GET /v1/search/categories/top` after create, deactivate and reactivate events. It went red when the route's `ORDER BY` lost the product count.
- **TAC-018-5** (6750888, line-length fix 70c5efa). The test drove only `sync.run` and read the table, which leaves "Search-AI still starts" and "keyword search works" unproven. A new test enters the app's own lifespan with Catalog's gRPC down, finds a product through `/v1/search`, sees `/v1/search/categories/top` answer 503, then answer 200 with the tree once a Catalog server starts. It went red when the lifespan awaited the tree load instead of running it in the background.
- **AC-018-3.6** (4accb05). The criterion says "at any level", but only a first-level link was pressed. The added case expands a child and presses the deeper link, expecting `/categories/1111` with price and sort kept. It went red when nested levels stopped receiving the link builder, while the old case stayed green.

Every mutation was reverted with `git checkout`, and no production file changed.

**Test-diff review** (a70ab47~1..0f4bb13). I found no new skips or `.only`, no widened tolerances, and no behaviour under test newly mocked. The removed or changed lines all have a declared reason:
- `tests/unit/test_ping.py` was deleted along with the ping route (design §3.6).
- `skeleton.spec.ts` compares the category set instead of the order, because BR-018-17 now orders by product count.
- `App.spec.ts` moved from `category` to the strip.
- Inventory's migration test now migrates to version 2 instead of one step down, because 0004 is newer.

The `pyproject.toml` import-linter contract was widened (adds `grpc` and `hivespace` as forbidden outside providers), not loosened. No coverage threshold is configured or changed.

## Independent execution
| Suite | Command | Result |
| :-- | :-- | :-- |
| .NET solution | `dotnet build HiveSpace.slnx && dotnet test --solution HiveSpace.slnx` | 0 build warnings; 1,004 passed. The 13 `tests/system` tests failed when Aspire's orchestrator dependency check timed out while every test assembly ran at once (environment, not an assertion). |
| System, alone | `dotnet test --project tests/system/HiveSpace.SystemTests` | Run 1: 11 passed, 1 skipped, 1 failed (`CatalogSeedFlowTests`, pre-existing flake, see Minor). Run 2: 12 passed, 1 skipped. |
| Go | `go test -count=1 -short ./libs/go/... ./services/inventory/... ./services/cart/...` | 97 passed (the first run was partly cached, so it was re-run with `-count=1`) |
| Go with Postgres | `TESTCONTAINERS_RYUK_DISABLED=true go test -count=1 -v ./services/inventory/internal/store/postgres/ ./libs/go/eventbus/` | All passed, including the 8 `TestTac0182*`, `TestAClaimedEventIsSkippedByAnotherRelay` and the 0004 migration down/up |
| Search-AI | `uv run pytest`, `mypy`, `lint-imports` | Head 0f4bb13: 45 passed, mypy clean, 2 contracts kept. After corrections: 46 passed. |
| Search-AI ruff (CI `python.yml`) | `uv run ruff check src tests` | **1 error: E501 at `router.py:109`** (production). `ruff format --check`: clean. |
| Web | `pnpm install && pnpm turbo run lint typecheck test build --force` | 13/13 tasks, 0 cached. After corrections, storefront vitest: 170 passed. |
| Contract | `tests/contract` `pnpm test` | Run 1: 275/276 (an Identity code-sign-in timing check failed at 300.004 s, pre-existing flake). Run 2: 276/276, search-ai scenarios included. |
| E2E | `tests/e2e` `pnpm test`; nothing answered on :5080, so Playwright started and stopped a fresh AppHost | 31 passed, 1 skipped (pre-existing mobile skip). `browse-and-search.feature` passed on desktop (1.2 min) and at 360 px (41.8 s). |

**Migrations.** Search-AI `0001_read_model` was applied up, down and up again on a fresh Testcontainers database (`test_schema.py`), and Inventory `0004_stock_version` likewise (`TestStockVersionMigrationAppliesDownAndUp`). The AppHost used its existing persistent containers.

## Direct verification
- **TAC-018-1 / NFR-PERF-002 (indicative).** Setup: 10,000 Active products indexed through the real consumers into a throwaway Postgres, with Search-AI under uvicorn. Load: 20 concurrent users for 60 s after a warm-up, mixing keyword, browse, price-filtered and sorted searches. Result: 16,185 requests, 0 errors, **p50 70 ms, p95 107 ms, p99 132 ms** (limit: p95 ≤ 500 ms). Caveats: one Windows machine; the service was called directly, not through the gateway; the throwaway database and server were removed afterwards. The implementer's figure through the gateway (p95 156 ms, tasks.md) agrees.
- **FR-CAT-018 (60 s freshness):** observed in the E2E journey. Create, rename, deactivate and reactivate each reached `GET /v1/search` inside the 60 s poll, on both viewports.
- **Contracts:** the route shapes match design §3.1–§3.2 as amended. The contract scenarios assert `PageMeta`, `category.path`/`children` with `isLeaf`, and the error codes. The proto message name follows the CR-10 amendment.
- **Screens:** loading, error, empty, leaf and phone states are checked by the web and E2E tests. I did not do a separate visual spot-check.
- **Written rules:** Search-AI follows `docs/repo-structure.md` §4.4 (`features/keyword_search`, `features/indexing`, `providers/catalog`, `db/`, `migrations/`). import-linter, Sheriff (web lint) and the .NET architecture tests pass. dev-standards' Python lint gate does not pass (Rework finding below).

**Pending (CI-only, not run here):** `golangci-lint` (depguard), `buf lint` / `buf breaking` / `buf generate` diff, Spectral on `search-ai.yaml`.

## Findings
**Rework**
1. **Python lint gate red.** `services/search-ai/src/search_ai/features/keyword_search/router.py:109`: the comment line is 120 characters against ruff's 110 (E501). It was added in c1d81b8 (CR-1 fix, after T13's clean lint). CI runs `uv run ruff check src tests` in `.github/workflows/python.yml`, so this branch fails CI. Fix: wrap the comment. Re-verify with `uv run ruff check src tests` and `uv run pytest` in `services/search-ai`.

**Design defect:** none.

**Minor**
- Contract scenario tags don't match their FRs. The `top-categories.feature` scenarios are tagged `@FR-SRCH-004` (they encode BR-018-17 and FR-CAT-021). "A result shows its title, price range and shop" is tagged `@FR-SRCH-007` (FR-SRCH-010). "A category cannot be sorted by relevance" is tagged `@FR-SRCH-008` (FR-SRCH-006).
- Search-AI's `/health` and `/ready` lost their only test when `test_ping.py` was deleted.
- Plain `uvicorn search_ai.main:app` on Windows answers every search with 503: psycopg's async mode cannot use the ProactorEventLoop. The contract runner passes `--loop asyncio:SelectorEventLoop`, and the AppHost-run service worked in E2E, so the shipped paths are fine. Running the service by hand on Windows is not, and the README does not say so.
- Pre-existing flakes, outside FEAT-018's code:
  - `CatalogSeedFlowTests.ProductTemplate` reads the category and the attributes with two `LIMIT 1` queries that have no `ORDER BY`, so they can come from different products (`catalog.attribute_required`).
  - Identity contract `code-sign-in.steps.ts:83` requires `expiresIn <= 300` against the client clock and saw 300.004 s.
  - The full-solution .NET run starts the system tests' AppHost while other assemblies run, and Aspire's orchestrator check timed out.
- Design §6 maps AC-018-3.7 to "Web (phone viewport)", but jsdom has no viewport. The phone layout is proved by the E2E at 360 px only.

## RTM
Not written: the verdict is Rework. On acceptance after the fix, the appends would be:
- **Full:** FR-SRCH-001..009, FR-SRCH-012, FR-CAT-018.
- **Partial:** FR-SRCH-010 (images FEAT-036, ratings FEAT-033), FR-SRCH-011 (NL search FEAT-019), FR-CAT-021 (FEAT-014 also holds a partial), FR-LOC-007 (category names). FR-LOC-007's Plan ref does not list FEAT-018 yet; design §8 already flags this plan correction.
