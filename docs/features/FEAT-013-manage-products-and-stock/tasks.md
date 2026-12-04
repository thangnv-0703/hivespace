# Tasks: FEAT-013 — Manage products and stock

> Executes: docs/features/FEAT-013-manage-products-and-stock/technical-design.md
> Status: pending | in-progress | done per task · Last updated: 2026-11-30
> Prerequisites: feature-spec Agreed (2026-11-30). T12 needs ui-design's SCR-SEL-003 and SCR-SEL-004 (edit mode) designs; T1–T11 do not. AC-013-1.10 also needs FEAT-012's amended spec signed off again (design §8). FEAT-012 is merged.

- [x] T1 — Contracts first:
      - `catalog.yaml`: `listMyProducts`, `getMyProduct`, `updateMyProduct` (`Idempotency-Key` header), `setMyProductStock` and `setMyProductStatus`, all `security: [bearer]` with `AcceptLanguage`. Schemas: `ProductSummaryPage` (with `PageMeta`), `ProductSummary` (`priceRange` min/max `Money`, `category` `CategoryRef`, `availableStock` nullable), `ProductDetail`, `UpdateProductRequest` (`version`, `variants[].variantId`, optional `stock`), `SetStockRequest`, `StockList`, `ProductStatusResult`; responses `200`, `400`, `401`, `403`, `404`, `409`, `503` as in design §3.1.
      - `ProductChanged/v1`: `status` enum `["active", "inactive"]`.
      - Error codes and vi/en messages: `catalog.product_changed`, `catalog.stock_reserved` (409); `catalog.variant_has_reservations`, `catalog.stock_below_reserved` (409 details, `{reserved}`); `catalog.variant_not_found`, `catalog.variant_combination_changed`, `catalog.version_required`, `catalog.stock_variants_required`, `catalog.status_invalid`, `catalog.page_invalid`, `catalog.product_filter_invalid`, `catalog.search_too_long` `{max}` (400).
      - `inventory.proto`: `GetStock`, `ApplyStockChanges` and their messages (design §3.7). Regenerate the Go and Python stubs and `web/packages/api-client`.
      - New `contracts/features/catalog/manage-products.feature`, `product-stock.feature` and `product-status.feature`: one scenario per §6 contract row, the UC-006 paths (main, 2a, 2b, 1a, 3a, 3b, 3c), the Inventory-unavailable cases of TAC-013-5 and the authorization cases of TAC-013-7. Tag them with `@operation:<id>`, the FR ids (FR-CAT-006..010, FR-INV-010, FR-SHOP-011, FR-ROLE-004) and `@UC-006`.
      (design §3; D-10, D-16, D-17; TAC-013-11)
      Done when: Spectral shows 0 errors; `buf lint` and `buf breaking` (against `main`) pass; the vi/en key-parity check passes; the stubs and client regenerate with no manual edits; `tests/contract` discovers the new scenarios (red).
- [x] T2 — Inventory schema and domain:
      - `migrations/0003_stock_changes.{up,down}.sql` (design §4.2).
      - `domain.Stock.Retired`, `Available()` returning 0 when retired, `PlanChanges`, `Target`, `Conflict` (`BelowReserved`, `HasReservations`, `Retired`) and `Movement` (design §5.6; D-2, D-11).
      Done when: Go unit tests cover `PlanChanges`:
      - 10/0 → 40 is one update +30 (AC-013-3.1);
      - 10/4 → 3 is `BelowReserved` with 4 (AC-013-3.3);
      - 10/4 → 4 gives available 0 (AC-013-3.4);
      - retiring a variant with reserved 3 is `HasReservations` (AC-013-2.6);
      - a target on a retired variant is `Retired`;
      - an unchanged target produces no movement;
      - −1, 1,000,000, and a variant both targeted and retired are invalid.

      And `TestTac0138…`: the migration applies up and down on an empty database (TAC-013-8).
- [x] T3 — Inventory store and app: `Store.GetStock` (batch) and `Store.ApplyStockChanges` (one transaction: `stock_changes`, missing rows, `FOR UPDATE` in id order, plan, updates, movements); `CreateStock` also writes the initial `adjust` movement; `app.GetStock` and `app.ApplyStockChanges` with their argument checks (design §5.6; D-3, D-11, D-15).
      Done when: Go integration tests against real Postgres show:
      - AC-013-3.1, 3.4 and 3.7 (one movement +30, reason `adjust`, reference, `on_hand_after` 40; 40 → 40 adds none);
      - all-or-nothing: one conflict leaves every row and `stock_changes` untouched (AC-013-2.8, 3.5);
      - a replayed `change_id` reapplies nothing (TAC-013-9);
      - a missing row is created by a target or a retire;
      - `VariantCreated` writes one +25 movement and a duplicate none (TAC-013-10);
      - TAC-013-2: a concurrent `ApplyStockChanges` and a conditional reservation update (`UPDATE stock SET reserved = reserved + $q WHERE variant_id = $1 AND reserved + $q <= on_hand AND retired_at IS NULL`), 200 iterations under `go test -race`, never break `reserved <= on_hand`.
- [x] T4 — Go auth and Inventory gRPC:
      - New `libs/go/authx` (validator over discovery and JWKS; `RequireRole` interceptor).
      - Inventory config `AUTH_ISSUER` / `AUTH_METADATA_ADDRESS`.
      - `transport/grpc` `GetStock` and `ApplyStockChanges` with the status mapping (`FAILED_PRECONDITION` + `ErrorInfo` + `PreconditionFailure`, `INVALID_ARGUMENT`); the interceptor on those two methods only.
      - AppHost: Inventory gets the auth variables and `.WaitFor(identity)`.

      (design §3.7, §5.6; D-9, D-10)
      Done when:
      - `authx` unit tests with a test ES256 key and an `httptest` JWKS accept a valid token, and reject a bad signature, an expired token, a wrong issuer and an unknown `kid` after a refresh;
      - Inventory gRPC tests (bufconn) cover TAC-013-6 (no token / bad token → `UNAUTHENTICATED`, no `Seller` → `PERMISSION_DENIED`, `GetAvailability` still anonymous) and the status mapping with the violation's subject and reserved count;
      - `golangci-lint` (depguard) passes;
      - the AppHost starts.
- [x] T5 — Catalog schema and domain:
      - `ProductStatus.Inactive`; `Variant.RemovedAt` with `Remove`, `Reprice` and `MoveTo`; `Product.LastEditKey`, `LiveVariants`, `ApplyEdit`, `Deactivate` and `Reactivate`.
      - `VariantDraft.VariantId` and nullable `Stock`; `ValidVariant.VariantId`.
      - `ProductEdit.Plan`.
      - `CatalogDbContext` mapping and migration `ManageProducts` (status check, `LastEditKey`, list index, `RemovedAt`, non-unique variant position index, `unaccent`).

      (design §4.1, §5.2; D-2, D-5, D-6)
      Done when:
      - `Catalog.UnitTests` cover `ProductEdit.Plan` (keep/add/remove by id; unknown, removed or repeated id → `catalog.variant_not_found`; changed combination → `catalog.variant_combination_changed`; option added → every old variant removed: AC-013-2.4, 2.5, 2.7) and `ApplyEdit` (version +1, status unchanged: AC-013-2.14; removed variants keep price and combination: AC-013-2.9);
      - the FEAT-012 validator tests still pass unchanged (TAC-013-12);
      - `Tac_013_8_ManageProducts…`: the migration applies up and down on an empty database;
      - the architecture tests pass.
- [x] T6 — Catalog ports and adapters:
      - `IProductStore.FindForUpdateAsync` / `FindAsync`; new `IProductReadStore` (`ListAsync`, `LiveVariantIdsAsync`) with `EfProductReadStore` (unaccent/lower/escaped `LIKE`, live-variant price range and count, `CategoryRef`, total, order, page of 20).
      - `IInventoryClient.GetStockAsync` / `ApplyStockChangesAsync` with the records and exceptions under `Abstractions/Inventory/` (one per file).
      - `InventoryClient` with the 2 s deadline, `authorization` forwarding, 1000-id chunks and the error mapping.

      (design §5.3, §5.4; D-7, D-8)
      Done when:
      - Catalog integration tests (Testcontainers) cover the list: own shop only, 25 products → 20 on page 1 by `updatedAt` desc (AC-013-1.1); `áo thun`, `ÁO THUN`, `ao thun` → "Áo thun cotton" only, and `50%` literal (AC-013-1.4); price range min/max/equal (AC-013-1.3); a removed variant is excluded from count and range;
      - a `FindForUpdateAsync` second transaction blocks until the first commits;
      - `InventoryClient` tests against an in-process gRPC test server: conflict → `InventoryConflictException` with reserved counts; unavailable or past the deadline → `InventoryUnavailableException`; metadata carries the bearer;
      - `PortLayoutTests` pass.
- [x] T7 — Catalog handlers:
      - `ListMyProducts` (with the Out of stock path), `GetMyProduct`, `UpdateMyProduct` (design §3.3 order of checks), `SetMyProductStock` and `SetMyProductStatus`.
      - Extract `ProductEventStager` (live variants, status) and `ShopReadiness` from `CreateProductHandler`, with no behaviour change.

      (design §3.3, §3.6, §5.3; D-1, D-3, D-4, D-6, D-12, D-15)
      Done when: Catalog integration tests with a fake `IInventoryClient` cover:
      - AC-013-2.2 (version +1, `ProductChanged` v2 holds the changes);
      - AC-013-2.3 (all errors, nothing saved, no outbox row, no Inventory call);
      - AC-013-2.6 and 2.8 (conflict → rollback, product unchanged);
      - AC-013-2.12 and TAC-013-3 (stale version → `catalog.product_changed`; two concurrent saves → one wins);
      - TAC-013-1 (a replay of the last key → current product, one version bump, one Inventory call; a commit failure injected after Inventory → a retry with the same key completes);
      - TAC-013-4 (outbox rows exactly as specified; none on refusal or on a no-op status);
      - AC-013-4.1, 4.4 and 4.5 (status changes, shop not ready keeps Inactive);
      - AC-013-3.8 (stock on Inactive);
      - TAC-013-5 at the handler level (an edit of details only works with Inventory down; with stock → `dependency_unavailable`);
      - D-12 (`/stock` leaves `UpdatedAt` and `Version` unchanged);
      - FEAT-012's create tests unchanged.
- [x] T8 — Catalog Api: the five routes with `SellerPolicy`; `ProductBodyReader` update mode (`version`, `variantId`, optional `stock`; still unknown keys for create), `StockBodyReader`, status reader and string-read list query; error mapping with `{reserved}` args; `AddHttpContextAccessor` (design §3.1, §3.2, §5.5; D-14).
      Done when:
      - Catalog unit tests for the readers: an unknown key, `variantId` in create → unknown key, `stock: 2.5` → `catalog.stock_invalid`, `page=abc` → `catalog.page_invalid`;
      - an Api integration test shows `409 catalog.stock_reserved` with `details[].message` naming the reserved count in vi and en;
      - `dotnet build` shows no warnings in Catalog.
- [x] T9 — Contract-test support: `tests/contract/support/inventory-fake.ts` (`@grpc/grpc-js` + `@grpc/proto-loader` over `contracts/proto`; in-memory stock with the domain's rules; seeding, stop and delay controls; records requests and `authorization`); `service.ts` starts it for `catalog`; step definitions for the new features (design §5.7; D-13).
      Done when: `cd tests/contract && pnpm test` passes every scenario of the three new feature files and every existing one, including `create-product.feature` (TAC-013-12). This covers AC-013-1.1..1.7, 1.9, 2.1..2.8, 2.10, 2.12..2.14, 3.1..3.6, 3.8, 4.1, 4.4, 4.5, TAC-013-5, TAC-013-6 (token recorded) and TAC-013-7.
- [x] T10 — Authorization suite (dev-standards §9.2): seller B against seller A's product on all five operations → `404`, and A's product, stock and status unchanged; `q` with SQL-injection text returns only literal matches (TAC-013-7, AC-013-2.13; NFR-SEC-006).
      Done when: the authorization scenarios pass in `tests/contract` and the Catalog integration test `Tac_013_7…` passes.
- [x] T11 — Web data layer (no screens):
      - `features/products/api.ts` wrappers for the five operations, and `model.ts` additions: edit-mode state with `version` and the per-session `Idempotency-Key`; keeping a kept combination's `variantId` when the grid rebuilds; sending `stock` for changed kept variants only; mapping `409` and `503` to UI states.
      - Routes `/products` and `/products/:productId`.

      (design §5.8; D-4, D-5, D-6)
      Done when:
      - seller-centre unit tests: rebuilding the grid after adding the value "Vàng" keeps the Đỏ/Xanh ids and adds one without (AC-013-2.4); adding an option drops all ids (AC-013-2.7); an unchanged stock input is not sent (D-4); the key is reused on retry and renewed after success (TAC-013-1);
      - `pnpm turbo run lint typecheck test` passes, with Sheriff green.
- [x] T12 — UI integration (screens from ui-design's manifest for SCR-SEL-003 and SCR-SEL-004 edit mode; wiring only):
      - **List:** filters, search, pager, empty states, row actions, the quick stock panel, the deactivate confirm, and the shop-not-ready link.
      - **Editor, edit mode:** stock numbers, the option-change warning, the reserved and changed-meanwhile messages, Reload, and the leave and category guards.
      - **FEAT-012 confirmation:** "View my products".
      - **Specs and mockups:** [ui-design.md](ui-design.md) (SCR-SEL-003, SCR-SEL-004 edit mode) and the visual mockups in [mockups/](mockups/) (the spec wins on any difference). Build `Table` (design.md §4.5) in `web/packages/ui` first; it does not exist there yet.

      (design §5.8; SCR-SEL-003, SCR-SEL-004)
      Done when: seller-centre component tests pass for AC-013-1.2, 1.3, 1.7, 1.8, 1.9, 1.10, 2.1, 2.7, 2.10, 2.11, 2.12, 3.2, 3.5, 4.1, 4.5 and 4.6; each screen renders and conforms to its ui-design spec in the states listed in ux-foundations (loading, no products, filtered empty, error; validation errors, saving).
- [x] T13 — System test (real services through the AppHost): extend `tests/system` `ProductCreationFlowTests` with a seller who:
      1. creates a product with Màu {Đỏ, Xanh} and stock 10 and 5;
      2. lists it;
      3. sets Đỏ's stock to 40 through `/stock`;
      4. has 4 units of Xanh reserved by SQL in Inventory's database (FEAT-017 has no `Reserve` yet) and is refused setting Xanh to 3 (`409`, 4 named);
      5. is refused removing Xanh;
      6. adds Vàng with stock 7, which is then visible in the editor;
      7. deactivates and reactivates the product.

      Inventory's `stock` and `stock_movements` match each step, and Catalog's bearer reaches Inventory (TAC-013-6 end-to-end) (design §5.1; D-13).
      Done when: `dotnet test --project tests/system/HiveSpace.SystemTests` passes with `Parameters__postgres-password` set.
- [x] T14 — Verify: every row of design §6 (AC-013-1.1..4.6, TAC-013-1..12) demonstrably passes.
      - `dotnet build HiveSpace.slnx && dotnet test --solution HiveSpace.slnx`, the Go suite with and without `-short`, `pnpm turbo run lint typecheck test build`, `tests/contract`, Spectral, `buf lint`/`breaking`, and the vi/en parity check are all green.
      - Write-backs: none beyond the RTM Design ref, which is done at design time.
      - No E2E task is owed: UC-006 is not an architecture §8.6 hero flow.

      Done when: every command above passes from a clean checkout, and any red is recorded with its cause.

- [x] T15 — Rework for DD-1: `UpdateMyProductHandler` sends `ApplyStockChanges` with a new UUID v7 `change_id` on every attempt, not the `Idempotency-Key` (`LastEditKey` is unchanged). No contract, schema, Inventory or web change (design §3.3 step 8; D-3, D-6; TAC-013-1, TAC-013-13).
      Done when, in Catalog integration tests:
      - TAC-013-13, written first and seen red: a commit fails after Inventory applied; the same key with a changed body that removes a variant with 3 reserved → `409 catalog.stock_reserved`, nothing saved; with a changed total on an unreserved variant → `200` and that total is on hand;
      - `Tac_013_1_a_commit_that_fails_after_inventory_applied_is_healed_by_the_retry` still completes the save; its `[key, key]` assertion becomes two distinct change ids (the design changed, TAC-013-1);
      - TAC-013-3 and the double-submit test still pass.

- [x] T16 — Verify the amendment: `dotnet build HiveSpace.slnx && dotnet test --solution HiveSpace.slnx` and `cd tests/contract && pnpm test` are green. System tests need empty local volumes (acceptance report M-5). Then `/acceptance-verification` re-runs.
      > 2026-12-03: build clean; solution tests 860/863, the 3 failures being system tests run on the non-empty local volume; system tests then 11/11 on empty volumes; contract 253/253.
