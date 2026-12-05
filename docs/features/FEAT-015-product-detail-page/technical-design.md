# Technical Design: FEAT-015 — Product detail page

> Feature from: docs/implementation-plan.md · Epic: E3 Catalog
> Business spec: [feature-spec.md](feature-spec.md) (Agreed 2026-12-04)
> Implements: FR-CAT-012, FR-CAT-013, FR-CAT-014, FR-CAT-015 · Realizes: UC-009 (main 1–3; exc 1a, 2b, 3a) · Screens: SCR-STF-003, SCR-SEL-003 (one link) (designed by ui-design)
> Status: Verified · Date: 2026-12-05
> Diagram: [design-flow.html](design-flow.html) (interactive flow diagram, html-flow-diagram)

## 1. Intent

Two public, read-only Catalog endpoints: product details, and live availability, which Catalog gets from Inventory over gRPC. A storefront page at `/products/{id}` calls both, so details show even when stock cannot be checked.

Answers to feature-spec §7:

| Question | Answer |
| :-- | :-- |
| Live availability, "briefly unavailable" | Separate endpoint (D-1). Unavailable means the gRPC call fails or passes its 500 ms deadline (D-4). |
| Return window | AppHost value `Platform__ReturnWindowDays` (D-6). |
| Shop name and seller type | Catalog's shop snapshot, which gains seller type (D-7). |
| Page address | `/products/{productId}` (D-8). |
| NFR-PERF-001 | §5.2 and TAC-015-4. |
| Language of picked values | List values have vi and en names in the category data, so both are returned; a blank en falls back to vi. Typed text shows as written. |

## 2. Codebase context

- **Catalog** has anonymous category reads and seller product endpoints; no public product route. `ProductDetails.BuildAsync` is seller-shaped (on-hand and reserved) and is not reused.
- **Shop snapshot** keeps the name but drops `sellerType`, although `ShopRegistered/v1` and `ShopChanged/v1` carry it. Last Catalog migration: `ManageProducts`.
- **Inventory** `GetAvailability` is a stub. `Store.GetStocks` and `Stock.Available()` (0 when retired) already exist.
- **Skeleton probe:** `ListCategoriesHandler` calls Inventory on every category request and returns `availabilityProbe`. This feature removes it.
- **Gateway** needs an explicit anonymous route; routes without a policy require a session.
- **Conventions:** public operations use `security: []`; ids are read as strings so a malformed one is `common.not_found`; `LocalizedText {vi, en}`; `Money {amount, currency}`.
- **Divergences (recorded, not changed here):**
  - `docs/ux-foundations.md` SCR-STF-003 lists add to cart, buy now and reviews, and has no "availability unknown" state (feature-spec §6).
  - `docs/design.md` VariantSelector calls a sold-out chip "Unavailable"; AC-015-2.8 needs it to stay selectable. ui-design settles this.
  - `docs/architecture.md` §5.1 draws a gateway → Inventory REST call that does not exist.
  - dev-standards §6.1 rule 5 (callee validates the token): `GetAvailability` stays anonymous on purpose (FEAT-013 D-9).

## 3. API contracts

Change `contracts/openapi/catalog.yaml` and `contracts/proto/hivespace/inventory/v1/inventory.proto` first.

### 3.1 `GET /v1/products/{productId}` (`getProduct`)

Public (`security: []`). No side effects.

`200` `PublicProduct`:

```json
{
  "productId": "uuid",
  "title": "string",
  "description": "plain text with \n",
  "category": { "id": 1, "name": { "vi": "…", "en": "…" } },
  "attributes": [ { "attributeId": 1, "name": { "vi": "…", "en": "…" }, "values": [ { "vi": "…", "en": "…" } ] } ],
  "options": [ { "name": "Màu", "values": ["Đỏ", "Xanh"] } ],
  "variants": [ { "variantId": "uuid", "optionValues": ["Đỏ"], "price": { "amount": 150000, "currency": "VND" } } ],
  "priceRange": { "min": { "amount": 150000, "currency": "VND" }, "max": { "amount": 180000, "currency": "VND" } },
  "shop": { "name": "string", "sellerType": "individual | business" },
  "returnWindowDays": 7
}
```

- `variants`: live variants only, in grid order (AC-015-2.12). With no options, one variant with `optionValues: []`.
- `attributes`: only filled ones (AC-015-1.4), in the category's effective attribute order. A typed text is returned with the same string in `vi` and `en`. An attribute the category no longer links goes last, by id.
- `shop`: exactly these two fields (BR-015-8).
- No image or rating fields: the page shows a static placeholder and "No reviews yet" (AC-015-1.6). FEAT-036 and FEAT-033 add fields.

Errors: `404 common.not_found` for a malformed id, an unknown id, or an Inactive product, with identical bodies and no seller exception (BR-015-2, UC-009 exc 1a). `default` Error.

### 3.2 `GET /v1/products/{productId}/availability` (`getProductAvailability`)

Public. No side effects.

`200` `ProductAvailability`:

```json
{ "items": [ { "variantId": "uuid", "state": "in_stock | low_stock | sold_out | unknown", "remaining": null } ] }
```

| Available (on-hand − reserved) | `state` | `remaining` |
| :-- | :-- | :-- |
| more than 10 | `in_stock` | `null` |
| 1 to 10 | `low_stock` | the number |
| 0 or less | `sold_out` | `null` |
| no stock record | `unknown` | `null` |

One item per live variant, in grid order (BR-015-4, BR-015-7).

Errors:

- `404 common.not_found`: same rule as §3.1.
- `503 common.dependency_unavailable`: Inventory failed or timed out (UC-009 exc 2b, AC-015-2.11).

### 3.3 Removed: `CategoryList.availabilityProbe`

Removed from `catalog.yaml`. Its only reader is a system test.

### 3.4 gRPC `InventoryService.GetAvailability`

- Request: 1 to 1000 UUIDs, otherwise `INVALID_ARGUMENT` with `ErrorInfo {reason "inventory.invalid_argument"}`, as `GetStock` does.
- Response: one `VariantAvailability {variant_id, available}` per variant that has a stock record; others are omitted. `available` is 0 for a retired variant (FEAT-013 §8).
- `probe` is marked `[deprecated = true]` and left empty (D-5).
- No bearer token (anonymous, FEAT-013 D-9). Internal ingress only.

### 3.5 Gateway

```json
"products": { "ClusterId": "catalog", "AuthorizationPolicy": "anonymous", "Match": { "Path": "/v1/products/{**rest}", "Methods": ["GET"] } }
```

GET only, so a later write under this path (FEAT-033 reviews) is not anonymous by accident.

## 4. Schema changes

One Catalog migration, `ShopSellerType` (entity: shop snapshot, a Catalog projection):

| Table | Change |
| :-- | :-- |
| `shop_snapshots` | `SellerType varchar(16) NOT NULL`, check `CK_shop_snapshots_SellerType`: `"SellerType" IN ('individual', 'business')` |

- No data backfill (D-7). Local databases must be reset, then the catalog seed run again. The migration adds no usable default, so it fails on a database that still has snapshot rows instead of inventing a seller type.
- `Down` drops the constraint and the column.
- Inventory: no schema change.

## 5. Component design

### 5.1 Inventory (Go)

- `internal/app`: replace the stub. `GetAvailability(ctx, ids) ([]domain.VariantAvailability, error)` validates like `GetStock`, reads `Store.GetStocks`, and maps `Stock.Available()`.
- `internal/domain/availability.go`: delete `SkeletonProbe`.
- `internal/transport/grpc/server.go`: map errors the way the `GetStock` handler does.

### 5.2 Catalog (.NET)

| Piece | Responsibility |
| :-- | :-- |
| `Domain/Shops/ShopSnapshot` | New `SellerType`; set by `Registered`, `FromChange` and `Apply`. |
| `Features/Shops/ApplyShopEventHandler` | Facts records gain `SellerType`. |
| `Domain/Products/Availability.cs` | The §3.2 rule, threshold 10. FEAT-021 and later reuse it. |
| `Abstractions/Persistence/IPublicProductReadStore.cs` | New port (one per file): an Active product with its live variants, options, attributes, shop, category, and the names of its attributes and picked values. |
| `Features/Products/GetPublicProduct.cs` | Builds §3.1. |
| `Features/Products/GetProductAvailability.cs` | Loads live variant ids, calls Inventory, applies the rule. |
| `IInventoryClient` / `InventoryClient` | `ProbeAsync` becomes `GetAvailabilityAsync(ids)`, using `CallAsync`, no bearer, 500 ms deadline. |
| `Features/Categories/ListCategories` | Drop the Inventory call and `AvailabilityProbe`. |
| `Api/Endpoints/ProductEndpoints.cs` | The two anonymous routes; mapped in `Program.cs`. |

Performance (NFR-PERF-001): reads are `AsNoTracking`; only the product's own `ValueId`s are loaded, never an attribute's whole value list; the category lineage for attribute order is read as ids in one recursive query. The availability read is one id query plus one gRPC call. No cache.

### 5.3 AppHost

`DotnetServices.cs`: one constant, 7, passed to Catalog as `Platform__ReturnWindowDays`. Catalog's web host requires a positive value and fails to start without it; `tests/contract` and the .NET integration fixtures set it. FEAT-028 passes the same constant to Order.

### 5.4 Storefront

In `web/apps/storefront/src/features/catalog/`, which already owns this API client:

- `api.ts`: `fetchProduct(id)` (a `common.not_found` result is its own outcome) and `fetchAvailability(id)`.
- `variantSelection.ts` (pure, unit-tested): matching variant for the choice, price or range, and sold-out marks.
- `ProductPage.vue`, plus the pieces ui-design names; exported through `index.ts`.
- Route `/products/:productId` in `app/router.ts`; vi and en strings in `locales/`.

Page behaviour:

| Rule | Behaviour |
| :-- | :-- |
| Loading | The two requests run in parallel; details never wait for availability. |
| Selection | Nothing preselected with options; no options means the single variant is shown (BR-015-5). |
| Price | Range (one price if equal) until every option is chosen, then the variant's price, through `formatMoney`. |
| Sold-out marks | A value is marked when every variant matching it and the current choices in the other options is `sold_out`. Marked values stay selectable (BR-015-6). `unknown` never marks. |
| All sold out | When every item is `sold_out`, the page says the product is sold out. |
| Availability failed | No stock text or marks; message and Retry, which refetches availability only (BR-015-7). A chosen variant that is `unknown` shows the same. |
| Not found | "Product not available" with a link home, for 404 on either request. |
| Description | Rendered as text with `white-space: pre-line`; never `v-html`. |
| Buttons | No Add to cart or Buy now (AC-015-1.7). |

### 5.5 Seller centre

`ProductListPage.vue` row actions gain "View on storefront" for `active` rows only. It opens `VITE_STOREFRONT_ORIGIN` + `/products/{productId}` in a new tab (`window.open` with `noopener`), because `DropdownMenu`'s `to` renders a router link, which cannot cross hosts.

## 6. Acceptance criteria mapping

| AC (from feature-spec.md) | Technical checks that prove it |
| :-- | :-- |
| AC-015-1.1 | Contract: `getProduct` without a token → `200` with title, description, attributes, variants, shop name and seller type, `returnWindowDays`. E2E: all shown, with "No reviews yet". |
| AC-015-1.2 | Contract: description returned byte for byte. E2E: line breaks kept; `<b>giảm giá</b>` visible as text. |
| AC-015-1.3 | Contract: `vi` and `en` on category, attribute and list values. Web test: labels and seller type follow the locale; seller text unchanged. |
| AC-015-1.4 | Contract: a blank optional attribute is absent from `attributes`. |
| AC-015-1.5 | Contract: `returnWindowDays` = 7. Web test: the page states 7 days. |
| AC-015-1.6 | Web test: placeholder image and "No reviews yet". |
| AC-015-1.7 | Web test: no Add to cart or Buy now control. |
| AC-015-2.1 | Unit (`variantSelection`): no choice → range or single price, prompt to choose. |
| AC-015-2.2 | Unit: partial choice → range, no availability for a variant. |
| AC-015-2.3 | Unit and E2E: full choice → that variant's price and state; changing a value updates both. |
| AC-015-2.4 | Unit: no options → price and availability at once. |
| AC-015-2.5 | Unit (.NET): 11 → `in_stock`, `remaining` null. Web test: "In stock". |
| AC-015-2.6 | Unit (.NET): 1 and 10 → `low_stock` with the number. Web test: "Only N left". |
| AC-015-2.7 | Go: all stock reserved → `available` 0. .NET: 0 → `sold_out`. Web test: "Sold out". |
| AC-015-2.8 | Unit: marks for the current choice of the other option; marked value selectable and shows its price. |
| AC-015-2.9 | Web test: all `sold_out` → page shows with a sold-out statement. |
| AC-015-2.10 | Web test: 150000 VND → "150.000 ₫" (vi), "₫150,000" (en). |
| AC-015-2.11 | Contract: Inventory failing or delayed → availability `503 common.dependency_unavailable` while `getProduct` is `200`. Web test: no stock claim, message, Retry succeeds after recovery. |
| AC-015-2.12 | Contract: after removing a variant it is in neither response. |
| AC-015-3.1 | Contract: Inactive product → `404 common.not_found` on both, also with its seller's token. E2E: message and link home. |
| AC-015-3.2 | Contract: unknown and malformed ids → the same `404`. |
| AC-015-4.1 | E2E: seller chooses "View on storefront" → storefront page of that product. |
| AC-015-4.2 | Web test: Inactive row has no such action. |

Technical criteria:

- **TAC-015-1** (BR-015-8, FR-SHOP-009): Given any product, when `getProduct` returns, then `shop` has only `name` and `sellerType`, and the response has no pickup, payout, shop id or stock quantity.
- **TAC-015-2** (NFR-REL-005, ADR-0002): Given a duplicate or stale `ShopChanged`, when it is applied, then the snapshot's seller type is unchanged.
- **TAC-015-3** (ADR-0019, dev-standards §6.1): Given Inventory does not answer, when availability is requested, then Catalog gives up after 500 ms.
- **TAC-015-4** (NFR-PERF-001): Given the seed data and 50 concurrent users, when product pages are requested, then 95% of `getProduct` and of availability requests finish within 300 ms. Measured locally and recorded; not a CI gate.
- **TAC-015-5** (BR-015-1, design §3.5): Given a `POST` to `/v1/products/…` without a session, when it reaches the gateway, then it is not forwarded anonymously.
- **TAC-015-6** (D-6): Given no `Platform:ReturnWindowDays`, when Catalog's web host starts, then it fails with a clear message.

## 7. Decisions

- **D-1 Separate availability endpoint.** Driver: AC-015-2.11, NFR-PERF-001 (user choice). Rejected: availability inside the product response. Consequence: two requests; the page handles each on its own.
- **D-2 State plus count only when low.** Driver: BR-015-4. Rejected: raw quantity, which would publish stock levels. Consequence: the threshold lives in Catalog.
- **D-3 No stock record is `unknown`.** Driver: BR-015-7; rows are created by event, so a new product may briefly have none. Rejected: `sold_out`. 
- **D-4 500 ms deadline.** Driver: UC-009 exc 2b. Rejected: the 2 s used by seller calls, too long for a public page. Consequence: a cold Inventory can give one 503; Retry covers it.
- **D-5 Deprecate `probe`, do not delete it.** Driver: `buf breaking` in CI. Rejected: removing the field.
- **D-6 One AppHost value, required.** Driver: BR-015-3, FEAT-028 (user choice). Rejected: a default in Catalog's appsettings, a second source.
- **D-7 Seller type from events, reset instead of backfill.** Driver: BR-015-8; nothing is deployed with real data (user choice). Rejected: republishing from Identity; a nullable column.
- **D-8 `/products/{id}`, no slug.** User choice. A slug can be added later without breaking these links.
- **D-9 Product page lives in the `catalog` web feature.** Driver: only a feature's `api.ts` imports the client, and `catalog` already owns this one.

## 8. Escalations & open items

No architecture amendment: no new entity or boundary change.

- **Action for you:** reset local databases and re-run the catalog seed after the migration (D-7).
- **Partial coverage:** FR-CAT-012 (images, rating) completes with FEAT-036 and FEAT-033; FR-CAT-014 ("prevent adding to cart") with FEAT-021.
- **Doc corrections suggested:** the three divergences in §2 about ux-foundations, design.md and architecture.md.
