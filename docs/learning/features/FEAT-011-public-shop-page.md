# FEAT-011 — Public shop page: what I learned

> Built: 2026-12-15 · Status: accepted ·
> Design: [technical-design](../../features/FEAT-011-public-shop-page/technical-design.md) ·
> Spec: [feature-spec](../../features/FEAT-011-public-shop-page/feature-spec.md) ·
> Review: [code-review](../../features/FEAT-011-public-shop-page/code-review.md) ·
> Acceptance: [acceptance-report](../../features/FEAT-011-public-shop-page/acceptance-report.md)

## 1. The 60-second pitch

- **Situation:** HiveSpace is a marketplace. Buyers could find a product, but
  not the seller behind it. The plan's phase 1 ends when a visitor can open a
  shop's page, see who the seller is and browse everything the shop sells,
  without signing in.
- **Task:** build a public page from data owned by two services. The profile
  lives in Identity, next to the shop's **private** pickup address and bank
  details; the product list lives in Search-AI's read model. The hard
  constraint: the province/city of the pickup address becomes public, every
  other address field and the bank details must never leak, not even to the
  shop's own seller.
- **Action:** (1) a new anonymous Identity endpoint backed by a **projection
  of exactly the public columns**, so private data is never even read;
  (2) reuse of the existing search endpoint with a `shopId` filter and a new
  **composite index** instead of a second product-list query; (3) province
  became **reference data** — 34 official codes in Identity's domain, a
  **breaking contract change** from free text to `provinceCode` with a
  migration that fails on purpose on old data; (4) the browser composes the
  page from two **parallel calls** that fail independently, with the sort in
  the URL and a product card that holds **two sibling links** instead of a
  link inside a link.
- **Result:** accepted on the first audit (no rework). 30+ acceptance
  criteria each tied to a test: Search-AI pytest (67), Identity unit (226)
  and integration (232), 306 Gherkin contract scenarios, Vitest and
  Playwright journeys at desktop and 360 px. Two review rounds caught that
  the two services disagreed on what a valid shop id is.

## 2. Concepts used

| Concept | Role in this feature | Note |
| :-- | :-- | :-- |
| Data minimisation (projection of public columns) | The public query selects only public columns, so a private column is never read or serialised | [data-minimisation](../concepts/data-minimisation.md) |
| Public endpoints behind an API gateway, route precedence | Two anonymous routes added next to authenticated ones; a literal route keeps `/v1/shops/me` protected | [api-gateway-routing](../concepts/api-gateway-routing.md) |
| Reference data | 34 provinces as a constant list with official codes, served by `GET /v1/provinces` | [reference-data](../concepts/reference-data.md) |
| Contract-first API, breaking changes | `province` → `provinceCode` in `identity.yaml` v1 without `/v2`, because the only client changed in the same PR | [contract-first-api](../concepts/contract-first-api.md) |
| Database migrations (intentional failure) | Rename and narrow a column; the migration fails on old data on purpose, because the rule is re-seed, not convert | [database-migrations](../concepts/database-migrations.md) |
| Read model (CQRS projection) | The shop's product list comes from Search-AI's event-fed copy, not from Catalog | [read-model-projection](../concepts/read-model-projection.md) |
| Event-carried state transfer, eventual consistency | Product and shop-name changes reach the page through events within the 60-second budget | [event-carried-state-transfer](../concepts/event-carried-state-transfer.md) |
| Database indexing | `(shop_id, created_at DESC, product_id)` serves the default "newest" order | [database-indexing](../concepts/database-indexing.md) |
| Pagination with a unique sort | 20 per page, every order ends with `product_id` so pages never overlap | [pagination](../concepts/pagination.md) |
| Input validation and canonical identifiers | Both services must agree on what a valid shop id looks like | [input-validation](../concepts/input-validation.md) |
| Graceful degradation (partial failure) | Profile and list load and fail independently | [graceful-degradation](../concepts/graceful-degradation.md) |
| Stale responses in the UI | A request counter drops answers for a shop the visitor already left | [stale-responses](../concepts/stale-responses.md) |
| URL as UI state | `?sort=` survives refresh, back and sharing; the page number does not | [url-state](../concepts/url-state.md) |
| Accessible links (stretched link) | A card with two sibling links, valid HTML, keyboard and middle-click work | [stretched-link](../concepts/stretched-link.md) |
| XSS-safe text rendering | Seller text is shown with `white-space: pre-line`, never `v-html` | [xss](../concepts/xss.md) |
| Time zones and i18n | "Joined November 2026" computed in `Asia/Ho_Chi_Minh`, wording from i18n messages | [time-zones](../concepts/time-zones.md), [i18n](../concepts/i18n.md) |

## 3. How it works in HiveSpace

### 3.1 Flow

```mermaid
sequenceDiagram
    autonumber
    participant B as Browser (storefront SPA)
    participant G as Gateway (YARP)
    participant I as Identity
    participant S as Search-AI
    participant BR as Broker (Service Bus)
    participant C as Catalog

    Note over B: /shops/{shopId} — ShopRoute mounts ShopPage + ShopProducts
    par profile
        B->>G: GET /v1/shops/{shopId} (no cookie needed)
        G->>I: route "shop-public", policy anonymous
        I->>I: projection: id, name, description, sellerType, province code, created_at
        I-->>B: 200 PublicShop, or 404 common.not_found
    and products
        B->>G: GET /v1/search?shopId=…&sort=newest&page=1
        G->>S: existing anonymous search route
        S->>S: WHERE shop_id = … ORDER BY created_at DESC, product_id LIMIT 20
        S-->>B: 200 { items, page.total }
    end
    Note over B: header shows page.total as the product count

    rect rgba(128,128,128,0.1)
    Note over C,S: earlier, asynchronously (≤ 60 s)
    C->>BR: ProductChanged (outbox)
    BR->>S: update read model (inbox)
    I->>BR: ShopChanged (name only, never the address)
    BR->>S: update shop name on cards
    end
```

### 3.2 Walkthrough

1. **The route composes two features.** The storefront rule is that features
   do not import each other. So `app/` wires them:
   [ShopRoute.vue:14-16](../../../web/apps/storefront/src/app/ShopRoute.vue)
   puts the search feature's `ShopProducts` into the shop feature's
   `ShopPage` through a slot and passes the list's `total` up as the product
   count. Same trick as `HomeRoute.vue`.
2. **Two calls in parallel, independent failures** (graceful degradation).
   [ShopPage.vue:24-37](../../../web/apps/storefront/src/features/shop/pages/ShopPage.vue)
   loads the profile; `ShopProducts` loads the list. If the list fails, the
   header stays without a count and the list shows Retry. If the profile is
   404, the whole page becomes "Shop not available".
   [api.ts:11-16](../../../web/apps/storefront/src/features/shop/api.ts)
   turns `common.not_found` into `null` — an *outcome*, not an exception.
3. **Stale answers are dropped.** `let request = 0; const mine = ++request`
   and `if (mine !== request) return` in `ShopPage.vue`: if the visitor moves
   from shop A to shop B and A's answer arrives late, it is ignored. This is
   the "last request wins" guard without `AbortController`.
4. **Gateway: anonymous on purpose, and route precedence.**
   [appsettings.json:21-23](../../../gateway/src/Gateway/appsettings.json)
   adds `shop-public` (`GET /v1/shops/{shopId}`, policy `anonymous`) and a
   literal `shops-me` route. Without the literal, `/v1/shops/me` would match
   `{shopId}` (a parameter beats the `{**rest}` catch-all) and lose its
   session check at the gateway. Identity still checks the token itself, so
   it would not be an open hole, but one layer of defence would be gone.
   `gateway/tests/Gateway.Tests/AuthTests.cs` pins it (TAC-011-2).
5. **Identity reads only public columns** (data minimisation).
   [EfPublicShopReadStore.cs:9-15](../../../services/identity/src/Identity.Infrastructure/Persistence/EfPublicShopReadStore.cs)
   is one `AsNoTracking().Select(...)` of id, name, description, seller type,
   province code and `created_at`. Contact name, phone, street and bank
   columns are not in the SQL at all, so no future serialiser change can leak
   them. Textbook alternative: load the entity and map a DTO — works, but the
   private data is in memory and one wrong mapping leaks it.
6. **Malformed id = unknown id.**
   [ShopEndpoints.cs:40-43](../../../services/identity/src/Identity.Api/Endpoints/ShopEndpoints.cs)
   binds `shopId` as a **string**, accepts only the 36-character dashed form
   (`TryParseExact(..., "D")` plus a length check, because `TryParseExact`
   trims whitespace), and otherwise looks up `Guid.Empty`, which finds
   nothing → the same `404 common.not_found` body. No 400 that tells a prober
   "this is not even an id". Search-AI uses the same rule with a regex in
   [router.py:98-102](../../../services/search-ai/src/search_ai/features/keyword_search/router.py).
7. **Province names are added in the application layer.**
   [GetPublicShopHandler.cs:20-31](../../../services/identity/src/Identity.Application/Features/Shops/GetPublicShopHandler.cs)
   looks the code up in
   [Province.cs:9-47](../../../services/identity/src/Identity.Domain/Shops/Province.cs)
   and returns `{code, name: {vi, en}}`. The server sends both languages and
   the client picks one, so the response is cacheable and the same for every
   visitor.
8. **Search reuses the existing query** (D-2).
   [router.py:57-60](../../../services/search-ai/src/search_ai/features/keyword_search/router.py)
   rejects `shopId` with any other filter **before** any other check, so the
   answer has exactly one detail `{shopId, search.shop_with_filter}`.
   [queries.py:85-87](../../../services/search-ai/src/search_ai/features/keyword_search/queries.py)
   adds `p.shop_id = CAST(:shop_id AS uuid)`; sorts, paging, count and the
   sold-out flag are reused. The orders in
   [queries.py:48-53](../../../services/search-ai/src/search_ai/features/keyword_search/queries.py)
   all end with `product_id`, so ties never make pages overlap.
9. **The index matches the default order.**
   [0002_products_by_shop.py](../../../services/search-ai/migrations/versions/0002_products_by_shop.py)
   creates `(shop_id, created_at DESC, product_id)`: equality column first,
   then the sort columns in the same order and direction as `ORDER BY`, so
   Postgres reads the first 20 rows straight from the index. Price orders sort
   the shop's own rows in memory — a deliberate cost, a shop has few products.
10. **Province as reference data, validated in the domain.**
    [PickupAddress.cs:69-80](../../../services/identity/src/Identity.Domain/Shops/PickupAddress.cs)
    returns `identity.address_field_required` for a blank code and
    `identity.province_invalid` for a code not in the list.
    [ProvinceEndpoints.cs:12](../../../services/identity/src/Identity.Api/Endpoints/ProvinceEndpoints.cs)
    serves the same list to the seller centre's picker
    ([PickupPayoutPage.vue:59-87](../../../web/apps/seller-centre/src/features/settings/PickupPayoutPage.vue)).
    One source for validation, the picker and the shop page.
11. **A migration that fails on purpose.**
    [AddShopProvinceCode.cs:17-37](../../../services/identity/src/Identity.Infrastructure/Persistence/Migrations/20261214233625_AddShopProvinceCode.cs)
    renames `pickup_province` to `pickup_province_code`, narrows it to
    `varchar(2)` and adds a `^[0-9]{2}$` check. On a database still holding
    "Ha Noi" it fails — intended, because BR-011-14 says re-seed, not convert
    (see also the memory rule "re-seed over repair code").
12. **Two links on one card** (stretched link).
    [ProductCard.vue:39-58](../../../web/packages/ui/src/ProductCard.vue):
    the card root is a `div`, not a link. The title link has a CSS
    `after:absolute after:inset-0` pseudo-element that covers the whole card,
    so clicking anywhere opens the product. The shop-name link sits above it
    with a higher `z-index`. Valid HTML (no `<a>` inside `<a>`), and both
    links keep keyboard focus, middle-click and "open in new tab".
13. **Sort in the URL, page number not.**
    [ShopProducts.vue:31-49](../../../web/apps/storefront/src/features/search/components/ShopProducts.vue)
    reads `?sort=`, drops values the page could not have written with
    `router.replace`, and always restarts at page 1 (AC-011-2.7).
14. **"Joined November 2026" in Vietnam time.**
    [time.ts:17-25](../../../web/packages/core/src/time.ts) uses
    `Intl.DateTimeFormat(...).formatToParts` with `timeZone:
    Asia/Ho_Chi_Minh`, so `2026-11-30T18:00:00Z` is December. The sentence
    itself is an i18n message, because `Intl`'s Vietnamese output ("tháng 11
    năm 2026") is not the wording the spec asks for.
15. **The seller's own check.** "View my shop" in
    [DashboardPage.vue:63](../../../web/apps/seller-centre/src/features/dashboard/DashboardPage.vue)
    is a full link to the storefront origin (another host, ADR-0027), in a
    new tab with `noopener`. The seller sees exactly what a stranger sees —
    the endpoint has no "owner" branch.

## 4. Decisions and trade-offs

| Decision | Alternatives considered | Why this one | Cost accepted | Source |
| :-- | :-- | :-- | :-- | :-- |
| Identity serves the public profile directly | Catalog's shop snapshot, as the plan said | The snapshot lacks description, province and joined date; adding them means new event fields, a version bump on address edits and publishing the province in an event | The shop page needs Identity up; a synchronous read from the owner | D-1 |
| `shopId` filter on `GET /v1/search` | A new Catalog "products by shop" endpoint | Sorts, paging, count and card fields are identical; one query to maintain | `shopId` must refuse other filters (a new rule) | D-2 |
| `/shops/{shopId}`, no slug | `/shops/tiem-banh-an` | A rename never breaks a shared link (BR-011-9); same form as `/products/{id}` | URLs are not readable or SEO-friendly | D-3 |
| 34 provinces as a code constant + endpoint | DB table; a copy in the web code | Changes only by law; one source for validation, picker and page | A deploy to change the list | D-4 |
| Store the official 2-digit code, rename to `provinceCode` | Keep the field name `province` holding a code | Codes are language-neutral; a field name that lies misleads every client | A breaking change to `identity.yaml` v1, done without `/v2` because the only client changed in the same PR | D-5 |
| Two sibling links, title stretched | Link inside a link; `@click` on the card | Valid HTML, real links (keyboard, middle-click, new tab) | Needed an amendment to design.md §4.7 | D-6 |
| A province change sends no event | Publish the province in `ShopChanged` | The address stays private to Identity; the page reads it live | None for now; a future "filter by location" would need it | §5.1 |
| Re-seed, no data conversion | A migration that maps "Ha Noi" → `01` | Development only; conversion code is throw-away | Every developer resets databases once | BR-011-14 |

## 5. What went wrong / gotchas

1. **Two services disagreed on what a shop id is** (CR-2, CR-7).
   - *Symptom:* `/shops/{id-without-dashes}` showed a profile (Identity 200)
     with a list that could never load (Search-AI 404).
   - *Root cause:* .NET `Guid.TryParse` accepts `N`, `B` and `P` forms; then
     `TryParseExact("D")` still trims surrounding whitespace. Python's
     `re.fullmatch` on the dashed pattern accepts neither.
   - *Fix:* length 36 **and** `TryParseExact(..., "D")` in
     [ShopEndpoints.cs:40-43](../../../services/identity/src/Identity.Api/Endpoints/ShopEndpoints.cs)
     (commits 6f71fdf, cb47b03).
   - *Lesson:* when two services answer about the same identifier, define its
     **canonical form** once and test both sides with the same odd inputs
     (braces, no dashes, upper case, whitespace).
2. **"Exactly one error detail" took two rounds** (CR-1, CR-6).
   - *Symptom:* `shopId` together with `q` and `categoryId` gave two
     details; after the first fix, a too-long `q` or a wrong `currency` still
     added a second one.
   - *Root cause:* the shop rule was one more `errors.append` among the
     others, so other rules still ran.
   - *Fix:* check the shop rule first and `raise` at once
     ([router.py:57-60](../../../services/search-ai/src/search_ai/features/keyword_search/router.py),
     commits f13a457, 1dd1132).
   - *Lesson:* "report every error" and "report one decisive error" are
     different policies; a mutually exclusive mode needs an early exit.
3. **The plan named the wrong data source.** The plan said "Catalog shop
   snapshot"; the design found it lacked three fields and would have needed
   new event content, including a private-address field. D-1 changed the
   source and recorded a plan correction. *Lesson:* check what a read model
   really holds before building on it.
4. **A reversed decision.** FEAT-010 chose free-text address fields (D-2).
   Once the province became public, spelling variants ("Ha Noi", "Hà Nội",
   "HN") would show on the page. The spec reversed it for the province only,
   which forced a breaking contract change, a migration and changes in seed
   data, Gherkin, system and E2E tests. *Lesson:* data that becomes public or
   filterable usually needs to be structured.
5. **A design-system rule blocked a requirement.** design.md said a product
   card has "no nested interactive elements"; AC-011-3.2 needed a shop link
   in the card. Solved with the stretched-link pattern and an amendment, not a
   quiet exception.
6. **Gateway route precedence.** Adding `GET /v1/shops/{shopId}` as
   anonymous would also have matched `/v1/shops/me`. The literal `shops-me`
   route keeps it authenticated at the gateway.
7. **Found after acceptance (uncommitted at the time of writing):** moving
   from a product page to a shop page kept the old scroll position, because
   the router had no `scrollBehavior`. The fix in `app/router.ts` scrolls to
   the top on a new path, restores the saved position on back/forward and
   keeps the position on a query-only change (re-sort). *Lesson:* SPAs must
   re-implement what full page loads gave for free.
8. **Acceptance minor finding:** AC-011-6.2 ("the saved address stays as it
   was") is only tested from an empty address; no test saves a valid address
   first and then sends a bad one. A handler that wrote before validating
   would pass.

## 6. Interview questions

### Fundamentals

1. **What is data minimisation in an API, and how do you enforce it in code rather than by convention?**
   <details><summary>Answer</summary>

   Return — and ideally **read** — only the data the caller needs. Enforce it
   structurally: a **dedicated response type** with only public fields, a
   **projection query** that selects only those columns, a schema with
   `additionalProperties: false`, and a test that asserts the exact key set
   and that known private values never appear in the body. Convention
   ("remember not to map phone") fails the day someone adds a field.
   </details>

2. **Why should a malformed id and an unknown id return the same 404?**
   <details><summary>Answer</summary>

   From the caller's view both mean "there is no such resource". A distinct
   400 for "not a valid id" leaks validation details, gives a prober a
   cheaper oracle, and forces every client to handle two cases that mean the
   same thing. Same **status and body** makes them indistinguishable. Keep
   400 for parameters that have a meaning beyond identity (a bad sort, a bad
   price).
   </details>

3. **How do you build a composite index for `WHERE shop_id = ? ORDER BY created_at DESC, id LIMIT 20`?**
   <details><summary>Answer</summary>

   **Equality columns first**, then the **sort columns in the same order and
   direction**: `(shop_id, created_at DESC, id)`. The database seeks to the
   shop, reads rows already sorted and stops after 20 — no sort step. The
   trailing `id` makes the order unique so pages are stable. A price sort
   cannot use this index; it needs its own index or an in-memory sort.
   </details>

4. **What is reference data, and where should it live?**
   <details><summary>Answer</summary>

   Small, slow-changing lists that other data points to: countries,
   provinces, currencies, units. Store a **stable code** (ISO, government
   code), not a display name, and keep names per language next to it. Where:
   a constant in code if it changes only by law or release; a table if
   admins edit it; an external service if many systems share it. Expose it
   through one endpoint so validation and UI pickers cannot drift.
   </details>

5. **Why is `<a>` inside `<a>` a problem, and what is the stretched-link pattern?**
   <details><summary>Answer</summary>

   The HTML spec forbids interactive content inside `<a>`; browsers re-parent
   it, screen readers announce a confusing structure, and clicks hit the
   wrong target. The **stretched link** keeps one main link and gives it an
   absolutely positioned `::after` that covers the card, so the whole card is
   clickable. Other links are siblings placed above it with `position:
   relative; z-index`. Everything stays a real link: focus, middle-click,
   "open in new tab".
   </details>

6. **What is a breaking API change? Name three examples.**
   <details><summary>Answer</summary>

   A change that makes an existing, correct client fail or misbehave.
   Examples: **renaming or removing** a field, **changing a type or meaning**
   (`province` text → code), making an optional input **required**, adding a
   new enum value a strict client rejects, tightening validation. The usual
   cures: a new version (`/v2`), additive change plus deprecation, or — when
   you own every client — change them in the same release.
   </details>

### Applied (about this project)

1. **How does HiveSpace make sure the public shop page never shows the seller's phone or bank details?**
   <details><summary>Answer</summary>

   Four layers. (1) `EfPublicShopReadStore` projects only id, name,
   description, seller type, province code and `created_at`, so private
   columns are not in the SQL. (2) `PublicShopView` has no field for them.
   (3) The OpenAPI `PublicShop` schema has `additionalProperties: false`.
   (4) A contract scenario saves a full address and payout, then asserts the
   body has exactly the expected keys — also with the **owner's** token — and
   contains none of the saved values. The province is also kept out of every
   event (TAC-011-1).
   </details>

2. **The shop page needs data from Identity and Search-AI. Why does the browser call both instead of a backend aggregating them?**
   <details><summary>Answer</summary>

   No service may call another for this (only gRPC for real needs), and the
   two parts are independent: the profile does not need the list. Two
   parallel calls let each **load and fail on its own** — the header still
   shows if search is down. The cost is two round trips and composing in the
   UI (`ShopRoute.vue` slot). A BFF aggregator would be one call but would
   couple their availability and need its own partial-failure logic.
   </details>

3. **Why did adding a public `GET /v1/shops/{shopId}` route need a second, literal route?**
   <details><summary>Answer</summary>

   ASP.NET/YARP routing prefers a parameter segment over a catch-all, so
   `/v1/shops/me` would match the anonymous `{shopId}` route instead of the
   authenticated `{**rest}` one, losing the gateway's session check. A
   literal `/v1/shops/me` route beats the parameter and keeps it protected.
   Identity still validates the token, so it is defence in depth, pinned by
   `Gateway.Tests/AuthTests.cs`.
   </details>

4. **Why does the shop product list reuse `/v1/search` instead of a new endpoint, and what rule did that create?**
   <details><summary>Answer</summary>

   Sorting, paging, the total, sold-out flags and card fields are identical to
   category browse (FEAT-018), so one query and one index strategy serve both
   (D-2). The new rule: `shopId` cannot be combined with `q`, `categoryId` or
   prices; `router.py` checks it **first** and returns one detail
   `search.shop_with_filter`. A shop Search-AI does not know yet returns 200
   with total 0 — Identity, not Search-AI, decides whether a shop exists.
   </details>

5. **Why does the URL keep `?sort=` but not the page number?**
   <details><summary>Answer</summary>

   Sort is a user choice that should survive refresh, back and sharing
   (AC-011-2.7). The page number in a "Load more" list would mean reloading
   to page 3 shows only page 3's items, or forces loading pages 1–3 at once.
   So the URL stores the choice, and loading always starts at page 1.
   `ShopProducts.vue` also `replace`s (not `push`) and drops unknown sort
   values, so history is not polluted.
   </details>

6. **How does HiveSpace store and show the shop's province?**
   <details><summary>Answer</summary>

   The seller picks from 34 official provinces (`Province.All`, codes from
   Decision 19/2025/QĐ-TTg). Identity stores only the 2-digit code in
   `pickup_province_code` (DB check `^[0-9]{2}$`; membership checked in the
   domain). The public endpoint returns `{code, name: {vi, en}}`, and the
   storefront shows the name in the visitor's language. Free text was
   rejected because spellings would vary on a public page.
   </details>

### Deep-dive and follow-ups

1. **Search-AI is down. What does the visitor see, and why is that the right call?**
   <details><summary>Answer</summary>

   The header still shows (Identity answered) but **without a product count**;
   the list area shows an error with Retry. The page is not all-or-nothing
   because the profile alone is useful (who is the seller). The count comes
   from the list's `page.total`, so it is hidden rather than shown as 0 — a
   wrong 0 would be a lie. If Identity is down instead, the whole page shows
   an error, since without the profile there is no page.
   </details>

2. **The seller renames the shop. Walk through what changes where, and how fast.**
   <details><summary>Answer</summary>

   Identity updates the row and, in the same transaction, writes `ShopChanged`
   to its **outbox**. The shop page header reads Identity live, so it shows
   the new name at once. Search-AI and Catalog consume `ShopChanged`
   (idempotent consumer) and update the shop name on product cards within
   seconds — inside the 60 s budget (FR-SHOP-013). The URL holds the id, not
   the name, so old links still work (BR-011-9).
   </details>

3. **Why not let Identity's public endpoint accept any GUID format, like `Guid.TryParse` does?**
   <details><summary>Answer</summary>

   Because a second service answers about the same id. If Identity accepts
   `{...}` or no-dash forms and Search-AI does not, the page shows a shop
   whose list can never load (CR-2). Canonical form across services: only
   the 36-char dashed form, no whitespace (CR-7, `TryParseExact` trims). A
   broader lesson: lenient parsing at one edge and strict at another creates
   inconsistent states.
   </details>

4. **You changed `province` to `provinceCode` in v1 of a public API without `/v2`. Defend it, and say when you would not.**
   <details><summary>Answer</summary>

   The changed operations are the seller's own `/v1/shops/me` endpoints, and
   the only client (the seller centre) shipped in the same PR, so no deployed
   client could break. dev-standards §6 rule 4 was knowingly broken and
   recorded (D-5). With third-party or mobile clients you cannot update in
   lock-step, I would add `provinceCode` alongside `province`, deprecate, and
   remove later — or version the endpoint.
   </details>

5. **The shop has 50,000 products and sorts by price. What breaks and how would you fix it?**
   <details><summary>Answer</summary>

   The index covers only `created_at` order, so price sorts read every row of
   the shop and sort in memory, and `OFFSET` gets slower on deep pages. Fixes:
   add `(shop_id, min_price, product_id)` and `(shop_id, max_price DESC,
   product_id)`; switch to **keyset pagination** (`WHERE (min_price, id) >
   (:last_price, :last_id)`); and consider an estimated total. Today's
   assumption is that shops are small.
   </details>

## 7. Try it yourself

1. Run the AppHost, open a shop page and watch the network panel: two
   requests start together. Stop the Search-AI resource in the Aspire
   dashboard and reload — predict the page before you look.
2. `curl -i http://localhost:5080/v1/shops/<id-without-dashes>` and
   `.../{<id>}` and `.../%20<id>`: all must be 404 with the same body as an
   unknown id. Then call `/v1/search?shopId=<id>&q=bag` and count the
   details.
3. Without a cookie, `curl -i http://localhost:5080/v1/shops/me`: 401. Then
   remove the `shops-me` route from a local copy of `appsettings.json` and
   predict what changes (do not commit it).
4. In `psql` on the Search-AI database, run `EXPLAIN ANALYZE` on the
   shop query with `ORDER BY created_at DESC, product_id` and then with
   `ORDER BY min_price, product_id`. Compare the plans.

## 8. References

- [OWASP API Security Top 10 2023 — API3 Broken Object Property Level Authorization](https://owasp.org/API-Security/editions/2023/en/0xa3-broken-object-property-level-authorization/) — why returning more properties than needed is a vulnerability.
- [PostgreSQL docs — Indexes and ORDER BY](https://www.postgresql.org/docs/current/indexes-ordering.html) — how a B-tree index serves an ordered `LIMIT` query.
- [HTML Living Standard — the `a` element](https://html.spec.whatwg.org/multipage/text-level-semantics.html#the-a-element) — content model: no interactive content inside a link.
- [ASP.NET Core routing — route precedence](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/routing#url-matching) — literal vs parameter vs catch-all segments (used by YARP).
- [Vue Router — Scroll Behavior](https://router.vuejs.org/guide/advanced/scroll-behavior.html) — the `scrollBehavior` fix in §5.7.
- [MDN — Intl.DateTimeFormat.prototype.formatToParts](https://developer.mozilla.org/en-US/docs/Web/JavaScript/Reference/Global_Objects/Intl/DateTimeFormat/formatToParts) — formatting parts of a date in a given time zone.
