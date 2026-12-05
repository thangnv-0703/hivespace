# Acceptance Report: FEAT-015 — Product detail page

> Verdict: Accepted · Date: 2026-12-05
> Standard: feature-spec.md (Agreed 2026-12-04) and technical-design.md §6 @ 81b1686 · Sources: srs.md, use-cases.md
> Repo state audited: 81b1686, plus test corrections 6f72dcd

## Verdict summary
Accepted. Every business and technical criterion has a faithful test that passed in this run, after five weak or missing assertions were corrected. No rework or design-defect finding. Some CI-only checks were not run here (see Pending), and FR-CAT-012 and FR-CAT-014 are verified only in part.

## Audit table
"Contract" = `contracts/features/catalog/product-page.feature`; "API" = `PublicProductApiTests`; "Page" = `product-page.spec.ts`; "Selection" = `variantSelection.spec.ts`; "E2E" = `view-product.feature` (desktop and 360 px).

| AC | Encodes | Test(s) | Audit | Observed |
| :- | :------ | :------ | :---- | :------- |
| AC-015-1.1 | FR-CAT-012, UC-009 main 1–2 | Contract, API, E2E | faithful | green |
| AC-015-1.2 | FR-CAT-012 | Contract, API, Page, E2E | E2E corrected | green |
| AC-015-1.3 | FR-CAT-012, FR-LOC-006/007 | Contract, API, Page | faithful | green |
| AC-015-1.4 | FR-CAT-012 | API | corrected (no assertion before) | green |
| AC-015-1.5 | FR-CAT-015 | Contract, API, Page, E2E | faithful | green |
| AC-015-1.6 | FR-CAT-012 (partial) | Page, E2E | faithful | green |
| AC-015-1.7 | scope (FEAT-021) | Page | faithful | green |
| AC-015-2.1 | FR-CAT-013 | Selection, Page, E2E | single-price case added | green |
| AC-015-2.2 | FR-CAT-013 | Selection, Page | page assertion added | green |
| AC-015-2.3 | FR-CAT-013, UC-009 main 3 | Selection, Page, E2E | faithful | green |
| AC-015-2.4 | FR-CAT-013 | Selection, Page | page assertion added | green |
| AC-015-2.5 | FR-CAT-014 | `AvailabilityTests`, Contract, Page | faithful | green |
| AC-015-2.6 | FR-CAT-014 | `AvailabilityTests`, Contract, Page, E2E | faithful | green |
| AC-015-2.7 | FR-CAT-014, UC-009 exc 3a | Go `TestGetAvailability`, Contract, Page, E2E | faithful | green |
| AC-015-2.8 | FR-CAT-014 | Selection, Page | faithful | green |
| AC-015-2.9 | FR-CAT-014 | Page | faithful | green |
| AC-015-2.10 | FR-CUR-002 | Page, E2E (en) | faithful | green |
| AC-015-2.11 | UC-009 exc 2b | Contract, API, Page | faithful | green |
| AC-015-2.12 | FR-CAT-013 | Contract, API | faithful | green |
| AC-015-3.1 | FR-CAT-008, UC-009 exc 1a | Contract, API, E2E | faithful | green |
| AC-015-3.2 | UC-009 exc 1a | Contract, API, Page | faithful | green |
| AC-015-4.1 | FR-CAT-012 | `products-manage.spec.ts`, E2E | faithful | green |
| AC-015-4.2 | FR-CAT-008 | `products-manage.spec.ts` | faithful | green |
| TAC-015-1 | FR-SHOP-009 | API (exact key sets) | faithful | green |
| TAC-015-2 | NFR-REL-005 | `ShopSnapshotProjectionTests` | faithful | green |
| TAC-015-3 | ADR-0019 | `InventoryClientTests` | faithful | green |
| TAC-015-4 | NFR-PERF-001 | measured | — | pass |
| TAC-015-5 | BR-015-1 | Gateway `RoutingTests` | faithful | green |
| TAC-015-6 | D-6 | API | faithful | green |

## Corrected tests
Commit 6f72dcd.
- AC-015-1.2: the E2E used `toHaveText`, which collapses line breaks. It now compares `innerText` exactly.
- AC-015-1.4: no fixture had a linked attribute left blank. One was added to the exact-list assertion.
- AC-015-2.1, 2.2, 2.4: the page's display for equal prices, a partial two-option choice and a product with no options was not asserted. Three tests added.

The corrected tests pass but were not seen to fail: the temporary break of production code (mutation check) was refused by the session's permission classifier.

**Test-diff review** (cd0eb47..81b1686): no skips or loosened assertions. Two `ListCategories` cases about the Inventory probe were removed or reduced, as design §3.3 removes the probe. No coverage configuration is enforced or changed.

## Independent execution
| Suite | Command | Result |
| :-- | :-- | :-- |
| .NET (includes system tests) | `dotnet build` / `dotnet test --solution HiveSpace.slnx` | 1007 passed, 1 skipped (full-size seed measurement), 0 warnings |
| Go unit | `go test -short ./libs/go/... ./services/inventory/... ./services/cart/...` | 95 passed |
| Go Inventory with Postgres | `go test -count=1 ./services/inventory/...` | failed twice at container start (Ryuk reaper); 90 passed with `TESTCONTAINERS_RYUK_DISABLED=true` |
| Python | `uv run pytest`, `mypy`, `lint-imports` | 98 passed; clean |
| Web | `pnpm turbo run lint typecheck test build --force` | 13/13 tasks |
| API client | `pnpm generate:api` | no diff |
| Contract | `tests/contract` `pnpm test` | 262/262 |
| E2E | `tests/e2e` `pnpm test`, AppHost started by the run | 29 passed, 1 skipped |

Migrations: `ShopSellerType` up, down and up on a fresh Testcontainers database (`MigrationTests`). The AppHost runs used the existing local volume, which was not reset again.

## Direct verification
- **TAC-015-4:** 50 concurrent users, 60 s after a 10 s warm-up, about 1 s think time, through the gateway, 631 active products, no non-200 responses. `getProduct` p50 17, p95 29, p99 40 ms. Availability p50 7, p95 15, p99 27 ms. Indicative: one Windows machine, Debug build, generator seed data rather than the committed sample (still a placeholder, FEAT-039).
- **Screen:** a seeded two-option product rendered with price range, prompt, specifications, shop card and return window; one `h1`; document title correct; no horizontal scroll at 360 px. A malformed id showed "This product isn't available" with a home link. Loading, failure and sold-out states were checked by tests only.
- **Contracts:** response shapes in code match design §3.1–§3.2.
- **Written rules:** architecture tests and import boundaries pass; web lint (Sheriff) passes.

**Pending (not run here; CI runs them):** `golangci-lint` (depguard), `buf lint`, `buf breaking`, `buf generate` diff, Spectral.

## Findings
**Rework:** none.

**Design defect:** none.

**Minor:**
- `toggle` in `variantSelection.ts` is used only by its unit tests; `VariantSelector.vue` has its own copy of the rule, so the "clears an option" test does not cover the shipped behaviour.
- Design §6 maps AC-015-2.1 and 2.4 to unit tests of `variantSelection`, but the price display lives in `ProductPage.vue`.
- `tests/system/.../SkeletonTests.cs`: a closing brace was left on the same line as the last assertion.
- `web/apps/seller-centre/.eslintcache` is tracked, so running lint dirties the working tree (not introduced by this audit's commit).
- Go integration tests need a Ryuk workaround on this machine; scaffold-notes records a socket override instead.

## RTM
Test ref written for FR-CAT-012 (partial), FR-CAT-013, FR-CAT-014 (partial) and FR-CAT-015.
