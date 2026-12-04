# Technical Design: FEAT-013 — Manage products and stock

> Feature from: docs/implementation-plan.md · Epic: E3 Catalog
> Business spec: [feature-spec.md](feature-spec.md) (Agreed 2026-11-30)
> Implements: FR-CAT-006, FR-CAT-007, FR-CAT-008, FR-CAT-009, FR-CAT-010, FR-INV-010, FR-INV-011 · Uses: FR-CAT-002..005, FR-CAT-020, FR-CAT-022, FR-CAT-023, FR-SHOP-011, FR-ROLE-003, FR-ROLE-004, FR-INV-001, FR-INV-004, FR-CUR-002, FR-CUR-003, FR-LOC-004 · Realizes: UC-006 (main 1–3; alt 2a, 2b; exc 1a, 3a, 3b, 3c) · Screens: SCR-SEL-003, SCR-SEL-004 edit mode (designed by ui-design)
> Status: Verified · Date: 2026-11-30
> Diagram: [design-flow.html](design-flow.html) (interactive flow diagram, html-flow-diagram)
> Amended: 2026-12-03, acceptance finding DD-1 (D-3, §3.3 step 8, TAC-013-1, TAC-013-13)

## 1. Intent
Five seller-only Catalog endpoints, beside FEAT-012's create: a paged product list, a product read, a full product update (`PUT`), and two sub-resource updates for stock and status. Catalog still owns products and variants, and Inventory still owns stock (architecture §5.2). Every seller stock change goes through Catalog, which calls Inventory synchronously so a change below the reserved quantity is refused at once (architecture §5.2, §5.3). The call is one new atomic Inventory RPC, `ApplyStockChanges`. It sets on-hand totals and retires removed variants all-or-nothing under row locks, and it records a stock movement for each change (FR-INV-010, FR-INV-011). A product edit validates under a row lock and a version check, calls Inventory only when the edit touches stock or removes variants, and then commits with `ProductChanged` (the next version) and one `VariantCreated` per added variant in the outbox.

Answers to feature-spec §7 "For detailed design":
- **How Catalog knows the reserved quantity, and what happens when Inventory is unavailable.** Catalog does not check the reserved quantity itself. It asks Inventory to apply the change, and Inventory refuses atomically if any variant is reserved (D-1, D-2). The editor and the list read on-hand, reserved and available through a new `GetStock` RPC. If Inventory is down or slow (2 s deadline):
  - an edit that touches stock or removes a variant is refused with `503 common.dependency_unavailable` and nothing is saved;
  - an edit of details or prices only still saves;
  - the editor and the list show the stock as unknown (`null`);
  - the Out of stock filter answers `503` (TAC-013-5).
- **Does a quick stock edit count as "the product changed" (AC-013-2.12)?** No. The product's `version` covers Catalog data only (details, structure, prices, status). Stock is set as an absolute total through its own sub-resource and is not versioned (D-4). The editor sends stock only for the variants whose stock the seller changed, so a save never writes back a stock number it merely displayed.
- **A stock change racing a buyer's reservation.** The check and the write are one transaction in Inventory. It locks the variants' `stock` rows (`SELECT … FOR UPDATE`, in id order), checks `target ≥ reserved` and that no retired variant has a target, and only then updates. FEAT-017's reservation is a conditional update on the same row, so the two serialize. `CHECK (reserved <= on_hand)` backs this up at the database (FR-INV-004, TAC-013-2).
- **What "removed" means for a variant.** In Catalog the row stays and gets `RemovedAt`, so orders and history can still read it with the price it had. It drops out of the product, `ProductChanged`, the list and the editor. In Inventory its stock row gets `retired_at`: it is never reservable or settable again, and it reports available 0 (D-2). A removed value added back later becomes a new variant with a new id (BR-013-5).
- **How title search matches Vietnamese.** It ignores case and accents: `unaccent(lower(Title)) LIKE '%' || unaccent(lower(q)) || '%'`, with `%`, `_` and `\` escaped. "ao thun" and "áo thun" both find "Áo thun cotton". `unaccent` folds `đ` to `d` (D-8).
- **Protection against a double submit or retry.** `PUT /products/{id}` requires an `Idempotency-Key`. The product stores the key of its last applied edit; a repeat with that key returns `200` with the current product and changes nothing. Each attempt that reaches Inventory sends a new `change_id`, so a retry after a failure in the middle of a save is checked in full; stock totals and retirement are absolute, so applying them again adds nothing (D-3, D-6). The stock and status sub-resources set absolute values, so they are naturally idempotent (dev-standards §5).

## 2. Codebase context
Surveyed on 2026-11-30 on `feat/013-manage-products-and-stock` at `0632b57` (FEAT-001..006, 009, 010, 012 and 014 merged).

- **Catalog** (rich, .NET): FEAT-012 added `products`, `product_options`, `variants`, `product_attribute_values` and `shop_snapshots` (migration `20261129151924_Products`, PascalCase columns).
  - `Product.Create` builds the aggregate and stores the status through a converter that only knows `active`, with `CK_products_Status IN ('active')`. `ProductStatus` has only `Active`.
  - `variants` has a **unique** index (`ProductId`, `Position`) and no removal column.
  - `ProductValidator.Validate(ProductDraft, CategoryFacts)` is the single implementation of the FEAT-012 rules. `VariantDraft` has no id, and its stock is required.
  - `CreateProductHandler` stages `ProductChanged` (version 1) and `VariantCreated`.
  - `ICatalogUnitOfWork` gives the transaction and the shared tree lock; `IEventOutbox.Stage` adds outbox rows.
  - `ProductBodyReader` reads the body by hand, so unknown keys become field errors and fractions reach the rules (FEAT-012 D-14).
  - `CatalogAuthentication.SellerPolicy` and `GetUserId()` exist.
  - `IInventoryClient` (port in `Abstractions/Inventory/`, namespace `Catalog.Application.Abstractions`) has only the skeleton `ProbeAsync`. `GrpcClients/InventoryClient` sets a 2 s deadline and is registered with `AddGrpcClient`.
- **Inventory** (rich, Go): `stock(variant_id, on_hand, reserved, created_at, updated_at)` with `reserved <= on_hand` (migration `0002_stock`).
  - `app.Service.HandleEvent` creates stock from `VariantCreated` in one transaction with the inbox row.
  - The gRPC server has only the stub `GetAvailability`.
  - **There is no authentication on the gRPC server.**
  - There is no movement table.
- **Proto:** `contracts/proto/hivespace/inventory/v1/inventory.proto` (`buf` STANDARD lint, FILE breaking). Stubs are generated for Go and Python by `contracts/buf.gen.yaml`; .NET compiles the proto through `Grpc.Tools` in Catalog.Infrastructure.
- **Gateway:** `catalog-seller` (`/v1/seller/{**rest}`, `authenticated`) already covers the new paths. No gateway change is needed.
- **Errors:** `common.not_found` (404), `common.dependency_unavailable` (503) and `catalog.shop_not_ready` with its two details already exist. `FieldError` carries numeric `Args` (FEAT-012 D-7).
- **Paging:** the shared `PageMeta {page, pageSize, total}` exists but no list endpoint uses it yet. This is its first use (dev-standards §5 Pagination).
- **Contract tests:** Catalog runs against its own Postgres, a fake token issuer and a dead Inventory address (`http://127.0.0.1:1`).
- **Web:** `features/products/` has `ProductEditorPage.vue` (create mode), `CategoryPicker.vue`, `model.ts` and `api.ts`. The routes are `/products/new` and the dashboard; there is no list route.
- **Divergences recorded:**
  1. The plan row names the RPC `SetOnHand`. The contract is `ApplyStockChanges`, because one atomic call must also retire variants (D-1, D-17).
  2. Written rule dev-standards §6.1 rule 5 ("the callee validates" the bearer token) is not met by the Inventory server, which has no auth. This feature adds validation for the methods it introduces (D-9). `GetAvailability` stays anonymous for the product page (FEAT-015).
  3. The unique variant position index from FEAT-012 cannot hold once removed variants keep their rows. It becomes a plain index (§4.1).
  4. ux-foundations' SCR-SEL-003 route is `/product/list` (from the reference). The seller centre's existing prefix is `/products/` (FEAT-012), so the list route is `/products`.

## 3. API contracts
Conventions inherited from FEAT-012 §3:
- JSON with camelCase properties, under `/v1/seller/…` with `bearer` security and the `seller` policy.
- The user is identified from `sub` only, and the shop is the snapshot of `sub` (FR-ROLE-004).
- Errors use the shared `Error` envelope with `details[{field, code, message}]`, and `Accept-Language` picks the message language.
- Prices use `Money`; product and variant ids are `Id`; category, attribute and value ids are integers.
- Bodies are `additionalProperties: false` and read by hand (unknown keys and wrong types become field errors).
- Updates use `PUT`, never `PATCH` (dev-standards §6 rule 7).

**Another shop's product** (or an unknown id, a malformed id, or a caller who has no shop snapshot) → `404 common.not_found` on every endpoint below. A caller without the Seller role → `403 common.forbidden`. A caller with no token → `401 common.unauthenticated` (AC-013-2.13, D-14).

### 3.1 Endpoints

| Endpoint | Request | Success | Errors |
| :-- | :-- | :-- | :-- |
| `GET /v1/seller/products` (`listMyProducts`) | query `page` (int ≥ 1, default 1), `q` (string ≤ 120), `status` (`all` default, `active`, `inactive`, `out_of_stock`) | `200 ProductSummaryPage` | `400 common.validation_failed`; 401; 403; `503 common.dependency_unavailable` (only `status=out_of_stock`) |
| `GET /v1/seller/products/{productId}` (`getMyProduct`) | — | `200 ProductDetail` | 401; 403; 404 |
| `PUT /v1/seller/products/{productId}` (`updateMyProduct`) | header `Idempotency-Key` (UUID, required); body `UpdateProductRequest` | `200 ProductDetail`; a repeat of the last applied key → `200` with the current product | 400; 401; 403; 404; `409 catalog.product_changed`; `409 catalog.stock_reserved`; 503 |
| `PUT /v1/seller/products/{productId}/stock` (`setMyProductStock`) | body `SetStockRequest` | `200 StockList` | 400; 401; 403; 404; `409 catalog.stock_reserved`; `409 catalog.product_changed`; 503 |
| `PUT /v1/seller/products/{productId}/status` (`setMyProductStatus`) | body `{status: "active" \| "inactive"}` | `200 ProductStatusResult` | 400; 401; 403; 404; `409 catalog.shop_not_ready` |

### 3.2 Schemas

**`ProductSummaryPage`** = `{items: ProductSummary[], page: PageMeta}`; page size is always 20 (BR-013-12).

**`ProductSummary`**:
```
{
  productId: Id, version: integer, title: string,
  category: CategoryRef,                       // {id, name: LocalizedText} — the SPA picks vi/en (AC-013-1.2)
  status: "active" | "inactive",
  priceRange: { min: Money, max: Money },      // over live variants; min = max when all equal (AC-013-1.3)
  variantCount: integer,                       // live variants
  availableStock: integer | null,              // sum of live variants' available; null when unknown (D-7)
  updatedAt: date-time
}
```
List semantics (BR-013-12, D-7, D-8):
- Only the caller's shop. Sorted by `UpdatedAt` descending, then `Id` descending, so the order is stable. 20 per page; `total` is the count of matching products.
- `q` is cleaned with `NameCleaner.Clean`, and an empty result means no filter. It matches titles ignoring case and accents.
- `status=active` / `inactive` filters on `Status`. `status=out_of_stock` keeps products whose live variants all report available 0 in Inventory, whatever their status (BR-013-12 has no status condition). Variants with no stock row yet count as unknown, not 0.
- A page past the last returns `items: []` with the real `total`.
- Validation: `page` not an integer ≥ 1 → detail `{field: "page", code: "catalog.page_invalid"}`. A `status` value outside the enum → `catalog.product_filter_invalid`. `q` longer than 120 after cleaning → `catalog.search_too_long` `{max}`.

**`ProductDetail`** (what the editor opens with, AC-013-2.1, AC-013-3.2):
```
{
  productId: Id, version: integer, status: "active" | "inactive",
  category: CategoryRef, categoryId: integer,
  title: string, description: string,
  attributes: [ { attributeId: integer, valueIds: integer[], texts: string[] } ],
  options:    [ { name: string, values: string[] } ],
  variants:   [ { variantId: Id, optionValues: string[], price: Money,
                  stock: { onHand: integer, reserved: integer, available: integer } | null } ],
  createdAt: date-time, updatedAt: date-time
}
```
Variants are the live ones in grid order. `stock` is `null` when Inventory is unavailable or has no row yet.

**`UpdateProductRequest`** (the full editable representation; FR-CAT-006):
```
{
  version: integer,                       // the version the editor opened (AC-013-2.12)
  categoryId, title, description, attributes, options,      // exactly as CreateProductRequest (FEAT-012 §3.1)
  variants: [ { variantId?: Id,          // present = keep this variant; absent = a new variant
                optionValues: string[], price: Money,
                stock?: integer } ]       // new variant: required (initial on-hand)
                                          // kept variant: optional, present only when the seller changed it
}
```
- Every live variant whose id is not in `variants` is **removed** (BR-013-3, BR-013-5).
- A kept variant keeps its id, so its stock and order history stay with it. Its `optionValues` must equal its stored combination exactly (D-5). Adding or removing a whole option therefore removes every old variant: the SPA sends no ids in that case, and any id it did send would fail the combination check (BR-013-4, AC-013-2.7).
- `status` is not in the body. It changes only through `/status` (BR-013-10, AC-013-2.14).

**`SetStockRequest`** = `{variants: [{variantId: Id, onHand: integer}]}`, 1–50 entries, each variant at most once. It sets the new on-hand totals of the listed variants and leaves the rest unchanged (BR-013-6, AC-013-3.5). The stock is set as a total, not a delta, so applying it again changes nothing.

**`StockList`** = `{variants: [{variantId, stock: {onHand, reserved, available}}]}` for the listed variants after the change.

**`ProductStatusResult`** = `{productId, status, version, updatedAt}`. The SPA keeps this version, so its next save is not a false conflict.

### 3.3 `PUT /v1/seller/products/{productId}`: order of checks
Each stop saves nothing; "→" ends the request.
1. `401` / `403` as above.
2. `Idempotency-Key` missing or not a UUID → `400`, detail `{field: "Idempotency-Key", code: "catalog.idempotency_key_invalid"}` (reused).
3. Load the product by id within the caller's shop → otherwise `404 common.not_found`.
4. `LastEditKey = key` → `200` with the current `ProductDetail` (a replay; D-6).
5. Body shape (unknown key, wrong type), and `version` missing → detail `{field: "version", code: "catalog.version_required"}` → `400`.
6. Open the transaction. Take the shared category-tree lock (FEAT-014 D-7), then `SELECT … FROM products WHERE "Id" = @id FOR UPDATE`. `Version ≠ request.version` → `409 catalog.product_changed` (AC-013-2.12, UC-006 exc 3c).
7. Run `ProductValidator` (every FEAT-012 rule, BR-013-2) plus the edit rules of §3.4, collecting **all** failures → `400 common.validation_failed`.
8. Build the edit plan (`ProductEdit`): removed variant ids, stock targets for kept variants that carry `stock`, and initial stock for new variants (their new ids). If the plan has removals or targets, call `ApplyStockChanges(change_id = new UUID v7, targets = kept targets + new variants, retire = removed, reference = "product:{id}")` with a 2 s deadline, forwarding the seller's bearer token:
   - `FAILED_PRECONDITION` → roll back → `409 catalog.stock_reserved` with one detail per conflict (§3.5) (AC-013-2.6, 2.8, 3.3; UC-006 exc 3a, 3b).
   - `UNAVAILABLE`, `DEADLINE_EXCEEDED` or any other failure → roll back → `503 common.dependency_unavailable`.
9. Apply the plan to the aggregate:
   - `Version + 1`, `UpdatedAt = now`, `LastEditKey = key`;
   - rewrite options and attributes, update kept prices and positions, set `RemovedAt` on removed variants, add the new variants;
   - stage `ProductChanged` (the new version) and one `VariantCreated` per new variant.

   Then commit → `200 ProductDetail`. Its stock comes from `ApplyStockChanges`' items plus `GetStock` for the untouched variants, and is `null` if that read fails.

An edit of details or prices only (no removals and no `stock`) skips step 8 and never depends on Inventory.

### 3.4 Edit rules (added to FEAT-012 §3.2; all are `400` details)

| Field | Rule | Code |
| :-- | :-- | :-- |
| `variants[k].variantId` | not a live variant of this product, or given twice | `catalog.variant_not_found` |
| `variants[k].optionValues` | a kept variant whose combination differs from its stored one (D-5) | `catalog.variant_combination_changed` |
| `variants[k].stock` | new variant: missing, not whole, < 0 or > 999,999; kept variant: present and out of range | `catalog.stock_invalid` `{max}` (reused) |
| `version` | missing | `catalog.version_required` |

The grid rule (`catalog.variant_grid_mismatch`), the limits, duplicates, the category and its attributes (FEAT-012 §3.2) apply unchanged to the submitted product. Changing the category validates the attributes against the new category; the SPA clears them after the seller confirms (AC-013-2.10).

### 3.5 `409 catalog.stock_reserved` details

| Situation | `details.field` | `details.code` | Args |
| :-- | :-- | :-- | :-- |
| A removed variant has reserved stock (AC-013-2.6, 2.8) | `variants[{variantId}]` (addressed by id, because it is not in the request) | `catalog.variant_has_reservations` | `{reserved}` |
| A kept variant's new stock is below its reserved quantity (AC-013-3.3) | `variants[k].stock` (or `variants[k].onHand` on `/stock`) | `catalog.stock_below_reserved` | `{reserved}` |

Messages (vi/en), for example: vi `catalog.stock_below_reserved`: "Đang có {reserved} sản phẩm được giữ chỗ, không thể đặt tồn kho thấp hơn." en: "{reserved} units are reserved; stock cannot be set below that." vi `catalog.variant_has_reservations`: "Phân loại này đang có {reserved} sản phẩm được giữ chỗ, chưa thể xoá." `catalog.product_changed`: vi "Sản phẩm đã được thay đổi ở nơi khác. Hãy tải lại phiên bản mới nhất." en "This product was changed elsewhere. Reload its latest version."

### 3.6 `PUT …/stock` and `PUT …/status`
**Stock** (FR-CAT-007, FR-INV-010):
1. `401` / `403` / `404`.
2. Shape, then each entry: `variantId` not a live variant of this product, or repeated → `catalog.variant_not_found`; `onHand` not whole, < 0 or > 999,999 → `catalog.stock_invalid` `{max}` (AC-013-3.6); an empty list → `catalog.stock_variants_required`. All failures together → `400`.
3. `ApplyStockChanges(change_id = new UUID v7, targets, retire = [], reference = "product:{id}")`. A conflict `BELOW_RESERVED` → `409 catalog.stock_reserved` with `variants[k].onHand` details. A conflict `RETIRED` (a concurrent edit removed the variant) → `409 catalog.product_changed`. Failure → `503`.
4. → `200 StockList`. This writes nothing in Catalog: no version change and no `UpdatedAt` change (D-4, D-12). It works on Inactive products too (AC-013-3.8).

**Status** (FR-CAT-008, FR-CAT-009, FR-SHOP-011):
1. `401` / `403` / `404`; `status` not `active`/`inactive` → `400 catalog.status_invalid`.
2. In one transaction with `SELECT … FOR UPDATE`:
   - Same as the current status → `200` with no change and no event, because setting a status twice is naturally idempotent.
   - `inactive` → `Deactivate`.
   - `active` → the shop snapshot's `MissingParts()`. Any missing part → `409 catalog.shop_not_ready` with the same details as create (AC-013-4.5, BR-013-9); otherwise `Reactivate`.
3. A change bumps `Version` and `UpdatedAt` and stages `ProductChanged` with the new `status`; commit → `200 ProductStatusResult`. The SPA asks the seller to confirm before deactivating (AC-013-4.1); the API needs no confirmation flag.

### 3.7 Inventory gRPC (`hivespace.inventory.v1`, additive; proto first)
```proto
// Seller-facing; both require a valid bearer token with role Seller in metadata (D-9).
rpc GetStock(GetStockRequest) returns (GetStockResponse);
rpc ApplyStockChanges(ApplyStockChangesRequest) returns (ApplyStockChangesResponse);

message GetStockRequest { repeated string variant_ids = 1; }            // 1..1000
message GetStockResponse { repeated VariantStock items = 1; }            // variants without a row are omitted
message VariantStock {
  string variant_id = 1; int64 on_hand = 2; int64 reserved = 3;
  int64 available = 4;                                                   // 0 when retired
  bool retired = 5;
}
message ApplyStockChangesRequest {
  string change_id = 1;                    // UUID; a repeat is a no-op that returns the current stock
  repeated StockTarget targets = 2;        // set on-hand totals (0..999,999); a missing row is created
  repeated string retire_variant_ids = 3;  // a missing row is created retired
  string reference = 4;                    // stored on each movement, ≤ 100 chars, e.g. "product:<uuid>"
}
message StockTarget { string variant_id = 1; int64 on_hand = 2; }
message ApplyStockChangesResponse { repeated VariantStock items = 1; }   // every target and retired variant
```
Errors follow dev-standards §6.1 rule 4 (D-10):
- **`FAILED_PRECONDITION`**: nothing applied. Details are `google.rpc.ErrorInfo {reason: "inventory.stock_conflict", domain: "inventory"}` plus `google.rpc.PreconditionFailure`, with one violation per conflict: `{type: "BELOW_RESERVED" | "HAS_RESERVATIONS" | "RETIRED", subject: <variant_id>, description: <reserved as a decimal string>}`.
- **`INVALID_ARGUMENT`**: a bad UUID, an on-hand out of range, a variant both targeted and retired, more than 1000 ids, or an empty change. Details carry `ErrorInfo {reason: "inventory.invalid_argument"}`.
- **`UNAUTHENTICATED`** / **`PERMISSION_DENIED`**: from the auth interceptor.

`GetAvailability` is unchanged (still a stub; FEAT-015).

### 3.8 Events
- **`ProductChanged/v1`**, changed additively:
  - `status` enum becomes `["active", "inactive"]`.
  - Each edit and status change sends the full snapshot with `version` = the product's new `Version`.
  - `variants` lists live variants only, so a removed variant "is no longer offered" (AC-013-2.5).
  - No consumer exists yet (FEAT-018). Widening an enum before any consumer is non-breaking (dev-standards §7).
- **`VariantCreated/v1`**: unchanged. One is sent per variant an edit adds, with its initial `onHand`. Inventory's handler already ignores a variant that has a row (FEAT-012 D-9), so the synchronous upsert of §3.3 step 8 and the event agree (D-15).
- No new event types.

### 3.9 OpenAPI, Spectral, client, Gherkin, proto
- Edit `contracts/openapi/catalog.yaml` first with the five operations and the schemas above. `priceRange` and `price` are `Money` by `$ref`, and the list uses `PageMeta`. Spectral must report 0 errors.
- Regenerate `web/packages/api-client`.
- Edit `contracts/proto/hivespace/inventory/v1/inventory.proto`. `buf lint` and `buf breaking` must pass (the change is additive). Regenerate the Go stubs (`libs/go/gen`) and the Python stubs (`libs/python/hivespace_contracts`).
- Add `contracts/features/catalog/manage-products.feature` (list, read, update), `product-stock.feature` and `product-status.feature`, with `@operation:` tags and one scenario per UC-006 path and authorization case (§6).

## 4. Schema changes

### 4.1 Catalog: migration `ManageProducts` (after `Products`)
Every change is to an entity architecture §5.2 already gives Catalog (products, variants, deactivation).

| Table | Change | Detail |
| :-- | :-- | :-- |
| `products` | alter check | `CK_products_Status` → `"Status" IN ('active', 'inactive')` (FR-CAT-008). |
| `products` | add column | `LastEditKey uuid NULL`: the `Idempotency-Key` of the last applied `PUT` (D-6). |
| `products` | add index | `IX_products_ShopId_UpdatedAt` on (`ShopId`, `UpdatedAt` DESC, `Id` DESC), for the list order (BR-013-12). |
| `variants` | add column | `RemovedAt timestamptz NULL`. `NULL` means live (D-2). |
| `variants` | replace index | Drop the unique `IX_variants_ProductId_Position`; create a non-unique index on (`ProductId`, `Position`). Removed variants keep their old positions, and kept variants are renumbered within one save. The domain owns the order. |
| (database) | extension | `CREATE EXTENSION IF NOT EXISTS unaccent` (EF `HasPostgresExtension`), for title search (D-8). Neon supports it. |

- **Down** reverses each change: it drops the extension, the columns and the index, restores the unique index, and puts the check back to `('active')`. It runs on an empty database (dev-standards §7).
- **Status converter:** `active` ↔ `ProductStatus.Active`, `inactive` ↔ `ProductStatus.Inactive`.
- **Kept as they are:** `product_options` and `product_attribute_values` keep their keys. An edit deletes and re-inserts a product's rows.

### 4.2 Inventory: migration `0003_stock_changes` (golang-migrate)

| Table | Change | Columns / constraints |
| :-- | :-- | :-- |
| `stock` | add column | `retired_at timestamptz NULL` (D-2). |
| `stock_movements` | new | `id uuid PK DEFAULT gen_random_uuid()`; `variant_id uuid NOT NULL REFERENCES stock(variant_id)`; `change integer NOT NULL CHECK (change <> 0)`; `reason varchar(16) NOT NULL CHECK (reason IN ('adjust','reserve','release','consume'))`; `reference varchar(100) NOT NULL`; `on_hand_after integer NOT NULL`; `reserved_after integer NOT NULL`; `created_at timestamptz NOT NULL`. Index (`variant_id`, `created_at`). |
| `stock_changes` | new | `change_id uuid PK`; `applied_at timestamptz NOT NULL`. This is the idempotency record for `ApplyStockChanges`, in the same role the inbox plays for events. |

- `stock_movements` is the "movements" data architecture §5.2 gives Inventory (FR-INV-011). Only `adjust` is written in this feature; `reserve`, `release` and `consume` are FEAT-017's and the order features' (§8).
- A change of 0 is not a movement, so it is not recorded (D-11).
- `0003_stock_changes.down.sql` drops both tables and the column.

## 5. Component design

### 5.1 Flow (edit that removes a variant and sets stock)
```mermaid
sequenceDiagram
    participant SPA as "Seller centre (SCR-SEL-004)"
    participant GW as "Gateway"
    participant CAT as "Catalog"
    participant DB as "Catalog DB"
    participant INV as "Inventory"
    participant IDB as "Inventory DB"
    participant SB as "Service Bus"
    SPA->>GW: "PUT /v1/seller/products/{id} + Idempotency-Key, version"
    GW->>CAT: "relay bearer token"
    CAT->>DB: "product in caller's shop; LastEditKey replay check"
    CAT->>DB: "BEGIN; tree lock shared; SELECT product FOR UPDATE; version check"
    CAT->>CAT: "ProductValidator + edit rules; build ProductEdit plan"
    CAT->>INV: "ApplyStockChanges(change_id=new per attempt, targets, retire) + bearer, 2 s deadline"
    INV->>IDB: "BEGIN; stock_changes; lock rows; check reserved; update; movements; COMMIT"
    INV-->>CAT: "items, or FAILED_PRECONDITION with conflicts"
    CAT->>DB: "apply plan, version+1, outbox ProductChanged + VariantCreated; COMMIT"
    CAT-->>SPA: "200 ProductDetail (or 409 / 503, nothing saved)"
    CAT->>SB: "relay ProductChanged, VariantCreated"
    SB->>INV: "VariantCreated (row exists → no-op)"
```

### 5.2 Catalog Domain (`Catalog.Domain/Products`, pure)
- **`ProductStatus`** gains `Inactive`.
- **`VariantDraft`** gains `Guid? VariantId`, and `Stock` becomes `decimal?`. The create path passes `VariantId = null` and keeps "missing stock reads −1", so FEAT-012's behaviour is unchanged. `ProductValidator` accepts `Stock = null` only when `VariantId` is set, and reports a stock out of range as before. The edit rules of §3.4 that need stored data are checked by `ProductEdit`, not by the validator.
- **`ValidVariant`** gains `Guid? VariantId`, and its `Stock` becomes `int?`.
- **`Variant`** gains `DateTimeOffset? RemovedAt`, `bool IsLive`, `internal void Remove(now)`, `internal void Reprice(Money)` and `internal void MoveTo(int position)`.
- **`ProductEdit.Plan(Product current, ValidProduct next, Func<Guid> newId) → EditPlanResult`** (pure). It matches `next.Variants` to the live variants by id:
  - An unknown, removed or repeated id → `catalog.variant_not_found`.
  - A combination that differs from the stored one → `catalog.variant_combination_changed`.
  - Otherwise it yields `Kept(variant, newPosition, price, stock?)`, `Added(newId, position, optionValues, price, stock)` and `Removed(variant)`.
  - Its result is either errors or an `EditPlan` with `Targets` (kept with stock, plus added) and `Retire` (removed ids).
- **`Product.ApplyEdit(ValidProduct next, EditPlan plan, Guid editKey, DateTimeOffset now)`**:
  - replaces `CategoryId`, `Title`, `Description`, `Options` and `Attributes` (FEAT-012's construction, reused through a shared private builder);
  - applies `Kept`, `Added` and `Removed`;
  - sets `Version++`, `UpdatedAt` and `LastEditKey`;
  - leaves `Status` untouched (BR-013-10).
- **`Product.Deactivate(now) → bool`** and **`Product.Reactivate(now) → bool`** bump `Version` and `UpdatedAt` only when the status changes.
- **`Product.LiveVariants`** returns the variants with `RemovedAt == null`, ordered by `Position`. The events, the reads and `TotalStock` use it.

### 5.3 Catalog Application (`Catalog.Application/Features/Products`)
One handler per file:
- **`ListMyProducts`**: `IProductReadStore.ListAsync(shopId, ListQuery)` returns the page rows. Each row has the id, version, title, category ref, status, min and max price, live variant count, live variant ids and `UpdatedAt`. One `IInventoryClient.GetStockAsync` call over the page's variant ids (at most 20 × 50 = 1000) then fills `availableStock`; on `InventoryUnavailableException` it stays `null`. For `out_of_stock`:
  1. `IProductReadStore.LiveVariantIdsAsync(shopId, q)` returns every live variant of the shop's products matching `q`.
  2. Catalog calls `GetStock` in chunks of 1000.
  3. It keeps the products whose variants are all found with available 0.
  4. `ListAsync` runs with `onlyIds`.

  If Inventory fails here, the result is `503` (D-7).
- **`GetMyProduct`**: loads the product with its live variants, then `GetStock`, with `null` stock on failure.
- **`UpdateMyProduct`**: runs §3.3 and maps `InventoryConflict` to the §3.5 details.
- **`SetMyProductStock`**: runs §3.6.
- **`SetMyProductStatus`**: runs §3.6, reusing `ShopSnapshot.MissingParts` and the same detail mapping as `CreateProductHandler`, which is moved to a shared `ShopReadiness.Violations(...)` helper.
- **`ProductEventStager`**: the `ProductChanged` and `VariantCreated` staging is moved out of `CreateProductHandler`, so create, edit and status share one payload builder. The payload has live variants only and the current status.
- **Ports** (one per file, `PortLayoutTests`):
  - `Abstractions/Persistence/IProductStore` gains `FindForUpdateAsync(Guid shopId, Guid productId)`, which runs `SELECT … FOR UPDATE` inside the open transaction and loads options, variants and attributes, and `FindAsync(Guid shopId, Guid productId)` for reads and the replay check.
  - New `Abstractions/Persistence/IProductReadStore`: `ListAsync` and `LiveVariantIdsAsync` (no tracking; projections).
  - `Abstractions/Inventory/IInventoryClient` gains `GetStockAsync(IReadOnlyList<Guid>)` → `IReadOnlyDictionary<Guid, StockLevel>` and `ApplyStockChangesAsync(StockChange)` → `IReadOnlyList<StockLevel>`. It throws `InventoryConflictException(IReadOnlyList<StockConflict>)` or `InventoryUnavailableException`. `ProbeAsync` stays.
  - New records (`StockLevel`, `StockChange`, `StockConflict`, `StockConflictKind`) and exceptions live under `Abstractions/Inventory/`, each in its own file.

### 5.4 Catalog Infrastructure
- **`Persistence/EfProductStore`**: `FindForUpdateAsync` takes the row lock with `FromSql($"SELECT * FROM products WHERE \"Id\" = {id} AND \"ShopId\" = {shopId} FOR UPDATE")` and then loads the children (parameterized, dev-standards §8.1).
- **`Persistence/EfProductReadStore`**:
  - The list query filters on `ShopId`, `Status`, `onlyIds` and, for `q`, `EF.Functions.Like(EF.Functions.Unaccent(p.Title.ToLower()), pattern, "\\")`, with the pattern built from the escaped, unaccented, lower-cased term.
  - It projects min and max `PriceAmount` and the count over `RemovedAt == null` variants, and joins `categories` for `CategoryRef`.
  - It counts `total` with the same filter and orders by `UpdatedAt DESC, Id DESC`, `Skip((page-1)*20).Take(20)`.
- **`CatalogDbContext`**: maps `RemovedAt`, `LastEditKey` and the status converter, replaces the variant index, and adds `HasPostgresExtension("unaccent")`. Migration `ManageProducts`.
- **`GrpcClients/InventoryClient`** implements the new port methods:
  - 2 s deadline, as on every internal call (dev-standards §6.1 rule 3).
  - The `authorization` metadata is copied from the incoming request (`IHttpContextAccessor`, ADR-0019, architecture §5.3).
  - `GetStock` chunks at 1000 ids.
  - It maps `StatusCode.FailedPrecondition` with `PreconditionFailure` (read through `Grpc.StatusProto`, package `Grpc.StatusProto`) to `InventoryConflictException`, and `Unavailable`, `DeadlineExceeded`, `Internal` and `Unknown` to `InventoryUnavailableException`.
  - `ApplyStockChanges` is idempotent by `change_id`, so the gRPC retry policy may retry it. `GetStock` is a read.

### 5.5 Catalog Api
`Endpoints/SellerProductEndpoints.cs` gains the five routes, all `RequireAuthorization(SellerPolicy)`.
- **`ProductBodyReader`** gains a mode for `UpdateProductRequest`. `version` and `variants[].variantId` are allowed keys there and remain unknown keys for create. `stock` may be absent on an entry that has a `variantId`.
- **New readers:** `StockBodyReader` for `SetStockRequest` and a small status reader. The list query is read through `[FromQuery]` with string inputs, so a bad `page` becomes a field error instead of a bind failure.
- **Errors:** `Result.OrThrow()` maps the handlers' `catalog.product_changed`, `catalog.stock_reserved` and `common.dependency_unavailable` to the error envelope, and the `{reserved}` args flow through `FieldError.Args` (FEAT-012 D-7).
- `AddHttpContextAccessor()` is registered for the token forwarding.

### 5.6 Inventory (Go)
- **`migrations/0003_stock_changes.{up,down}.sql`** (§4.2).
- **`internal/domain/stock.go`**:
  - `Stock` gains `Retired bool`, and `Available()` returns 0 when retired.
  - New `PlanChanges(current map[string]Stock, targets []Target, retire []string) (Changes, []Conflict, error)` is pure:
    - It validates the ranges (`ErrInvalidStock`) and rejects a variant that is both targeted and retired.
    - It reports these conflicts:
      - `BelowReserved` when a target is below the reserved quantity;
      - `HasReservations` when a retired variant has reserved stock;
      - `Retired` when a target falls on a retired variant.
    - Otherwise it returns the updates with a non-zero delta and the retirements.
  - New `Movement{VariantID, Change, Reason, Reference, OnHandAfter, ReservedAfter}` with reason `ReasonAdjust`.
- **`internal/app`**:
  - `GetStock(ctx, ids)` and `ApplyStockChanges(ctx, Change)` call new `Store` methods. The UUID and size checks live here.
  - `createStock` also records an `adjust` movement for a non-zero initial `onHand`, with reference `variant-created:<eventId>` (D-11). Store method `CreateStock` writes it in the same transaction.
  - Domain conflicts are returned as `app.ConflictError{Conflicts}`.
- **`internal/store/postgres`**: `Store.GetStock(ctx, ids)` (batch) and `Store.ApplyStockChanges(ctx, change, plan func(map[string]domain.Stock) (domain.Changes, []domain.Conflict, error))` run in one transaction:
  1. `INSERT INTO stock_changes … ON CONFLICT DO NOTHING`. Zero rows means a replay: commit, then return the current rows.
  2. `INSERT INTO stock (variant_id, on_hand, reserved, …) VALUES (…, 0, 0, …) ON CONFLICT DO NOTHING` for each id that has no row.
  3. `SELECT … FROM stock WHERE variant_id = ANY($1) ORDER BY variant_id FOR UPDATE`.
  4. Call `plan`. If there are conflicts, roll back (the change id and the created rows go too) and return them.
  5. Update `on_hand` and `updated_at`, set `retired_at = now()`, and insert the movements.
  6. Commit and return the rows.

  The single-row `GetStock` used by the FEAT-012 tests is kept as a wrapper.
- **`internal/transport/grpc`**:
  - It maps the requests to the app and errors to statuses. Conflicts become `FAILED_PRECONDITION` with `ErrorInfo` and `PreconditionFailure` (`google.golang.org/genproto/googleapis/rpc/errdetails`); `ErrInvalidStock` and argument errors become `INVALID_ARGUMENT`.
  - An auth interceptor covers `GetStock` and `ApplyStockChanges` only (D-9).
- **`libs/go/authx`** (new, cross-cutting): `NewValidator(ctx, issuer, metadataURL)` fetches discovery and the JWKS (cached, refreshed on an unknown `kid`) with `github.com/MicahParks/keyfunc/v3` and `github.com/golang-jwt/jwt/v5`. `Validate(token) (Claims{Sub, Roles}, error)` checks the ES256 signature, issuer and lifetime, with no audience (FEAT-012 §8). A unary interceptor helper `RequireRole(role, methods...)` reads `authorization: Bearer …` from the incoming metadata.
- **`internal/platform/config.go`**: `AUTH_ISSUER` and `AUTH_METADATA_ADDRESS`. The AppHost sets them to the same values as Catalog's `Auth__Issuer` and `Auth__MetadataAddress`, and Inventory gets `.WaitFor(identity)`.

### 5.7 Contract-test support (D-13)
`tests/contract/support/inventory-fake.ts` is a `@grpc/grpc-js` server loaded from `contracts/proto` with `@grpc/proto-loader`.
- It implements `GetStock` and `ApplyStockChanges` over an in-memory map with the same rules as the domain: it locks nothing, but checks the reserved quantity and retired flag, and rejects conflicts with `FAILED_PRECONDITION` and `PreconditionFailure`. It also records every request and the forwarded `authorization`.
- Steps can seed `onHand` and `reserved` per variant (for example "variant Vàng has 3 units reserved"), stop the fake (Inventory unavailable), or delay it beyond the deadline.
- `service.ts` starts it for `catalog` and passes `Inventory__GrpcAddress`, replacing the dead address.

### 5.8 Web (seller centre; wiring only, screens from ui-design)
- **Routes:** `/products` (`product-list`, SCR-SEL-003) and `/products/:productId` (`product-edit`, SCR-SEL-004 edit mode). The sidebar's "Products" goes to `/products`.
- **`features/products/api.ts`** is the only caller of the generated `listMyProducts`, `getMyProduct`, `updateMyProduct`, `setMyProductStock` and `setMyProductStatus` (Sheriff).
- **List:** `page`, `q` (debounced) and `status` live in the route query. Formatting:
  - rows show `category.name` in the UI language, the price range through the existing money formatter (a single price when `min = max`), and an `availableStock` of `null` as "—";
  - the empty states are "no products yet" with "Create product" and "nothing matches" with "Clear" (AC-013-1.7, 1.8);
  - the row actions are Edit, Quick stock (a panel from `getMyProduct` that saves through `setMyProductStock`) and Deactivate/Reactivate (a confirm before deactivating, AC-013-4.1). A `409 catalog.shop_not_ready` shows the missing parts with a link to `/settings/pickup-payout` (AC-013-4.5).
- **Editor, edit mode:** `ProductEditorPage.vue` gains an edit mode loaded from `getMyProduct`.
  - It holds `version` and one `Idempotency-Key` per editing session, renewed after a successful save.
  - Kept variants carry their `variantId`. Rebuilding the grid keeps the id of each combination that is still present and drops it otherwise. When an option is added or removed it warns that price and stock will not carry over (AC-013-2.7).
  - `stock` is sent only for the kept variants whose stock input changed. The editor shows on-hand, reserved and available (AC-013-3.2).
  - Error handling: a `409 catalog.stock_reserved` shows each detail at its variant (by id or index). A `409 catalog.product_changed` shows "changed meanwhile" with "Reload" (AC-013-2.12). A `503` shows a retry message and keeps the form.
  - The leave guard and the category-change confirm from FEAT-012 also apply to edit mode (AC-013-2.10, 2.11).
- **FEAT-012 confirmation:** the confirmation after create gains "View my products" → `/products` (AC-013-1.10).

## 6. Acceptance criteria mapping

| AC (from feature-spec.md) | Technical checks that prove it |
| :-- | :-- |
| AC-013-1.1 | Contract: seller A with 3 products and seller B with 2 → A's `GET /v1/seller/products` has `total` 3 and only A's ids; integration: 25 products → page 1 has 20, ordered by `updatedAt` desc. |
| AC-013-1.2 | Contract: each item has `title`, `category {id, name {vi, en}}`, `status`, `priceRange`, `availableStock` (from the fake's stock) and `variantCount`. Web unit: the category name shows in vi or en by locale. |
| AC-013-1.3 | Contract: variants 150000 and 220000 → `priceRange {min 150000 VND, max 220000 VND}`; all at 150000 → min = max. Web unit: "150.000 ₫ – 220.000 ₫" (vi), "₫150,000 – ₫220,000" (en), a single price when equal. |
| AC-013-1.4 | Integration: titles "Áo thun cotton" and "Quần jean"; `q=áo thun`, `q=ÁO THUN` and `q=ao thun` → only the first; `q=50%` matches a literal "50%". |
| AC-013-1.5 | Contract: `status=active` / `inactive` / `out_of_stock` / `all` return exactly the matching groups; `status=sold` → `400 catalog.product_filter_invalid`. |
| AC-013-1.6 | Contract (fake Inventory): product P1 with all variants at available 0 and P2 with one variant at 2 → `out_of_stock` lists P1 only; with Inventory stopped → `503 common.dependency_unavailable`. |
| AC-013-1.7 | Contract: a seller with no products → `items: []`, `total` 0. Web unit: the empty state with "Create product" linking to `/products/new`. |
| AC-013-1.8 | Web unit: `q` and a filter with no matches → "nothing matches" with "Clear", which resets `q` and `status`. |
| AC-013-1.9 | Contract: 45 products → `page=3` has 5 items, `total` 45. Web unit: the pager shows 3 pages and moves between them. |
| AC-013-1.10 | Web unit: after a create, the confirmation shows "View my products", which navigates to `/products`. |
| AC-013-2.1 | Contract: `GET /v1/seller/products/{id}` returns the category, title, description, attributes, options, live variants with price and `stock {onHand, reserved, available}`, `status` and `version`. Web unit: the editor fills from it. |
| AC-013-2.2 | Contract: change the title, description, an attribute and one variant's price → `200`, `version` +1; then `GET` and the list show the new values. Integration: `ProductChanged` with the new version holds them. |
| AC-013-2.3 | Unit (`ProductValidator`, reused): every FEAT-012 limit applies to an edit. Contract: a 5-character title and a price of 0 in one `PUT` → `400` with two details; the product is unchanged (same `version`), with no outbox row and no Inventory call. |
| AC-013-2.4 | Contract: Màu {Đỏ, Xanh} → `PUT` keeps the Đỏ and Xanh ids and adds Vàng without an id (stock 5) → 3 live variants; the Đỏ and Xanh prices are unchanged; the fake got a target for the new variant only. Integration: one `VariantCreated` for Vàng. |
| AC-013-2.5 | Contract: Vàng with reserved 0 left out of `PUT` → `200`, 2 live variants; the fake got `retire [Vàng]`. Integration: the `variants` row has `RemovedAt` set; the next `ProductChanged.variants` has no Vàng. |
| AC-013-2.6 | Contract: the fake has Vàng reserved 3; Vàng left out → `409 catalog.stock_reserved`, detail `{field: "variants[<VàngId>]", code: "catalog.variant_has_reservations"}` whose message names 3; the product is unchanged. Go store test: retiring a row with reserved 3 → `HasReservations`, nothing updated. |
| AC-013-2.7 | Unit (`ProductEdit`): a kept id sent with a 2-value combination after the option "Size" was added → `catalog.variant_combination_changed`. Contract: the new grid without ids → `200`, all old variants removed, new ones created with their own price and stock. Web unit: adding an option shows the warning before save and drops the ids. |
| AC-013-2.8 | Contract: an option replacement while one old variant has reserved 2 → `409 catalog.stock_reserved` with that variant's detail (2); nothing saved; the fake applied nothing (all-or-nothing). |
| AC-013-2.9 | Integration: a removed variant's row still exists with its `PriceAmount` and `OptionValues` (no delete path in any handler; the FKs keep it). Order display is owned by FEAT-022/024, and their obligation is recorded (§8). |
| AC-013-2.10 | Contract: change `categoryId` to another leaf whose required attribute is missing → `400 catalog.attribute_required`; filled → `200`. Web unit: changing the category with attribute values asks to confirm; confirm clears, cancel keeps both. |
| AC-013-2.11 | Web unit: a dirty edit form, route leave → confirm; confirm leaves and nothing is sent; `beforeunload` is registered while dirty. |
| AC-013-2.12 | Contract: `PUT` with `version` 1 after another save made it 2 → `409 catalog.product_changed`, nothing saved. Web unit: shows the message and "Reload", which refetches. |
| AC-013-2.13 | Contract: seller B `GET`/`PUT`/`…/stock`/`…/status` on A's product → `404 common.not_found` and A's product is unchanged; a token without `Seller` → `403`. |
| AC-013-2.14 | Contract: an Inactive product edited → `200`, `status` still `inactive`; the body has no `status` key (sending one → `400` unknown key). |
| AC-013-3.1 | Contract: `PUT …/stock` `{onHand: 40}` on a variant with fake stock 10/0 → `200` `{onHand 40, reserved 0, available 40}`. Go store test: on_hand 40, `Available()` 40. |
| AC-013-3.2 | Contract: `GET` detail variants carry `onHand`, `reserved` and `available`; with Inventory stopped → `stock: null`. Web unit: the editor shows the three numbers, or "—". |
| AC-013-3.3 | Contract: fake 10/4, `onHand: 3` → `409 catalog.stock_reserved`, detail `variants[0].onHand` `catalog.stock_below_reserved` with 4 in the message; the fake's stock is unchanged. Go store test: `BelowReserved`, row unchanged, no movement. |
| AC-013-3.4 | Go store test: 10/4 set to 4 → on_hand 4, `Available()` 0. Contract: `200` with `available: 0`. |
| AC-013-3.5 | Contract: `PUT …/stock` with two variants sets both atomically; one below reserved → neither is set. Web unit: the quick stock panel saves through `setMyProductStock` and shows errors per variant. |
| AC-013-3.6 | Contract: `onHand` −1, 1,000,000 and 2.5 → `400 catalog.stock_invalid` naming 999,999. Unit: `catalog.stock_invalid` for a kept variant's `stock` out of range in `PUT`. |
| AC-013-3.7 | Go store test: 10 → 40 → one `stock_movements` row `{change: +30, reason: adjust, reference: "product:<id>", on_hand_after 40}` with `created_at`; 40 → 40 → no row. |
| AC-013-3.8 | Contract: a `…/stock` call on an Inactive product → `200`, and the fake got the target. |
| AC-013-4.1 | Contract: `PUT …/status {inactive}` → `200 status: inactive`, `version` +1. Web unit: Deactivate asks to confirm; cancel sends nothing. |
| AC-013-4.2 | Integration: the deactivation stages `ProductChanged` with `status: "inactive"` (Search-AI removes it in FEAT-018); the stored `Status` is `inactive`. Browse, search and cart refusal are FEAT-018/021 obligations (§8). |
| AC-013-4.3 | Integration: deactivation changes no variant, price or stock row (the fake gets no call); the product row remains. Order display and completion are FEAT-022..027 obligations (§8). |
| AC-013-4.4 | Contract: Inactive product, snapshot ready → `PUT …/status {active}` → `200 active`; integration: `ProductChanged` has `status: "active"`. |
| AC-013-4.5 | Contract: snapshot without payout → `409 catalog.shop_not_ready`, detail `catalog.shop_payout_missing`; the status stays `inactive`. Web unit: the message names the part and links to `/settings/pickup-payout`. |
| AC-013-4.6 | Web unit: list row actions Deactivate/Reactivate call `setMyProductStatus` (with confirm before deactivating); the editor offers the same. |

Technical criteria:

| ID | Criterion | Source |
| :-- | :-- | :-- |
| TAC-013-1 | Given an applied `PUT` with key K, when it is repeated with K (even with another body), then the response is `200` with the current product, `version` is bumped once, one `ProductChanged` exists, and Inventory is not called again. Given Catalog's commit failed after Inventory applied a save, when the seller retries the same body with K, then the save completes, the call carries a new `change_id`, and no movement is added for a total that is already set. | dev-standards §5 Idempotency, D-3, D-6 |
| TAC-013-2 | Given a variant with on_hand 10, when `ApplyStockChanges` to 5 and a concurrent conditional reservation of 6 race (Go test, 200 iterations, `-race`), then `reserved <= on_hand` always holds and exactly one of them wins whenever both cannot fit. | FR-INV-004, FR-INV-010 |
| TAC-013-3 | Given two concurrent `PUT`s with the same `version`, then one returns `200` and the other `409 catalog.product_changed`. | BR-013-11, D-4 |
| TAC-013-4 | Given a successful edit, then its transaction holds exactly one `ProductChanged/v1` (the new version, live variants only, valid against the schema) and one `VariantCreated/v1` per added variant. Given a refused edit, or a status PUT with no change, then no outbox row is written. | ADR-0002, dev-standards §7 |
| TAC-013-5 | Given Inventory stopped, or answering slower than 2 s: an edit with removals or `stock` → `503`, nothing saved; an edit of details only → `200`; `GET` detail → `200` with `stock: null`; the list → `200` with `availableStock: null`; `out_of_stock` → `503`; `…/stock` → `503`. | architecture §5.3, dev-standards §6.1 rule 3 |
| TAC-013-6 | Given `GetStock` or `ApplyStockChanges` without a bearer, with a bad signature, or with an expired token → `UNAUTHENTICATED`; with a token without `Seller` → `PERMISSION_DENIED`; Catalog's calls carry the seller's token (the fake records it). | dev-standards §6.1 rule 5, ADR-0019 |
| TAC-013-7 | Authorization suite: seller B cannot read, list or change seller A's product through any of the five operations; `q=' OR 1=1 --` returns only matching titles. | NFR-SEC-006, FR-ROLE-004 |
| TAC-013-8 | Migrations apply up and down on an empty database: Catalog `ManageProducts`, Inventory `0003_stock_changes`. | dev-standards §7 |
| TAC-013-9 | Given `ApplyStockChanges` replayed with the same `change_id`, then nothing is reapplied and the movements stay as after the first call; given a refused change, then neither `stock_changes` nor created rows remain. | NFR-REL-005, D-3 |
| TAC-013-10 | Given `VariantCreated` with onHand 25, then Inventory records one `adjust` movement +25; a duplicate delivery adds none (FEAT-012 TAC-012-4 still passes). | FR-INV-011, NFR-REL-005 |
| TAC-013-11 | `priceRange.min`, `priceRange.max` and variant prices are `Money` by `$ref`; Spectral reports 0 errors; `buf lint` and `buf breaking` pass. | FR-CUR-003, ADR-0010, dev-standards §6.1 |
| TAC-013-12 | FEAT-012 regression: `create-product.feature` and the Catalog tests pass unchanged; `variantId` and `version` stay unknown keys for `createProduct`. | FEAT-012 §3 |
| TAC-013-13 | Given Catalog's commit failed after Inventory applied a save, when the seller retries with the same key and a **changed** body, then Inventory checks and applies the new body: removing a variant with reserved stock, or a total below reserved, → `409 catalog.stock_reserved` with nothing saved in Catalog; a new total on an unreserved variant is the stored on-hand after `200`. | AC-013-2.6, 2.8, 3.3; BR-013-5, BR-013-6; FR-INV-010 |

Business rules, where each is enforced:

| BR | Enforced in |
| :-- | :-- |
| BR-013-1 | `seller` policy; product loaded by (`shopId` of `sub`, id), 404 otherwise (§3, §5.3) |
| BR-013-2 | `ProductValidator` reused on `PUT` (§3.3 step 7) |
| BR-013-3 | `ProductEdit.Plan` keep, add and remove by id (§3.4, §5.2) |
| BR-013-4 | kept combination must be unchanged → option change removes all old variants (§3.4, D-5) |
| BR-013-5 | `ApplyStockChanges` retire gate, `HasReservations`; `RemovedAt` soft removal; re-added value gets a new id (§3.7, §4, D-2) |
| BR-013-6 | absolute `onHand` targets, 0–999,999, `BelowReserved`; available = on-hand − reserved (§3.6, §5.6) |
| BR-013-7 | `stock_movements` written for each `adjust`; no read endpoint (§4.2, D-11) |
| BR-013-8 | `PUT …/status` + SPA confirm; `ProductChanged` status; no delete operation (§3.6, §3.8) |
| BR-013-9 | reactivation checks `ShopSnapshot.MissingParts` (§3.6) |
| BR-013-10 | `ApplyEdit` and `…/stock` never change `Status` (§5.2, §3.6) |
| BR-013-11 | `version` checked under `FOR UPDATE` → `catalog.product_changed` (§3.3, D-4) |
| BR-013-12 | list query, filter, sort, page size, price range and available sum (§3.2, D-7, D-8) |
| BR-013-13 | prices are per variant in Catalog; orders keep their own price (FEAT-022); an edit changes only `variants.Price` (§5.2) |

## 7. Decisions

**D-1 Seller stock changes are one synchronous, atomic Inventory call made by Catalog.**
- Driver: architecture §5.2 ("Seller stock edits go through Catalog, which calls Inventory synchronously so FR-INV-010 can reject at once") and §5.3; AC-013-3.3 and 2.6 need an immediate answer with the reserved quantity.
- Rejected:
  - Events, which cannot refuse at once.
  - A stock copy in Catalog, which would be a second owner of stock.
  - The SPA calling Inventory, which is not reachable through the gateway, and Inventory does not know who owns a variant.
- Consequence: `ApplyStockChanges` is the one write RPC. Catalog is unavailable for stock work while Inventory is down (TAC-013-5).

**D-2 A removed variant is soft-removed in Catalog and retired in Inventory; the retire is the gate.**
- Driver: BR-013-5 and AC-013-2.9 (it stays on orders); AC-013-2.6 (refused while reserved); feature-spec §7.
- Rejected:
  - A hard delete, which breaks order history and FKs.
  - Checking the reserved quantity with `GetStock` and then removing, which leaves a window for a reservation in between. Inventory's locked check is the only place without that window.
- Consequence:
  - `variants.RemovedAt`, `stock.retired_at`.
  - FEAT-017's reservation must refuse retired rows (§8).

**D-3 Save order: validate under the product lock, then Inventory, then commit; a retry heals a failure in between and is checked like a first save.**
- Driver: "nothing is saved" on every refusal (AC-013-2.3, 2.6, 2.8, 3.3). Inventory is the gate and must answer before Catalog commits.
- Rejected:
  - Committing in Catalog first. A refusal by Inventory would then need an undo of a committed product.
  - A compensating "revert" RPC, which is more code for a failure that needs a Catalog database error right after a successful Inventory call.
- Consequence:
  - If Catalog's commit fails after Inventory applied the change, the stock targets stay applied and the removed variants stay retired, so they show as sold out (the safe side: no oversell).
  - The seller's retry re-runs the whole save. Catalog sends a new `change_id`, so Inventory checks the reservations again and applies what this attempt asks for; the body may differ from the failed one. A total already set records no movement (D-11) and a retired variant stays retired.
  - **Amended 2026-12-03 (acceptance finding DD-1).** `change_id` was the `Idempotency-Key`. Inventory skips a repeated `change_id` without comparing content, so a changed retry saved in Catalog with no check: a reserved variant could be removed and a new total was dropped.
  - Rejected for DD-1: refusing a reused `change_id` with different content (a stored hash, a new error and a new client key, for a case a fresh id handles); deriving `change_id` from key and content (a body changed and then changed back would be skipped again).
  - Accepted cost: a retry sets the seller's total again, even if stock moved since the failed attempt, as saving through `/stock` again would. It is never set below reserved.
  - A seller who abandons the save leaves retired-but-listed variants, recorded in §8.
  - Holding the product row lock across one call with a 2 s deadline blocks only other saves of the same product.

**D-4 Product details are versioned and checked; stock is not.**
- Driver: BR-013-11 and AC-013-2.12; feature-spec §7 item 2.
- Rejected: one version for details and stock, which would make every quick stock edit or reservation-driven change a "changed meanwhile" for an open editor.
- Consequence:
  - The editor sends only the stock values the seller changed, so it never writes back a stale displayed number.
  - Status changes do bump the version (the editor adopts it from the status response).

**D-5 A kept variant is its id plus its unchanged combination.**
- Driver: BR-013-3 and BR-013-4, AC-013-2.4 and 2.7.
- Rejected: matching kept variants by combination text without ids. A respelled value would silently transfer stock, and two edits racing could misattribute stock.
- Consequence: a value rename or an option add or remove is a removal plus an addition. One rule (`catalog.variant_combination_changed`) covers BR-013-4.

**D-6 `Idempotency-Key` on the product `PUT`, remembered as `LastEditKey`.**
- Driver: feature-spec §7 (double submit), dev-standards §5. A double submit must not answer "changed meanwhile".
- Rejected: an idempotency table, when one column is enough because only the latest edit can be replayed (an older key fails the version check, as it should).
- Consequence: the `/stock` and `/status` sub-resources need no key, because they set absolute values.

**D-7 The list pages in Catalog and asks Inventory for the page's stock; the Out of stock filter asks for the whole shop.**
- Driver: BR-013-12 and AC-013-1.2, 1.5, 1.6. Stock lives in Inventory (D-1). No NFR bounds the seller list.
- Rejected:
  - A stock projection in Catalog fed by a new Inventory event. That is a new event and a second copy of stock: an architecture amendment for one filter.
  - Storing product and shop ids on Inventory's rows so Inventory can aggregate. That puts Catalog concepts in Inventory.
- Consequence:
  - Normal pages make one `GetStock` call of at most 1000 ids.
  - The Out of stock filter costs one call per 1000 live variants in the shop, which is fine for MVP shop sizes.
  - The scale limit and its upgrade path are recorded in §8.

**D-8 Title search ignores case and accents.**
- Driver: AC-013-1.4 (case); feature-spec §7 left accents to design. Sellers often type without diacritics; ADR-0003 uses `unaccent` for buyer search too.
- Rejected:
  - Case only, which surprises a seller who types "ao thun".
  - A trigram index, which is not needed for one shop's rows.
- Consequence: the `unaccent` extension in Catalog's database, and a sequential scan within the shop's products (filtered by the `ShopId` index).

**D-9 Inventory validates the bearer token on the new seller RPCs.**
- Driver: dev-standards §6.1 rule 5, ADR-0019, architecture §8.1 ("each service validates it").
- Rejected: trusting Catalog because the call is internal. The written rule wins for new code.
- Consequence:
  - New `libs/go/authx`.
  - `GetAvailability` stays anonymous for the product page (FEAT-015).
  - Ownership is still enforced by Catalog, which knows the shops (Inventory only knows variants).

**D-10 gRPC conflicts as `FAILED_PRECONDITION` with `ErrorInfo` and `PreconditionFailure`.**
- Driver: dev-standards §6.1 rule 4.
- Rejected: conflicts in an OK response, against the written rule.
- Consequence: the reserved quantity travels as the violation's `description`, a decimal string parsed by Catalog's adapter.

**D-11 Movements are written in Inventory for seller adjustments and initial stock; a zero change is not a movement.**
- Driver: FR-INV-011, BR-013-7, AC-013-3.7.
- Consequence: `reserve`, `release` and `consume` reuse the table and the `CHECK` list in FEAT-017 and the order features.

**D-12 `UpdatedAt` (the list order) follows Catalog data: details, structure, prices and status. A stock change does not move a product up the list.**
- Driver: stock is Inventory's data (D-1), and `/stock` writes nothing in Catalog (D-4).
- Consequence: noted in §8 in case the owner reads "updated" differently.

**D-13 Contract tests use a fake Inventory gRPC server.**
- Driver: FEAT-017 has no `Reserve` yet, so a reserved quantity can only be seeded. Catalog's contract tests must also cover Inventory being unavailable.
- Consequence: the real Inventory rules are proved by Go domain and store tests against real Postgres. The system test (`tests/system`) proves the real path through the AppHost.

**D-14 Another shop's product is `404`, not `403`.**
- Driver: NFR-SEC-006. Product ids must not reveal whether they exist.
- Consequence: the authorization suite asserts 404 (TAC-013-7).

**D-15 Variants added by an edit get their stock row synchronously, and `VariantCreated` stays as the backstop.**
- Driver: the editor must show the new variant's stock right after the save; the architecture's `VariantCreated` per variant (§5.4).
- Consequence: Inventory's `ON CONFLICT DO NOTHING` makes the event a no-op. A retry generates new ids for the added variants (D-3), and its own call creates their rows. An abandoned attempt leaves unreferenced rows, which are harmless.

**D-16 `ProductChanged` lists live variants only and carries the status.**
- Driver: AC-013-2.5 and 4.2 ("no longer offered", "no longer found"); architecture §5.4 (full snapshot).
- Consequence: search consumers need no separate removal or deactivation event.

**D-17 The RPC is named `ApplyStockChanges`, not the plan's `SetOnHand`.**
- Driver: D-1 and D-2 need set and retire in one transaction.
- Consequence: the plan row's touchpoint name should be updated (§8).

## 8. Escalations & open items
- **Architecture:** no new entity and no boundary change.
  - Variants, deactivation and products are Catalog's; stock and movements are Inventory's (§5.2). The Catalog → Inventory "set on-hand" edge (§5.3) gains *retire*, which falls under "stock edit". Suggested wording for the architecture owner: "set on-hand, retire variants". This is not blocking.
- **FEAT-012 spec amended (Q10):** AC-012-1.2 gains "View my products", and FEAT-012's feature-spec is back to Draft. **It needs a new FEAT-012 sign-off via `/clarify-feature FEAT-012`** before AC-013-1.10 is accepted.
- **Downstream obligations** (each feature's design must take these up):
  - **FEAT-017:** `Reserve` refuses retired stock rows; reserve, release and consume write `stock_movements` (`reserve`/`release`/`consume`); `Reserve` is a conditional update on the same `stock` row, so it serializes with `ApplyStockChanges` (TAC-013-2).
  - **FEAT-015:** the product page hides Inactive products and offers live variants only; `GetAvailability` reports retired variants as 0.
  - **FEAT-018:** index on `ProductChanged`. `status: inactive` removes the product; the variants list replaces the stored one; the newest `version` wins.
  - **FEAT-021:** Cart → Catalog refuses an Inactive product or a removed variant (FR-CART-003).
  - **FEAT-022/024/025/027:** orders keep their own line snapshot (variant id, option values, price) and never depend on the variant being live (AC-013-2.9, 4.3).
- **Residual of D-3:** a Catalog commit failure after Inventory applied an edit, followed by the seller abandoning the retry, leaves removed variants retired but still listed (shown as sold out) and the requested stock applied. This is safe (no oversell) and logged as a warning with the product id. The same holds for a variant the failed attempt retired when the seller's retry **keeps** it: with a `stock` value the save is refused as `catalog.product_changed`; without one it saves, and the variant stays sold out until it is removed and added again. DD-1 did not need a compensating RPC; add one if this is seen.
- **Out of stock filter scale (D-7):** it costs one `GetStock` per 1000 live variants of the shop. If a shop grows past about 20,000 variants, move the filter to an Inventory-side aggregate or a stock projection (an architecture amendment then).
- **"Most recently updated" (D-12):** restocking does not reorder the list. If the owner expects it to, Catalog can touch `UpdatedAt` after a successful `/stock` call, with no contract change. That is the owner's call through `/clarify-feature` if it matters.
- **Plan:** the FEAT-013 row's touchpoint `SetOnHand` becomes `GetStock` and `ApplyStockChanges` (D-17); FR-INV-004 is used (implementation-planning).
- **Inventory auth configuration:** Inventory now needs the Identity issuer and discovery URL, like Catalog. Initial deployment should check that the same JWKS reachability note as FEAT-012 §8 applies.
- **Pre-existing:** FEAT-012's acceptance report P-1 (the skeleton E2E spec expects the removed seed category) is still open and not caused by this feature.
- **E2E:** UC-006 is not among architecture §8.6's hero flows, so tasks.md has no E2E task. The system test extends FEAT-012's product flow through the real services instead (T13).
