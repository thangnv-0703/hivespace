# Tasks: FEAT-018 — Keyword search, category browse and home

> Executes: docs/features/FEAT-018-keyword-search-category-browse-and-home/technical-design.md
> Status: pending · Last updated: 2026-12-07

- [ ] T1 — Contracts (design §3).
  - Rewrite `search-ai.yaml`: `searchProducts`, `listTopCategories`, and removal of the ping operation.
  - Add `catalog.proto`.
  - Add `StockChanged/v1`; add `createdAt` to `ProductChanged/v1`.
  - Add `search.price_range_invalid` with vi and en messages.
  - Regenerate the Python stubs and the web API client.

  Done when: spectral, `buf lint` and `buf breaking` pass; the generated code is up to date (CI drift check).
- [ ] T2 — Catalog (design §3.3, §3.4, §5.2):
  - `createdAt` in `ProductChangedData`;
  - `ICategoryTreeReader` and `EfCategoryTreeReader`;
  - `CategoryTreeGrpcService` on an h2c `grpc` endpoint.

  Done when:
  - integration tests show the outbox `ProductChanged` validates against the new schema with `createdAt` = `CreatedAt` (TAC-018-2);
  - a gRPC test over `valid-v1` streams every category, parents first, siblings by position, with names and images;
  - architecture tests pass.
- [ ] T3 — Inventory event (design §3.5, §4.2, §5.3; FR-CAT-018, BR-018-10):
  - migration `0004_stock_version`;
  - `StockChanged` staged in `CreateStock` and `ApplyStockChanges`;
  - `eventbus.NewEnvelope`.

  Done when: Go tests show:
  - one event per changed variant with the right `available` and an increasing `version`;
  - none for an unchanged variant or a repeated change id;
  - 0 for a retired variant;
  - the payload validates against the schema;
  - the migration applies up and down.
- [ ] T4 — Inventory outbox relay (design §5.3): `libs/go/eventbus` `Publisher`, `ClaimUnsent` and `MarkSent`, `RunOutboxRelay` started in `cmd/inventory`.

  Done when:
  - a Testcontainers test shows staged rows published in order and marked sent;
  - a failed send leaves them unsent and they are retried;
  - the message has `Subject` and an `eventType` property equal to the event type (TAC-018-2);
  - depguard passes.
- [ ] T5 — Wiring (design §3.6, §5.4):
  - AppHost: `searchdb`, `search-ai-events` subscription, Search-AI messaging and Catalog gRPC reference, Catalog `grpc` endpoint;
  - gateway: the `search` and `search-root` anonymous GET routes; remove the `search-ai` route.

  Done when:
  - gateway tests show anonymous GET to `/v1/search` and `/v1/search/categories/top` is forwarded to search-ai, a POST is not, and the Catalog gRPC port has no route (TAC-018-6);
  - the AppHost starts with every resource healthy.
- [ ] T6 — Search-AI foundation (design §4.1, §5.1):
  - `settings.py`, `db/`, Alembic `0001_read_model`;
  - `hivespace_common.errors` and the error handler;
  - lifespan with migration and subscription;
  - remove the ping slice.

  Done when:
  - the migration applies up and down on Testcontainers Postgres;
  - `search_fold('Áo Khoác Đồng')` = `ao khoac dong`;
  - mypy, ruff and import-linter pass.
- [ ] T7 — Search-AI indexing (design §5.1; FR-CAT-018, BR-018-2, BR-018-15): the `products`, `shops`, `stock` and `category_tree` consumers, plus `providers/catalog` with the start-up tree loader.

  Done when: Py-int tests pass for:
  - AC-018-2.4 and AC-018-8.7;
  - TAC-018-3 (duplicates and stale versions, including stale active after inactive);
  - the tree pull rewriting `category_path`;
  - a product indexed before the tree;
  - start-up with Catalog down, then recovered (TAC-018-5).
- [ ] T8 — Search-AI queries and routes (design §3.1, §3.2, §5.1; FR-SRCH-001..009, FR-SRCH-012, BR-018-4..10, BR-018-17).

  Done when:
  - Py-int tests pass for AC-018-1.4, 2.1–2.6, 3.1, 3.2, 4.4, 4.5, 4.7, 4.8, 5.3, 8.4–8.6;
  - route tests cover every §3.1 error, including the 503 on a database timeout.
- [ ] T9 — Contract scenarios: `contracts/features/search-ai/search.feature` and `top-categories.feature` with `@operation` tags. Extend the `tests/contract` runner to start Search-AI with its database and to seed it through events (design §6).

  Done when: `tests/contract` passes, with every "Contract" check in design §6 present.
- [ ] T10 — Storefront logic and data (design §5.5; BR-018-9, BR-018-12): `features/search/api.ts`, `searchQuery.ts`, the routes `/search` and `/categories/:categoryId`, and vi/en strings.

  Done when:
  - unit tests for AC-018-2.7, 4.6 (client side) and 6.2 (URL round-trip, page not stored) pass;
  - the locale parity check passes.
- [ ] T11 — Storefront screens (SCR-STF-001, SCR-STF-002). Build them from ui-design.md, produced by ui-design before this task:
  - `HomePage` (banner, `CategoryGrid`, feed);
  - `SearchResultsPage` with `CategoryTree`, Filter panel, `PriceFilter`, sort, `ResultCard` and "Load more";
  - `CategoryStrip` replacing `CategoryBar`;
  - `HeaderSearch` replacing the layout stubs.

  Done when:
  - component tests for AC-018-1.1–1.3, 1.5–1.7, 2.8, 3.3–3.7, 3.8, 5.1, 5.2, 5.4, 6.1 and 8.1–8.3 pass;
  - TAC-018-5 passes (image error → placeholder);
  - lint (Sheriff), typecheck and build pass;
  - `tests/system` checks that read the old category bar are updated and pass.
- [ ] T12 — E2E: extend the hero flow for UC-007 in `tests/e2e/features/` (main, alt 1a, alt 1b, exc 2a).
  - Anonymous home page, then a category tile, breadcrumb, sub-category and tree.
  - Keyword search with and without diacritics, price filter, sort, and "Load more".
  - Open a product and come back with the state kept.
  - A seller's change shows up within 60 s (AC-018-7.1, TAC-018-4).
  - Phone width with the Filter panel and a narrower strip.

  Done when: the scenarios pass on desktop and at 360 px against the local stack.
- [ ] T13 — Verify.
  - Reset local databases and re-seed (D-8).
  - Run every suite in AGENTS.md "Commands".
  - Measure TAC-018-1 with 10,000 Active products: generate them with `tools/datagen` if the seed has fewer, use 20 concurrent users for 60 s through the gateway, and record p50, p95 and p99 here.

  Done when: every AC and TAC in design §6 is shown to pass.
