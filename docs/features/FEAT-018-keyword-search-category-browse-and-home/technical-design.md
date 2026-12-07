# Technical Design: FEAT-018 — Keyword search, category browse and home

> Feature from: docs/implementation-plan.md · Epic: E5 Search-AI
> Business spec: [feature-spec.md](feature-spec.md) (Agreed 2026-12-07)
> Implements: FR-SRCH-001..012, FR-CAT-018, FR-CAT-021 (shown on screen), FR-LOC-007 (category names) · Realizes: UC-007 (main 1–4; alt 1a, 1b; exc 2a) · Screens: SCR-STF-001, SCR-STF-002 (designed by ui-design)
> Status: Verified · Date: 2026-12-07
> Diagram: [design-flow.html](design-flow.html) (interactive flow diagram, html-flow-diagram)

## 1. Intent

Search-AI stops being a stub. It keeps its own product read model in Postgres (ADR-0003). Four sources build it:

- Catalog's `ProductChanged`;
- Identity's shop events;
- a new Inventory event, `StockChanged`;
- the category tree, which Search-AI reads from Catalog over a new gRPC call.

On every start, Search-AI also replays every product and shop from a second new Catalog gRPC call, through the same version checks, so events the local broker lost or that predate the subscription are repaired (D-13).

Two public endpoints serve the storefront:

- `GET /v1/search` covers the home feed, keyword search and category browse.
- `GET /v1/search/categories/top` returns the ordered top-level categories for the strip and the home grid.

The storefront gains a home page, a results page that serves both `/search` and `/categories/{id}`, and a category strip that fits the screen width.

Answers to feature-spec §7:

| Question | Answer |
| :-- | :-- |
| Relevance, and Vietnamese without diacritics | Postgres full text with the `simple` configuration over `unaccent(lower(text))`. The title has weight A and the description weight B. Ranked with `ts_rank_cd` (D-2). |
| 60-second freshness, and the index behind or down | Events through the broker, applied within seconds. If the index is behind, results are stale until it catches up. Events lost by the broker are repaired by the start-up sync (D-13). If the search database is down, the endpoint returns `503 common.dependency_unavailable` and the page shows an error with Retry (D-9). |
| "Newest" | When the product was first listed: Catalog's `Product.CreatedAt`, now carried as `createdAt` on `ProductChanged` (D-4, user choice). |
| NFR-PERF-002 | §5.1 query plan and TAC-018-1 (p95 ≤ 500 ms at 20 users, 10,000 products). |
| "Sold out" without slowing the list | Inventory publishes `StockChanged` per variant; Search-AI keeps `available` per variant and computes the mark for the 20 rows of a page only (D-3, user choice). |
| Order of sub-categories and tree nodes | Category file order (`position`), as Catalog already returns it. |
| Ties in sort order, stable "Load more" | Every order ends with `product_id`, so pages never overlap for unchanged data. When data changes between pages, the client drops any card it already shows (D-5). |

## 2. Codebase context

- **Search-AI** (`services/search-ai`) is the Python lean template stub: FastAPI with `/v1/search-ai/ping` only. It has no database, no settings and no consumer. AppHost (`PythonServices.cs`) starts it with no database, no messaging and no subscription.
- **Pattern to copy:** Notification (`services/notification`):
  - `main.py` lifespan runs the Alembic migration, then starts `hivespace_common.eventbus.run_subscription`;
  - `hivespace_common.inbox.record` gives one-time processing;
  - `/health` and `/ready` endpoints.
- **Events in force:**
  - `ProductChanged/v1`, from Catalog: a full snapshot, live variants only, a monotonic `version`, no stock, no creation time.
  - `ShopRegistered/v1` and `ShopChanged/v1`, from Identity: a name. Only `ShopChanged` carries a `version`; it starts at 2.
  - `CategoryTreeChanged/v1`, from Catalog: carries only `changedAt`. "Consumers read the current tree" (FEAT-014 D-6).
  - None of these has a consumer outside Catalog today, so adding a required field to `ProductChanged` is non-breaking (dev-standards §7, as in FEAT-013 §3).
- **Catalog:**
  - `Product.CreatedAt` exists. `ProductEventStager.ProductChanged` builds the payload.
  - Categories are read one level at a time (`listCategories?parentId`, FEAT-014 D-4); each node has `LocalizedText` names, `position`, and `imageUrl` on top-level nodes.
  - Catalog hosts no gRPC server yet. It is only a client, of Inventory.
- **Inventory (Go):**
  - `stock(variant_id, on_hand, reserved, created_at, updated_at)` plus `outbox` and `inbox` tables. The last migration is `0003_stock_changes`.
  - Nothing writes or relays the outbox. `libs/go/eventbus` only receives.
  - Stock changes in two places: the `VariantCreated` consumer (`CreateStock`) and `ApplyStockChanges`.
- **.NET outbox wire format** (`libs/dotnet/.../Outbox.cs`): JSON envelope body, `ContentType application/json`, `Subject` = `eventType`, application properties `eventType` and `traceparent`. The Go publisher must match it.
- **Gateway:**
  - routes `/v1/search-ai/{**rest}` with no policy, so a session is required;
  - routes `/v1/categories/{**rest}` and `GET /v1/products/{**rest}` anonymously.
- **Conventions:**
  - public operations use `security: []` and the shared `AcceptLanguage` parameter;
  - `LocalizedText {vi, en}` is chosen by the client;
  - `Money {amount, currency}`, minor units; VND has none;
  - errors use the shared `Error {code, message, details}`, with codes in `contracts/errors/error-codes.yaml` and messages in `messages.{vi,en}.yaml`;
  - paging uses a 1-based `page`, as in `listMyProducts`.
- **Storefront:**
  - `features/home/HomePage.vue` is a stub;
  - `features/catalog/CategoryBar.vue` (walking skeleton) lists the root categories from Catalog in a scrolling row;
  - routes are `/` and `/products/:productId`;
  - `shared/layouts/StorefrontLayout.vue` holds stub search `Input`s, marked "search arrives with FEAT-018", and mounts `CategoryBar`.
- **Divergences (recorded):**
  - `docs/repo-structure.md` §2 lists `outbox` and `errors` in `hivespace_common`, and neither exists. This feature adds `hivespace_common.errors`, the shared Error body. The Python outbox is not needed: Search-AI publishes nothing.
  - repo-structure §4.4 names the slices `features/keyword_search/` and `features/indexing/` and the folder `db/`. This design follows those names.
  - `docs/architecture.md` §5.4 says `CategoryTreeChanged` is "used by NL interpretation". It is now also the trigger for browse (§8).

## 3. API contracts

Change the contracts first:

- `contracts/openapi/search-ai.yaml`;
- `contracts/proto/hivespace/catalog/v1/catalog.proto` (new: `ListCategoryTree` and `ListProducts`);
- `contracts/events/StockChanged/v1.schema.json` (new);
- `contracts/events/ProductChanged/v1.schema.json`;
- `contracts/errors/*`.

### 3.1 `GET /v1/search` (`searchProducts`)

Public (`security: []`, BR-018-1). No side effects. Parameters:

| Name | Type | Rule |
| :-- | :-- | :-- |
| `q` | string, ≤ 200 chars | Trimmed. Blank means no keyword. |
| `categoryId` | integer | A category id, the Catalog/Tiki key. |
| `minPrice`, `maxPrice` | integer ≥ 0 | Amount in minor units of `currency` (BR-018-8). |
| `currency` | string `^[A-Z]{3}$`, default `VND` | The currency of the price bounds, so they are never a bare number (dev-standards §5 Money, D-12). Only the configured currency (`VND`) is accepted. |
| `sort` | `relevance` \| `newest` \| `price_asc` \| `price_desc` | Default `relevance` with `q`, else `newest` (BR-018-5). |
| `page` | integer ≥ 1 | Default 1. The page size is fixed at 20 (BR-018-6). |

Modes (BR-018-7):

| `q` | `categoryId` | Mode |
| :-- | :-- | :-- |
| — | — | Home feed, or all products (FR-SRCH-012) |
| set | — | Keyword search (FR-SRCH-001/002) |
| — | set | Category browse, with every category below it (FR-SRCH-003) |
| set | set | Refused |

`200` `SearchResults`:

```json
{
  "items": [
    {
      "productId": "uuid",
      "title": "Áo khoác gió nam",
      "shop": { "id": "uuid", "name": "Shop A" },
      "price": { "min": { "amount": 150000, "currency": "VND" }, "max": { "amount": 350000, "currency": "VND" } },
      "soldOut": false
    }
  ],
  "page": { "page": 1, "pageSize": 20, "total": 57 },
  "category": {
    "id": 1795,
    "name": { "vi": "Áo khoác", "en": "Jackets" },
    "path": [ { "id": 915, "name": { "vi": "Thời trang nam", "en": "Men's fashion" } } ],
    "children": [ { "id": 1796, "name": { "vi": "…", "en": "…" }, "isLeaf": false } ]
  }
}
```

- `items`: Active products only (BR-018-2), at most 20. `price.min` equals `price.max` when every variant costs the same (AC-018-5.2). `soldOut` follows the rule in §5.1.
- `shop.name` is `null` while the shop snapshot is missing. The card then shows no shop name until the event arrives. It has no image or rating fields (BR-018-11).
- `page`: the shared `PageMeta` (`shared/components.yaml`), as in `listMyProducts`. `page.total` is the count of every match, not just this page. A page past the last has `items: []` and the real total.
- `category`: present only in browse mode. `path` runs from the top level down to the parent, without the category itself, for the breadcrumb (AC-018-3.3). `children` are the direct sub-categories in file order (AC-018-3.4), each with `isLeaf` (no sub-categories below it) so the left list knows which can expand (AC-018-3.5); a leaf has `[]`.

Errors:

| Status | Code | When |
| :-- | :-- | :-- |
| 400 | `common.validation_failed` | One `details` entry per invalid field, `{field, code}`, the way `listMyProducts` reports `catalog.page_invalid`: `search.category_with_query` (`q` together with `categoryId`), `search.sort_invalid` (`sort=relevance` without `q`, or an unknown `sort`), `search.price_invalid` (a price that is not an integer ≥ 0), `search.currency_invalid` (not the configured currency), `search.page_invalid` (not an integer ≥ 1), `search.query_too_long` (`q` longer than 200). |
| 400 | `search.price_range_invalid` | `minPrice` > `maxPrice` (BR-018-9, AC-018-4.6). |
| 404 | `common.not_found` | `categoryId` is not a known category. |
| 503 | `common.dependency_unavailable` | The search database failed or timed out (D-9). |

### 3.2 `GET /v1/search/categories/top` (`listTopCategories`)

Public. No side effects. `200`:

```json
{ "items": [ { "id": 915, "name": { "vi": "…", "en": "…" }, "imageUrl": "https://salt.tikicdn.com/…" } ] }
```

- Every top-level category, including those with no active products (BR-018-16, BR-018-17).
- Ordered by the count of Active products in the category and in every category below it, highest first. Ties keep the file `position` (AC-018-8.4..8.6). The count is not returned.
- `imageUrl` is the same value Catalog returns. `null` means the placeholder (FEAT-014 D-10).
- `503 common.dependency_unavailable` covers both a failed database and a tree that has not been loaded yet.

### 3.3 gRPC `hivespace.catalog.v1.CatalogService` (new): `ListCategoryTree` and `ListProducts`

```proto
service CatalogService {
  // Streams every category, parents before children, siblings in file order. Anonymous, internal ingress only.
  rpc ListCategoryTree(ListCategoryTreeRequest) returns (stream CategoryNode);
  // Pages every product, Active and Inactive, ordered by product id, to rebuild read models (D-13).
  // Anonymous, internal ingress only. page_size 1..500 (0 means 500), otherwise INVALID_ARGUMENT with
  // ErrorInfo {reason "catalog.invalid_argument"}; a malformed after_product_id is INVALID_ARGUMENT too.
  rpc ListProducts(ListProductsRequest) returns (ListProductsResponse);
}
message ListCategoryTreeRequest {}
message CategoryNode {
  int32 id = 1;
  optional int32 parent_id = 2; // unset for a top-level category
  string name_vi = 3;
  string name_en = 4;
  int32 position = 5;
  optional string image_url = 6;
}
message ListProductsRequest {
  string after_product_id = 1; // empty: from the start
  int32 page_size = 2;
}
message ListProductsResponse {
  repeated ProductSnapshot products = 1;
  string next_after_product_id = 2; // empty: no more pages
}
message ProductSnapshot {
  // The same content and version as the product's latest ProductChanged (§3.4), minus attributes and options.
  string product_id = 1;
  string shop_id = 2;
  int32 category_id = 3;
  string title = 4;
  string description = 5;
  string status = 6;                       // "active" | "inactive"
  repeated VariantPrice variants = 7;      // live variants only
  int32 version = 8;
  google.protobuf.Timestamp created_at = 9;
  ShopRef shop = 10;                       // unset when Catalog has no snapshot of the shop
}
message VariantPrice {
  string variant_id = 1;
  hivespace.common.v1.Money price = 2;
}
message ShopRef {
  string shop_id = 1;
  string name = 2;
  int32 version = 3;                       // Catalog's ShopSnapshot.Version: 1 from ShopRegistered, then ShopChanged's
}
```

- The server streams so that about 6,100 nodes (≈ 1 MB) never meet the 4 MB message limit.
- Python stubs are regenerated into `libs/python/hivespace_contracts`; the C# server code comes from `Grpc.Tools` in `Catalog.Api`.
- `ListCategoryTree` errors: `UNAVAILABLE` or `INTERNAL` only; there is no input to validate.
- `ListProducts` reads one page in one `AsNoTracking` query with its live variants and the left-joined shop snapshot. It carries nothing that a buyer cannot see through REST, apart from the inactive status.

### 3.4 Event `ProductChanged/v1`, changed

- Add `"createdAt": { "type": "string", "format": "date-time" }` to `properties` and to `required`. It is the product's `CreatedAt` and never changes.
- No consumer exists before this feature, so no `v2` is needed.

### 3.5 Event `StockChanged/v1`, new (producer: inventory)

```json
{
  "title": "StockChanged v1 (producer: inventory). A variant's sellable quantity (on-hand minus reserved, 0 when retired) after any change. One event per variant; correlation id is the variant id. Consumers drop a version not higher than the one they hold.",
  "required": ["variantId", "available", "version", "changedAt"],
  "properties": {
    "variantId": { "type": "string", "format": "uuid" },
    "available": { "type": "integer", "minimum": 0 },
    "version":   { "type": "integer", "minimum": 1 },
    "changedAt": { "type": "string", "format": "date-time" }
  },
  "additionalProperties": false
}
```

Staged in the same transaction as the write:

- `CreateStock` stages one event when a row is inserted, with `version` 1.
- `ApplyStockChanges` stages one per variant whose `on_hand` changed or that was retired. A repeated change id stages nothing.
- Reservation features (FEAT-017 and later) must stage it too (§8).

### 3.6 Gateway

Replace the `search-ai` route:

```json
"search": { "ClusterId": "search-ai", "AuthorizationPolicy": "anonymous", "Match": { "Path": "/v1/search/{**rest}", "Methods": ["GET"] } },
"search-root": { "ClusterId": "search-ai", "AuthorizationPolicy": "anonymous", "Match": { "Path": "/v1/search", "Methods": ["GET"] } }
```

- GET only, so FEAT-019's `/v1/search/nl` gets its rate-limit policy separately.
- The `/v1/search-ai/ping` route and operation go away. Their only users are the template `ping` test and contract scenario, which are removed along with them.

### 3.7 Error codes

`error-codes.yaml`: `search.price_range_invalid: { http: 400 }`. Messages:

- vi: "Giá tối thiểu phải nhỏ hơn hoặc bằng giá tối đa."
- en: "The minimum price must not be above the maximum price."

The detail codes `search.category_with_query`, `search.sort_invalid`, `search.price_invalid`, `search.currency_invalid`, `search.page_invalid` and `search.query_too_long` are added as `{ http: 400 }`, as Catalog's detail codes are. Each gets a vi and an en message (NFR-L10N-004 parity).

## 4. Schema changes

### 4.1 Search-AI: new database `searchdb`, Alembic `0001_read_model`

Conceptual entity: the Search-AI product read model (ADR-0003, architecture §5.2). Every table below is a projection of data owned elsewhere.

```sql
CREATE EXTENSION IF NOT EXISTS unaccent;

-- Immutable wrapper so the expression can be used in stored columns (unaccent() itself is STABLE).
CREATE FUNCTION search_fold(text) RETURNS text
  LANGUAGE sql IMMUTABLE PARALLEL SAFE
  AS $$ SELECT public.unaccent('public.unaccent'::regdictionary, lower($1)) $$;

CREATE TABLE inbox (event_id uuid NOT NULL, consumer varchar(200) NOT NULL, processed_at timestamptz NOT NULL,
                    PRIMARY KEY (event_id, consumer));

CREATE TABLE categories (
  id         integer PRIMARY KEY,
  parent_id  integer NULL,
  name_vi    text NOT NULL,
  name_en    text NOT NULL,
  position   integer NOT NULL,
  image_url  text NULL,
  path       integer[] NOT NULL          -- ids from the top level down to and including this one
);
CREATE INDEX ix_categories_parent ON categories (parent_id, position);

CREATE TABLE shops (shop_id uuid PRIMARY KEY, name text NOT NULL, version integer NOT NULL);

CREATE TABLE products (
  product_id     uuid PRIMARY KEY,
  shop_id        uuid NOT NULL,
  category_id    integer NOT NULL,
  category_path  integer[] NOT NULL DEFAULT '{}',   -- from categories.path; '{}' until the tree is known
  title          text NOT NULL,
  description    text NOT NULL,
  prices         bigint[] NOT NULL,                 -- every live variant's amount, minor units
  min_price      bigint NOT NULL,
  max_price      bigint NOT NULL,
  currency       char(3) NOT NULL,
  created_at     timestamptz NOT NULL,
  version        integer NOT NULL,
  document       tsvector GENERATED ALWAYS AS (
                   setweight(to_tsvector('simple', search_fold(title)), 'A') ||
                   setweight(to_tsvector('simple', search_fold(description)), 'B')) STORED
);
CREATE INDEX ix_products_document ON products USING gin (document);
CREATE INDEX ix_products_category_path ON products USING gin (category_path);
CREATE INDEX ix_products_created ON products (created_at DESC, product_id);
CREATE INDEX ix_products_min_price ON products (min_price, product_id);
CREATE INDEX ix_products_max_price ON products (max_price DESC, product_id);

CREATE TABLE product_versions (product_id uuid PRIMARY KEY, version integer NOT NULL);  -- survives deactivation

CREATE TABLE product_variants (variant_id uuid PRIMARY KEY, product_id uuid NOT NULL);
CREATE INDEX ix_product_variants_product ON product_variants (product_id);

CREATE TABLE variant_stock (variant_id uuid PRIMARY KEY, available bigint NOT NULL, version bigint NOT NULL);
```

- `products` holds Active products only. A `status: inactive` snapshot deletes the row and its `product_variants`. `product_versions` keeps the highest version seen, so a stale `active` snapshot that arrives late cannot bring back a deactivated product (TAC-018-3).
- `variant_stock` has no foreign key: a `StockChanged` can arrive before the product's first `ProductChanged`.
- `shops.version`: `ShopRegistered` is stored as version 1, and `ShopChanged` carries 2 or more.
- `pg_trgm` and `vector` are not created here; FEAT-019 adds them (D-2).
- Down: drop everything above.

### 4.2 Inventory: `0004_stock_version`

```sql
ALTER TABLE stock ADD COLUMN version bigint NOT NULL DEFAULT 1;
```

Every update to a row sets `version = version + 1`. Down drops the column. Existing rows start at 1; the local reset (D-8) makes that moot.

### 4.3 Catalog

No schema change. `CreatedAt` is already stored.

## 5. Component design

### 5.1 Search-AI (Python, lean, repo-structure §4.4)

| Piece | Responsibility |
| :-- | :-- |
| `settings.py` | `DATABASE_URL`, `MESSAGING` connection, `EVENTS_TOPIC`, `EVENTS_SUBSCRIPTION`, the Catalog gRPC address, and the query timeout (2 s). |
| `db/` | Engine and session (`create_engine`, `migrate` as in Notification), plus the repositories used by the features. |
| `main.py` | Lifespan: migrate; start the subscription; start the start-up sync (`features/indexing/sync.py`) in the background. `/health`, `/ready`. Maps `hivespace_common.errors` exceptions to the shared Error body with localized messages. |
| `features/indexing/consumer.py` | Dispatches by `eventType`. Each event is one transaction: `inbox.record` plus its effect. A duplicate does nothing (NFR-REL-005). |
| `features/indexing/sync.py` | The start-up sync (D-13), one background task per start: (1) load the tree as `category_tree.py` does, every start rather than only when empty; (2) page `ListProducts` 500 at a time from the empty cursor; each page is one transaction that applies every `shop` through `shops.py` and every product through `products.py`, with the same version checks as the events. It retries a failed call with backoff (1 s doubling to 60 s) and resumes from the last committed cursor; once the last page is applied it logs the counts and ends. Events keep being consumed while it runs; the version checks make the order irrelevant. |
| `features/indexing/products.py` | `ProductChanged`, and each `ProductSnapshot` from the sync. Drop it if `version` ≤ `product_versions.version`. Otherwise upsert `product_versions`, then for `active`: upsert `products` (prices, min, max, `created_at`, `category_path` from `categories.path`, or `'{}'` if the category is unknown) and replace `product_variants`. For `inactive`: delete from `products` and `product_variants`. |
| `features/indexing/shops.py` | `ShopRegistered` inserts the shop at version 1 if absent. `ShopChanged` and a sync `ShopRef` upsert it when their version is higher. |
| `features/indexing/stock.py` | `StockChanged` upserts `variant_stock` when its version is higher. |
| `features/indexing/category_tree.py` | On `CategoryTreeChanged`, and from the start-up loader: stream the tree, compute each `path`, and in one transaction replace `categories`, then run `UPDATE products SET category_path = c.path FROM categories c WHERE c.id = products.category_id`. A failed pull raises, so the message is retried by the broker (its inbox row is not committed). |
| `providers/catalog/` | `CategoryTreeSource` and `ProductSnapshotSource` protocols plus the gRPC implementation (10 s deadline per call; the tree stream is consumed fully before any write). The only module that imports `grpc` and the Catalog stubs (import-linter). |
| `features/keyword_search/router.py` | The two routes, parameter validation, response models (Pydantic). |
| `features/keyword_search/queries.py` | Builds the SQL below. |

Search query (one statement for the page, one `count(*)` with the same `WHERE`):

```sql
-- WHERE, every part only when its parameter is present
p.document @@ websearch_to_tsquery('simple', search_fold(:q))          -- FR-SRCH-001/002
AND p.category_path @> ARRAY[:category_id]                              -- FR-SRCH-003, BR-018-4
AND EXISTS (SELECT 1 FROM unnest(p.prices) x WHERE x BETWEEN :min AND :max)  -- FR-SRCH-005, BR-018-8 (open bound = no limit)
-- ORDER BY
relevance:  ts_rank_cd(p.document, query) DESC, p.created_at DESC, p.product_id
newest:     p.created_at DESC, p.product_id
price_asc:  p.min_price ASC, p.product_id
price_desc: p.max_price DESC, p.product_id
LIMIT 20 OFFSET (:page - 1) * 20
```

- Shop names and the sold-out mark are read for the ≤ 20 rows of the page only:

  ```sql
  sold_out = EXISTS (SELECT 1 FROM product_variants v WHERE v.product_id = p.product_id)
         AND NOT EXISTS (SELECT 1 FROM product_variants v LEFT JOIN variant_stock s USING (variant_id)
                         WHERE v.product_id = p.product_id AND (s.variant_id IS NULL OR s.available > 0))
  ```

  A variant with no stock row counts as available, the same rule as FEAT-015 D-3. Sold out never changes the order (BR-018-10).
- `websearch_to_tsquery` ANDs the words, so "áo khoác" and "ao khoac" both fold to `'ao' & 'khoac'` and match "Áo khoác gió nam" (AC-018-2.1, 2.3). A query that folds to no lexeme, such as punctuation only, returns 0 results, not an error.
- Browse mode also reads the category with its `path` names and its `children`, ordered by `position`.
- Top categories:

  ```sql
  SELECT c.id, c.name_vi, c.name_en, c.image_url, count(p.product_id) AS n
  FROM categories c LEFT JOIN products p ON p.category_path[1] = c.id
  WHERE c.parent_id IS NULL GROUP BY c.id ORDER BY n DESC, c.position;
  ```

- Performance (NFR-PERF-002): the GIN indexes serve the keyword and category filters, and 10,000 rows fit in memory. The page and the count run on one connection. The statement timeout is 2 s, after which the endpoint answers 503. No cache.

### 5.2 Catalog (.NET)

| Piece | Responsibility |
| :-- | :-- |
| `ProductEventStager` / `ProductChangedData` | Add `CreatedAt` (`product.CreatedAt`). Integration tests validate the payload against the updated schema. |
| `Catalog.Application/Abstractions/Persistence/ICategoryTreeReader.cs` | New port: every category with id, parent, names, position and image, parents first, then by position. |
| `Catalog.Infrastructure/Persistence/EfCategoryTreeReader.cs` | One `AsNoTracking` query, ordered by depth (recursive CTE) and position. |
| `Catalog.Application/Abstractions/Persistence/IProductSnapshotReader.cs` | New port (one per file, `PortLayoutTests`): `ListAsync(Guid? after, int size)` returns products ordered by id with live variants, `CreatedAt`, `Version` and the shop snapshot's name and version. |
| `Catalog.Infrastructure/Persistence/EfProductSnapshotReader.cs` | One `AsNoTracking` query per page, keyed on `Id > after`. |
| `Catalog.Api/Grpc/CatalogGrpcService.cs` | Implements `ListCategoryTree` by writing each node to the stream, and `ListProducts` with the page-size check (`google.rpc.ErrorInfo` on `INVALID_ARGUMENT`). Anonymous. |
| `Program.cs` | `AddGrpc()`, `MapGrpcService<CatalogGrpcService>()`, and a second Kestrel endpoint `grpc` with HTTP/2 only (h2c), from configuration. |

### 5.3 Inventory (Go)

| Piece | Responsibility |
| :-- | :-- |
| `migrations/0004_stock_version` | §4.2. |
| `internal/domain` | `StockChanged` fact `{VariantID, Available, Version, ChangedAt}`, built from a `Stock` after a write. No JSON here (domain imports nothing from `internal/`). |
| `internal/store/postgres/stock.go` | `CreateStock` and `ApplyStockChanges` bump `version` and insert one `outbox` row per changed variant in the same transaction. The envelope is built through `eventbus.NewEnvelope` (UUID v7 id, producer `inventory`, correlation id = variant id, `traceparent` from the context). |
| `internal/store/postgres/outbox.go` | `ClaimUnsent(ctx, n)` with `FOR UPDATE SKIP LOCKED` ordered by `occurred_at`, and `MarkSent`. |
| `libs/go/eventbus/publisher.go` | `Publisher` over `azservicebus.Sender`, with the same wire format as the .NET outbox (§2). `NewEnvelope` helper. No service concept. |
| `internal/app/relay.go` | `RunOutboxRelay(ctx, store, publisher)`: poll every 500 ms, publish in order, mark sent; on error, log and retry next tick (at-least-once). |
| `cmd/inventory` | Starts the relay beside the HTTP and gRPC servers and the subscription. |

### 5.4 AppHost

- `Infrastructure.cs`: `topic.AddServiceBusSubscription("search-ai-events", "search-ai")`.
- `PythonServices.cs` (search-ai):
  - `searchdb`; `DATABASE_URL`;
  - `.WithReference(infra.Messaging)`, `EVENTS_TOPIC`, `EVENTS_SUBSCRIPTION=search-ai`;
  - `CATALOG_GRPC` = Catalog's `grpc` endpoint;
  - `WaitFor` for the database and messaging.

  The method then needs the Catalog resource, which changes the call order in `AppHost.cs`.
- `DotnetServices.cs`: Catalog gets `.WithHttpEndpoint(name: "grpc", env: "Kestrel__Endpoints__Grpc__Port")` or its equivalent; implementation picks the variant that matches how Inventory's `grpc` endpoint is declared.
- `GoServices.cs`: Inventory already references messaging. The sender uses the same connection.

### 5.5 Storefront

New feature folder `web/apps/storefront/src/features/search/`. Only its `api.ts` imports the generated client (Sheriff):

| Piece | Responsibility |
| :-- | :-- |
| `api.ts` | `searchProducts(params)`, `fetchTopCategories()`. Maps `search.price_range_invalid` to its own outcome. |
| `searchQuery.ts` (pure, unit-tested) | URL ⇄ state: `q`, `minPrice`, `maxPrice`, `sort` in the query string; `categoryId` from the path. Drops `sort=relevance` without `q`, drops blank `q`, rejects min > max before any request (BR-018-9, BR-018-12). |
| `SearchResultsPage.vue` | Routes `/search` and `/categories/:categoryId`. Breadcrumb (`Home › Search for "…"`, or the category path); in browse mode the left panel holds `CategoryTree` and `PriceFilter` (desktop), or the sub-categories stay on the page and the "Filter" panel holds `PriceFilter` (phone); a leaf category (`children: []`) has neither panel (BR-018-18); sort menu (relevance only with `q`); results grid; total; "Load more"; empty, error and loading states. |
| `CategoryTree.vue` | Lists the current category's direct sub-categories from the response `category.children`. A child with `isLeaf: false` expands in place; deeper levels load lazily through Catalog `listCategories?parentId`, through `features/catalog`'s `index.ts` (AC-018-3.5). |
| `ResultCard.vue` | Placeholder image, title, price or range through `formatMoney`, "No reviews yet", shop name, "Sold out" badge; links to `/products/{id}`. |
| `CategoryStrip.vue` | Replaces the skeleton `CategoryBar` in `StorefrontLayout`. One line, no scrollbar: renders every item, measures with a `ResizeObserver`, and hides the ones that overflow (AC-018-8.1, 8.2). Data from `fetchTopCategories`. |
| `features/home/HomePage.vue` | Banner (vi/en strings, call to action scrolls to `#categories`); `CategoryGrid` (tiles with `imageUrl` or the placeholder, which is also used when an image fails to load); newest feed (`searchProducts({sort:'newest'})`) with "Load more". |

- "Load more" fetches `page + 1` and appends, skipping any `productId` already shown. The page number is not written to the URL (BR-018-12).
- Changing a filter or the sort replaces the URL query and starts again from page 1 (AC-018-6.2).
- `HeaderSearch.vue`, exported through `index.ts`, replaces the two stub `Input`s in `StorefrontLayout.vue` (desktop row and phone drop-down). It submits to `/search?q=…`, ignores blank input (AC-018-2.7), and shows the current `q` on the results page.
- The skeleton `CategoryBar` and its `fetchCategories` usage are removed. `tests/system` and E2E checks that read `data-testid="category"` move to the strip.

## 6. Acceptance criteria mapping

Levels:

- **Py-int**: Search-AI pytest against a Testcontainers Postgres, with events fed to the consumer functions.
- **Contract**: `contracts/features/search-ai/*.feature` through `tests/contract`. Events are published to the emulator, or the database is seeded through the consumers.
- **Web**: Vitest.
- **E2E**: Playwright journey in `tests/e2e/features/`.

| AC (from feature-spec.md) | Technical checks that prove it |
| :-- | :-- |
| AC-018-1.1 | Contract: `GET /v1/search` with no token and no parameters → 200, 20 items newest first. Web: home shows the banner, then the grid, then the feed. E2E: anonymous home page. |
| AC-018-1.2 | Contract: `listTopCategories` returns `imageUrl` or `null`. Web: a tile with `imageUrl` renders the image and name; `null` or an image `error` renders the placeholder. |
| AC-018-1.3 | Web: with locale vi or en, tile names, strip names and banner text use that language; the card title and shop name are unchanged. |
| AC-018-1.4 | Py-int: 25 products → page 1 has 20, page 2 has 5, `page.total` 25. Web: "Load more" appends page 2. |
| AC-018-1.5 | Contract: empty index → 200, `items: []`, `page.total: 0`. Web: banner and grid show, with the feed's "no products yet" text. |
| AC-018-1.6 | Web: the call to action scrolls to the category grid. |
| AC-018-1.7 | Web: a tile links to `/categories/{id}`. |
| AC-018-2.1 | Py-int and Contract: "Áo khoác gió nam" is found by `q=áo khoác`. |
| AC-018-2.2 | Py-int: a product whose description alone has the word is found. |
| AC-018-2.3 | Py-int and Contract: `q=ao khoac` finds "Áo khoác gió nam"; `q=dong ho` finds "Đồng hồ". |
| AC-018-2.4 | Py-int: after `ProductChanged` with `status: inactive`, a matching search does not return it. |
| AC-018-2.5 | Py-int: title match ranks above description-only match; default sort with `q` is relevance. |
| AC-018-2.6 | Py-int: 45 matches → `page.total` 45, 20 items; page 3 has 5. Web: "Load more". |
| AC-018-2.7 | Web (`searchQuery` and the header box): blank or spaces-only input makes no request and no navigation. Contract: `q=%20%20` is treated as no keyword (the home feed). |
| AC-018-2.8 | Web: with `q`, the breadcrumb reads `Home › Search for "<q>"`, with no tree and no sub-category list. Contract: `q` with `categoryId` → 400 `common.validation_failed` with detail `search.category_with_query`. |
| AC-018-3.1 | Py-int: products in a category and in its grandchild are both returned for the category. |
| AC-018-3.2 | Py-int: browse default order is `created_at` desc. Contract: `categoryId` with `sort=relevance` → 400 with detail `search.sort_invalid`. Web: the sort menu has no relevance without `q`. |
| AC-018-3.3 | Contract: browse response `category.path` lists the levels top-down. Web: breadcrumb `Home › Thời trang nam › Áo khoác`, each level linked. |
| AC-018-3.4 | Contract: `category.children` in file order, each with `isLeaf`; a leaf has `[]`. Web: list shown only when not empty (left on desktop, above the results on a phone), each item linked. |
| AC-018-3.5 | Web: `CategoryTree` lists only `category.children`; a child with `isLeaf: false` expands on demand through `listCategories`, a leaf child has no toggle; with `children: []` neither the left panel nor the price filter renders (BR-018-18). |
| AC-018-3.6 | Web: pressing a category in the left list, at any level, navigates to `/categories/{id}`, keeping price and sort and dropping nothing else. |
| AC-018-3.7 | Web (phone viewport) and E2E at 360 px: breadcrumb and sub-categories stay on the page, the price filter is in the "Filter" panel; a leaf has no "Filter" button. |
| AC-018-3.8 | Contract: a category with no Active product at or below it → 200, `page.total: 0`. Web: the no-results message. |
| AC-018-4.1 | Removed in feature-spec (Q16). Nothing to prove; AC-018-2.8 covers the absence of a category filter. |
| AC-018-4.2 | Removed in feature-spec (Q14). Replaced by AC-018-3.4..3.6. |
| AC-018-4.3 | Removed in feature-spec (Q14). Replaced by AC-018-3.3. |
| AC-018-4.4 | Py-int and Contract: variants 150,000 and 350,000, `maxPrice=200000` → returned. |
| AC-018-4.5 | Py-int: every variant above `maxPrice` → not returned; variants 100,000 and 500,000 with range 200,000–300,000 → not returned. |
| AC-018-4.6 | Contract: `minPrice=300000&maxPrice=200000` → 400 `search.price_range_invalid`. Web: the message beside the price fields, no request, current results kept. |
| AC-018-4.7 | Py-int: `price_asc` by lowest variant price, `price_desc` by highest, `newest` by `createdAt`, each with `product_id` last. |
| AC-018-4.8 | Py-int: keyword plus price plus sort, and category plus price plus sort, return only items meeting every condition, in order. |
| AC-018-5.1 | Contract: an item has `title`, `price`, `shop.name`. Web: card shows the placeholder image and "No reviews yet". |
| AC-018-5.2 | Contract: two prices → `min` ≠ `max`; one → equal. Web: range or single price formatted as VND. |
| AC-018-5.3 | Py-int: every variant at `available: 0` → `soldOut: true` and the same position as without stock data. Inventory Go test: `StockChanged` staged with `available` 0 when stock is set to 0 or the variant is retired. Web: "Sold out" badge. |
| AC-018-5.4 | Web: card links to `/products/{productId}`. E2E: from results to the product page. |
| AC-018-6.1 | Web: `page.total: 0` shows the no-results text with the broaden suggestion. |
| AC-018-6.2 | Web (`searchQuery`): state round-trips through the URL; the page is not stored. E2E: search with filters and sort, open a product, go back → same state and first 20; reload gives the same. |
| AC-018-7.1 | E2E (TAC-018-4): a seller creates, edits, deactivates and reactivates a product; each change is visible in search within 60 s. |
| AC-018-8.1 | Web: strip renders on every storefront route, one line, `overflow: hidden`, no scrollbar; overflowing items are not rendered visible. |
| AC-018-8.2 | Web: at a narrower width, fewer items are visible. E2E at 360 px. |
| AC-018-8.3 | Web: a strip item links to `/categories/{id}`. |
| AC-018-8.4 | Py-int: top categories with 120, 85 and 3 Active products (counting descendants) are ordered in that order. |
| AC-018-8.5 | Py-int: two roots with the same count keep `position` order. |
| AC-018-8.6 | Py-int: a root with no products is returned after all roots with products. Contract: its browse returns `page.total: 0`. |
| AC-018-8.7 | Py-int: after create, deactivate and reactivate events, the order changes. E2E: covered by TAC-018-4's timing. |

Technical criteria:

- **TAC-018-1 (NFR-PERF-002).** Given 10,000 Active products in the index and 20 concurrent users, when they run a mix of keyword, browse, price-filtered and sorted searches through the gateway for 60 s, then 95% complete within 500 ms. Measured locally once and recorded in tasks.md; not a CI gate.
- **TAC-018-2 (ADR-0002, dev-standards §7).** Given a product is created, edited or its status changed, then the outbox `ProductChanged` validates against the updated schema and has `createdAt` equal to the product's creation time. Given a stock row is created, changed or retired, then exactly one `StockChanged` per changed variant is staged in the same transaction, validates against its schema, and the relay publishes it with `Subject` = `StockChanged`.
- **TAC-018-3 (NFR-REL-005, ADR-0003).** Given any consumed event is delivered twice, the read model is unchanged by the second. Given a `ProductChanged`, `ShopChanged` or `StockChanged` whose version is not higher than the stored one, it is ignored, including an older `active` snapshot after an `inactive` one.
- **TAC-018-4 (FR-CAT-018).** Given the local stack, when a seller changes a product, then the change is reflected in `GET /v1/search` within 60 s.
- **TAC-018-5 (NFR-REL-008).** Given a category image URL that fails to load, the tile shows the placeholder and the page keeps working. Given Catalog's gRPC is down when Search-AI starts, Search-AI still starts, keyword search works, and the tree loads once Catalog is back.
- **TAC-018-6 (ADR-0019, dev-standards §6.1).** Given the Catalog gRPC endpoint, it is reachable on internal ingress only; the gateway has no route to it.
- **TAC-018-7 (dev-standards §5 Money, §6).** Given `currency=USD`, a negative or non-integer price, `page=0`, an unknown `sort` or a `q` of 201 characters, then 400 `common.validation_failed` with one `details` entry per field, with the matching `search.*` code. Given no `currency`, VND is assumed. The response `page` validates against the shared `PageMeta`.
- **TAC-018-8 (D-13, FR-CAT-018).** Given products and shops in Catalog whose events Search-AI never received, and one product whose newer `inactive` event Search-AI already applied, when Search-AI starts, then after the sync every Active product is searchable with its shop name, `createdAt` and category path, Inactive ones are not, and the already-applied newer version is unchanged. Given Catalog is down at start, the sync retries and completes once Catalog is back, while search keeps answering from the current model.
- **TAC-018-9 (dev-standards §6.1).** Given `ListProducts` with `page_size` 501 or a malformed `after_product_id`, then `INVALID_ARGUMENT` with ErrorInfo reason `catalog.invalid_argument`. Given 1,203 products and page size 500, paging returns each exactly once, then an empty `next_after_product_id`.

## 7. Decisions

- **D-1 One `GET /v1/search` for home, keyword and browse.**
  - Driver: the three share filters, sort, paging and card shape (FR-SRCH-007/008/012).
  - Rejected: separate `/home` and `/categories/{id}/products` endpoints, which would have three copies of one query.
  - Consequence: mode rules are validated (§3.1).
- **D-2 `unaccent` plus `simple` full text, title weighted above description. No trigram yet.**
  - Driver: ADR-0003, AC-018-2.1..2.3. None of the ACs needs typo tolerance.
  - Rejected: adding `pg_trgm` now, which is unproven without FEAT-019's evaluation set.
  - Consequence: ADR-0003's trigram is deferred to FEAT-019, which revisits relevance with the evaluation set (FR-NLS-011).
- **D-3 Availability through a new `StockChanged` event, per variant, with a per-variant version.**
  - User choice, 2026-12-07.
  - Rejected:
    - a query-time `GetAvailability` call, which would add a synchronous dependency and latency;
    - the storefront asking per card, which means 20 calls.
  - Consequence: Inventory gains an outbox relay; reservation features must publish it too (§8).
- **D-4 "Newest" is when the product was first listed (`createdAt`).**
  - User choice, 2026-12-07.
  - Rejected: last activation time, under which a reactivated product jumps to the top.
  - Consequence: `ProductChanged` gains a required `createdAt` (non-breaking, no consumer yet).
- **D-5 Offset paging with a total and a `product_id` tiebreak; the client drops duplicates on "Load more".**
  - Driver: BR-018-6 needs the total anyway, and relevance scores make poor cursors.
  - Rejected: keyset cursors.
  - Consequence: a product added between pages can push one item to the next page, which the client then hides as a duplicate. A removed one can make one item skip. Both are accepted for an append-only list.
- **D-6 The browse response carries the category path and children.**
  - Driver: `getCategory` on a leaf returns its attribute values (hundreds of KB, FEAT-014 §8), and Search-AI already holds the tree.
  - Rejected: three client calls per browse page.
  - Consequence: the left list's first level comes from the response (`children` with `isLeaf`); deeper levels load from Catalog lazily (FEAT-014 D-4). Amended 2026-12-07 with feature-spec Q18: the list shows only the current category's sub-categories, not the whole tree.
- **D-7 Addresses `/search?q=…` and `/categories/{id}?…`, ids only.**
  - Driver: FEAT-014 D-8 left browse URLs here; ids are stable and every link is shareable (AC-018-6.2).
  - Rejected: slugs, which have no source.
  - Consequence: a slug can be added later without breaking links.
- **D-8 Stock has no backfill; reset local databases and re-seed once.**
  - Narrowed by D-13 (user choice, 2026-12-07): products and shops are repaired by the start-up sync; only stock is not.
  - Driver: `StockChanged` is new, so stock rows created before this feature never had an event. Inventory has no list call, and its `GetAvailability` carries no version to compare.
  - Rejected: a stock list RPC in Inventory, which is another new call for a gap that a one-time reset closes.
  - Consequence: one reset and re-seed after this feature lands (§8). Afterwards a lost `StockChanged` can leave one "Sold out" mark wrong until that variant's next stock change, because a variant with no stock row counts as available.
- **D-9 Freshness through the broker; 503 when the store fails.**
  - Driver: FR-CAT-018, NFR-REL-008. Keyword search never depends on an LLM or another service at query time.
  - Rejected: a fallback to Catalog, which has no search.
  - Consequence: Search-AI's database is the one dependency of browse and search.
- **D-10 Catalog's first gRPC server, streaming.**
  - Driver: FEAT-014 §8 obligation, ADR-0019, about 6,100 nodes.
  - Rejected:
    - calling Catalog's REST API internally (ADR-0019 says gRPC);
    - one message (near the size limit as the tree grows).
  - Consequence: Catalog gets an h2c endpoint and its first proto.
- **D-11 The tree is loaded on start when empty, and on every `CategoryTreeChanged`.**
  - Driver: a subscription created after the first load misses that event (FEAT-014 §8).
  - Rejected: polling.
  - Consequence: a product indexed before the tree has `category_path '{}'`. It shows in keyword search and the home feed but not in browse until the tree arrives. The tree load fixes every row. Since D-13 the tree is also reloaded on every start, as the sync's first step.

- **D-12 The price bounds carry a `currency`, and validation errors name a code per field.**
  - Driver: dev-standards §5 (Money is never a bare number; every rejection has a stable code per field), the `PageMeta` and `details` conventions of `listMyProducts`.
  - Rejected: bare VND integers, and a `details` entry with a field but no code.
  - Consequence: `currency` defaults to `VND`, and only the configured currency is accepted, so a second currency is configuration plus a stored-currency filter, not a contract change. Six `search.*` detail codes are added (§3.7).

- **D-13 Start-up sync of products and shops from Catalog.**
  - User choice, 2026-12-07.
  - Driver: the Service Bus emulator is not persistent, so an event relayed but not consumed when the stack stops is lost; data created before the `search-ai` subscription existed never reaches Search-AI (FEAT-012 D-10, FEAT-039 §8); FR-CAT-018.
  - Rejected: (a) reset and re-seed after every loss, which needs someone to notice; (b) re-publish commands in Catalog and Identity, which flood the broker and need a run in two services.
  - Consequence: a second Catalog gRPC method, `ListProducts`, carrying the shop name and version from Catalog's shop snapshot, so Identity needs nothing. About 20 calls for 10,000 products, in the background on every start; search answers from the current model meanwhile. The version checks make the sync and the events safe in any order (TAC-018-8). Stock stays with D-8.

## 8. Escalations & open items

- **Architecture amendment, applied with this design** (small: no new domain entity; one event and one call). The user chose D-3 on 2026-12-07.
  - §5.3 gains `Search-AI → Catalog | Category tree (on start and on CategoryTreeChanged) and products with shop names (start-up sync, D-13) | Keep the last tree and model; retry`.
  - §5.4 gains `StockChanged | Inventory | Search-AI | Available per variant with a monotonic version; "Sold out" on result cards`.
  - §5.4's `ProductChanged` note gains `createdAt`, and `CategoryTreeChanged`'s note says browse uses it too.
- **Obligation for reservation features** (FEAT-017 and the checkout and order features): every change to `reserved` must stage `StockChanged` in the same transaction, or result cards drift from the product page.
- **Consider: exact Vietnamese words rank first.** Folding makes "áo" (jacket) and "ao" (pond) the same word. A second, unfolded tsvector used only in the score (for example `ts_rank_cd(document, q) + 0.5 * ts_rank_cd(document_exact, q_exact)`) would rank exact matches higher without changing what matches. Leave it for FEAT-019's evaluation set (D-2) unless a reviewer finds the order poor.
- **Action for you:** after this feature lands, reset the local databases and re-run the catalog seed once (D-8), so every stock row has a `StockChanged`. Products and shops do not need it (D-13).
- **Initial deployment:** products and shops are covered by the start-up sync (D-13). Stock still needs the `search-ai` subscription to exist before the seed sets stock, or a stock backfill (D-8).
- **Plan correction (implementation-planning):** the FEAT-018 row should list FR-SRCH-012, FR-CAT-021 and FR-LOC-007, and the Inventory event (feature-spec §6).
- **Repo structure:** `hivespace_common.errors` is added here; `hivespace_common.outbox` is still missing (§2).
- **FEAT-014 note:** "category filters should use the effective attributes" does not apply, because attribute filters are out of scope (feature-spec §4).
- **Content-Security-Policy:** if one is added, `img-src` must allow `https://salt.tikicdn.com` (FEAT-014 §8).
