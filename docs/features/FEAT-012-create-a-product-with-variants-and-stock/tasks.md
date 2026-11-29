# Tasks: FEAT-012 — Create a product with variants and stock

> Executes: docs/features/FEAT-012-create-a-product-with-variants-and-stock/technical-design.md
> Status: pending | in-progress | done per task · Last updated: 2026-11-27
> Prerequisites: feature-spec Agreed (2026-11-27). T12 needs ui-design's SCR-SEL-004 (create mode) design. T1–T11 do not depend on it. FEAT-014 is merged.

- [x] T1 — Contracts first:
      - `catalog.yaml`: `createProduct` (`POST /v1/seller/products`, `security: [bearer]`, `Idempotency-Key` header, `AcceptLanguage`), with `CreateProductRequest`, `ProductAttributeInput`, `ProductOptionInput`, `VariantInput` (`price` by `Money` `$ref`), `ProductCreated`, and responses `201`, `400`, `401`, `403`, `409`. The description states that a replay returns the first result.
      - `contracts/events/ProductChanged/v1.schema.json` and `VariantCreated/v1.schema.json`.
      - `ShopChanged/v1` gains the required `pickupAddressSet` and `payoutSet`.
      - Error codes of §3.3 in `error-codes.yaml`, with vi and en messages that use `{min}`/`{max}`.
      - New `contracts/features/catalog/create-product.feature`: scenarios for the main path, every §6 contract row, shop not ready (address, payout, both, no snapshot), `401`, `403`, an unknown `shopId` key and an idempotent replay. Tag them `@operation:createProduct @FR-CAT-001 @FR-CAT-002 @FR-CAT-004 @FR-CAT-005 @FR-CAT-020 @FR-CAT-022 @FR-CAT-023 @FR-SHOP-011 @FR-ROLE-003 @FR-ROLE-004 @UC-005`.
      - Regenerate `web/packages/api-client`.
      (design §3; D-2, D-3, D-7, D-14; TAC-012-8)
      Done when: Spectral shows 0 errors, the event schemas are valid JSON Schema 2020-12, the vi/en key-parity check passes, the client regenerates with no manual edits, and `tests/contract` discovers the new scenarios (red).
- [ ] T2 — Errors building block:
      - `FieldError.Args` (`JsonIgnore`).
      - `MessageCatalog.Format(code, language, args)`, with numbers formatted per language.
      - `ApiErrorResponder` uses it.
      (design §5.7; D-7)
      Done when: `HiveSpace.BuildingBlocks.Errors.Tests` pass for a message with `{max}` in vi (`100.000.000`) and en (`100,000,000`), a code without args unchanged, and `Args` absent from the serialized JSON.
- [ ] T3 — Identity `ShopChanged` per part:
      - `Shop.SetPickupAddress` / `SetPayout` report a flip of either flag and bump `ProfileVersion`.
      - The payload gains `pickupAddressSet` / `payoutSet`.
      - FEAT-010's event tests are updated to the new send rule.
      (design §3.5, §5.8; D-2; AC-012-4.5 producer side)
      Done when: Identity unit and integration tests pass:
      - saving the address first writes one `ShopChanged` (address true, payout false, `setupComplete` false);
      - then saving the payout writes one more (both true, `setupComplete` true);
      - re-saving either writes none;
      - every row validates against the updated schema and carries no address or bank property.
- [ ] T4 — Shared .NET inbox consumer: `IInboxHandler`, `InboxDispatcher<TContext>.ProcessAsync`, `InboxConsumer<TContext>` (`ServiceBusProcessor`, manual complete or abandon, dead-letter on a malformed envelope, `traceparent` continued) and `AddInboxConsumer`. Add the AppHost subscription `catalog-events` → `catalog` (design §5.5; D-5; ADR-0002).
      Done when: `HiveSpace.BuildingBlocks.Messaging` tests (Testcontainers Postgres with a test `DbContext`) show:
      - a new event runs its handler and writes the inbox row in one commit;
      - a duplicate event id runs nothing;
      - a handler that throws leaves neither the inbox row nor its state change;
      - an event type with no handler writes only the inbox row.
      Also, the AppHost starts with the new subscription.
- [ ] T5 — Catalog schema:
      - Domain entities `ShopSnapshot`, `Product`, `ProductOption`, `Variant` (with `Money` `Price`) and `ProductAttributeValue`.
      - `CatalogDbContext` mapping.
      - Migration `Products` (five tables, checks, indexes, restrict FKs to the tree) with its down step.
      - `MigrationTests` extended.
      (design §4.1, §5.4)
      Done when: TAC-012-9 (Catalog) passes: the migration applies up, down and up after `SharedAttributeLists`; `dotnet ef migrations has-pending-model-changes` reports none; the checks reject a `product_attribute_values` row with both or neither of `ValueId`/`Text`, a `PriceAmount` of 0 and a `Status` other than `active`; deleting a referenced `attribute_values` row fails; the architecture tests stay green.
- [ ] T6 — Catalog domain rules:
      - `ProductLimits`, `TextCleaner.CleanMultiline`, `CategoryFacts`/`AttributeRule`.
      - `ProductValidator` covering every row of design §3.2, including attribute merging and the grid check.
      - `Product.Create`.
      - `ShopSnapshot.Apply`/`MissingParts`.
      (design §3.2, §5.2; FR-CAT-002, FR-CAT-004, FR-CAT-005, FR-CAT-020, FR-CAT-022, FR-CAT-023, FR-CUR-003; BR-012-3..9, BR-012-12; D-6, D-8, D-11)
      Done when: `Catalog.UnitTests` pass for:
      - AC-012-1.4, 1.5, 1.9–1.17, 2.1–2.4, 3.2 (a table over every limit at min−1 and max+1, with args), 3.3–3.5 and 3.7;
      - code points counted after NFC, and vi and en value names both matched;
      - TAC-012-5's version rule at domain level.
- [ ] T7 — Catalog shop snapshot:
      - `IShopSnapshotStore` + `EfShopSnapshotStore`.
      - `ApplyShopEventHandler`.
      - `ShopEventsInboxHandler`.
      - `AddInboxConsumer<CatalogDbContext>` in `AddCatalogInfrastructure`.
      (design §5.3–§5.5; D-2, D-5)
      Done when: Catalog integration tests drive `InboxDispatcher` with `ShopRegistered` and `ShopChanged` envelopes and show:
      - TAC-012-5 (duplicate and stale versions ignored; an unrelated type writes only the inbox row);
      - the projected flags match the payload;
      - the running AppHost projects a real shop registration and setup into `shop_snapshots`, checked by SQL.
- [ ] T8 — Catalog authentication:
      - `JwtBearer` (metadata address, issuer, `role` claim, no inbound mapping), the `seller` policy and `AddApiErrors`.
      - AppHost: `Auth__Issuer`, `Auth__MetadataAddress`, `WaitFor(identity)`.
      - Contract support: a fake issuer (discovery + JWKS from a per-run ES256 key) started for `catalog`, and a step helper that mints tokens with or without `Seller`.
      (design §5.6; D-4; FR-ROLE-003)
      Done when:
      - contract scenarios for `401` (no token, expired, wrong key) and `403` (no Seller role) pass (TAC-012-2 auth part, AC-012-1.6);
      - the category scenarios still pass anonymously;
      - on the AppHost, a seller-centre session's relayed token is accepted by Catalog.
- [ ] T9 — Create product:
      - Ports `IProductStore`, `ICatalogUnitOfWork` and `ICategoryReadStore.FindAsync`, with their EF adapters.
      - `EfCategoryUsage`, which replaces and deletes `EmptyCategoryUsage`.
      - `CreateProductHandler` (the order of checks in §3.1, the shared tree lock, outbox staging of `ProductChanged` v1 and `VariantCreated` per variant).
      - `SellerProductEndpoints` with decimal binding.
      - Contract steps in `tests/contract/steps/` that seed snapshots and categories by SQL.
      (design §3.1–§3.4, §5.3–§5.6; FR-CAT-001, FR-SHOP-011, FR-ROLE-004; UC-005 main 1–4, exc 4a, 4b; D-1, D-3, D-10, D-12, D-13)
      Done when:
      - `create-product.feature` passes in full (AC-012-1.1–1.3, 1.5–1.10, 1.14, 2.1–2.3, 2.6, 3.1, 3.3–3.7, 4.1–4.3);
      - integration tests pass for AC-012-1.11, 1.12, 1.17, 2.4, 2.5 (outbox side), 4.5 and TAC-012-1 (replay and two concurrent same-key requests), TAC-012-2 (SQL-injection title), TAC-012-3 (outbox rows validated against the schemas; none on a refusal), TAC-012-6 (a create waits for an exclusive tree lock held by a test) and TAC-012-7;
      - FEAT-014's AC-014-2.5, 2.7 and 2.8 pass end-to-end with a real product in the leaf.
- [ ] T10 — Gateway: route `catalog-seller` (`/v1/seller/{**rest}`, default `authenticated` policy) (design §5.10).
      Done when: the gateway's `RoutingTests` pass a new case where an anonymous `POST /v1/seller/products` gets `401` and an authenticated one reaches the catalog cluster with the bearer token relayed.
- [ ] T11 — Inventory stock:
      - Migration `0002_stock` (up/down).
      - `domain.Stock` (`NewStock`, `Available`).
      - `app.HandleEvent` taking `{ID, Type, Data}`, with `VariantCreated` handling.
      - `store/postgres.Store.CreateStock` and `GetStock` (inbox + stock insert in one transaction, `ON CONFLICT DO NOTHING`).
      - `transport/events` passes `Data`.
      - The README is updated.
      (design §4.3, §5.9; FR-INV-001; D-9)
      Done when:
      - `go test -race ./services/inventory/...` passes table tests for `NewStock`/`Available` and an integration test for AC-012-2.5 (25 → on-hand 25, reserved 0, available 25), AC-012-2.6 (0), TAC-012-4 (the same event twice → one row, one inbox row; a second event id for the same variant → row unchanged) and TAC-012-9 (Inventory up, down, up);
      - `golangci-lint` (depguard) is clean;
      - on the AppHost, a product created through the gateway yields its stock rows in the inventory database within seconds.
- [ ] T12 — Seller-centre wiring (screen spec: [ui-design.md](ui-design.md#scr-sel-004--product-editor), mockups in [mockups/](mockups/)):
      - Build the design.md components not yet in `web/packages/ui`: `Modal`/`ConfirmModal` with `useModal()` (ADR-0022), `MoneyInput`, `VariantMatrix`, `Skeleton`, and `Combobox` (design.md §4.2).
      - `features/products/` (`index.ts`, `api.ts`) and the route `/products/new` (already in the sidebar).
      - The lazy category picker, attribute fields by kind, grid rebuilding, a per-session `Idempotency-Key`, mapping `details[].field` to inputs, the shop-not-ready panel with a settings link, the confirmation, the leave guard, and the category-change confirm dialog.
      - vi/en strings with key parity.
      (design §5.11; AC-012-1.2, 1.3, 1.4, 1.17, 1.18, 1.19, 2.2, 2.3, 2.4, 3.7, 4.4)
      Done when:
      - `pnpm turbo run lint typecheck test build` passes in `web/`, including Vitest specs for each listed AC and Sheriff boundaries;
      - on the local stack, a seller with a ready shop creates a product through `http://seller.localhost:5080/products/new` and sees the confirmation, and a seller without payout sees the panel naming it.
- [ ] T13 — Verify:
      - Every AC-012-* and TAC-012-1..9 in design §6 maps to a passing test or a recorded demonstration.
      - All of these are green: `dotnet build HiveSpace.slnx && dotnet test --solution HiveSpace.slnx`, the Go command in AGENTS.md, `tests/contract`, `tests/system` and the web pipeline.
      - RTM Test ref cells are left to acceptance verification.
      Done when: all of the above pass on a clean run, and the PR notes the FEAT-010 event change (design §8) and that `GetAvailability` stays a stub until FEAT-015.
