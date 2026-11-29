# Technical Design: FEAT-012 — Create a product with variants and stock

> Feature from: docs/implementation-plan.md · Epic: E3 Catalog
> Business spec: [feature-spec.md](feature-spec.md) (Agreed 2026-11-27)
> Implements: FR-CAT-001, FR-CAT-002, FR-CAT-004, FR-CAT-005, FR-CAT-020, FR-CAT-022, FR-CAT-023 (applied to products), FR-SHOP-011, FR-INV-001, FR-CUR-003 (product prices) · Uses: FR-CAT-003, FR-ROLE-003, FR-ROLE-004, FR-LOC-004, FR-LOC-007, FR-CUR-002 · Realizes: UC-005 (main 1–4; exc 4a, 4b) · Screens: SCR-SEL-004 create mode (designed by ui-design)
> Status: Verified · Date: 2026-11-27
> Diagram: [design-flow.html](design-flow.html) (interactive flow diagram, html-flow-diagram)

## 1. Intent
One seller-only REST call, `POST /v1/seller/products`, creates a product with its options, its variants (price as Money) and its category attribute values in one Catalog transaction. The same transaction writes `ProductChanged` and one `VariantCreated` per variant to the outbox. Inventory consumes `VariantCreated` and creates each variant's stock row, so on-hand, reserved and available are kept per variant (FR-INV-001). Catalog decides shop readiness (FR-SHOP-011) from its own shop snapshot, which it projects from Identity's `ShopRegistered` and `ShopChanged`. That makes Catalog the first .NET service that consumes events, and the first service other than Identity that validates the user's bearer token.

Answers to feature-spec §7 "For detailed design":
- **Build order:** done. FEAT-014 is accepted and merged (`17c7065`); its obligations to FEAT-012 are taken up in §5.3 (FEAT-014 technical-design §8).
- **How Catalog knows a shop is ready, and lag after setup (AC-012-4.5):** from the Catalog shop snapshot (D-2). `ShopChanged` gains `pickupAddressSet` and `payoutSet` so Catalog can name each missing part, and Identity sends it whenever either one flips. The snapshot trails Identity by the outbox relay and the broker, normally under 2 seconds locally. A seller who saves payout and opens the product form at once may, in that window, be told the shop is not ready; retrying works. This is accepted and recorded (§8).
- **How initial stock reaches Inventory, and what the seller sees if that is slow or fails:** through `VariantCreated` (architecture §5.2, D-9). The product is created and confirmed at once, and the confirmation's total stock comes from the request. Stock rows appear in Inventory within seconds; if Inventory is down, events wait in the broker and are applied when it returns. Until then the stock is simply not visible anywhere yet: there is no product page (FEAT-015) and no product list (FEAT-013) in this feature.
- **Double submit or retry:** a required `Idempotency-Key` header. A repeat with the same key in the same shop returns the first result and creates nothing (D-3).
- **How characters are counted:** Unicode code points after NFC normalization and cleaning (D-6). Vietnamese letters are one code point each in NFC, so this matches what the seller sees, and Postgres `varchar(n)` counts the same way.

## 2. Codebase context
Surveyed on 2026-11-27 on `feat/012-create-a-product-with-variants-and-stock` at `17c7065` (FEAT-001..006, 009, 010 and 014 merged).

- **Catalog** is a rich service (Api → Application → Domain, Infrastructure → Application; `LayerRulesTests`, `PortLayoutTests` with one port per file under `Application/Abstractions/<Concern>/`). Its migrations are `Initial`, `CategoryTree` and `SharedAttributeLists`, and its columns use EF's PascalCase. The tree is in `categories`, `attributes`, `attribute_values` and `category_attributes` with integer Tiki ids (FEAT-014 D-9). `ICategoryReadStore.GetEffectiveAttributesAsync(int)` returns `AttributeData(Link, Definition, Values)` for a leaf (empty for a non-leaf or unknown id). `ICategoryUsage` is answered by `EmptyCategoryUsage`. `CategoryTreeLock.Key` guards loads with `pg_advisory_xact_lock`. `NameCleaner.Clean` does NFC normalization, drops control and format characters, collapses whitespace and trims. FEAT-014 compares names ignoring case with `StringComparer.OrdinalIgnoreCase`.
- **Catalog has no authentication.** `Program.cs` has no `AddAuthentication`. Its only routes are the anonymous category reads. Identity validates tokens with OpenIddict's local validation; its access tokens are ES256-signed JWTs and are **not** encrypted (`DisableAccessTokenEncryption`), with a `role` claim and `sub`. No audience is set. ADR-0019 and architecture §8.1 say every service validates the JWT through JWKS and enforces role and ownership itself.
- **Gateway** routes `/v1/categories/**` and `/v1/catalog/**` to Catalog as anonymous. Every route without a policy gets `authenticated` and the token relay (`GatewayAuth`). There is no `/v1/seller/**` route yet.
- **Messaging:** `HiveSpace.BuildingBlocks.Messaging` has the envelope, outbox, relay, `InboxMessage` and `AddOutboxAndInbox`, but **no .NET consumer**: the only consumers are Inventory (Go, `libs/go/eventbus`) and Notification (Python). The AppHost topic `hivespace-events` has subscriptions `inventory` and `notification` only, with no filters, so each subscription receives every event type. Catalog's `IEventOutbox` has `WriteAsync` and `Stage`.
- **Events:** `ShopRegistered/v1 {shopId, ownerUserId, name, sellerType, registeredAt}` (version 1 by FEAT-010 D-6) and `ShopChanged/v1 {shopId, ownerUserId, name, description, sellerType, setupComplete, version ≥ 2, changedAt}`. Identity sends `ShopChanged` only on a profile change or when `setupComplete` flips (FEAT-010 D-6), so the event cannot tell which of the two parts is missing. Nothing consumes either event yet besides Notification's no-op.
- **Errors:** `ApiException` / `FieldError(Field, Code, Message?)` / `MessageCatalog` (codes and vi/en messages embedded from `contracts/errors/`). A detail's message is looked up by code and has **no parameters**; Identity uses one code per field and limit ("Tên hiển thị tối đa 80 ký tự.").
- **Money:** `HiveSpace.BuildingBlocks.Money` (`Money(long Amount, string Currency)`, `Currencies.Vnd` exponent 0). The shared OpenAPI `Money` is `{amount: int64, currency: ^[A-Z]{3}$}`.
- **Inventory (Go, rich):** skeleton only. It has the `outbox` and `inbox` tables, `app.Service.HandleEvent(eventID, eventType)`, which records the inbox row outside any transaction, and a stub `GetAvailability` ("STUB: FEAT-015"). `transport/events.Handler` passes only id and type, not `data`.
- **Contract tests** (`tests/contract/support/service.ts`) start Catalog against its own Postgres container with a dead broker and seed by SQL. Identity tests read tokens from Identity itself; Catalog has no token source yet.
- **Web:** `web/apps/seller-centre/src/features/{auth,dashboard,settings,shop}`. There is no products feature yet.
- **Divergences recorded:**
  1. The plan row lists only FR-CAT-001/002/004/005; the spec adds FR-CAT-020/022/023 (FEAT-014 §8 already asked implementation-planning to add them).
  2. FEAT-010 D-6 sends `ShopChanged` only when `setupComplete` flips; FR-SHOP-011 and AC-012-4.1..4.3 need each part named. This design extends the event additively (D-2).
  3. ux-foundations' SCR-SEL-004 flow includes "Upload images"; images are FEAT-036 (spec §4).
  4. `GetAvailability` stays a stub; FEAT-015 makes it real. FR-INV-001's available quantity is proved at the Inventory store and domain level here.

## 3. API contracts
Conventions inherited: JSON, camelCase, `/v1`, shared `Error` with `details[{field, code, message}]`, `Accept-Language` picks the message language, `Money` by `$ref`, UUID v7 ids (`Id`) for product and variant, integer ids for category, attribute and value (FEAT-014 D-9), bearer security, `X-HS-CSRF: 1` added by the SPA on non-GET calls through the gateway, user from `sub` only. Request bodies are `additionalProperties: false`.

### 3.1 Catalog REST

| Endpoint | Request | Success | Errors |
| :-- | :-- | :-- | :-- |
| `POST /v1/seller/products` (`createProduct`, new; gateway route `catalog-seller`, `/v1/seller/{**rest}`, policy `authenticated`) | header `Idempotency-Key` (UUID, required); body `CreateProductRequest` | `201 ProductCreated`; a repeat with the same key returns the first `201` and body | `400 common.validation_failed`; `401 common.unauthenticated`; `403 common.forbidden`; `409 catalog.shop_not_ready` |

**`CreateProductRequest`**
```
{
  categoryId: integer (int32),
  title: string,
  description: string,
  attributes: [ { attributeId: integer, valueIds: integer[], texts: string[] } ],   // may be []
  options:    [ { name: string, values: string[] } ],                                 // 0–2 items
  variants:   [ { optionValues: string[], price: Money, stock: integer } ]            // ≥ 1 item
}
```
- `attributes`: one entry per attribute the seller filled. `valueIds` are picked list values. `texts` are typed text: for an open list (`allowsCustomValue`) or the single value of a free-text attribute. Either array may be empty. An attribute left blank is omitted or sent with both arrays empty.
- `options[i].values` are in the seller's order. `variants[k].optionValues[i]` is the value of `options[i]`, so it has as many entries as `options`. With no options there is exactly one variant with `optionValues: []` (BR-012-4).
- The SPA always sends the full grid (D-11). The server checks it rather than building it, so each price and stock stays tied to the combination the seller saw.
- `price.amount` and `stock` are declared integers. The server also accepts a JSON number with a fraction, so it can report `catalog.price_not_whole` or `catalog.stock_invalid` alongside every other error (D-14).

**`ProductCreated`** = `{productId: Id, title: string, status: "active", variantCount: integer, totalStock: integer, createdAt: date-time}`. This is what the confirmation shows (AC-012-1.2). `totalStock` is the sum of the variants' `stock`. There is no `Location` header, because reading a product arrives with FEAT-013/015.

**Order of checks** (each stop saves nothing; "→" ends the request):
1. No or invalid token → `401` (gateway, then Catalog). A token without the `Seller` role → `403 common.forbidden` (FR-ROLE-003, AC-012-1.6).
2. `Idempotency-Key` missing or not a UUID → `400 common.validation_failed`, detail `{field: "Idempotency-Key", code: "catalog.idempotency_key_invalid"}`.
3. Shop = snapshot whose `OwnerUserId = sub`. No snapshot, or a part missing → `409 catalog.shop_not_ready` with one detail per missing part (D-2, AC-012-4.1..4.3). No snapshot means `ShopRegistered` has not arrived; a just-registered shop has neither part, so both are named.
4. A product with this shop and key exists → `201` with that product's `ProductCreated` (D-3). This is checked before validation, so a retry of an accepted request never fails on data that changed since (for example a list value removed, which loads refuse anyway).
5. Body shape: unknown key or wrong JSON type → `400 common.validation_failed` on that key (inherited). A fraction where an integer is expected is not a shape error (D-14).
6. Take `pg_advisory_xact_lock_shared(CategoryTreeLock.Key)` (FEAT-014 D-7), read the category and its effective attributes, and run every rule in §3.2, collecting **all** failures → `400 common.validation_failed` with one detail per failure (FR-CAT-005, AC-012-3.1).
7. Insert the product, options, variants and attribute values; stage `ProductChanged` and one `VariantCreated` per variant; commit → `201`. A unique violation on (`ShopId`, `IdempotencyKey`) at commit (two concurrent submits) re-reads and returns the winner's `201`.

### 3.2 Validation rules (details; FR-CAT-005, BR-012-3..9, BR-012-12)
Cleaning before any check (D-6):
- **Line text** (title, option names and values, attribute texts) uses `NameCleaner.Clean`: NFC, control and format characters dropped, whitespace collapsed, trimmed.
- **Description** uses `TextCleaner.CleanMultiline`: NFC, `\r\n` and `\r` → `\n`, control and format characters dropped except `\n`, tabs → space, each line's trailing spaces and the whole text's leading and trailing blank lines trimmed (BR-012-12).
- Lengths are code points of the cleaned text. Case-insensitive comparisons use `StringComparer.OrdinalIgnoreCase` on cleaned text, as FEAT-014 does.

`{min}` and `{max}` in messages are filled from the limit (D-7). A field path uses the request's indexes, except that attributes are addressed by id.

| Field (`details.field`) | Rule | Code |
| :-- | :-- | :-- |
| `categoryId` | missing/0 | `catalog.category_required` |
| `categoryId` | not a category | `catalog.category_not_found` |
| `categoryId` | not a leaf (FR-CAT-003) | `catalog.category_not_leaf` |
| `title` | empty after cleaning | `catalog.title_required` |
| `title` | < 10 / > 120 | `catalog.title_too_short` `{min}` / `catalog.title_too_long` `{max}` |
| `description` | empty / < 20 / > 5,000 | `catalog.description_required` / `_too_short` `{min}` / `_too_long` `{max}` |
| `attributes[{id}]` | a required effective attribute missing or empty (FR-CAT-004, AC-012-1.5) | `catalog.attribute_required` |
| `attributes[{id}]` | id not among the leaf's effective attributes, or given twice | `catalog.attribute_not_in_category` |
| `attributes[{id}]` | a `valueIds` entry not in the attribute's list (`attribute_values.AttributeId`), or `texts` on a closed list (AC-012-1.10) | `catalog.attribute_value_invalid` |
| `attributes[{id}]` | a `texts` entry empty after cleaning (AC-012-1.13, 1.16) | `catalog.attribute_text_required` |
| `attributes[{id}]` | a `texts` entry > 100 (AC-012-1.13, 1.16) | `catalog.attribute_text_too_long` `{max}` |
| `attributes[{id}]` | more distinct entries than allowed: 1 for single or text, `MaxValues` for multiple, after merging (below) (AC-012-1.9, 1.15) | `catalog.attribute_too_many_values` `{max}` |
| `attributes[{id}]` | a free-text attribute with `valueIds` | `catalog.attribute_value_invalid` |
| `options` | > 2 options (AC-012-3.7) | `catalog.too_many_options` `{max}` |
| `options[i].name` | empty / > 20 | `catalog.option_name_required` / `catalog.option_name_too_long` `{max}` |
| `options[i].values` | empty / > 20 values | `catalog.option_values_required` / `catalog.option_too_many_values` `{max}` |
| `options[i].values[j]` | empty / > 30 | `catalog.option_value_required` / `catalog.option_value_too_long` `{max}` |
| `options[i].values[j]` | equal to an earlier value ignoring case (BR-012-5, AC-012-3.4) | `catalog.variant_duplicate` |
| `variants` | the option grid has > 50 combinations (AC-012-3.5); the grid is not checked further | `catalog.too_many_variants` `{max}` |
| `variants` | the variants are not exactly the grid: wrong count, a combination missing or repeated, `optionValues` of the wrong length or a value not in its option (BR-012-4, AC-012-2.3) | `catalog.variant_grid_mismatch` |
| `variants[k].price` | currency not an enabled currency (FR-CUR-002) | `catalog.price_currency_unsupported` |
| `variants[k].price` | not a whole number of minor units (whole dong) (AC-012-3.3) | `catalog.price_not_whole` |
| `variants[k].price` | < 1,000 or > 100,000,000 | `catalog.price_out_of_range` `{min}` `{max}` |
| `variants[k].stock` | not a whole number, < 0 or > 999,999 | `catalog.stock_invalid` `{max}` |

Attribute entry rules (BR-012-7, FR-CAT-020, FR-CAT-022):
- Each typed text is cleaned. If it equals a value of the attribute's list ignoring case, it becomes that value id (AC-012-1.12). This applies only to open lists; on a closed list any text is `catalog.attribute_value_invalid`.
- Picked ids and matched texts are merged as a set of value ids; the remaining texts are merged ignoring case, keeping the first spelling. The count of the merged entries is what is checked against the maximum (AC-012-1.15).
- A free-text attribute (`Kind = text`) takes one text, 1–100 code points (BR-012-7 after Q14).
- Effective attributes come from `GetEffectiveAttributesAsync`, so an inheriting leaf uses its nearest ancestor's attributes and their required flags (FR-CAT-023, AC-012-1.14).

Shop readiness details (in the `409`): `{field: "shop.pickupAddress", code: "catalog.shop_pickup_address_missing"}` and `{field: "shop.payout", code: "catalog.shop_payout_missing"}`. The SPA turns the `409` into the "shop not ready" panel with a link to settings (AC-012-4.4).

### 3.3 Error codes (`contracts/errors/error-codes.yaml` and both message files)
New codes, all `http: 400` except `catalog.shop_not_ready`, `catalog.shop_pickup_address_missing` and `catalog.shop_payout_missing` (`409`): `catalog.idempotency_key_invalid`, `catalog.category_required`, `catalog.category_not_found`, `catalog.category_not_leaf`, `catalog.title_required`, `catalog.title_too_short`, `catalog.title_too_long`, `catalog.description_required`, `catalog.description_too_short`, `catalog.description_too_long`, `catalog.attribute_required`, `catalog.attribute_not_in_category`, `catalog.attribute_value_invalid`, `catalog.attribute_text_required`, `catalog.attribute_text_too_long`, `catalog.attribute_too_many_values`, `catalog.too_many_options`, `catalog.option_name_required`, `catalog.option_name_too_long`, `catalog.option_values_required`, `catalog.option_too_many_values`, `catalog.option_value_required`, `catalog.option_value_too_long`, `catalog.variant_duplicate`, `catalog.too_many_variants`, `catalog.variant_grid_mismatch`, `catalog.price_currency_unsupported`, `catalog.price_not_whole`, `catalog.price_out_of_range`, `catalog.stock_invalid`.

Messages name the field and the limit in each language, for example vi `catalog.title_too_short: "Tên sản phẩm cần ít nhất {min} ký tự."`, en `"The product name needs at least {min} characters."`; vi `catalog.attribute_too_many_values: "Chọn tối đa {max} giá trị."`; vi `catalog.price_out_of_range: "Giá phải từ {min} ₫ đến {max} ₫."` (numbers formatted for the language, D-7). Key parity between vi and en is checked by the existing script.

### 3.4 Events (producer: catalog; written in the create transaction, ADR-0002)

**`ProductChanged/v1`** (new schema; correlation id = product id): `{productId: uuid, shopId: uuid, categoryId: integer, title, description, status: "active", attributes: [{attributeId: integer, valueIds: integer[], texts: string[]}], options: [{name, values: string[]}], variants: [{variantId: uuid, optionValues: string[], price: {amount: integer, currency}}], version: integer ≥ 1, changedAt: date-time}`, `additionalProperties: false`.
- This is a full snapshot (architecture §5.4). Creation is `version` 1; FEAT-013's edits bump it. Consumers drop any version that is not higher than the one they hold.
- It carries no stock, which Inventory owns.
- The worst case is about 20 KB (a 5,000-character description and 50 variants), far under the 256 KB broker limit.
- There is no consumer yet: Search-AI subscribes in FEAT-018, and the 60-second index rule is FEAT-018's (spec §4).

**`VariantCreated/v1`** (new schema; one per variant; correlation id = product id): `{variantId: uuid, productId: uuid, shopId: uuid, onHand: integer 0–999,999, createdAt: date-time}`, `additionalProperties: false`. Consumer: Inventory (D-9).

### 3.5 Event change: `ShopChanged/v1` (producer: identity; additive, D-2)
- Adds `pickupAddressSet: boolean` and `payoutSet: boolean`, both required, with `setupComplete = pickupAddressSet AND payoutSet`.
- Identity now also sends the event when either flag flips. Before, only `setupComplete` flipping did.
- Adding fields is non-breaking (dev-standards §7). The only current receiver is Notification's no-op handler, and v1 has no other consumer, so making the fields required is safe.
- `version` still comes from `shops.profile_version`, which is bumped on every send. Address and bank values are never carried (FR-SHOP-009).

### 3.6 OpenAPI, Spectral, client, Gherkin
- Edit `catalog.yaml` first: `createProduct` with `security: [bearer]`, the `Idempotency-Key` header parameter and `AcceptLanguage`, and the schemas above with `Money` by `$ref`. Spectral must have 0 errors.
- Regenerate `web/packages/api-client`.
- New `contracts/features/catalog/create-product.feature` with `@operation:createProduct`, one scenario per UC-005 path (main, 4a, 4b) and per authorization case (§6).

## 4. Schema changes

### 4.1 Catalog: migration `Products` (after `SharedAttributeLists`)
PascalCase columns as in Catalog's earlier migrations. Each table belongs to an entity architecture §5.2 gives Catalog: "products, variants, attributes" and "a shop snapshot fed by `ShopChanged` events". No new conceptual entity is added.

| Table | Change | Columns / constraints |
| :-- | :-- | :-- |
| `shop_snapshots` | new | `ShopId` uuid PK; `OwnerUserId` uuid not null, unique index; `Name` varchar(60) not null; `PickupAddressSet` bool not null; `PayoutSet` bool not null; `Version` int not null; `UpdatedAt` timestamptz not null. |
| `products` | new | `Id` uuid PK (v7); `ShopId` uuid not null; `CategoryId` int not null FK → `categories.Id` (restrict); `Title` varchar(120) not null; `Description` varchar(5000) not null; `Status` varchar(16) not null with `CK_products_Status` (`Status IN ('active')`; FEAT-013 widens it); `Version` int not null; `IdempotencyKey` uuid not null; `CreatedAt`, `UpdatedAt` timestamptz not null. Unique index `IX_products_ShopId_IdempotencyKey`; index `IX_products_CategoryId`. |
| `product_options` | new | `ProductId` uuid FK → `products` (cascade); `Position` smallint (0 or 1) with check; `Name` varchar(20) not null; `Values` varchar(30)[] not null (ordered, 1–20 entries, checked in the domain). PK (`ProductId`, `Position`). |
| `variants` | new | `Id` uuid PK (v7); `ProductId` uuid not null FK → `products` (cascade); `Position` int not null; `OptionValues` varchar(30)[] not null default `'{}'`; `PriceAmount` bigint not null with `CK_variants_PriceAmount` (`PriceAmount > 0`); `PriceCurrency` char(3) not null. Unique index (`ProductId`, `Position`). |
| `product_attribute_values` | new | `ProductId` uuid FK → `products` (cascade); `AttributeId` int not null FK → `attributes` (restrict); `Position` smallint not null; `ValueId` int null FK → `attribute_values` (restrict); `Text` varchar(100) null; check `CK_product_attribute_values_OneOf` (`("ValueId" IS NULL) <> ("Text" IS NULL)`). PK (`ProductId`, `AttributeId`, `Position`). Index on `ValueId`. |

- **Stock is not stored in Catalog.** The seller's initial stock goes only into the `VariantCreated` outbox rows (D-9).
- **Price** is `PriceAmount` plus `PriceCurrency` (FR-CUR-003, ADR-0010); the domain checks the limits (BR-012-3) so they stay configuration, not schema.
- **Restrict FKs to the tree** back up FEAT-014's rule that loads never remove a category, attribute or value (BR-014-7).
- **Down** drops the five tables (dev-standards §7: up and down on an empty database).
- No existing table changes.

### 4.2 Identity
No schema change. `shops.profile_version` is bumped on the extra `ShopChanged` sends (D-2).

### 4.3 Inventory: migration `0002_stock` (golang-migrate)
| Table | Change | Columns / constraints |
| :-- | :-- | :-- |
| `stock` | new | `variant_id` uuid PK; `on_hand` integer not null `CHECK (on_hand >= 0)`; `reserved` integer not null default 0 `CHECK (reserved >= 0 AND reserved <= on_hand)`; `created_at`, `updated_at` timestamptz not null. |

- Available quantity is `on_hand - reserved`, computed by the domain and never stored (FR-INV-001). The check keeps it at 0 or more for FEAT-017's reservations (FR-INV-004).
- `0002_stock.down.sql` drops the table.

## 5. Component design

### 5.1 Flow
```mermaid
sequenceDiagram
    participant SPA as "Seller centre (SCR-SEL-004)"
    participant GW as "Gateway"
    participant CAT as "Catalog"
    participant DB as "Catalog DB"
    participant SB as "Service Bus"
    participant INV as "Inventory"
    participant ID as "Identity"
    ID->>SB: "ShopRegistered / ShopChanged (outbox)"
    SB->>CAT: "subscription catalog"
    CAT->>DB: "upsert shop_snapshots (inbox, version check)"
    SPA->>GW: "POST /v1/seller/products + Idempotency-Key"
    GW->>CAT: "relay bearer token"
    CAT->>DB: "snapshot by sub, idempotency lookup"
    CAT->>DB: "shared tree lock, effective attributes"
    CAT->>DB: "insert product, variants, values + outbox rows (one tx)"
    CAT-->>SPA: "201 ProductCreated"
    CAT->>SB: "relay ProductChanged, VariantCreated x N"
    SB->>INV: "subscription inventory"
    INV->>INV: "inbox + insert stock row (one tx)"
```

### 5.2 Catalog Domain (`Catalog.Domain/Products`, pure)
- **`ProductLimits`**: the BR-012-3 numbers plus `AttributeTextMax = 100` as constants in one class, so messages and tests read them from one place.
- **`TextCleaner.CleanMultiline`**: in `Catalog.Domain/Categories/`, beside FEAT-014's `NameCleaner`, which is reused unchanged (moving it would touch FEAT-014's code for no gain).
- **`ProductDraft`** (input record) and **`ProductValidator.Validate(draft, CategoryFacts facts) → ValidationResult`**:
  - `CategoryFacts` holds whether the category exists and is a leaf, plus its effective attributes as `AttributeRule(Id, Required, Kind, AllowsMultiple, MaxValues, AllowsCustomValue, IReadOnlyDictionary<string, int> ValuesByName, ISet<int> ValueIds)`. `ValuesByName` maps each value's vi **and** en name, cleaned and case-insensitive, to its id, so text typed in either language matches.
  - It returns either a list of `DomainError(Field, Code, IReadOnlyDictionary<string, long>? Args)` or a normalized `ValidProduct` (cleaned texts, merged attribute entries, the grid in option order).
  - It is pure and has no I/O. It is the single implementation of §3.2.
- **`Product`** aggregate: `Product.Create(ValidProduct, Guid shopId, Guid idempotencyKey, Func<Guid> newId, DateTimeOffset now)` builds the `Product` with `ProductOption`s, `Variant`s (`Money Price`, from `HiveSpace.BuildingBlocks.Money`, which is allowed in Domain as a pure value type, ADR-0028), and `ProductAttributeValue`s. `Status = Active` (BR-012-1) and `Version = 1`. `TotalStock` and the per-variant initial stock are carried for the events and the response but not mapped to a column.
- **`ShopSnapshot`**: `Apply(int version, …) → bool` ignores a version that is not higher than the one it holds; `MissingParts()` returns `PickupAddress` and/or `Payout`.

### 5.3 Catalog Application (`Catalog.Application/Features/Products`, `Features/Shops`)
- **`CreateProductHandler`** runs the order of checks in §3.1 and maps `DomainError` → `FieldError` with its args.
- New ports, one per file:
  - `Abstractions/Persistence/IShopSnapshotStore`: `FindByOwnerAsync(Guid)`, `FindAsync(Guid)`, `Add`.
  - `Abstractions/Persistence/IProductStore`: `FindByIdempotencyKeyAsync(Guid shopId, Guid key)` returning a `ProductCreated` summary, `Add(Product)`.
  - `Abstractions/Persistence/ICatalogUnitOfWork`: `ExecuteInTransactionAsync(Func<Task>)`, `SaveChangesAsync`, and `LockCategoryTreeSharedAsync()`.
  - `ICategoryReadStore` is reused: a new light method `FindAsync(int id) → Category?` (existence and `IsLeaf`, without the path that `GetDetailAsync` loads) and the existing `GetEffectiveAttributesAsync`.
- **`ApplyShopEventHandler`** (`Features/Shops`): for `ShopRegistered` it inserts a snapshot with version 1, both parts `false`, if none exists. For `ShopChanged` it upserts when `version` is higher. It is called by the inbox adapter in the inbox transaction.
- **FEAT-014 obligations** (its technical-design §8) are met here:
  - integer `CategoryId` and value ids;
  - an `ICategoryUsage` implementation, `EfCategoryUsage` (`SELECT DISTINCT "CategoryId" FROM products`), which replaces `EmptyCategoryUsage` (deleted);
  - the shared tree lock before reading the category;
  - leaf only;
  - effective attributes;
  - value ids checked by `AttributeId`;
  - typed text only where `AllowsCustomValue`;
  - merged counting.

### 5.4 Catalog Infrastructure
- **`Persistence/EfProductStore`, `EfShopSnapshotStore`, `EfCatalogUnitOfWork`, `EfCategoryUsage`**: one adapter per file. `LockCategoryTreeSharedAsync` runs `SELECT pg_advisory_xact_lock_shared({0})` inside the open transaction (parameterized, dev-standards §8.1).
- **`CatalogDbContext`** maps the five tables of §4.1. `Variant.Price` is a complex property (`PriceAmount`, `PriceCurrency`). `OptionValues` and `Values` are `List<string>` mapped to `varchar[]`.
- **`Messaging/ShopEventsInboxHandler : IInboxHandler`**: it deserializes `ShopRegistered/v1` and `ShopChanged/v1` and calls `ApplyShopEventHandler`. Every other event type gets the inbox row only.
- **Ids:** UUID v7 via `Guid.CreateVersion7()` (ADR-0009).

### 5.5 Shared .NET messaging: inbox consumer (`libs/dotnet/HiveSpace.BuildingBlocks.Messaging`, D-5)
- `IInboxHandler { bool Handles(string eventType); Task HandleAsync(EventEnvelope envelope, CancellationToken ct); }`.
- `InboxConsumer<TContext> : BackgroundService` uses a `ServiceBusProcessor` on (`topic`, `subscription`) with manual completion and continues the `traceparent` (NFR-OBS-001). For each message it:
  1. creates a scope;
  2. begins a transaction on `TContext`;
  3. inserts `InboxMessage(eventId, consumer)`, where an existing row means a duplicate: roll back and complete the message (NFR-REL-005);
  4. calls the matching handlers;
  5. runs `SaveChanges` and commits;
  6. completes the message.

  A handler exception rolls back and abandons the message, so the broker retries and dead-letters after its max delivery count (ADR-0002). A malformed envelope is dead-lettered.
- `AddInboxConsumer<TContext>(builder, connectionName, subscription, consumerName)` registers it. The processing core (`InboxDispatcher<TContext>.ProcessAsync(EventEnvelope)`) is public, so tests drive it without a broker.
- **AppHost** `Infrastructure.cs`: `topic.AddServiceBusSubscription("catalog-events", "catalog")`.

### 5.6 Catalog Api
- **Authentication (D-4):** `AddAuthentication().AddJwtBearer` with:
  - `MetadataAddress` = `Auth:MetadataAddress`, which the AppHost sets to Identity's internal `/.well-known/openid-configuration`;
  - `ValidIssuer` = `Auth:Issuer` (Identity's public issuer);
  - `ValidateAudience = false`, because Identity issues no audience (§8);
  - `MapInboundClaims = false` and `RoleClaimType = "role"`.
- **Policies:** `seller` (authenticated + `role=Seller`). `AddApiErrors()` makes 401 and 403 use the envelope. `UseAuthentication`/`UseAuthorization` come before the endpoints; the category routes stay `AllowAnonymous`.
- **`Endpoints/SellerProductEndpoints.cs`**: `POST /v1/seller/products` with `RequireAuthorization("seller")`. The shop comes from `GetUserId()` only (FR-ROLE-004, AC-012-1.7). It binds `CreateProductBody`, with amounts and stock as `decimal` (D-14), maps it to `ProductDraft`, and returns `Results.Created((string?)null, body)`.
- **AppHost** `DotnetServices.cs`: Catalog gets `Auth__Issuer` (the same value as `Identity__Issuer`), `Auth__MetadataAddress` (from the identity endpoint) and `.WaitFor(identity)`.

### 5.7 Errors building block (D-7)
- `FieldError` gains `[property: JsonIgnore] IReadOnlyDictionary<string, long>? Args = null`.
- `ApiErrorResponder` fills a null `Message` with `MessageCatalog.Format(code, language, args)`, which replaces `{name}` with the number formatted for the language (vi `100.000.000`, en `100,000,000`).
- Codes without args behave as before. Unit tests cover the formatting and that `Args` never reaches the JSON.

### 5.8 Identity (D-2)
- `Shop.SetPickupAddress` / `SetPayout` return whether **either** readiness flag flipped (instead of only `SetupComplete`) and bump `ProfileVersion` when they do.
- `ShopChanged` payload adds `pickupAddressSet` and `payoutSet`.
- FEAT-010's AC-9 test changes from "the second save writes one row" to "each save that sets a part for the first time writes one row". The FEAT-010 acceptance report is not rewritten; this design records the change (§7 D-2).

### 5.9 Inventory (Go)
- **`migrations/0002_stock.{up,down}.sql`** (§4.3).
- **`internal/domain/stock.go`**: `NewStock(variantID string, onHand int64) (Stock, error)`, which rejects a negative or over-limit on-hand, and `(Stock) Available() int64`.
- **`internal/app`**:
  - `HandleEvent(ctx, Event)` takes `{ID, Type, Data []byte}`.
  - `VariantCreated` decodes the payload into an app command, builds the domain `Stock` and calls the store's `CreateStock(ctx, eventID, consumer, stock)`. That runs one transaction: insert the inbox row (`ON CONFLICT DO NOTHING`), and only if it was new, `INSERT INTO stock … ON CONFLICT (variant_id) DO NOTHING`.
  - Other types: inbox row only, in its own transaction.
- **`internal/store/postgres`**: `Store.CreateStock` and `Store.GetStock` (for tests and FEAT-015). The old `Inbox.Record` is folded into the store's transactional methods.
- **`internal/transport/events`**: passes `e.Data` through.
- `GetAvailability` stays a stub (FEAT-015).

### 5.10 Gateway
- `appsettings.json` route `catalog-seller`: `{ClusterId: "catalog", Match: {Path: "/v1/seller/{**rest}"}}`, with no explicit policy (so `authenticated` and the token relay apply).
- Gateway tests assert that an anonymous call to it gets `401`.

### 5.11 Web (seller centre; wiring only, screens from ui-design)
- `features/products/` with `index.ts`. Only `api.ts` calls `createProduct` from the generated client (Sheriff).
- **Route:** `/products/new`, the existing sidebar link "Products › Add product" (ui-design, open items "Route"; ux-foundations lists `/product/new` from the reference).
- **Wiring the screen needs:**
  - the category picker reads `listCategories(parentId)` and `getCategory(id)` lazily (FEAT-014 D-4);
  - on load, `getMyShop` (FEAT-010) shows shop readiness up front (ui-design U-20); the `409` remains the authority;
  - attribute fields render from `CategoryAttribute.kind`, `selection`, `maxValues` and `allowsCustomValue`;
  - the variant grid is rebuilt from the options on every change (AC-012-2.3);
  - money is shown with the existing locale formatter (AC-012-2.4);
  - one `Idempotency-Key` (`crypto.randomUUID()`) per form session, reused on retry and renewed after "Create another product";
  - a `400` maps `details[].field` to inputs (attribute fields by id), and the `409` maps to the shop-not-ready panel linking to settings;
  - a leave guard (router `beforeRouteLeave` and `beforeunload`) while the form is dirty and not submitted (AC-012-1.18);
  - a confirm dialog on category change when any attribute has a value (AC-012-1.19; native dialog, ADR-0022).

## 6. Acceptance criteria mapping

| AC (from feature-spec.md) | Technical checks that prove it |
| :-- | :-- |
| AC-012-1.1 | Contract: seller with ready snapshot, leaf, valid body → `201 ProductCreated` with `status: "active"`; integration: rows in `products` (Status `active`, ShopId = snapshot's), `variants`, `product_attribute_values`. |
| AC-012-1.2 | Contract: `201` body has `title`, `variantCount`, `totalStock` (sum of stocks). Web unit: the confirmation shows them with "Create another product" and "Back to dashboard". |
| AC-012-1.3 | Contract: non-leaf `categoryId` → `400` detail `catalog.category_not_leaf`. Web unit: the picker only allows selecting `isLeaf` items and shows `name.vi`/`name.en` by locale. |
| AC-012-1.4 | Unit (`ProductValidator`): list single takes 1, multiple up to `MaxValues`, text takes free text; required missing → error, optional absent → valid. Web unit: fields render by `kind`/`selection`. |
| AC-012-1.5 | Unit + contract: required attribute omitted → `400`, detail `{field: "attributes[{id}]", code: "catalog.attribute_required"}`; no product row. |
| AC-012-1.6 | Contract: token without `Seller` role → `403 common.forbidden`; no product row. |
| AC-012-1.7 | Contract: the body has no shop field (unknown key `shopId` → `400`); product's `ShopId` is the snapshot of `sub`; authorization suite (NFR-SEC-006): seller B's request creates a product in B's shop only. |
| AC-012-1.8 | Contract: two creates with the same title and different keys → two `201`s, two rows. |
| AC-012-1.9 | Unit + contract: multiple attribute with `MaxValues` 5 and 6 ids → `catalog.attribute_too_many_values`, message contains 5. |
| AC-012-1.10 | Unit + contract: closed list, value id from another attribute, or a text → `catalog.attribute_value_invalid`. |
| AC-012-1.11 | Unit: open list, a picked id → stored `ValueId`; a typed "Hãng Nhỏ ABC" → stored `Text` as cleaned; integration: `product_attribute_values.Text` = typed text; `ProductChanged.attributes[].texts` carries it. |
| AC-012-1.12 | Unit: open list with "Samsung"; text "samsung " → stored as the "Samsung" value id, no `Text` row. |
| AC-012-1.13 | Unit: 101 code points → `catalog.attribute_text_too_long` (max 100); "   " → `catalog.attribute_text_required`. |
| AC-012-1.14 | Integration (fixture `inherit`): leaf without links under parent with a required attribute; omitted → `catalog.attribute_required`; filled → `201`. |
| AC-012-1.15 | Unit: open multiple max 5: 3 ids + 2 texts → valid; 3 ids + 3 texts → `catalog.attribute_too_many_values` (5); text equal to a picked value ignoring case counts once. |
| AC-012-1.16 | Unit: free-text attribute 101 code points → `catalog.attribute_text_too_long`; spaces only → `catalog.attribute_text_required`; " Cotton " → stored "Cotton". |
| AC-012-1.17 | Unit (`TextCleaner`) + integration: description with `\r\n` paragraphs stored with `\n` line breaks; `<b>giảm giá</b>` stored verbatim. Web unit: description rendered as text (no `v-html`). |
| AC-012-1.18 | Web unit: with a dirty, unsubmitted form, route leave asks to confirm; cancel stays with values intact; confirm leaves; `beforeunload` is registered while dirty. Contract: nothing exists server-side before submit (no draft endpoint). |
| AC-012-1.19 | Web unit: changing category with attribute values asks to confirm; confirm clears attributes and keeps title, description, options, variants; cancel keeps category and values. |
| AC-012-2.1 | Unit + contract: `options: []`, one variant `optionValues: []` → one `variants` row; `variantCount: 1`. |
| AC-012-2.2 | Unit: options Màu {Đỏ, Xanh} × Size {M, L, XL} → grid of 6; contract: 6 variants accepted, `variantCount: 6`. Web unit: grid shows 6 rows each with price and stock inputs. |
| AC-012-2.3 | Unit + contract: 5 of the 6 combinations, or one repeated → `catalog.variant_grid_mismatch`. Web unit: adding/removing a value rebuilds the full grid. |
| AC-012-2.4 | Integration: `PriceAmount` 150000, `PriceCurrency` `VND`; `ProductChanged.variants[].price` = `{amount:150000, currency:"VND"}`. Web unit: formatter shows "150.000 ₫" (vi) and "₫150,000" (en). |
| AC-012-2.5 | Integration: `VariantCreated` with `onHand` 25 in the outbox; Inventory integration: handling it gives `on_hand` 25, `reserved` 0, and domain `Available()` 25. |
| AC-012-2.6 | Contract: a variant with `stock: 0` → `201`; Inventory: stock row `on_hand` 0, `Available()` 0 (sold out is shown by FEAT-015, FR-CAT-014). |
| AC-012-3.1 | Contract: title of 5 chars + price 0 + stock −1 → one `400` with three details (`title`, `variants[0].price`, `variants[0].stock`); no rows. |
| AC-012-3.2 | Unit table over every BR-012-3 limit (min−1, max+1) → the §3.2 code with its `{min}`/`{max}` arg; messages resolve with the number in both languages. |
| AC-012-3.3 | Contract: `amount: 1500.5` → detail `catalog.price_not_whole` together with any other errors. |
| AC-012-3.4 | Unit + contract: option values "Đỏ" and "đỏ" → `catalog.variant_duplicate` at `options[0].values[1]`. |
| AC-012-3.5 | Unit + contract: 8 × 7 options → `catalog.too_many_variants` with 50. |
| AC-012-3.6 | Contract: the same invalid body with `Accept-Language: en` and `vi` → identical codes, messages from `messages.en.yaml` / `messages.vi.yaml`. |
| AC-012-3.7 | Unit + contract: three options → `catalog.too_many_options` with 2. Web unit: "add option" is disabled at 2 options. |
| AC-012-4.1 | Contract: snapshot with `PickupAddressSet = false`, `PayoutSet = true` → `409 catalog.shop_not_ready`, one detail `catalog.shop_pickup_address_missing`; no rows. |
| AC-012-4.2 | Contract: the reverse → detail `catalog.shop_payout_missing`. |
| AC-012-4.3 | Contract: both false (and: no snapshot) → both details. |
| AC-012-4.4 | Web unit: the `409` shows the panel with a link to the shop settings route (SCR-SEL-008). |
| AC-012-4.5 | Integration: apply `ShopChanged` with both flags true (version higher) through `InboxDispatcher` → the next create returns `201`. Identity integration: saving the last missing part writes `ShopChanged` with both flags true. |

Technical criteria:

| ID | Criterion | Source |
| :-- | :-- | :-- |
| TAC-012-1 | Given an accepted create, when the same seller repeats it with the same `Idempotency-Key` (even with a changed body), then the response is the first `201` body and no second product, variant or outbox row exists; two concurrent requests with one key create one product. | dev-standards §5 Idempotency, D-3 |
| TAC-012-2 | Given no token → `401` (gateway and Catalog); an expired or wrongly signed token → `401`; a title containing `'; DROP TABLE products;--` is stored verbatim. | FR-ROLE-003, NFR-SEC-006, ADR-0019 |
| TAC-012-3 | Given a successful create, then the same transaction holds exactly one `ProductChanged/v1` (version 1) and one `VariantCreated/v1` per variant, each valid against its schema; given a failed validation, then no outbox row exists. | ADR-0002, dev-standards §7 |
| TAC-012-4 | Given `VariantCreated` delivered twice, then Inventory has one stock row with the first `onHand` and two deliveries leave one inbox row. | NFR-REL-005 |
| TAC-012-5 | Given `ShopChanged` delivered twice, or a lower version after a higher one, then the snapshot keeps the highest version's values; an unrelated event type writes only the inbox row. | NFR-REL-005, ADR-0002 |
| TAC-012-6 | Given a category load holding the exclusive tree lock, when a product is created, then the create waits for the load and validates against the tree after it. | FEAT-014 D-7 |
| TAC-012-7 | Given products in leaf L, then `ICategoryUsage` returns L, and FEAT-014's AC-014-2.5, 2.7 and 2.8 now pass end-to-end: a load that gives L a child, adds a required attribute to L (directly or through inheritance) or drops an inherited attribute is refused. | FEAT-014 §8 |
| TAC-012-8 | Prices are `Money` in the request, storage and events (Spectral money rule passes); no bare amount. | FR-CUR-003, ADR-0010, dev-standards §5 |
| TAC-012-9 | Migrations apply up and down on an empty database (Catalog `Products`, Inventory `0002_stock`). | dev-standards §7 |

Business rules, where each is enforced:

| BR | Enforced in |
| :-- | :-- |
| BR-012-1 | `Product.Create` sets `Status = Active`; no draft endpoint (§3.1, §5.2) |
| BR-012-2 | §3.1 step 3, `ShopSnapshot.MissingParts` (§5.2, D-2) |
| BR-012-3 | `ProductLimits`, `ProductValidator` (§3.2) |
| BR-012-4 | grid check `catalog.variant_grid_mismatch` (§3.2, D-11) |
| BR-012-5 | `catalog.variant_duplicate` (§3.2) |
| BR-012-6 | price currency check, `Money` storage (§3.2, §4.1) |
| BR-012-7 | attribute entry rules (§3.2, D-8) |
| BR-012-8 | no uniqueness on `Title` (§4.1) |
| BR-012-9 | seller text stored and evented as cleaned, never translated; category names from FEAT-014's `LocalizedText` (§3.2, §3.4) |
| BR-012-10 | `VariantCreated.onHand` → Inventory `stock` with `reserved = 0` (§4.3, §5.9) |
| BR-012-11 | `seller` policy and shop from `sub` (§3.1 step 1, 3; §5.6) |
| BR-012-12 | `TextCleaner.CleanMultiline` (§3.2) |
| BR-012-13 | SPA leave guard; no server draft (§5.11) |
| BR-012-14 | SPA category-change confirm (§5.11) |

## 7. Decisions

**D-1 One request creates the whole product; stock travels by event.**
- Driver: FR-CAT-001/002 (product with variants), architecture §5.2 ("Catalog creates variants and Inventory creates the stock row from `VariantCreated`"), BR-012-1 (no drafts).
- Rejected: a gRPC `SetOnHand` from Catalog at create (the architecture reserves it for seller stock edits, FEAT-013, and it would make create fail when Inventory is down); separate endpoints for options or variants (drafts by another name).
- Consequence: the stock is eventually consistent with the product, typically within seconds.

**D-2 Shop readiness from Catalog's own snapshot, with `ShopChanged` naming each part.**
- Driver: FR-SHOP-011 asks to state what is missing (AC-012-4.1..4.3). FEAT-010 D-6 chose the snapshot over a synchronous call. Architecture §5.2 gives Catalog a shop snapshot.
- Rejected:
  - A gRPC call Catalog → Identity. This is a new synchronous dependency, not in architecture §5.3, so it would need an amendment, and create would fail when Identity is down.
  - Keeping only `setupComplete` and having the SPA name the parts from `getMyShop`. The API's own rejection would then not identify what is missing.
- Consequence:
  - It is an additive change to `ShopChanged/v1` and to FEAT-010's send rule (§3.5, §5.8). FEAT-010's AC-9 test is updated; no released consumer is affected.
  - Readiness trails Identity by seconds (§1, §8).

**D-3 Required `Idempotency-Key`, stored on the product.**
- Driver: feature-spec §7 (double submit), dev-standards §5 Idempotency.
- Rejected:
  - No key, relying on the SPA disabling the button. A network retry would then create a duplicate, and titles are not unique (BR-012-8), so a duplicate cannot be detected.
  - A separate idempotency table. That is a second entity for one column's worth of data.
- Consequence:
  - The unique index (`ShopId`, `IdempotencyKey`).
  - A replay returns the stored product's summary even if the body changed. This is documented in the OpenAPI description.

**D-4 Catalog validates Identity's JWT itself, by JWKS.**
- Driver: architecture §8.1, ADR-0019 ("every service validates the JWT through JWKS"), FR-ROLE-003.
- Rejected:
  - Trusting gateway-forwarded headers. The architecture says the services enforce, and an internal caller could forge the headers.
  - Validating through OpenIddict, which would add an OpenIddict dependency to Catalog for plain JWT validation.
- Consequence:
  - Catalog is the first non-Identity service with `JwtBearer`. The wiring lives in `Catalog.Api`; when Order, Payment or Media need it, move it to a shared extension (§8).
  - Contract tests run a small fake issuer, with discovery and JWKS from a test key, and mint tokens (§6, T8).

**D-5 A shared .NET inbox consumer.**
- Driver: ADR-0002 ("hand-written, small outbox and inbox in a shared .NET library"). Catalog is the first .NET consumer, and Order and Payment follow.
- Rejected: a Catalog-only consumer, which the ADR's shared-library rule and Order's next use would duplicate.
- Consequence: `libs/dotnet/HiveSpace.BuildingBlocks.Messaging` gains `IInboxHandler`, `InboxDispatcher` and `InboxConsumer` (cross-cutting, allowed in `libs/`). The handler's state change and the inbox row commit together, as ADR-0002 asks.

**D-6 Text is cleaned, then measured in code points after NFC.**
- Driver: BR-012-7 (cleaning), feature-spec §7, FEAT-014 BR-014-11 (same cleaner).
- Rejected: grapheme clusters, which Postgres `varchar(n)` cannot enforce; the SPA would also need `Intl.Segmenter` for a difference that only shows with emoji. UTF-16 length would be wrong for astral characters.
- Consequence: the SPA counts `[...text.normalize('NFC')].length` and its live counters agree with the server for every Vietnamese text.

**D-7 Field messages carry numeric arguments.**
- Driver: AC-012-1.9, 3.2, 3.5 and 3.7 state the limit. A multi-value attribute's maximum is per attribute (from the file), so it cannot live in a fixed message.
- Rejected: one code per limit value; the client composing messages (the server owns localized messages, dev-standards §5).
- Consequence: an additive `Args` on `FieldError`, never serialized; the responder formats `{min}` and `{max}`. Existing codes are untouched.

**D-8 Attribute values are one row each; a typed text equal to a list value is stored as the value.**
- Driver: FR-CAT-020/022, AC-012-1.12, and FEAT-018's filters will need value ids.
- Rejected: a jsonb blob per product, which cannot keep the FK to `attribute_values` that backs the load's no-removal rule.
- Consequence: the `ValueId`/`Text` either-or check; `ICategoryUsage` and later filters can join on ids.

**D-9 One `VariantCreated` per variant; Inventory's `stock` row is created idempotently.**
- Driver: architecture §5.4 names the event per variant; FEAT-013 adds variants to existing products, which needs the same per-variant event.
- Rejected: one event per product with all variants. It would need a second event shape when FEAT-013 adds a single variant.
- Consequence: up to 50 messages per product (well inside Service Bus limits). The inbox and stock insert commit in one transaction, and `ON CONFLICT DO NOTHING` also protects against a replayed event under a new id.

**D-10 `ProductChanged` is published from the first product.**
- Driver: plan row (events `ProductChanged`), architecture §5.4, FR-CAT-018 (FEAT-018 consumes it).
- Rejected: waiting for FEAT-018. Products created before then would never reach the index without a backfill.
- Consequence: the outbox carries an event with no subscriber until FEAT-018. FEAT-009's open item still applies: Search-AI's subscription must exist before data, or a backfill re-publishes.

**D-11 The client sends the variant grid; the server checks it is exactly the grid.**
- Driver: BR-012-4, AC-012-2.3. Each price and stock must stay tied to the combination the seller saw.
- Rejected: the server generating the grid from options plus a list of prices by position, which is fragile and invisible to the seller.
- Consequence: the `catalog.variant_grid_mismatch` code; the SPA rebuilds the grid on every option change.

**D-12 Shop readiness is checked before validation, and idempotency before validation.**
- Driver: UC-005's precondition (address and bank details) comes before data entry. A replay must return its first outcome (dev-standards §5).
- Consequence: a seller whose shop is not ready gets only the `409`, never field errors.

**D-13 Product create takes the shared tree lock.**
- Driver: FEAT-014 D-7 and §8. A load cannot give a leaf a child or a required attribute between the check and the commit.
- Consequence: creates run concurrently with each other and wait only for a running load.

**D-14 Amounts and stock bind as decimals at the API edge.**
- Driver: AC-012-3.1 and 3.3 ask for every error, including a fractional price, in one response. A failed integer bind would stop at the first error.
- Rejected: strict integer binding, which yields a single shape error.
- Consequence: the API DTO uses `decimal`, and the domain receives exact values. The OpenAPI schema still says integer, so the generated client never sends fractions.

## 8. Escalations & open items
- **Architecture:** no new entity and no boundary change. The shop snapshot, products, variants and attributes are Catalog's; stock is Inventory's. No escalation.
- **Change to a merged feature (FEAT-010):** `ShopChanged/v1` gains two required fields and is sent on each part's flip (D-2). FEAT-010's event test changes in T3, and its design note D-6 is superseded for the send rule. Notification's no-op subscription is unaffected.
- **Snapshot lag (AC-012-4.5):** readiness trails Identity by the outbox relay (1 s poll) plus broker delivery. A seller who saves payout and creates a product within that window is told the shop is not ready, and a retry succeeds. This is accepted as a technical consequence of D-2. If acceptance finds it visible in practice, the SPA can re-check after a short wait on a `409`, with no API change.
- **Subscriptions before data (FEAT-009 open item):** Catalog's new subscription receives only events published after it exists. Locally the stack is recreated. Before a shared environment holds real shops, add a backfill that re-publishes `ShopRegistered` and the latest `ShopChanged` per shop (initial-deployment owns this).
- **Audience:** Identity's access tokens carry no `aud`, so Catalog cannot check one. Suggest that Identity add resource audiences per service (architecture §8.1 owner); until then, issuer, signature and lifetime are validated.
- **Shared JWT wiring:** when a second service (Order, FEAT-021/022) needs bearer validation, move D-4's setup to a shared extension in `libs/dotnet` or ServiceDefaults.
- **JWKS URL:** Identity's discovery advertises `jwks_uri` on the public issuer (through the gateway). It is reachable locally and in Container Apps; initial deployment should confirm that Catalog's egress can reach it, or have Identity advertise an internal URL.
- **Picker size:** the category picker is lazy per level (FEAT-014 D-4) and has no search. No FR asks for search. Open lists of up to 1,000 values are filtered in the browser from `getCategory`. Re-measure FEAT-014's TAC-014-6 with the owner's final file; a per-attribute value search is a later technical option.
- **Option names:** two options may have the same name ("Màu" twice); the spec sets no rule. If the owner wants this refused, it goes back to `/clarify-feature`.
- **Plan:** the FEAT-012 row should list FR-CAT-020, FR-CAT-022 and FR-CAT-023, and FEAT-010's `ShopChanged` change (implementation-planning).
- **E2E:** UC-005 is not among architecture §8.6's hero flows, so tasks.md has no E2E task.
