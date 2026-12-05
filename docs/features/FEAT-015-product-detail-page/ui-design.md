# UI Design: FEAT-015 — Product detail page

> Feature from: docs/implementation-plan.md · Pairs with: technical-design.md · Business spec: feature-spec.md (Agreed 2026-12-04)
> Screens: SCR-STF-003 (new), SCR-SEL-003 (one row action added to FEAT-013's list) · Mode: per-feature · Status: Draft · Date: 2026-12-05
> Strategy: **code-native** for both screens. No design tool is connected and the manifest policy is `code-native`. SCR-STF-003 adapts `references/hivespace.web/apps/buyer/src/pages/Product/ProductDetailPage.vue`; SCR-SEL-003 extends [FEAT-013's spec](../FEAT-013-manage-products-and-stock/ui-design.md#scr-sel-003--product-list), which stays the base for everything not restated here.
> **Visual mockups (reference for implementation; the spec below wins on any difference):** committed copies in [mockups/](mockups/) and the live canvas https://claude.ai/artifact/UDjJprru5vT7BVWyJSCQPx (private to the owner).
> - `Main.dc.html`: SCR-STF-003 desktop, options partly chosen (price range, prompt, one sold-out mark).
> - `VariantChosen.dc.html`: desktop, every option chosen: variant price and "Only 3 left"; a second panel with a sold-out variant selected.
> - `PageStates.dc.html`: loading, availability can't be checked, every variant sold out, product not available, product failed to load.
> - `Mobile.dc.html`: 390 px, single column.
> - `SellerAction.dc.html`: SCR-SEL-003 "More actions" menu with "View on storefront".
>
> States not drawn: the no-options product (same summary without the selector), availability still loading after details arrived (a badge-sized Skeleton), Retry in progress (Button loading state, design.md §4).

## SCR-STF-003 — Product detail

- **Strategy & source:** code-native (this section is the design). Adapts the reference page's three-column layout to two columns and drops what the MVP does not have: shipping estimate, discount codes, similar products, benefits row, brand badges, "Buy" and "Add to cart" buttons (AC-015-1.7), and `v-html` on the description (AC-015-1.2).
- **Route:** `/products/:productId` (`product`), inside `StorefrontLayout` (sticky header and footer, design.md §3). Public: no `requiresAuth` (BR-015-1). Document title: "{title} | HiveSpace"; "HiveSpace" alone while loading or not found.
- **Composition** (container `max-w-[1440px] mx-auto px-4 md:px-6`, `py-6 md:py-8`, `bg-bg-canvas`):
  - **Top row** (from `lg`: a 12-column grid, `gap-8`; below `lg`: one column, `gap-4`):
    1. **Gallery** (`lg:col-span-5`): the image placeholder, a square `Card` without padding: `aspect-square bg-bg-subtle rounded-xl border border-border-default`, a 48 px lucide `image` icon in `text-text-muted` centred, and under it `text-sm text-text-muted` "Chưa có hình ảnh" / "No images yet". Decorative (`aria-hidden="true"` on the icon; the caption is plain text). FEAT-036 replaces it with the gallery (AC-015-1.6).
    2. **Summary** (`lg:col-span-7`), a `Card` (`p-4 md:p-6`), top to bottom, 16 px between blocks:
       - **Category line:** `text-sm text-text-muted`, the category name in the UI locale. Plain text, no link (browse is FEAT-018).
       - **Title:** the one `h1`, `text-title-sm font-semibold text-text-primary` (`text-xl` below `sm`, design.md §2.2), `break-words`. Shown as written (design.md §6).
       - **Rating row:** a 16 px lucide `star` outline in `text-text-muted` and `text-sm text-text-muted` "Chưa có đánh giá" / "No reviews yet" (AC-015-1.6). Not `commerce-rating`: there is no rating to colour. FEAT-033 replaces it with the summary.
       - **Price block:** the price in `text-title-sm font-semibold text-commerce-price tabular-nums` (design.md §2.2 "PDP price"), then the availability slot on the same line from `sm` (wrapping under it below `sm`), `gap-3`. The block is an `aria-live="polite"` region, so a change of price or availability is announced.
       - **Prompt** (only while an option is unchosen): `text-sm text-text-secondary` "Chọn {names} để xem giá và tình trạng hàng." / "Choose {names} to see the price and availability.", where `{names}` lists the unchosen option names as written, joined with `Intl.ListFormat` (vi "Màu và Size", en "Màu and Size").
       - **VariantSelector** (only when `options` is not empty; design.md §4.7, with the sold-out treatment of E-1 below, approved 2026-12-05): one group per option, 16 px apart. Each group is a `fieldset` whose `legend` is `text-sm font-medium text-text-secondary` "{option name}" followed by `: {chosen value}` in `text-text-primary` once chosen. Chips wrap, `gap-2`; each chip is a `<button type="button">` with `aria-pressed`, at least 44 px tall, `px-4`, radius lg, `text-sm`, showing the value as written.
         - *Rest:* `bg-bg-surface border border-border-control text-text-primary`; hover `bg-bg-subtle`.
         - *Selected:* `border-action-primary-bg text-text-link bg-brand-50` (dark `bg-brand-950`) with a 16 px `check` icon before the value.
         - *Sold out* (E-1): `border-dashed border-border-control text-text-muted line-through`, still a normal, enabled button; its accessible name adds ", hết hàng" / ", sold out" through a visually hidden span, and it has `title` "Hết hàng" / "Sold out".
         - *Selected and sold out:* the selected style (border, tint, check) with a dashed border and **no** line-through, so the chosen value stays fully readable; the price block's "Sold out" badge says why. The visually hidden ", sold out" stays in its name.
         - Pressing a selected chip clears that option (nothing is preselected, so a choice can be undone). Tab moves between chips; Space or Enter toggles.
       - **Return window row:** a 20 px lucide `rotate-ccw` in `text-text-muted` and `text-sm text-text-secondary` "Trả hàng trong {n} ngày" / "Returns accepted within {n} days" (AC-015-1.5).
       - No Add to cart, Buy now or quantity control, and no sticky bottom bar on mobile (AC-015-1.7; design.md §3's sticky bar arrives with FEAT-021).
  - **Lower row** (from `lg`: the same 12-column grid, `mt-8`; below `lg`: stacked, `mt-4`, `gap-4`):
    3. **Shop card** (`lg:col-span-4 lg:order-2`, `lg:self-start`): a `Card` headed "Người bán" / "Sold by" (`text-lg font-semibold`). Inside, a row: a 40 px `Avatar` with the shop name's initials (design.md §4.5 fallback; the logo arrives with FEAT-036), then the shop name in `text-md font-semibold text-text-primary` as written, and under it a neutral `Badge` "Cá nhân" / "Individual seller" or "Doanh nghiệp" / "Business seller". Nothing else: no address, no payout, no link (BR-015-8; the shop page is FEAT-011).
    4. **Specifications card** (`lg:col-span-8 lg:order-1`): a `Card` headed "Thông tin chi tiết" / "Specifications", containing a `dl`. Each row is a two-column grid (`grid-cols-[minmax(0,2fr)_minmax(0,3fr)]`, `gap-4`, `py-3`, `border-b border-border-default`, none on the last row): `dt` in `text-sm text-text-muted`, `dd` in `text-sm text-text-primary`, multiple values joined with ", ". Hidden when `attributes` is empty.
    5. **Description card** (`lg:col-span-8 lg:order-1`, under the specifications): a `Card` headed "Mô tả sản phẩm" / "Description", body `text-md text-text-primary whitespace-pre-line break-words`, rendered with text interpolation only, never `v-html` (AC-015-1.2). No collapse: the whole description shows.
- **Content & data mapping** (technical-design §3.1, §3.2, §5.4):
  - `GET /v1/products/{productId}` (`getProduct`) → `PublicProduct`:
    - category line ← `category.name[locale]`;
    - title ← `title`; description card ← `description`;
    - specifications ← `attributes[]`: `dt` ← `name[locale]`, `dd` ← `values[].[locale]` joined (AC-015-1.3, 1.4);
    - VariantSelector ← `options[]` (`name`, `values[]` as written); the chosen variant is the `variants[]` item whose `optionValues` equals the choice, in option order (`variantSelection.ts`);
    - price ← `priceRange.min` – `priceRange.max` through the shared money formatter, one price when the amounts are equal, until every option is chosen; then the variant's `price` (AC-015-2.1 to 2.3, 2.10: "150.000 ₫" vi, "₫150,000" en). Range separator: an en-dash with a space either side, as on SCR-SEL-003;
    - shop card ← `shop.name`, `shop.sellerType` (`individual` | `business`) → the locale label (AC-015-1.3);
    - return window ← `returnWindowDays`.
  - `GET /v1/products/{productId}/availability` (`getProductAvailability`) → `items[]` by `variantId`:
    - availability slot, only once the variant is determined (every option chosen, or a product with no options):

      | `state` | Shows |
      | :-- | :-- |
      | `in_stock` | `success` `Badge` "Còn hàng" / "In stock" (AC-015-2.5) |
      | `low_stock` | `warning` `Badge` "Chỉ còn {remaining} sản phẩm" / "Only {remaining} left" (AC-015-2.6) |
      | `sold_out` | `neutral` `Badge` "Hết hàng" / "Sold out" (AC-015-2.7). Neutral, not error: red is for prices and errors (design.md §7) |
      | `unknown` | nothing in the slot; the *availability can't be checked* Alert (BR-015-7, technical-design D-3) |

    - sold-out marks on chips: a value is marked when every variant matching it and the current choices in the other options is `sold_out`; `unknown` never marks (AC-015-2.8, technical-design §5.4).
  - Both requests start together on route entry; the summary never waits for availability (technical-design D-1). Changing `productId` in place (a later link from one product to another) refetches both and clears the choice.
- **Conformance:** corrected and one escalation. Corrections against the reference: its Tiki-hosted badge images, hardcoded `#0A68FF` icons and raw CSS classes → role tokens and lucide; `v-html` description → text; three columns → two (shipping, discounts and similar products have no requirement in this feature); "Buy" and "Add to cart" buttons dropped. Escalation **E-1** (VariantSelector sold-out chip) was approved by the user on 2026-12-05; design.md §4.7 was amended the same day (below).
- **Built in this feature:** `VariantSelector` is specified in design.md §4.7 but absent from `web/packages/ui`. It is built there in T9, never as an app-local copy (design.md §4). It takes the options, the current choice and the set of sold-out values as props and emits the new choice; it holds no API or i18n logic beyond the labels it is given.
- **Mockup:** `Main.dc.html`, `VariantChosen.dc.html`, `PageStates.dc.html`, `Mobile.dc.html`.

### default
As composed above. A product with options opens with nothing chosen: the price range, the prompt, and no availability badge (AC-015-2.1, 2.2). Once every option is chosen, the variant's price and its badge replace the range and the prompt (AC-015-2.3). A product with no options (one variant, `optionValues: []`) shows no selector and no prompt; its price and badge show at once (AC-015-2.4).

### loading
- **Details pending:** a Skeleton in the page's shape (design.md §4.4): the square image block; in the summary card a 40 % line (category), two 80 % `title`-height lines, a 30 % line (rating), a 160 × 38 px block (price) and two rows of four 44 × 72 px chip blocks; then the lower row's two card outlines with three lines each. `aria-busy="true"` on `main`; one visually hidden "Đang tải sản phẩm" / "Loading product".
- **Details shown, availability pending:** a 96 × 22 px Skeleton in the availability slot when a variant is determined; no chip is marked yet. Never shows a stock claim while pending (BR-015-7).

### variant sold out
The chosen variant is `sold_out`: its price shows with the neutral "Hết hàng" / "Sold out" badge, and its chip shows the selected-and-sold-out style (dashed, no line-through). Choosing another value updates both (AC-015-2.3, 2.8). Feature-spec AC-015-2.8 needs the value to stay selectable, which is escalation E-1 (approved).

### out of stock
Every `items[].state` is `sold_out` (AC-015-2.9): the page shows as usual, and the availability slot shows the neutral "Hết hàng" / "Sold out" badge at once, even before a choice, with `text-sm text-text-secondary` "Tất cả phân loại của sản phẩm này đã hết hàng." / "Every option of this product is sold out." under the price instead of the prompt (for a product with options; a product without options shows the badge only). Every chip carries the sold-out mark and stays selectable, so the buyer can still see each variant's price.

### availability unavailable
`getProductAvailability` returns `503 common.dependency_unavailable`, fails on the network, or the determined variant is `unknown` (AC-015-2.11, UC-009 exc 2b):
- The details, the selector and the prices show as usual. No badge, no sold-out marks, no "sold out" statement.
- In the summary card, under the price block, an error `Alert` (design.md §4.4): title "Chưa kiểm tra được tình trạng hàng" / "We can't check availability right now", message "Thông tin và giá sản phẩm vẫn hiển thị bình thường. Hãy thử lại sau giây lát." / "The details and prices are still shown. Try again in a moment.", action a `secondary` `Button` "Thử lại" / "Retry" (`refresh-cw` icon, 44 px).
- Retry refetches availability only (technical-design §5.4); the button shows the loading state meanwhile. Success removes the Alert and applies badges and marks; a second failure keeps the Alert.
- When the response is `200` but only some items are `unknown`, the Alert shows only while the determined variant is one of them; other variants behave normally.

### not found
`404 common.not_found` from either request (an Inactive, unknown or malformed id; AC-015-3.1, 3.2, BR-015-2): the shared `ErrorPage` (code 404) inside `StorefrontLayout`, title "Sản phẩm này hiện không có sẵn" / "This product isn't available", message "Sản phẩm có thể đã ngừng bán hoặc đường dẫn không đúng." / "It may no longer be sold, or the link may be wrong.", action "Về trang chủ" / "Go to home page" → `/`. Identical for the product's own seller. If availability answers 404 after the details showed, the page switches to this state.

### error
`getProduct` fails with a network error or `5xx` other than 404: in place of the page content, an error `Alert` (design.md §4.4) titled "Chưa tải được sản phẩm" / "We couldn't load this product", message "Hãy kiểm tra kết nối rồi thử lại." / "Check your connection and try again.", action a `secondary` `Button` "Thử lại" / "Retry" that refetches both requests. The stable error code may show in muted `text-xs` under the message (design.md §6).

- **Responsive notes:**
  - **From `lg`:** two rows of the 12-column grid as composed. The gallery is `lg:sticky lg:top-[calc(var(--size-header-stf)+24px)]` so the placeholder stays beside a long summary; under reduced motion this is unchanged (no animation).
  - **`md` to `lg`:** one column; the image is `max-w-[480px] mx-auto w-full`.
  - **Below `md`:** one column, full-width image; order: image, summary, shop card, specifications, description (the `lg:order-*` classes only apply from `lg`). Card padding 16 px.
  - **At 360 px:** chips wrap; no horizontal scroll; the price and badge wrap onto two lines; spec rows keep two columns (the label column 40 %).
- **Accessibility notes:**
  - One `h1` (the title); card headings are `h2`.
  - The price block is `aria-live="polite"`; the sold-out state of a chip is in its accessible name, not colour or strikethrough alone (design.md §5.8).
  - Each option group is a `fieldset`/`legend`; chips are toggle buttons (`aria-pressed`), the APG toggle-button pattern.
  - Focus never moves on its own when the price or badge changes. When Retry succeeds and the Alert (with the focused Retry button) disappears, focus moves to the price block (`tabindex="-1"`), so it is not lost.
- **Decisions:**
  - **U-1 Two columns, not the reference's three.** Driver: the third column held shipping, discounts and similar products, none of which this feature has; the shop card fits under the summary on mobile and beside the specifications on desktop. Rejected: keeping three columns with empty sections.
  - **U-2 Toggle-button chips, not a radio group.** Driver: nothing is preselected and the buyer may clear a choice (BR-015-5); radios cannot be unchecked. Rejected: `radiogroup` with arrow keys.
  - **U-3 Sold out is a neutral badge.** Driver: design.md §7 keeps red for prices, discounts and errors, and sold out is a state, not an error; low stock keeps the warning tone that QuantityControl already uses for "Only N left" (design.md §4.2). Rejected: error tone.
  - **U-4 No description collapse.** Driver: simplicity; the reference's "Xem thêm" needed `v-html` measurement. Rejected: collapsing after 8 lines.

## SCR-SEL-003 — Product list

- **Strategy & source:** code-native, defined by [FEAT-013's spec](../FEAT-013-manage-products-and-stock/ui-design.md#scr-sel-003--product-list). This feature adds one row action; everything else is unchanged.
- **Composition:** the row's `DropdownMenu` (opened by "More actions for {title}") gains **"Xem trên trang mua sắm" / "View on storefront"** (lucide `external-link`, 16 px), placed after **Edit** and before **Deactivate**, for **Active rows only** (AC-015-4.1, 4.2). Inactive rows show Edit and Reactivate as before. The same menu serves the stacked mobile rows.
- **Content & data mapping:** the item opens `VITE_STOREFRONT_ORIGIN + "/products/" + productId` in a new tab (`noopener`), leaving the list open (technical-design §5.5), with `productId` and `status` from the existing `listMyProducts` row. No new request.
- **Conformance:** pass. The wording follows the seller header's existing "Về trang mua sắm" / "Go to storefront".
- **Mockup:** `SellerAction.dc.html`.

### row action states
Only the menu changes: "View on storefront" has no loading or error state of its own (it is a navigation). While a status call runs on the row, it is disabled with the other actions, as FEAT-013 specifies.

## Cross-screen decisions
- **Same product id on both surfaces.** The seller link and the storefront route both use `productId`, with no slug (technical-design D-8).
- **Availability vocabulary.** "Còn hàng / In stock", "Chỉ còn N sản phẩm / Only N left" and "Hết hàng / Sold out" are the buyer-facing words. The seller list keeps its own "Out of stock" filter and badge from FEAT-013; the two surfaces show different facts (a variant's state for buyers, a product total for sellers).

## Escalations & open items
- **E-1 → ux-foundations (design.md §4.7 VariantSelector). Approved by the user 2026-12-05 with one change: no strikethrough on a selected sold-out chip; applied to design.md §4.7 and recorded in §9 on 2026-12-05.** design.md styles an "Unavailable" chip with `text-text-disabled` and the reason "Out of stock", which reads as disabled and uses a token reserved for disabled controls (§2.1). Feature-spec AC-015-2.8 and BR-015-6 need a sold-out value to stay selectable so its price can be seen. Proposed amendment: rename the state **Sold out**; style it `border-dashed border-border-control text-text-muted line-through` (text-muted on surface is 4.97:1, §2.1), enabled and selectable, with ", sold out" in its accessible name; add a **selected and sold out** state (the selected style with a dashed border and no strikethrough, so the value stays readable; the price block's badge carries the reason); and state that chips are toggle buttons (`aria-pressed`) that can be cleared. Needed by SCR-STF-003 now; FEAT-021's cart uses the same selector. No token change.
- **O-1 → ux-foundations (inventory, non-blocking).** The SCR-STF-003 inventory row lists add to cart, buy now and reviews, which arrive with FEAT-021 and FEAT-033, and has no "availability can't be checked" state. Proposed: add that state to the row's key states. Same note as technical-design §2.
- **Later features:** the gallery (FEAT-036), the rating summary and reviews (FEAT-033), Add to cart, Buy now, quantity and the mobile sticky bar (FEAT-021), the shop link (FEAT-011).
