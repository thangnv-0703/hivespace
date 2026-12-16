# Technical Design: FEAT-011 — Public shop page

> Feature from: docs/implementation-plan.md · Epic: E2 Shop
> Business spec: [feature-spec.md](feature-spec.md) (Agreed 2026-12-14)
> Implements: FR-SHOP-009, FR-SHOP-012, FR-SHOP-013, FR-SHOP-014, FR-SHOP-015 · Realizes: UC-030, UC-004 (main 2, 4) · Screens: SCR-STF-004 (new), SCR-SEL-008 (province field), links on SCR-STF-001, SCR-STF-002, SCR-STF-003 and in the seller centre (designed by ui-design)
> Status: Verified · Date: 2026-12-14
> Diagram: [design-flow.html](design-flow.html) (interactive flow diagram, html-flow-diagram)

## 1. Intent

The storefront page `/shops/{shopId}` makes two public reads in parallel:

- **Identity** returns the shop's public profile from its own table (new endpoint).
- **Search-AI** returns the shop's Active products and their count (existing `GET /v1/search`, new `shopId` parameter).

Identity also gains the list of 34 provinces. A pickup address now stores a province code instead of typed text. No event changes, and no service calls another.

Answers to feature-spec §7:

| Question | Answer |
| :-- | :-- |
| Source of profile, joined date and list | Profile and joined date: Identity, which has `created_at` for every shop, old ones included (D-1). List and count: Search-AI (D-2). |
| How the province leaves the private address | Only as one field of the new endpoint, read by a query that never selects the other address or bank columns (§5.1). It is not put in any event. |
| Page address | `/shops/{shopId}`, no readable name (D-3). |
| What cards and the product page need | Cards: nothing, `SearchItem.shop.id` is already returned. Product page: `PublicShop` gains `id` (§3.4). |
| "Newest" and ties | Same query as FEAT-018: `created_at DESC, product_id`. |
| List unavailable, profile available | The profile shows without a product count. The list area shows an error with Retry (§5.4). |
| Shop name on cards after a rename | Yes: Search-AI and Catalog already apply `ShopChanged` within seconds, inside the same 60 s. |
| The 34 provinces | A constant list in Identity's domain with official codes; the code is stored (D-4, D-5). |
| Seed and browser test | §5.5. |
| Place of "View my shop" | ui-design. The dashboard and the shop profile page already load `shopId`, so either costs no extra call. |

## 2. Codebase context

Surveyed on 2026-12-14 on `feat/011-public-shop-page` at `4782333`.

- **Identity:** `ShopEndpoints` has only the caller's own shop (`/v1/shops`, `/v1/shops/me…`). `PickupAddress.Province` is free text in `pickup_province varchar(60)`. `ReadForm` reports unknown keys and wrong types per field. Last migration: `AddShopSettings`.
- **Search-AI:** `searchProducts` (`keyword_search/router.py`, `queries.py`) has every sort, the page meta and the card fields. `products.shop_id` exists without an index. Last migration: `0001_read_model`.
- **Catalog:** `PublicShopDto(Name, SellerType)` comes from the shop snapshot, whose key is the shop id.
- **Gateway:** `shops` (`/v1/shops/{**rest}`) needs a session. `products` shows the pattern for an anonymous GET route.
- **Storefront:** `ResultCard` maps a result to the shared `ProductCard`, which is one whole link. `useProductPages` and `LoadMore` do paging. Features do not import each other; `app/HomeRoute.vue` shows how `app/` combines two features through slots.
- **Seller centre:** `PickupPayoutPage.vue` has a text `Input` for the province. `VITE_STOREFRONT_ORIGIN` gives the storefront's address.
- **Divergences (recorded):**
  - repo-structure §8 puts feature files in `pages/`, `components/` and `composables/`; every storefront and seller-centre feature is flat. New files follow the rule (§5.4); existing files are not moved (§8).
  - `docs/design.md` §4.7 says a ProductCard has "no nested interactive elements"; AC-011-3.2 needs a second link in it (D-6, §8).
  - The plan's FEAT-011 row names the Catalog shop snapshot as the profile source; D-1 replaces it (§8).

## 3. API contracts

Change `contracts/openapi/{identity,search-ai,catalog}.yaml` and `contracts/errors/*` first, then regenerate `web/packages/api-client`.

### 3.1 Identity `GET /v1/shops/{shopId}` (`getShop`), new

Public (`security: []`). No side effects. The answer is the same for everyone, the shop's own seller included.

`200` `PublicShop` (`additionalProperties: false`):

```json
{
  "shopId": "uuid",
  "name": "Tiệm Bánh An",
  "description": "plain text with \n, or null",
  "sellerType": "individual | business",
  "province": { "code": "01", "name": { "vi": "Hà Nội", "en": "Hanoi" } },
  "joinedAt": "2026-11-24T03:00:00Z"
}
```

- `province` is `null` without a pickup address (BR-011-11).
- `joinedAt` is the shop's `created_at` (BR-011-3).
- No logo or cover field; FEAT-036 adds them.

Errors: `404 common.not_found` for an unknown or malformed id, with identical bodies (UC-030 exc 1b).

### 3.2 Identity `GET /v1/provinces` (`listProvinces`), new

Public reference data. `200` `{ "items": [ { "code": "01", "name": { "vi": "…", "en": "…" } } ] }`: all 34, ordered by code (§5.1). Clients sort by name in their language.

### 3.3 Identity `PUT /v1/shops/me/pickup-address`, changed

`PickupAddressUpdate` and `PickupAddress` (inside `MyShop`): `province` becomes `provinceCode`, a string (D-5). Everything else is unchanged.

| `provinceCode` | Result |
| :-- | :-- |
| missing, null or blank | `400 common.validation_failed`, detail `{provinceCode, identity.address_field_required}` |
| not one of the 34 codes | `400 common.validation_failed`, detail `{provinceCode, identity.province_invalid}` |
| the old key `province` | `400`, detail `{province, common.validation_failed}` (existing unknown-key rule) |

Nothing is saved on a `400`. The other fields keep their rules (FEAT-010 §3.1).

### 3.4 Catalog `GET /v1/products/{productId}`, changed

`PublicShop` becomes `{ id, name, sellerType }`. This replaces the "only name and seller type, no shop id" rule of FEAT-015 TAC-015-1: the id is now a public address.

### 3.5 Search-AI `GET /v1/search`, changed

New optional `shopId` parameter (`format: uuid`): only that shop's Active products.

- `sort`: `newest` (default), `price_asc`, `price_desc`, with the FEAT-018 meaning. `page` as today, 20 per page. `page.total` is the number of Active products.
- With `q`, `categoryId`, `minPrice` or `maxPrice` → `400 common.validation_failed`, detail `{shopId, search.shop_with_filter}`.
- Malformed `shopId` → `404 common.not_found`, the same rule as `categoryId`.
- A shop Search-AI does not know → `200` with no items and total 0. Identity decides whether a shop exists.

### 3.6 Gateway

```json
"shops-me": { "ClusterId": "identity", "Match": { "Path": "/v1/shops/me" } },
"shop-public": { "ClusterId": "identity", "AuthorizationPolicy": "anonymous", "Match": { "Path": "/v1/shops/{shopId}", "Methods": ["GET"] } },
"provinces": { "ClusterId": "identity", "AuthorizationPolicy": "anonymous", "Match": { "Path": "/v1/provinces", "Methods": ["GET"] } }
```

Without `shops-me`, `GET /v1/shops/me` would match `shop-public` and lose its session check at the gateway. The existing `shops` catch-all still covers everything else.

### 3.7 Error codes

| Code | vi | en |
| :-- | :-- | :-- |
| `identity.province_invalid` (400) | Chọn tỉnh hoặc thành phố trong danh sách. | Choose a province or city from the list. |
| `search.shop_with_filter` (400) | Trang cửa hàng không dùng cùng từ khóa, danh mục hoặc khoảng giá. | A shop's products cannot be combined with a keyword, category or price filter. |

## 4. Schema changes

### 4.1 Identity: EF migration `AddShopProvinceCode` (entity: Shop)

On `shops`:

| Change | Detail |
| :-- | :-- |
| `pickup_province` | renamed to `pickup_province_code`, type `varchar(2)` |
| `ck_shops_pickup_all_or_none` | recreated with the new column name |
| `ck_shops_pickup_province_code` | new: `pickup_province_code ~ '^[0-9]{2}$'` |

- The type change fails on a database that still holds typed names. That is intended: BR-011-14 says reset and re-seed, no conversion.
- Whether a code is one of the 34 is checked in the domain, not in the database.
- `Down` restores the old name, `varchar(60)` and the old check.

### 4.2 Search-AI: Alembic `0002_products_by_shop`

```sql
CREATE INDEX ix_products_shop ON products (shop_id, created_at DESC, product_id);
```

Price orders sort the shop's own rows in memory. Down drops the index.

### 4.3 Catalog

No schema change; the snapshot's key is the shop id.

## 5. Component design

### 5.1 Identity

| Piece | Responsibility |
| :-- | :-- |
| `Domain/Shops/Province.cs` | `Province(Code, Vi, En)`, the `All` list below and `Find(code)`. |
| `Domain/Shops/PickupAddress.cs` | `ProvinceCode` replaces `Province`; validation per §3.3. Its comment says the province alone is public. |
| `Application/Abstractions/Persistence/IPublicShopReadStore.cs` | New port: `FindAsync(shopId)` returns `PublicShopData(ShopId, Name, Description, SellerType, ProvinceCode?, CreatedAt)`. |
| `Infrastructure/Persistence/EfPublicShopReadStore.cs` | One `AsNoTracking` projection of exactly those columns, so private columns are never read (BR-011-2). |
| `Application/Features/Shops/GetPublicShopHandler.cs` | Adds the province names; `common.not_found` when there is no shop. |
| `Application/Features/Shops/` command, handler, `PickupAddressView` | `ProvinceCode` replaces `Province`. |
| `Api/Endpoints/ShopEndpoints.cs` | `GET /{shopId}`, `AllowAnonymous`; the id is read as a string so a malformed one is a 404. |
| `Api/Endpoints/ProvinceEndpoints.cs` | `GET /v1/provinces`, from `Province.All`. |

`ShopChanged` and its sending rules stay as they are: a province change sends nothing (FEAT-010 D-6 still holds).

The list, `code vi / en`:

| | | |
| :-- | :-- | :-- |
| 01 Hà Nội / Hanoi | 31 Hải Phòng / Hai Phong | 66 Đắk Lắk / Dak Lak |
| 04 Cao Bằng / Cao Bang | 33 Hưng Yên / Hung Yen | 68 Lâm Đồng / Lam Dong |
| 08 Tuyên Quang / Tuyen Quang | 37 Ninh Bình / Ninh Binh | 75 Đồng Nai / Dong Nai |
| 11 Điện Biên / Dien Bien | 38 Thanh Hóa / Thanh Hoa | 79 TP Hồ Chí Minh / Ho Chi Minh City |
| 12 Lai Châu / Lai Chau | 40 Nghệ An / Nghe An | 80 Tây Ninh / Tay Ninh |
| 14 Sơn La / Son La | 42 Hà Tĩnh / Ha Tinh | 82 Đồng Tháp / Dong Thap |
| 15 Lào Cai / Lao Cai | 44 Quảng Trị / Quang Tri | 86 Vĩnh Long / Vinh Long |
| 19 Thái Nguyên / Thai Nguyen | 46 Huế / Hue | 91 An Giang / An Giang |
| 20 Lạng Sơn / Lang Son | 48 Đà Nẵng / Da Nang | 92 Cần Thơ / Can Tho |
| 22 Quảng Ninh / Quang Ninh | 51 Quảng Ngãi / Quang Ngai | 96 Cà Mau / Ca Mau |
| 24 Bắc Ninh / Bac Ninh | 52 Gia Lai / Gia Lai | |
| 25 Phú Thọ / Phu Tho | 56 Khánh Hòa / Khanh Hoa | |

Codes follow Decision 19/2025/QĐ-TTg (see §8 for how they were checked). Names leave out "Tỉnh" and "Thành phố", so a change of status needs no edit.

### 5.2 Search-AI

| Piece | Change |
| :-- | :-- |
| `keyword_search/router.py` | Read `shopId`; the §3.5 rules in `parse`. |
| `keyword_search/queries.py` | `Search.shop_id`; `_where` adds `p.shop_id = :shop_id`. Sorts, paging, count and the sold-out mark are reused. |
| `migrations/versions/0002_products_by_shop.py` | §4.2. |

### 5.3 Catalog and gateway

- `PublicShopDto(Guid Id, string Name, string SellerType)`, filled from `data.Shop.ShopId`.
- Gateway: the three routes of §3.6.

### 5.4 Web

**Shared packages**

- `packages/ui` `ProductCard`: new optional `shopTo`. The card root is no longer a link. The title link is stretched over the whole card, and the shop name is a second link above it, so there are no nested links (D-6). Without `shopTo` the shop name is plain text.
- `packages/core` `time.ts`: `monthAndYear(isoUtc, locale)` returns `{month, year}` in `Asia/Ho_Chi_Minh`: a number in vi, the month's name in en. `Intl`'s own vi text is "tháng 11 năm 2026", not the wording AC-011-1.2 asks for, so the sentence is an i18n message: "Tham gia tháng {month}, {year}" / "Joined {month} {year}".

**Storefront**

| Piece | Responsibility |
| :-- | :-- |
| `features/shop/api.ts` | `fetchShop(id)`; `common.not_found` is its own outcome. The only importer of the identity client here. |
| `features/shop/pages/ShopPage.vue` | Profile header and page states. Props `shopId`, `productCount?`; slot `products`. |
| `features/search/components/ShopProducts.vue` | Sort control, grid, "Load more", empty and error states through `useProductPages`. Prop `shopId`; emits `total`. |
| `features/search/searchQuery.ts`, `api.ts` | `SearchState.shopId`, sent to the API and never written to the query string. |
| `features/search/ResultCard.vue` | `shopTo` = `/shops/{shop.id}` when the shop name is known. |
| `features/catalog/ProductPage.vue` | The shop card links to `/shops/{product.shop.id}`. |
| `app/ShopRoute.vue`, `app/router.ts` | Route `/shops/:shopId`; puts `ShopProducts` into `ShopPage` and passes `total` up as the product count, as `HomeRoute` does. |

Page behaviour:

| Rule | Behaviour |
| :-- | :-- |
| Loading | Profile and products load in parallel, each with its own placeholder. |
| Not found | "Shop not available" with a link home; the product list is removed (AC-011-1.8). |
| Profile failed | Error with Retry instead of the page. |
| Products failed | The header stays, without a count. The list area shows an error with Retry. |
| No products | "This shop has no products yet", count 0, no sort control (AC-011-2.6). |
| Sort | `?sort=price_asc` or `?sort=price_desc`; `newest` and unknown values leave no parameter. The page number is not stored (AC-011-2.7). |
| Text | Description with `white-space: pre-line`, never `v-html`; no area when `null`. |
| Seller type | Shown as the seller declared it, with no "verified" mark or wording (BR-011-10). |
| Logo and cover | First letter of the name and a plain brand band (BR-011-7). |
| Changing shop | A new `shopId` in the same route reloads both parts; late answers for the old shop are dropped. |

**Seller centre**

- `features/settings/api.ts`: `fetchProvinces()`; `provinceCode` replaces `province`.
- `PickupPayoutPage.vue`: a picker over the 34 provinces, sorted by name in the active language, preselected from `MyShop`, with the public/private hint (FR-SHOP-015). ui-design picks `Combobox` or `Select`.
- If the province list fails to load, the field says so with a Retry and the address cannot be saved. The payout section still works.
- "View my shop": a link to `VITE_STOREFRONT_ORIGIN` + `/shops/{shopId}` in a new tab with `noopener`, shown whatever the setup state (AC-011-4.2).

### 5.5 Seed and tests that use a province

- `SeedSellerDetails`: the five names become the codes `01`, `79`, `48`, `31`, `92`, in the same order.
- These send or type a province and change with the contract: `tests/contract/steps/shop-settings.steps.ts`, `contracts/features/identity/shop-settings.feature`, `tests/system` (`ProductCreationFlowTests`, `ShopRegistrationFlowTests`), `tests/e2e/steps/shop.steps.ts`, the Identity unit and integration tests and the seller-centre `settings.spec.ts`.

## 6. Acceptance criteria mapping

Levels: **Unit/Int** (.NET), **Py-int** (Search-AI pytest with Postgres), **Contract** (`tests/contract`), **Web** (Vitest), **E2E** (Playwright).

| AC (from feature-spec.md) | Technical checks that prove it |
| :-- | :-- |
| AC-011-1.1 | Contract: `getShop` without a token → 200 with name, description, seller type and `joinedAt`. Web: header shows them and the count from `page.total`. E2E: an anonymous visitor opens the page. |
| AC-011-1.2 | Web: `2026-11-15T00:00:00Z` → "Tham gia tháng 11, 2026" and "Joined November 2026"; `2026-11-30T18:00:00Z` → December (Vietnam time). |
| AC-011-1.3 | Web: first letter of the name and the plain band. |
| AC-011-1.4 | Contract: `description` is `null`. Web: no description area. |
| AC-011-1.5 | Contract: a description with `\n` and `<b>giảm giá</b>` comes back unchanged. Web: shown as text, with `white-space: pre-line`. |
| AC-011-1.6 | Contract: for a shop with address and payout, the body has exactly the §3.1 keys, also with the owner's token, and contains none of the saved contact name, phone, district, ward, street, bank name, last four digits or holder. |
| AC-011-1.7 | Contract: `province.name` has `vi` and `en`. Web: labels, seller type, province and date follow the locale; name and description do not change. |
| AC-011-1.8 | Contract: unknown and malformed ids → the same `404 common.not_found`. Web: message and link home, no list. |
| AC-011-1.9 | Contract: code `01` → `{vi: "Hà Nội", en: "Hanoi"}`. Web: shown in the active language. |
| AC-011-1.10 | Contract: no pickup address → `province: null`. Web: no location. |
| AC-011-2.1 | Py-int: two shops with active and inactive products → only the shop's active ones, newest first. Contract: `shopId` scenario. |
| AC-011-2.2 | Py-int: 25 products → 20, then 5, total 25. Web: "Load more" appends. |
| AC-011-2.3 | Py-int: with `shopId`, `price_asc` by lowest and `price_desc` by highest variant price. Web: the control sends each value, and "newest" returns to the default. |
| AC-011-2.4 | Web: the page renders `ResultCard` (placeholder, title, price or range, "No reviews yet") linking to `/products/{id}`. |
| AC-011-2.5 | Py-int: an all-sold-out product keeps its place with `soldOut: true`. Web: badge. |
| AC-011-2.6 | Contract: a shop without products → total 0. Web: header with 0, the message, no sort control. |
| AC-011-2.7 | Web: `?sort=` round-trips, unknown values are dropped, and loading starts at page 1. |
| AC-011-3.1 | Contract: `getProduct` returns `shop.id`. Web: the shop card links to the shop. E2E: visitor goes from the product page to the shop page. |
| AC-011-3.2 | Web: `ResultCard`'s shop name links to `/shops/{shop.id}`; it is plain text while the name is `null`. |
| AC-011-3.3 | Web: the title link covers the card and goes to `/products/{id}`, and there is no link inside a link. E2E: existing browse journeys still open the product by pressing the card. |
| AC-011-4.1 | E2E: seller chooses "View my shop" → the storefront page of that shop. |
| AC-011-4.2 | Web: the link shows with unfinished setup. Contract: `getShop` for a just-registered shop → 200. |
| AC-011-5.1 | Contract: save name and description, then `getShop` returns the new text at once. |
| AC-011-5.2 | Py-int: `ProductChanged` created, changed, inactive and active again → the shop's list and total follow. E2E: after the seller deactivates the product, the shop page shows 0 products within 60 s. |
| AC-011-5.3 | Contract: after a rename, the same `shopId` returns the shop with its new name. |
| AC-011-5.4 | Contract: save another `provinceCode`, then `getShop` returns the new province at once. |
| AC-011-6.1 | Contract: `listProvinces` → 34 items with unique codes and both names. Web: the picker offers them in the active language and accepts no free text. |
| AC-011-6.2 | Contract: missing, `"Hà Nội"` and `"99"` → 400 with the §3.3 details, and the saved address is unchanged. Web: message on the field. |
| AC-011-6.3 | Web: the hint shows in vi and in en. |
| AC-011-6.4 | Web: `provinceCode: "01"` → Hà Nội preselected. E2E: after saving, a reload shows it. |

Technical criteria:

- **TAC-011-1** (BR-011-2, NFR-LEG-001): Given any shop, when `getShop` runs, then its SQL selects no contact name, phone, district, ward, street or payout column, and no `ShopChanged` payload has a province.
- **TAC-011-2** (FR-ROLE-003, design §3.6): Given no session, when the gateway gets `GET /v1/shops/{uuid}` or `GET /v1/provinces`, then it forwards them anonymously. `GET /v1/shops/me` and any write under `/v1/shops` still answer 401.
- **TAC-011-3** (dev-standards §5 Errors): Given `shopId` together with `q`, `categoryId`, `minPrice` or `maxPrice`, then 400 with one detail `{shopId, search.shop_with_filter}`. Given a malformed `shopId`, then 404.
- **TAC-011-4** (dev-standards §7): Both migrations apply up, down and up again on an empty database. `AddShopProvinceCode` fails on a row with a typed province.
- **TAC-011-5** (EIR-UI-003): The shop page has no horizontal scroll at 360 px.

## 7. Decisions

- **D-1 Identity serves the public profile directly.** User choice, 2026-12-14. Driver: FR-SHOP-013, and the private address stays in one service. Rejected: Catalog's shop snapshot, as the plan names. It lacks description, province and joined date, so it would need event changes, a version bump on address edits and a published province. Consequence: the shop page needs Identity running.
- **D-2 `shopId` on `GET /v1/search`, not a new endpoint.** Driver: sorts, paging, count and card fields are the same (FR-SHOP-012, FEAT-018 D-1). Rejected: a Catalog product list, a second copy of that query.
- **D-3 `/shops/{shopId}`, no slug.** Driver: BR-011-9; same form as `/products/{id}` (FEAT-015 D-8). Rejected: a name in the address, which a rename makes wrong.
- **D-4 The 34 provinces are a constant in Identity, served by `GET /v1/provinces`.** Driver: one source for validation, the picker and the shop page. Rejected: a database table (it changes only by law), and a second copy in the web code. FEAT-008 can reuse it.
- **D-5 Store the official two-digit code, and rename the field to `provinceCode`.** Driver: names differ by language, codes do not. Rejected: keeping the name `province` for a code, which misleads. This breaks `identity.yaml` v1 (dev-standards §6 rule 4). The seller centre is the only client and changes in the same pull request, so there is no `/v2`. It replaces FEAT-010 D-2 for this field only.
- **D-6 A product card has two links side by side, the title's stretched over the card.** Driver: AC-011-3.2 and 3.3. Rejected: a link inside a link (invalid HTML), and a click handler (no middle-click or keyboard link).

## 8. Escalations & open items

No architecture amendment: no new entity, event, service call or boundary change.

- **Action for you:** reset all local databases and re-run the catalog seed once after this lands (BR-011-14). Identity will not start on old data.
- **Plan correction** (implementation-planning): the FEAT-011 row should list FR-SHOP-009 and FR-SHOP-012..015, UC-030 and UC-004, SCR-SEL-008, and Identity `GET /v1/shops/{shopId}` instead of the Catalog snapshot.
- **For ui-design:** amend design.md §4.7 (ProductCard, "no nested interactive elements"), choose where "View my shop" sits, and choose the picker. The ux-foundations row for SCR-STF-004 should trace all five FRs and UC-030.
- **Province list check:** the 34 codes were checked on 2026-12-14 against provinces.open-api.vn, not against the decree's own table, which was not readable as text. Compare them once with the annex of Decision 19/2025/QĐ-TTg before merging. English names are the Vietnamese ones without diacritics, except Hanoi and Ho Chi Minh City.
- **Open question:** existing web features are flat, against repo-structure §8 (§2). Move them in a separate refactor, or change the rule? Not part of this feature.
- **Partial coverage:** FR-SHOP-009's real logo and cover come with FEAT-036.
