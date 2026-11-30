# Acceptance Report: FEAT-012 — Create a product with variants and stock

> Verdict: Accepted · Date: 2026-11-30
> Standard: feature-spec.md (AC-012-*, BR-012-*) + technical-design.md §6 (AC mapping, TAC-012-1..9) @ a25f36f · Sources: srs.md, use-cases.md (UC-005)
> Repo state audited: a25f36f, plus one test correction (cdbd80d). No production code was changed by this audit.

## Verdict summary
All 37 business criteria and the 9 technical criteria hold. Every suite was run fresh in this session; the only reds were caused by how this run set up its environment, not by the repo (see Independent execution). One test was too weak and was corrected: AC-012-1.3 had no assertion on attribute names per language. One failure is **pre-existing and not caused by this feature**: the skeleton E2E spec still expects the seeded category that FEAT-014's migration removed. It is recorded under Findings and routed to its owner; it is called out because the whole-repo E2E suite is therefore not fully green.

## Audit table
Tests carry AC ids only in some files (`Ac_012_*` in Catalog integration, `AC-012-*` in the web specs); elsewhere I traced by behaviour (minor finding M-1).

| AC | Encodes | Test(s) | Audit | Observed |
| :- | :------ | :------ | :---- | :------- |
| AC-012-1.1 | FR-CAT-001, UC-005 main | contract "creates a product with one variant"; `Ac_012_1_1_and_2_4…` | faithful (status `active`, shop id, rows) | green |
| AC-012-1.2 | FR-CAT-001 | contract body asserts title, variantCount, totalStock; web `AC-012-1.2 and 1.17` | faithful | green |
| AC-012-1.3 | FR-CAT-003, FR-LOC-007 | contract non-leaf/unknown category; web `AC-012-1.3` | weak (attribute names untested) → corrected | green |
| AC-012-1.4 | FR-CAT-004, FR-CAT-020 | `ProductValidatorTests` single/multiple/text; web `AC-012-1.4` | faithful | green |
| AC-012-1.5 | FR-CAT-004, FR-CAT-005 | validator test + contract "missing required attribute" | faithful | green |
| AC-012-1.6 | FR-ROLE-003 | contract "user without the Seller role" (403, nothing created) | faithful | green |
| AC-012-1.7 | FR-ROLE-004, NFR-SEC-006 | contract "body cannot name a shop"; `Ac_012_1_7…` two sellers | faithful | green |
| AC-012-1.8 | BR-012-8 | contract "Titles need not be unique" (2 products) | faithful | green |
| AC-012-1.9 | FR-CAT-020 | validator + contract (message names 5) | faithful | green |
| AC-012-1.10 | FR-CAT-020/022 | validator + contract (closed list, other list, text) | faithful | green |
| AC-012-1.11 | FR-CAT-022 | validator + `Ac_012_1_11_and_1_12…` stored text | faithful | green |
| AC-012-1.12 | FR-CAT-022 | validator + `Ac_012_1_11_and_1_12…` (value id, no text row) | faithful | green |
| AC-012-1.13 | FR-CAT-022 | validator: 101 code points and spaces-only | faithful | green |
| AC-012-1.14 | FR-CAT-023 | `Ac_012_1_14…`, contract "nearest ancestor's" | faithful | green |
| AC-012-1.15 | FR-CAT-020/022 | validator `Picked_and_typed_entries_count_together…` | faithful | green |
| AC-012-1.16 | FR-CAT-004 (Q14) | validator free-text test | faithful | green |
| AC-012-1.17 | BR-012-12 | `TextCleaner` test, `Ac_012_1_17…`, web (no markup rendered) | faithful | green |
| AC-012-1.18 | BR-012-13 | web `AC-012-1.18` (guard, cancel keeps values, confirm leaves, `beforeunload`) | faithful | green |
| AC-012-1.19 | BR-012-14 | web `AC-012-1.19` | faithful | green |
| AC-012-2.1 | FR-CAT-002 | validator + contract main path (1 variant) | faithful | green |
| AC-012-2.2 | FR-CAT-002 | validator grid of 6; contract 6 variants; web 6 rows | faithful | green |
| AC-012-2.3 | FR-CAT-002 | validator mismatch/repeat; web rebuild | faithful | green |
| AC-012-2.4 | FR-CUR-003 | `Ac_012_1_1_and_2_4…` (150000 VND); web input and range formats; core `formatMoney` vi/en | faithful | green |
| AC-012-2.5 | FR-INV-001 | `Ac_012_2_5…` event; Go `TestVariantCreatedGivesStock`, `TestAvailable` | faithful | green |
| AC-012-2.6 | FR-INV-001 | contract stock 0 → 201; validator; Go stock 0 | faithful | green |
| AC-012-3.1 | FR-CAT-005 | contract "every invalid value at its own field" (three details) | faithful | green |
| AC-012-3.2 | FR-CAT-005 | `Every_limit_refuses_one_past_it…` for each BR-012-3 limit, boundary passes | faithful | green |
| AC-012-3.3 | FR-CAT-005 | contract "not whole dong … with the other errors" | faithful | green |
| AC-012-3.4 | FR-CAT-005 | validator + contract (Đỏ / đỏ) | faithful | green |
| AC-012-3.5 | FR-CAT-005 | validator 56 combinations + contract (names 50) | faithful | green |
| AC-012-3.6 | FR-LOC-004 | contract en and vi (exact messages, same codes) | faithful | green |
| AC-012-3.7 | FR-CAT-005 | validator, contract (names 2); web button disabled | faithful | green |
| AC-012-4.1 | FR-SHOP-011 | contract (409, exactly the pickup detail) | faithful | green |
| AC-012-4.2 | FR-SHOP-011 | contract (409, exactly the payout detail) | faithful | green |
| AC-012-4.3 | FR-SHOP-011 | contract both, and unknown shop | faithful | green |
| AC-012-4.4 | FR-SHOP-011 | web `AC-012-4.4` (panel, part named, href `/settings/pickup-payout`) | faithful | green |
| AC-012-4.5 | FR-SHOP-011 | `Ac_012_4_5…`; Identity flow tests; system test `ProductCreationFlowTests` | faithful | green |
| TAC-012-1 | idempotency | contract repeat; `Tac_012_1_*` incl. concurrent | faithful | green |
| TAC-012-2 | auth, injection | contract 401 x3; `Tac_012_2…` | faithful | green |
| TAC-012-3 | outbox | `Ac_012_2_5_and_tac_012_3…`, `Tac_012_3…` (no outbox on refusal) | faithful | green |
| TAC-012-4 | inbox dedupe | Go `TestTac0124…`, `TestInboxDedupesAgainstRealPostgres` | faithful | green |
| TAC-012-5 | shop snapshot | `Tac_012_5_*` (duplicate, lower version, unrelated event) | faithful | green |
| TAC-012-6 | tree lock | `Tac_012_6…` | faithful | green |
| TAC-012-7 | category usage | `Tac_012_7_*` (three cases) | faithful | green |
| TAC-012-8 | Money rule | Spectral lint, 0 errors | observed | green |
| TAC-012-9 | migrations | `Tac_012_9_Products…` up/down, Go `TestTac0129…` | faithful | green |

## Corrected tests
- **AC-012-1.3** — `web/apps/seller-centre/src/__tests__/products.spec.ts`. The criterion says category and attribute names show in vi or en. The existing test asserted category names in vi only; nothing asserted attribute names in either language. Added `AC-012-1.3: attribute names show in the UI language` (mounts in vi and in en and checks the attribute name and its absence in the other language). Mutation check: forcing the name lookup to vi made it fail (`expected 'Thương hiệu *Samsung' to contain 'Brand'`); source restored. Commit `cdbd80d`.

## Anti-fake-green review
- Test-file diff over `FEAT-012 T1`..head: no skips, todos, deleted cases or newly mocked behaviour. No coverage configuration changed.
- Existing tests edited by the feature (FEAT-010 shop events/flow tests, gateway routing test host, catalog load tests): all follow the design's declared changes (D-2, §8). One assertion was replaced rather than loosened: `DoesNotContain("pickup"/"phone")` became `DoesNotContain` on the actual address, phone and bank values plus an allow-list of payload fields, because the payload now legitimately has `pickupAddressSet`. The replacement is at least as strict. Passes.

## Independent execution
All commands from the repo's own documentation, from the repo head, cold start.

| Suite | Command | Observed |
| :-- | :-- | :-- |
| .NET build | `dotnet build HiveSpace.slnx` | 0 errors |
| .NET all projects | `dotnet test --solution HiveSpace.slnx` | 758 of 768 passed; the 10 failures were `tests/system` run without `Parameters__postgres-password` (the AppHost cannot start, `MissingParameterValueException`) |
| System tests | `dotnet test --project tests/system/HiveSpace.SystemTests` with the variable set | 10/10 pass (includes the three `ProductCreationFlowTests`) |
| Go | `go test -short ./libs/go/... ./services/inventory/... ./services/cart/...`, then Inventory without `-short` (real Postgres via Docker) | pass |
| Web | `pnpm turbo run lint typecheck test build` | 13/13 tasks; 237 tests before the correction, 238 after (seller-centre 64 → 65) |
| Contract | `cd tests/contract && pnpm test` | 193/193 scenarios, 1067 steps |
| Spectral | `spectral lint "openapi/*.yaml"` as in CI | 0 errors, 18 pre-existing warnings |
| E2E | `tests/e2e`, built AppHost started cold on freshly reset data, `RateLimits__PermitLimit=1000` as `playwright.config.ts` sets it | 25 passed, 1 skipped, **2 failed** (`specs/skeleton.spec.ts`, desktop and mobile) |

Environment problems of this audit run, none caused by the repo: (1) `Parameters__postgres-password` unset, see above; (2) `playwright`'s `webServer` goes through `sh -c` and the Aspire CLI, which drop the hyphenated variable, so the AppHost never started its services; I ran the built AppHost directly (scaffold-notes §7); (3) the first E2E runs reused persistent Postgres that my own system and contract runs had written to; (4) my hand-started AppHost lacked the raised auth rate limit, giving varying journey failures (10, then 7); with the limit raised and a fresh store all 25 journeys pass. The AppHost was stopped with SIGINT and its containers and volumes were removed.

Migrations: Catalog `Products` and Inventory `0002_stock` apply up and down against empty databases (`Tac_012_9…`, `TestTac0129…`).

No flaky behaviour was seen in the final runs.

## Direct verification
- **Side effects (FR-INV-001, BR-012-10):** the system test `A_product_created_through_the_gateway_gets_its_stock_rows_in_inventory` observes the stock rows in Inventory after a create through the gateway; the Go store tests check on-hand 25, reserved 0, available 25 and 0 stock.
- **Contracts:** the createProduct request/response/error shapes are exercised by the Gherkin suite against the OpenAPI document; Spectral passes.
- **Binding NFRs:** NFR-REL-005 (inbox idempotency, TAC-012-4/5), NFR-SEC-006 (shop from the token, `Ac_012_1_7`), NFR-OBS-001 (no separate check) are covered by tests above. The feature has no performance NFR, so nothing is pending environment.
- **Written rules:** one port per file under `Catalog.Application/Abstractions/Persistence/`; the catalog architecture tests pass; Web features import through `index.ts`; generated code unchanged by hand. No break found.
- **Screens:** SCR-SEL-004 states (empty, error, shop-not-ready, confirmation) are covered by the web specs above. I did not compare it with the design canvas by eye.

## Findings
**Rework:** none.

**Design defect:** none. (§8 of the design already lists that `ShopChanged` readiness lags the outbox relay by about a second; not observed as a failure here.)

**Pre-existing, outside this feature (needs an owner):**
- **P-1** `tests/e2e/specs/skeleton.spec.ts` expects the seeded "Thời trang" category and fails on every stack that has not loaded a category tree (`GET /v1/categories` returns `items: []`). FEAT-014's `CategoryTree` migration drops the skeleton table and its seed row; FEAT-014 was accepted with "no E2E path owed", so the spec went stale unnoticed. This is not caused by FEAT-012 (its files do not touch that migration or the spec). A fix needs a decision (load the tree in E2E setup, or wait for FEAT-039's seed), so this audit did not change the test. Owner: FEAT-014 follow-up or FEAT-039. **Flag for the user:** the whole-repo E2E suite stays red until this is handled; treat it as blocking if you require a green E2E before the next feature.

**Minor:**
- **M-1** Traceability: the unit and contract tests do not name their AC ids (the integration and web tests do).
- **M-2** `tests/e2e` via `pnpm test` cannot start the stack in the cloud sandbox because of the hyphenated variable (scaffold-notes §7 already records this); a fix would be a variable-name-safe launch in `playwright.config.ts` or `scripts/cloud-setup.sh` (plan item P-11).
- **M-3** The seller-centre `.eslintcache` is a tracked file and is deleted by a lint run; unrelated to the feature.

## RTM
Test ref appended for FR-CAT-001, FR-CAT-002, FR-CAT-004, FR-CAT-005, FR-CAT-020, FR-CAT-022, FR-CAT-023, FR-SHOP-011, FR-INV-001: `features/FEAT-012-create-a-product-with-variants-and-stock/acceptance-report.md`; FR-CUR-003 carries `(partial)` because the plan marks it partial and Foundations is the other feature in its Plan ref.
