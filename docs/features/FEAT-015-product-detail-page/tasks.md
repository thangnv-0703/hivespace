# Tasks: FEAT-015 — Product detail page

> Executes: docs/features/FEAT-015-product-detail-page/technical-design.md
> Status: pending · Last updated: 2026-12-05

- [x] T1 — Contracts: add `getProduct` and `getProductAvailability` to `catalog.yaml`, remove `availabilityProbe`, update `GetAvailability` comments and deprecate `probe`; regenerate stubs and the API client (design §3.1–§3.4).
      Done when: spectral and `buf lint`/`buf breaking` pass and generated code is up to date.
- [x] T2 — Inventory: real `GetAvailability`, remove `SkeletonProbe` (design §3.4, §5.1; BR-015-4).
      Done when: Go tests cover reserved-out = 0, retired = 0, missing omitted, 0 or 1001 ids and bad ids rejected.
- [x] T3 — Catalog schema: `SellerType` on the shop snapshot, migration `ShopSellerType`, event handler (design §4, §5.2).
      Done when: migration applies up and down on an empty database; projection tests prove TAC-015-2 and both event types set seller type.
- [x] T4 — Catalog availability rule and Inventory client: `Availability.cs`, `GetAvailabilityAsync`, drop the probe from the category list (design §3.3, §5.2).
      Done when: unit tests for 0, 1, 10, 11 and no record pass; `InventoryClientTests` proves the 500 ms deadline (TAC-015-3); architecture tests pass.
- [x] T5 — Catalog endpoints and return window: read store, two handlers, `ProductEndpoints`, `Platform:ReturnWindowDays` in AppHost and test fixtures (design §3.1, §3.2, §5.2, §5.3; FR-CAT-012, FR-CAT-013, FR-CAT-015).
      Done when: integration tests pass, including TAC-015-1 and TAC-015-6.
- [x] T6 — Gateway: anonymous GET route `products` (design §3.5).
      Done when: gateway tests show anonymous GET forwarded and anonymous POST not (TAC-015-5).
- [x] T7 — Contract scenarios: `contracts/features/catalog/product-page.feature` with `@operation` tags; add a `GetAvailability` answer to `inventory-fake.ts`; update the system test that read the probe (design §6).
      Done when: `tests/contract` and `tests/system` pass.
      Note (2026-12-05): done after the local database reset: `tests/contract` 262/262, `tests/system` 12 passed, 1 skipped (full-size seed measurement).
- [x] T8 — Storefront logic and data: `variantSelection.ts`, `api.ts`, route, vi/en strings (design §5.4; FR-CAT-013, FR-CAT-014).
      Done when: unit tests for AC-015-2.1 to 2.4 and 2.8 pass; locale parity check passes.
- [x] T9 — Storefront page: build SCR-STF-003 from [ui-design.md](ui-design.md) (visual mockups in [mockups/](mockups/)), including `VariantSelector` in `web/packages/ui`, and wire both requests (design §5.4).
      Done when: component tests for AC-015-1.3, 1.5–1.7, 2.5–2.7, 2.9–2.11 pass; lint (Sheriff) and typecheck pass.
- [x] T10 — Seller centre: "View on storefront" for active rows (design §5.5; AC-015-4.1, 4.2; [ui-design.md](ui-design.md#scr-sel-003--product-list), mockup `mockups/SellerAction.dc.html`).
      Done when: component tests show it for active rows only.
- [x] T11 — E2E: extend the hero flow for UC-009: seller opens a product from the list, visitor chooses variants and sees price and stock, deactivated product shows "not available".
      Done when: the scenario passes on desktop and 360 px against the local stack.
      Note (2026-12-05): passes on desktop and 360 px after the database reset.
- [ ] T12 — Verify: reset local databases and re-seed; run all suites; measure TAC-015-4 at 50 concurrent users and record the result.
      Done when: every AC and TAC in design §6 is shown to pass.
