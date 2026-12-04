# Acceptance Report: FEAT-013 — Manage products and stock

> Latest verdict: **Accepted** (2026-12-03, re-verification, at the end of this file). The first verdict below is kept as written.

> Verdict: **Design defect** · Date: 2026-12-03
> Standard: feature-spec.md (signed off 2026-11-30) and technical-design.md §6 @ `d2d402a` · Sources: srs.md, use-cases.md (UC-006)
> Repo state audited: `d2d402a` (`origin/main`, FEAT-013 merged as #18)

## Verdict summary

The existing criteria pass, but the design allows a save that breaks AC-013-2.6 / BR-013-5. If Inventory applies a save and Catalog does not commit it, a retry with the **same `Idempotency-Key` and a changed form** is treated by Inventory as already applied. Catalog then commits the new form without any reservation or stock check. This was reproduced: a variant with 3 reserved units was removed and the response was success. The code follows design D-3 / D-6, so the finding goes to detailed-design's amendment path. The RTM is not written.

## Findings

### Design defect

**DD-1 — A retry with a changed body skips Inventory's gate.** Encodes AC-013-2.6, 2.8, 2.2, 3.1, 3.3; BR-013-5, BR-013-6; FR-INV-010; UC-006 exc 3a, 3b.

- **Design:** §3.3 step 8 sends `change_id = Idempotency-Key`. D-3 and D-6 assume the retry carries the same body. §3.7 makes a repeated `change_id` "a no-op that returns the current stock".
- **Code:** `services/inventory/internal/store/postgres/stock.go` (`ApplyStockChanges`) returns no conflicts on a replay and does not compare the content. `UpdateMyProduct.cs` then applies the new plan. The seller centre keeps one key until a save succeeds, including across edits and Reload (`model.ts` `rebase`).
- **Reproduction** (temporary test on the real handlers and Postgres, with the suite's in-memory Inventory, whose replay rule matches the store's; reverted afterwards):
  1. Xanh has 3 reserved. Save 1 sets Đỏ to 12. Inventory applies it and Catalog's commit fails.
  2. The seller changes the form: removes Xanh and sets Đỏ to 40. Same key.
  3. Observed: `success=True`, 1 live variant, Đỏ on hand **12**, Xanh **not retired** in Inventory.
- **Effects:** a reserved variant is removed from the product; the new stock total is silently dropped while the seller is told the save worked; the removed variant stays reservable in Inventory.
- **How it can happen:** a failed Catalog commit, or Inventory committing after Catalog's 2 s deadline (the seller sees `503`, edits and saves again). The second path was reasoned from the code, not reproduced.
- **Missing criterion:** TAC-013-1 covers a retry of the same save only. Nothing says what a reused key with different content must do.
- **For the amendment:** the server must not depend on the client to change the key. One option is to have Inventory store a hash of the change with `change_id` and refuse a mismatch. The design owner decides.

### Rework

None.

### Minor

- **M-1:** AC-013-2.9, 4.2, 4.3 and the buyer half of 4.4 cannot be observed yet (no browse, search, cart or orders). Only the stored state and `ProductChanged` are proven; FEAT-015/018/021/022+ carry the rest (design §8). When accepted, FR-CAT-008, FR-CAT-009 and FR-INV-011 should be marked `(partial)`.
- **M-2:** AC-013-3.7 names the movement's time; no test asserts `created_at` (the insert sets `now()`).
- **M-3 (not this feature):** `tests/e2e/specs/skeleton.spec.ts` failed on an empty database because the category load outlasted its 45 s wait.
- **M-4 (not this feature):** `contracts/features/identity/code-sign-in.feature` failed once (`expires in 300.004 s`) and passed on re-run.
- **M-5 (environment):** the AppHost's shared `hivespace-postgres` volume held 29,954 seeded products and 48,651 unsent Catalog outbox events, which made 3 system tests time out.
- **M-6 (environment):** Testcontainers' Ryuk did not start for Go on this machine; the Postgres package passed with `TESTCONTAINERS_RYUK_DISABLED=true`.

## Audit table

Web = `web/apps/seller-centre/src/__tests__/products-{manage,edit}.spec.ts`; Contract = `contracts/features/catalog/{manage-products,product-stock,product-status}.feature`; Int = `Catalog.IntegrationTests`.

| Criterion | Encodes | Tests | Audit | Observed |
| :-- | :-- | :-- | :-- | :-- |
| AC-013-1.1 | FR-CAT-010, FR-ROLE-004 | Contract, Int `ProductStoreTests` | faithful | green |
| AC-013-1.2 | FR-CAT-010 | Contract, Web | faithful | green |
| AC-013-1.3 | FR-CAT-010 | Contract, Web | faithful | green |
| AC-013-1.4 | FR-CAT-010 | Contract, Int | faithful | green |
| AC-013-1.5, 1.6 | FR-CAT-010 | Contract | faithful | green |
| AC-013-1.7, 1.8, 1.9 | FR-CAT-010 | Contract, Web | faithful | green |
| AC-013-1.10 | FEAT-012 AC-012-1.2 | Web `products.spec.ts` | faithful | green |
| AC-013-2.1 | FR-CAT-006, UC-006 main 1 | Contract, Web | faithful | green |
| AC-013-2.2 | FR-CAT-006 | Contract, Int | faithful for a first save | green; **broken on the DD-1 path** |
| AC-013-2.3 | FR-CAT-006 | Contract, Int | faithful | green |
| AC-013-2.4, 2.5 | FR-CAT-006 | Contract, Int, Web | faithful | green |
| AC-013-2.6, 2.8 | FR-INV-010, UC-006 exc 3b | Contract, Int, Go | faithful for a first save | green; **broken on the DD-1 path** |
| AC-013-2.7 | FR-CAT-006 | Contract, Web | faithful | green |
| AC-013-2.9 | FR-CAT-006 | Int `ProductStoreTests` | storage only (M-1) | green |
| AC-013-2.10, 2.11, 2.12 | FR-CAT-006, UC-006 exc 3c | Contract, Web | faithful | green |
| AC-013-2.13 | FR-ROLE-004, UC-006 exc 1a | Contract, Int | faithful | green |
| AC-013-2.14 | FR-CAT-006 | Contract | faithful | green |
| AC-013-3.1 | FR-CAT-007 | Contract, Go | faithful for a first save | green; **broken on the DD-1 path** |
| AC-013-3.2 | FR-CAT-007 | Contract, Web | faithful | green |
| AC-013-3.3, 3.4 | FR-INV-010, UC-006 exc 3a | Contract, Go | faithful | green |
| AC-013-3.5, 3.6, 3.8 | FR-CAT-007 | Contract, Web, Int | faithful | green |
| AC-013-3.7 | FR-INV-011 | Go store | faithful except time (M-2) | green |
| AC-013-4.1, 4.6 | FR-CAT-008 | Contract, Web | faithful | green |
| AC-013-4.2, 4.3 | FR-CAT-008 | Int, system | stored state and event only (M-1) | green |
| AC-013-4.4, 4.5 | FR-CAT-009, FR-SHOP-011 | Contract, Int, Web | faithful | green |
| TAC-013-1 | D-3, D-6 | Int, Contract, Web | faithful to its text; incomplete (DD-1) | green |
| TAC-013-2 | FR-INV-004 | Go race test | faithful | green, both orders seen (without `-race`) |
| TAC-013-3, 4, 5 | BR-013-11, ADR-0002 | Int, Contract | faithful | green |
| TAC-013-6 | ADR-0019 | Go gRPC, Contract, system | faithful | green |
| TAC-013-7 | NFR-SEC-006 | Int, Contract | faithful | green |
| TAC-013-8, 9, 10 | dev-standards §7, NFR-REL-005 | Go, Int | faithful | green |
| TAC-013-11 | ADR-0010 | Spectral, buf | faithful | green |
| TAC-013-12 | FEAT-012 §3 | Contract, .NET | faithful | green |

**Test diff review** (`298725f..2f50f3c`): no skips, no deleted cases, no loosened assertions. TAC-012-9's Go test changed from `Steps(-1)` to `Down()`, which the new migration requires. No coverage configuration changed.

**Mutation check:** disabling the reserved-variant guard in `domain/change.go` turned two domain tests red; restored.

## Corrected tests

None.

## Independent execution

| Run | Observed |
| :-- | :-- |
| `dotnet build HiveSpace.slnx` | 0 warnings, 0 errors |
| `dotnet test --solution HiveSpace.slnx` | 859 of 862; the 3 failures were system tests on the dirty shared volume (M-5) |
| `tests/system` on fresh volumes | 11 of 11 |
| Go, without `-short` | all packages green; `inventory/internal/store/postgres` needed M-6's setting. `-short` run had no failures |
| `pnpm turbo run lint typecheck test build --force` | 13 of 13 tasks |
| `tests/contract` | 252 of 253 (M-4), then 253 of 253 |
| `tests/e2e` on fresh volumes | 25 passed, 2 failed (M-3), 1 skipped; `skeleton.spec.ts` re-run with the tree loaded: 9 passed, 1 skipped |
| Python (notification, search-ai) | 98 and 3 tests; mypy and import-linter green |
| Spectral, `buf lint`, `buf breaking`, stub freshness, vi/en parity | green (Spectral: 0 errors, 18 warnings) |
| Migrations up and down | green (TAC-013-8 tests) |

Fresh volumes were obtained by temporarily renaming the AppHost's volumes in the audit worktree; the change was reverted and the audit volumes removed.

**Not run here:** `go test -race` (no C compiler), `golangci-lint`, gitleaks. PR #18 shows 12 CI checks passed, none failed. UC-006 owes no E2E path.

## Direct verification

- **Real stack:** the FEAT-013 system test (create, list, set stock, refuse below reserved, refuse removal, add, deactivate, reactivate, check `stock_movements`) passed.
- **Screens** (temporary Playwright spec, not committed): SCR-SEL-003 empty state, one-row list, 360 px layout with no horizontal overflow; SCR-SEL-004 edit mode with stock columns and a field-level title error. The Vietnamese screenshot rendered in English (the check did not switch the signed-in language), so vi rests on the component tests. Loading and error states rest on component tests.
- **NFR:** none binds the seller list. One list request took 137 ms with one product (indicative only).
- **Contracts:** the five operations behave as design §3 states in the contract suite.
- **Written rules:** `PUT` only; port layout and layer tests green; spot check of the new handler and store found no break.
- **Pending environment:** none.

## RTM

Not written — verdict Design defect.

---

## Re-verification · 2026-12-03

> Verdict: **Accepted** · Standard: feature-spec.md (signed off 2026-11-30) and technical-design.md §6 as amended 2026-12-03 · Repo state audited: `0f6483f` (branch `chore/013-acceptance`, on `origin/main` `d2d402a`)

**Independence:** the same session wrote DD-1, the design amendment and the fix. A fresh session would be a more independent check.

### DD-1

Resolved. Catalog sends a new `change_id` on every save attempt, so Inventory checks and applies each retry. TAC-013-1 is reworded and TAC-013-13 added.

- **Test diff** (`d2d402a..0f6483f`): code changes are `UpdateMyProduct.cs` and `ProductManageTests.cs`. No skips or configuration changes. One assertion changed (same change id twice → two distinct ids), which follows the amended TAC-013-1.
- **Corrected test:** TAC-013-13 did not cover a new total below reserved. The case was added (commit `FEAT-013 acceptance: correct test for TAC-013-13`). It passes with the fix and fails with the fix reverted.
- **Real store** (temporary probe, removed): the same targets and retire under two ids gave one movement for the set total and none for the retired variant; setting stock on a retired variant was refused as a conflict.

| Criterion | Audit | Observed |
| :-- | :-- | :-- |
| TAC-013-1 (amended) | faithful | green |
| TAC-013-13 | faithful after correction | green |
| AC-013-2.2, 2.6, 2.8, 3.1, 3.3; BR-013-5, 6 | retry path now covered | green |

All other rows of the first audit table are unchanged and ran green again.

### Findings

- **Design defect:** none. **Rework:** none.
- **Minor, M-1 to M-6** stand. M-3 recurred: `skeleton.spec.ts` category test failed on an empty database and passed once the tree was loaded.
- **M-7 (accepted trade-off, design D-3 / §8):** if a failed attempt retired a variant and the seller's retry keeps it, that variant stays sold out and its stock cannot be set (`catalog.product_changed`) until the seller removes and re-adds it. AC-013-3.1 cannot be met for that variant in that state. It needs a failed commit followed by a changed retry, and cannot oversell.
- **M-8 (environment):** `tests/e2e` run on a database already used by `tests/system` cannot load the category tree (1 root of 25). Run it on an empty database.

### Independent execution

| Run | Observed |
| :-- | :-- |
| `dotnet build`, `dotnet test --solution HiveSpace.slnx` (empty volumes) | build clean; 863 of 863 |
| Go, without `-short` (Ryuk disabled, M-6) | all packages green |
| `pnpm turbo run lint typecheck test build --force` | 13 of 13 tasks |
| `tests/contract` | 253 of 253 |
| `tests/e2e` (empty volumes) | 25 passed, 2 failed (M-3), 1 skipped; `skeleton.spec.ts` re-run: 9 passed, 1 skipped |
| Python (notification, search-ai) | 98 and 3 tests; mypy and import-linter green |
| Spectral, `buf lint`, `buf breaking`, vi/en parity | green (Spectral: 0 errors, 18 warnings) |

**Not run here:** `go test -race`, `golangci-lint`, gitleaks, stub freshness (no proto change). The commits after `d2d402a` are not pushed, so CI has not run on them.

**Screens:** not re-checked by hand; web code is unchanged since the first audit.

### RTM

Test ref appended for FR-CAT-006, 007, 010 and FR-INV-010; marked `(partial)` for FR-CAT-008, 009 and FR-INV-011 (M-1).

