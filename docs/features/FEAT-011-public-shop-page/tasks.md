# Tasks: FEAT-011 — Public shop page

> Executes: docs/features/FEAT-011-public-shop-page/technical-design.md
> Status: developer-done · Last updated: 2026-12-14

- [x] T1 — Contracts (design §3).
  - `identity.yaml`: `getShop`, `listProvinces`, `PublicShop`, `provinceCode` in place of `province`.
  - `search-ai.yaml`: `shopId`. `catalog.yaml`: `PublicShop.id`.
  - `identity.province_invalid` and `search.shop_with_filter` with vi and en messages.
  - Regenerate `web/packages/api-client`.

  Done when: Spectral and the i18n parity check pass, and the generated client is up to date. The seller centre's typecheck fails on `province` until T9.
- [x] T2 — Identity: province list and address (design §3.3, §4.1, §5.1, §5.5; FR-SHOP-014, BR-011-12, BR-011-14).
  - `Province`, `PickupAddress.ProvinceCode`, command, handler and view.
  - Migration `AddShopProvinceCode`; seed codes; existing Identity tests moved to codes.

  Done when:
  - unit tests cover a valid, a missing and an unknown code, and the list (34 unique codes, both names set);
  - TAC-011-4 passes for this migration;
  - the seed tests pass with the five codes, and all Identity tests pass.
- [x] T3 — Identity: public reads (design §3.1, §3.2, §5.1; FR-SHOP-009, UC-030 exc 1b; needs T2).
  - `IPublicShopReadStore`, `EfPublicShopReadStore`, `GetPublicShopHandler`, `GET /v1/shops/{shopId}`, `GET /v1/provinces`.

  Done when: integration tests pass for TAC-011-1, a shop without an address, and unknown and malformed ids; `PortLayoutTests` and the architecture tests pass.
- [x] T4 — Search-AI: products by shop (design §3.5, §4.2, §5.2; FR-SHOP-012).
  - Migration `0002_products_by_shop`; `shopId` in `router.py` and `queries.py`.

  Done when: Py-int tests pass for AC-011-2.1, 2.2, 2.3, 2.5 and 5.2, TAC-011-3, and TAC-011-4 for this migration; ruff, mypy and import-linter pass.
- [x] T5 — Catalog and gateway (design §3.4, §3.6, §5.3).
  - `PublicShopDto.Id`; update the test of TAC-015-1 to the new shape.
  - Gateway routes `shops-me`, `shop-public`, `provinces`.

  Done when: `getProduct` returns `shop` with exactly `id`, `name` and `sellerType`, and gateway tests pass for TAC-011-2.
- [x] T6 — Contract scenarios (design §6, "Contract").
  - New `contracts/features/identity/public-shop.feature` (`getShop`, `listProvinces`) with `@operation`, FR and `@UC-030` tags.
  - Update `shop-settings.feature`, `search.feature`, `product-page.feature` and their steps.

  Done when: every "Contract" check in design §6 is present and `tests/contract` passes.
- [x] T7 — Shared web pieces and links to the shop (design §5.4; AC-011-3.1..3.3). Build from [ui-design.md](ui-design.md), sections SCR-STF-001/002 and SCR-STF-003; mockup `Links.dc.html` in [mockups/](mockups/).
  - `ProductCard` `shopTo`, `ResultCard`, the product page's shop card, `monthAndYear`.

  Done when: Web tests pass for AC-011-1.2 and 3.1..3.3, and the existing card and search tests pass without losing an assertion.
- [x] T8 — Storefront shop page, SCR-STF-004 (design §5.4; FR-SHOP-009, FR-SHOP-012). Build from [ui-design.md](ui-design.md), section SCR-STF-004; mockups `Main`, `Mobile` and `States` in [mockups/](mockups/).
  - `features/shop/`, `ShopProducts.vue`, `SearchState.shopId`, `ShopRoute.vue`, the route, vi and en strings.

  Done when: Web tests pass for AC-011-1.1..1.10 and 2.2..2.7 and for the two failure rows of the §5.4 table; lint, typecheck and build pass for the storefront.
- [x] T9 — Seller centre: province picker on SCR-SEL-008 and "View my shop" (design §5.4; FR-SHOP-014, FR-SHOP-015). Build from [ui-design.md](ui-design.md), sections SCR-SEL-008 and SCR-SEL-002 ("View my shop" is on the dashboard); mockups `Province` and `Links` in [mockups/](mockups/).

  Done when: Web tests pass for AC-011-4.2 and 6.1..6.4 and for a failed province list; lint, typecheck and build pass for the whole `web` workspace.
- [x] T10 — System and E2E (design §5.5, §6 "E2E").
  - `tests/system`: send `provinceCode`. `tests/e2e/steps/shop.steps.ts`: pick the province; after a reload it is still chosen.
  - Extend `tests/e2e/features/view-product.feature` (its UC-009 path now leads to the shop): "View my shop" from the seller centre; a visitor goes from the product page's shop card to the shop page; after the product is deactivated, the shop page shows 0 products within 60 s.

  Done when: `tests/system` passes, and the E2E journeys pass on desktop and at 360 px (TAC-011-5).
- [x] T11 — Verify.
  - Reset local databases and re-seed (design §8). On the user's machine, ask the user first: it deletes local data. In a cloud session, do it without asking: the databases there are temporary.
  - Run every suite in AGENTS.md "Commands".

  Done when: every AC and TAC in design §6 is shown to pass.
