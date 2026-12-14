# UI Design: FEAT-011 — Public shop page

> Feature from: docs/implementation-plan.md · Pairs with: technical-design.md · Business spec: feature-spec.md (Agreed 2026-12-14)
> Screens: SCR-STF-004 (new); SCR-SEL-008 (province/city field); links added on SCR-STF-001, SCR-STF-002, SCR-STF-003 and SCR-SEL-002 · Mode: per-feature · Status: Verified · Date: 2026-12-14
> Strategy: **code-native**. No design tool is connected and the manifest policy is `code-native`. SCR-STF-004 has no reference page in `references/hivespace.web`.
> **Visual mockups (reference for implementation; the spec below wins on any difference):** committed copies in [mockups/](mockups/) and the live canvas https://claude.ai/artifact/2UXGDr7vaEd6UNdwtDhmqD (private to the owner).
> - `Main.dc.html`: SCR-STF-004 default, desktop.
> - `Mobile.dc.html`: SCR-STF-004 at 390 px: default, and a new shop (no location, no description, no products).
> - `States.dc.html`: SCR-STF-004 products failed, profile failed, not available, loading.
> - `Links.dc.html`: the product card with its shop link, the product page's shop card, and "View my shop" on the dashboard.
> - `Province.dc.html`: SCR-SEL-008 address card with the province list open, the missing-province error, and the failed province list.
>
> States not drawn: dark theme, English copy, "Load more" in progress or failed, re-sorting (skeleton cards under the real header), the province list while loading.

## SCR-STF-004 — Shop page

- **Strategy & source:** code-native (this section is the design).
- **Route:** `/shops/:shopId?sort=` inside `StorefrontLayout`. Public (BR-011-1). Document title "{shop name} | HiveSpace", or "HiveSpace" until the name is known and in the not-available state.
- **Composition** (container `max-w-[1440px] mx-auto px-4 md:px-6`, `py-6 md:py-8`; 24 px between the two sections below `md`, 32 px from `md`):
  1. **Shop header** (ShopHeader, **E-2**): a `section` shaped as a flush Card (`bg-bg-surface border border-border-default rounded-xl shadow-sm overflow-hidden`).
     - **Cover band:** full width, 96 px high, 160 px from `md`, `bg-brand-500` in both themes, plain, no text on it, `aria-hidden` (AC-011-1.3). FEAT-036 puts the image here.
     - **Logo:** the 64 px Avatar with the first letter of the name, upper case, `text-xl font-semibold`, `bg-brand-100 text-brand-700` (design.md §4.5), a 4 px `border-bg-surface` ring, overlapping the band by half its height; `aria-hidden` (the name follows). One letter here, not two: BR-011-7.
     - **Body** (`px-4 pb-4 md:px-6 md:pb-6`, 12 px under the logo):
       - Name: the page's `h1`, `text-xl font-semibold`, `text-title-sm` from `sm`, `break-words`. Beside it, wrapping under it when there is no room, a neutral `Badge` with the seller type. Neutral and worded as a type, with no check mark or shield: it is declared, not verified (BR-011-10).
       - Facts: a wrapping `ul` (`gap-x-6 gap-y-2`, `text-sm text-text-secondary`), each with a 16 px lucide icon in `text-text-muted`, `aria-hidden`: `map-pin` + province/city (with a visually hidden "Địa điểm: " / "Location: "); `package` + "{total} sản phẩm" / "{total} products"; `calendar` + "Tham gia tháng 11, 2026" / "Joined November 2026".
       - Description: `text-md text-text-primary`, `whitespace-pre-line break-words`, `max-w-3xl`, 16 px above. Text only, never HTML (AC-011-1.5).
     - A fact or a description with no value is left out entirely, with no placeholder text (AC-011-1.4, 1.10).
  2. **Products** (ProductGrid): `section` with a header row (`min-h-11`, 16 px below, so the grid does not jump when the sort control appears): `h2` "Sản phẩm" / "Products" (`text-xl font-semibold`) and, on the right, the sort `Select`, same label and wording as SCR-STF-002: "Sắp xếp" / "Sort by" (visible from `sm`, visually hidden below); options "Mới nhất" / "Newest", "Giá thấp đến cao" / "Price: low to high", "Giá cao đến thấp" / "Price: high to low".
     - Grid: 2 / 3 / 4 / 5 / 6 columns (design.md §3), in a `ul` of ResultCards **without the shop name**: the page is the shop, and a link to itself is noise. The rest of the card is as on SCR-STF-002 (AC-011-2.4, 2.5).
     - Then the same "Load more" block as SCR-STF-001 and SCR-STF-002: "Đang hiển thị {shown} / {total} sản phẩm" / "Showing {shown} of {total} products" and "Xem thêm" / "Load more" (AC-011-2.2).
- **Content & data mapping:**
  - Header ← `GET /v1/shops/{shopId}` (`getShop`, technical-design §3.1): `name`, `description`, `sellerType` → "Cá nhân" / "Individual seller", "Doanh nghiệp" / "Business seller" (the words of SCR-STF-003), `province.name[locale]`, `joinedAt` through `monthAndYear`.
  - Product count, grid and "Load more" ← `GET /v1/search?shopId=&sort=&page=` (§3.5): `page.total`, `items[]`.
  - Sort ⇄ `?sort=price_asc|price_desc`; "Newest" has no parameter. The URL is replaced, not pushed. The page number is never in it (AC-011-2.7).
  - The same for everyone, the shop's own seller included: no edit link (UC-030 alt 1a, AC-011-1.6).
- **Conformance:** escalations E-1 and E-2 approved and applied (2026-12-14): E-2 (ShopHeader, a new component and a use of the `brand-500` primitive that design.md did not name) and E-1 (ProductCard). Everything else is existing: Avatar, Badge, Select, ProductGrid, Skeleton, Alert.
- **Mockup:** `Main.dc.html`, `Mobile.dc.html`, `States.dc.html`.

### default
As composed above. Choosing a sort keeps the header, the sort control and its focus; the grid shows Skeleton cards with `aria-busy="true"` until the first 20 arrive.

### loading
The header and the products load side by side; neither waits for the other. Header: the band at once, a 64 px round Skeleton, a 240 × 30 px name bar, a 320 × 20 px facts bar (both at most full width). Products: the real `h2`, no sort control yet, 12 Skeleton cards. If the profile arrives first, the count is an 80 × 16 px Skeleton in its place in the facts.

### no products
`page.total: 0` (AC-011-2.6, 4.2): the header shows "0 sản phẩm" / "0 products"; no sort control; the §4.4 empty block: 48 px `package`, "Cửa hàng chưa có sản phẩm nào" / "This shop has no products yet", "Bạn quay lại sau nhé." / "Please check back later.", and `secondary` "Về trang chủ" / "Go to home".

### not available
`404` from `getShop` (AC-011-1.8): the shared `ErrorPage`, as on SCR-STF-003: "404", `h1` "Cửa hàng này hiện không có sẵn" / "This shop isn't available", "Đường dẫn có thể không đúng." / "The link may be wrong.", `primary` "Về trang chủ" / "Go to home". No header and no product section, whatever the product request returned.

### error
- **Profile failed** (network or 5xx): an error Alert in place of the whole page, "Chưa tải được cửa hàng" / "We couldn't load this shop", "Hãy kiểm tra kết nối rồi thử lại." / "Check your connection and try again.", with **Retry**, which loads both parts again. No product grid without saying whose it is.
- **Products failed:** the header stays, without the count. Under the `h2`, the error Alert "Không tải được sản phẩm." / "Couldn't load products." with **Retry** (products only). The sort control shows only if products were shown before.
- **"Load more" failed:** the Alert under the cards; the cards stay.

- **Responsive notes:** at 360 px the name wraps and the badge drops under it, the facts wrap onto two or three lines, the grid has 2 columns, and the sort `Select` shares the row with "Sản phẩm" (it may shrink; its label is hidden). No horizontal scroll (TAC-011-5): a 60-character name without spaces breaks.
- **Decisions:**
  - **U-1. The whole description shows, with no "Show more".** Driver: at most 1,000 characters, and no requirement asks for a toggle. Cost: on a phone, a full-length description pushes the products about 20 lines down. Rejected: a clamp with a toggle, which needs overflow measuring. Revisit if real descriptions run long.
  - **U-2. The band is `brand-500`, not the banner's `brand-950`.** Driver: BR-011-7 says the brand colour; `brand-950` reads as near-black. Rejected: a gradient or pattern ("plain").
  - **U-3. No breadcrumb.** Driver: a shop has no place in the category tree, and visitors arrive from many pages. SCR-STF-003 has none either.
  - **U-4. The count appears once, in the header.** Rejected: repeating it beside the `h2`; "Load more" already says how many are shown.

## SCR-SEL-008 — Pickup address and payout (changed)

Designed by FEAT-010 ([ui-design.md#scr-sel-008--pickup-address-and-payout](../FEAT-010-shop-settings/ui-design.md#scr-sel-008--pickup-address-and-payout)), which still holds except for the following, all in the "Pickup address" card. The payout card does not change.

- **Intro text** becomes "Nơi đơn vị vận chuyển đến lấy đơn hàng." / "Where carriers collect your orders." The old second sentence ("Only you can see it.") is no longer true.
- **Layout:** FEAT-010's row 2 (three columns) becomes two rows: the province/city alone at full card width, then District and Ward side by side from `md`. The hint fits on one line, and the public field stands apart from the private ones.
- **Province/city field:** the shared `Combobox`, single, required, `allowsCustom` off (AC-011-6.1).
  - Label "Tỉnh hoặc thành phố" / "Province or city" (unchanged). Placeholder "Tìm hoặc chọn…" / "Search or choose…". No match: "Không có kết quả" / "No matches". Clear button: "Xóa {value}" / "Clear {value}".
  - Options: the 34 items, `name[locale]`, sorted by `localeCompare` in that locale. Typing "ha noi" or "ho chi minh" finds them (accents ignored).
  - Hint: "Hiện công khai trên trang cửa hàng của bạn. Phần còn lại của địa chỉ được giữ riêng tư." / "Shown on your public shop page. The rest of the address stays private." (AC-011-6.3).
  - Changing the language renames and re-sorts the options and the chosen value; the choice stays.
- **Content & data mapping:** options ← `GET /v1/provinces` (`listProvinces`, technical-design §3.2), requested beside `GET /v1/shops/me`. Preselected ← `pickupAddress.provinceCode` (AC-011-6.4). Save ← `provinceCode` in `PUT /v1/shops/me/pickup-address` (§3.3). `Combobox` values are numbers: map with `Number(code)` and back with a two-digit pad.
- **Conformance:** pass. design.md §4.2 asks for a Combobox above about 10 options.
- **Mockup:** `Province.dc.html`.

### province list loading
The rest of the form is usable. The field shows its label, a 44 px Skeleton and the hint; "Save address" is disabled.

### province missing
Submit with nothing chosen (also when text was typed but no option picked: the text is dropped when the field loses focus): error on the field "Chọn tỉnh hoặc thành phố trong danh sách." / "Choose a province or city from the list.", nothing sent, the field focused if it is the first invalid one. The server's `provinceCode` details show in the same place (AC-011-6.2). Choosing an option clears this error at once, so that the hint it replaced comes back (FR-SHOP-015).

### province list failed
The Combobox is disabled with the error "Chưa tải được danh sách tỉnh, thành phố." / "We couldn't load the list of provinces." and a `secondary` `Button` "Thử lại" / "Retry" under it, which asks for the list only. "Save address" is disabled. Typed values stay, and the payout card works as usual.

- **Decisions:**
  - **U-5. `Combobox`, not `Select`.** Driver: 34 options, design.md §4.2, and typing without accents. Rejected: a native `Select`, which cannot be searched for "ho chi minh" under "TP Hồ Chí Minh".

## SCR-STF-001 — Home and SCR-STF-002 — Search and category results (card link added)

Designed by FEAT-018 ([ui-design.md](../FEAT-018-keyword-search-category-browse-and-home/ui-design.md#scr-stf-002--search-and-category-results)). Only the ResultCard changes (AC-011-3.2, 3.3, **E-1**):

- The card is a plain container with **two links side by side**, never one inside the other.
  - **Title link** to `/products/{productId}`, stretched over the whole card (`after:absolute after:inset-0`). Its focus ring is drawn around the card. Hover on the card is as before (`shadow-md`, 1 px lift).
  - **Shop link** to `/shops/{shop.id}`, above the stretched link (`relative z-raised`): a 14 px lucide `store` icon and the shop name, `text-xs text-text-secondary`, one line, truncated; hover `text-text-link-hover` and underlined. It is as wide as its text, so the space beside it still opens the product. 44 px tall, taking the card's bottom padding, so the card grows by about 14 px.
- Tab order: title, then shop. Accessible names: the product title; "Cửa hàng {name}" / "Shop {name}", which holds the visible text.
- `shop.name` is `null` → no shop line, as today. On SCR-STF-004 the shop line is left out.
- No other state or binding of the two screens changes: `shop.id` is already in `GET /v1/search`.
- **Mockup:** `Links.dc.html`.

## SCR-STF-003 — Product detail (shop card link added)

Designed by FEAT-015 ([ui-design.md#scr-stf-003--product-detail](../FEAT-015-product-detail-page/ui-design.md#scr-stf-003--product-detail)). The "Người bán" / "Sold by" card becomes pressable as a whole (AC-011-3.1):

- The shop name becomes the link to `/shops/{shop.id}`, stretched over the card; a 20 px lucide `chevron-right` in `text-text-muted` sits at the right end of the row, `aria-hidden`. Hover: `shadow-md`, the name in `text-text-link-hover`. The focus ring is drawn around the card.
- Avatar, name, badge and heading stay as they are.
- Binding: `GET /v1/products/{productId}` now returns `shop.id` (technical-design §3.4).
- **Mockup:** `Links.dc.html`.

## SCR-SEL-002 — Dashboard ("View my shop" added)

Designed by FEAT-009 ([ui-design.md#scr-sel-002--dashboard](../FEAT-009-register-shop/ui-design.md#scr-sel-002--dashboard)). The title row gains one action (AC-011-4.1, 4.2):

- `PageHeader` `actions` slot: `Button variant="secondary"` as a link, "Xem cửa hàng của tôi" / "View my shop", with a 20 px `external-link` end icon and visually hidden ", mở trong thẻ mới" / ", opens in a new tab". `href` = `VITE_STOREFRONT_ORIGIN` + `/shops/{shopId}`, `target="_blank" rel="noopener"`.
- With an action, `PageHeader` moves the breadcrumb above the title (design.md §3); below `sm` the button is full width under the title.
- Shown once the shop is loaded, whatever the setup state. Not shown while loading or after a load error: the shop id is not known then.
- Binding unchanged: `GET /v1/shops/me` → `shopId`.
- **Mockup:** `Links.dc.html`.
- **Decisions:**
  - **U-6. On the dashboard, and only there.** Driver: it is the page a seller lands on, also with an unfinished setup, and it already has the shop id. Rejected: the shell header next to "Go to storefront" (every page would have to load the shop); the shop profile page as well (the same link in two features that cannot share code; easy to add later).

## Cross-screen decisions

- **Shop name is always the link to the shop**, on cards and on the product page; titles always lead to the product.
- **Same words everywhere:** seller type as on SCR-STF-003; sort, count and "Load more" as on SCR-STF-002.
- **Stretched links, not click handlers** (technical-design D-6), so middle-click, "open in new tab" and the keyboard work.
- New strings in vi and en (NFR-L10N-004): a `shop` namespace on the storefront; `settings` and `dashboard` in the seller centre.

## Escalations & open items

- **E-1 → ux-foundations (design.md §4.7 ProductCard, §7). Approved by the user 2026-12-14; applied to design.md §4.7 and §7, recorded in §9.** "The whole card is one link, with no nested interactive elements" and §7's "don't nest links and buttons inside a ProductCard" ruled out AC-011-3.2. Proposed: the card is a container with two sibling links, the title's stretched over the card and an optional shop link above it, as specified under SCR-STF-001/002; still no link inside a link and no other control in the card; without a shop address the name is plain text. Needed by SCR-STF-001, SCR-STF-002 and SCR-STF-004. No token change.
- **E-2 → ux-foundations (design.md §4.7, new ShopHeader). Approved by the user 2026-12-14; applied to design.md §4.7, recorded in §9.** No component covered a cover band with an overlapping logo, and design.md allows primitives only where §4 names them. Proposed: **ShopHeader** as specified under SCR-STF-004, band `bg-brand-500` in both themes, 96 px (160 px from `md`), 64 px Avatar with one letter at `text-xl`. Needed by SCR-STF-004. No token change.
- **O-1 → ux-foundations (inventory, non-blocking).** SCR-STF-004 should trace FR-SHOP-009, FR-SHOP-012, FR-SHOP-013 and UC-030, and list the profile-failed and products-failed states. SCR-SEL-008 should add FR-SHOP-014 and FR-SHOP-015.
- **O-2 → implementation.** `Avatar.vue` draws initials in `text-sm` on `bg-bg-subtle text-text-muted`; design.md §4.5 says `bg-brand-100 text-brand-700`. The shop header needs the specified colours and a larger letter at 64 px. Follow design.md; correcting the colours also changes the product page's shop avatar, its only other user.
- **Gap until FEAT-036:** the real logo and cover image.
