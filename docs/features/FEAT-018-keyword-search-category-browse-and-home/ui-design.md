# UI Design: FEAT-018 — Keyword search, category browse and home

> Feature from: docs/implementation-plan.md · Pairs with: technical-design.md · Business spec: feature-spec.md (Agreed 2026-12-07)
> Screens: SCR-STF-001 (new), SCR-STF-002 (new), plus the storefront shell's header search and category strip · Mode: per-feature · Status: Verified · Date: 2026-12-07
> Strategy: **code-native** for both screens. No design tool is connected and the manifest policy is `code-native`. SCR-STF-001 adapts `references/hivespace.web/apps/buyer/src/pages/Home/HomePage.vue` (FlashSale and coupons dropped, per the inventory); SCR-STF-002 has no reference page.
> **Visual mockups (reference for implementation; the spec below wins on any difference):** committed copies in [mockups/](mockups/) and the live canvas https://claude.ai/artifact/LxdHaPEow8myWFSQb5b4Bp (private to the owner).
> - `Main.dc.html`: SCR-STF-001 home, desktop (header search, category strip, banner, category grid, newest feed with "Load more").
> - `Browse.dc.html`: SCR-STF-002 category browse, desktop (breadcrumb, left list of the current category's sub-categories with one opened, price filter, sort, cards with a range and a sold-out card).
> - `Keyword.dc.html`: SCR-STF-002 keyword results, desktop (`Home › Search for "ao khoac"`, price filter with the min > max error, no tree).
> - `States.dc.html`: no results, results failed to load, category not found, loading skeleton, home feed with no products.
> - `Mobile.dc.html`: SCR-STF-002 browse at 390 px (sub-category chips on the page), and its "Filters" sheet (price only).
>
> States not drawn: home loading (the same skeletons as `States.dc.html`), the category strip while loading or failed, a sub-category row loading or failing its children, a leaf category (no left panel, full-width grid), "Load more" in progress or failed (Button loading state and the §4.4 error Alert), "All products" mode (keyword layout with another title).

## Storefront shell: header search and category strip

Not a screen of its own: both live in `StorefrontLayout` (design.md §3) and show on every storefront route, so SCR-STF-001 and SCR-STF-002 both carry them. They replace the stub `Input`s and the walking-skeleton `CategoryBar` (technical-design §5.5).

**HeaderSearch** (design.md §4.7 SearchBar, keyword subset):
- A `form role="search"` holding the `Input` (type `search`, `maxlength="200"`, a 20 px lucide `search` icon at the start, `text-text-muted`) and, inside its right edge, a 44 px `ghost` icon button with `arrow-right`, `aria-label` "Tìm kiếm" / "Search". Enter submits too.
- Placeholder "Tìm sản phẩm" / "Search products". Corrected from the stub's "…cửa hàng" / "…shops" (shops are not searchable) and from design.md's natural-language example, which would mislead until FEAT-019 interprets "dưới 300k".
- Submit trims the text. Blank or spaces only: no request, no navigation, focus stays in the field (AC-018-2.7). Otherwise navigate to `/search?q=<text>`, dropping any price or sort from the previous page.
- On `/search` the field shows the current `q`; on other routes it is empty.
- Below `md`: the existing search icon opens the full-width field row under the header and focuses it; submitting closes it.
- No recent-queries dropdown and no rate-limit state: search history is out of scope (feature-spec §4) and the rate limit belongs to natural-language search (FEAT-019).

**CategoryStrip** (CategoryBar in ux-foundations; spec filed as E-3):
- A `nav aria-label="Danh mục"` / "Categories" row under the main header row, `border-t border-border-default bg-bg-surface`, inside the container. Height 44 px, one line, `overflow-hidden`, no scrollbar, no wrapping (AC-018-8.1).
- Items ← `GET /v1/search/categories/top` `items[]`, in response order (most products first, BR-018-17). Each is a link to `/categories/{id}`: `inline-flex h-11 items-center px-3 whitespace-nowrap text-sm text-text-secondary hover:text-text-primary`, focus ring per §4. Name ← `name[locale]`.
- Fitting: all items render; a `ResizeObserver` on the row hides (`hidden`, so out of the tab order and the accessibility tree) every item from the first that would cross the right edge. Narrower screens show fewer (AC-018-8.2); the rest are on the home grid.
- Loading: four `Skeleton` bars, 72 × 16 px, in the same 44 px row (no layout shift). Error: `text-sm text-text-muted` "Không tải được danh mục." / "Couldn't load categories." and a `ghost` `sm` "Thử lại" / "Retry". An empty list hides the row.
- The strip is fetched once per app load and shared with the home grid (one request, technical-design §5.5).

## SCR-STF-001 — Home

- **Strategy & source:** code-native (this section is the design). Adapts the reference home page; FlashSale, coupons and the carousel are dropped (BR-018-13: one fixed banner).
- **Route:** `/` (`home`), inside `StorefrontLayout`. Public (BR-018-1). Document title "HiveSpace".
- **Composition** (container `max-w-[1440px] mx-auto px-4 md:px-6`, `py-6 md:py-8`, sections 24 px apart below `md`, 40 px from `md`):
  1. **Banner** (HeroBanner, E-3): a `section` at radius xl, `bg-brand-950` with `text-text-on-brand` in both themes (the AuthLayout brand panel's colours, design.md §4.5), `px-6 py-10 md:px-12 md:py-12`. From `md` two columns: text left, the AuthLayout three-hexagon illustration right (decorative, `aria-hidden`); below `md` the illustration is hidden.
     - `h1` "Mua sắm dễ dàng trên HiveSpace" / "Shopping made easy on HiveSpace": `text-title-lg font-bold` from `md`, `text-title-sm` below (design.md §2.2).
     - Body `text-md` (`text-brand-100`): "Hàng nghìn sản phẩm từ các shop Việt. Tìm theo từ khóa hoặc theo danh mục." / "Thousands of products from Vietnamese shops. Find them by keyword or by category."
     - CTA: `Button variant="secondary" size="lg"` "Xem danh mục" / "Browse categories" with a 20 px `arrow-down` icon. Scrolls to `#categories` (smooth; instant under reduced motion) and moves focus to its heading (`tabindex="-1"`) (AC-018-1.6). Secondary, not primary, so the white button reads on the dark panel.
     - Static: no rotation, no timers (design.md §5 rule 10).
  2. **Category grid** (CategoryTile, E-3): `section id="categories"` with `h2` "Danh mục" / "Categories" (`text-xl font-semibold`, 16 px below). A grid of every top-level category: 3 columns below `sm`, 4 at `sm`, 6 at `md`, 8 at `lg`, 10 at `xl`; gap 12 px, 16 px from `md`.
     - Tile: one link to `/categories/{id}` (AC-018-1.7), `bg-bg-surface border border-border-default rounded-xl p-3`, centred column, `gap-2`; hover `shadow-md`.
     - Image: 64 px square (80 px from `md`), radius md, `object-contain`, `alt=""` (the name is the link text), lazy-loaded. `imageUrl` null, or the image failing to load (`error` event), shows the placeholder: the same box in `bg-bg-subtle` with a 24 px lucide `image` icon in `text-text-muted` (AC-018-1.2, TAC-018-5).
     - Name: `text-sm text-text-primary text-center`, clamped to 2 lines, `name[locale]` (AC-018-1.3).
  3. **Newest feed**: `section` with `h2` "Sản phẩm mới" / "New arrivals", then the ProductGrid (design.md §3: 2/3/4/5/6 columns) of ResultCards (below).
     - "Load more" block under the grid, centred, 16 px apart: `text-sm text-text-muted` "Đang hiển thị {shown} / {total} sản phẩm" / "Showing {shown} of {total} products", then `Button variant="secondary"` "Xem thêm" / "Load more". Hidden once every product is shown (AC-018-1.4).
- **Content & data mapping** (technical-design §3.1, §3.2, §5.5):
  - Category grid ← `GET /v1/search/categories/top` `items[]`: `id`, `name[locale]`, `imageUrl`. Every top-level category, in response order (BR-018-16, BR-018-17).
  - Feed ← `GET /v1/search?sort=newest&page=N` (no `q`, no `categoryId`): `items[]` into ResultCards; `page.total` into the count. "Load more" requests `page + 1` and appends, skipping any `productId` already shown (D-5).
  - Banner text: vi and en strings only; no data.
- **Conformance:** corrected; escalations E-1 and E-3 approved and applied (2026-12-07). Against the reference: FlashSale, coupons and the carousel dropped; raw colours → role tokens. HeroBanner and CategoryTile are not specified in design.md (§4.7 names neither, although ux-foundations lists HeroBanner and CategoryBar as specified there) → **E-3**. ResultCard needs ProductCard changes → **E-1**.
- **Mockup:** `Main.dc.html` (default), `States.dc.html` (feed empty, loading).

### default
As composed above, with at least one product.

### loading
The banner renders at once (static). The category grid shows 10 Skeleton tiles (the tile shape, image box and one text bar); the feed shows 12 Skeleton cards (square, two text bars). Each region swaps in when its own request returns; neither waits for the other.

### empty catalogue
No active products (`page.total: 0`, AC-018-1.5): the banner and the category grid show; the feed region shows the design.md §4.4 empty block: 48 px lucide `package` in `text-text-muted`, "Chưa có sản phẩm nào" / "No products yet", "Các shop sẽ sớm đăng bán. Bạn quay lại sau nhé." / "Shops will be listing soon. Please check back later." No CTA (the grid above is the way on). An empty categories list (never expected: the tree not being loaded is a 503) hides the grid section.

### error
Per region (design.md §4.4): the grid or the feed shows an error Alert "Không tải được danh mục." / "Couldn't load categories." or "Không tải được sản phẩm." / "Couldn't load products." with **Retry**; the other region keeps working. A failed "Load more" shows the same Alert under the grid; the cards already shown stay, and Retry requests the same page again.

- **Responsive notes:** at 360 px the banner stacks (no illustration), the grid has 3 tile columns, the feed 2 card columns.
- **Decisions:**
  - *Banner CTA is `secondary`.* Driver: the dark brand panel; a primary indigo button on brand-950 has a weak outline. Rejected: a primary button, a link.
  - *No "All categories" link in the strip.* Driver: AC-018-8.2 sends overflow to the home grid; a pinned link costs strip width. Rejected: a "More" dropdown, which is a second category list to keep in sync.

## SCR-STF-002 — Search and category results

- **Strategy & source:** code-native (this section is the design). No reference page.
- **Routes** (technical-design D-7): `/search?q=&minPrice=&maxPrice=&sort=` (`search`) and `/categories/:categoryId?minPrice=&maxPrice=&sort=` (`category`). Public. Both render this page; the mode follows the route (BR-018-7):

  | Mode | When | Title (`h1`) | Breadcrumb | Left column | Sort options |
  | :-- | :-- | :-- | :-- | :-- | :-- |
  | Keyword | `/search` with `q` | `Kết quả cho "{q}"` / `Results for "{q}"` | `Trang chủ › Tìm kiếm "{q}"` / `Home › Search for "{q}"` | Price only | Relevance (default), Newest, Price ↑, Price ↓ |
  | Browse | `/categories/{id}` | `category.name[locale]` | `Home › {path…} › {category}` | Sub-categories, then price; none at a leaf (BR-018-18) | Newest (default), Price ↑, Price ↓ |
  | All products | `/search` without `q` | "Tất cả sản phẩm" / "All products" | `Home › All products` | Price only | Newest (default), Price ↑, Price ↓ |

  Document title: "{h1} | HiveSpace".
- **Composition** (container, `py-6 md:py-8`):
  1. **Breadcrumb** (design.md §4.5, extended to STF by E-3): `nav aria-label="Breadcrumb"` with an `ol`; `text-sm text-text-muted`, 16 px `chevron-right` separators, every level but the last a link, the last `text-text-primary` with `aria-current="page"`. Keyword: `Home › Search for "{q}"` (AC-018-2.8). Browse: `Home`, then each `category.path[]` item linked to `/categories/{id}`, then the category (AC-018-3.3). Long trails wrap; they never scroll.
  2. **Result header** (16 px below): `h1` (`text-title-sm font-semibold`, `text-xl` below `sm`, `break-words`), and under it the count `text-sm text-text-muted` "{total} sản phẩm" / "{total} products" in an `aria-live="polite"` region (design.md §5 rule 7). On the right from `sm` (under the title below `sm`): the sort `Select`, label "Sắp xếp" / "Sort by" (visible label at its left from `sm`), options "Liên quan nhất" / "Most relevant", "Mới nhất" / "Newest", "Giá thấp đến cao" / "Price: low to high", "Giá cao đến thấp" / "Price: high to low"; relevance only in keyword mode (AC-018-3.2). Below `lg` the same row also holds the "Bộ lọc" / "Filters" button, except on a leaf category (Mobile below).
  3. **Sub-category chips** (browse only, below `lg` only, when `category.children` is not empty; AC-018-3.4, 3.7). From `lg` the left list replaces them. `nav aria-label="Danh mục con"` / "Subcategories", a wrapping row (`gap-2`, 16 px below the header) of chip links to `/categories/{id}`: `inline-flex min-h-11 items-center rounded-full border border-border-default bg-bg-surface px-4 text-sm text-text-secondary hover:bg-bg-subtle`, name ← `name[locale]`. Every child shows; the row wraps. A leaf has no row.
  4. **Active filter chip** (when a price bound is set): the shared `FilterChips` with one chip "Giá: {min} – {max}" / "Price: {min} – {max}" (one bound: "từ {min}" / "from {min}", "đến {max}" / "up to {max}"), its `x` removes the bound from the URL. Lets a phone user see a filter hidden in the sheet.
  5. **Body**: from `lg`, two columns: a 260 px `aside` (FilterPanel, design.md §4.7) and the results, `gap-8`. Below `lg`, results only; the price filter moves to the sheet. **Leaf category** (`category.children` is `[]`, BR-018-18): no aside, no sheet and no Filters button; the results take the full width with §3's grid (5 columns at `lg`, 6 at `xl`). A price range carried over from the previous page still applies and shows as the active filter chip, whose `x` removes it.
     - **Aside**, a `Card` (`p-4`), sticky under the header (`lg:sticky lg:top-[calc(var(--size-header-stf)+44px+16px)]`), `max-h` to the viewport bottom with `overflow-y-auto`. Sections 24 px apart, each headed `text-md font-semibold`:
       - **Sub-categories** (browse only, not at a leaf; CategoryTree, E-2), heading "Danh mục con" / "Subcategories". Only the current category's direct sub-categories, from `category.children`, in file order; the rest of the tree is not shown (AC-018-3.5, feature-spec Q18). A disclosure-navigation list (nested `ul`s, not `role="tree"`): each row is a 44 px `flex` with, for a non-leaf (`isLeaf: false`), a 44 px `ghost` icon button (`chevron-right`, rotated 90° when open, `aria-expanded`, `aria-controls` the child list, `aria-label` "Mở {name}" / "Expand {name}"), then the name as a link to `/categories/{id}` (`text-sm text-text-secondary`, wraps, 44 px leaf rows get a 44 px spacer for alignment). Deeper levels indent 16 px per level. Every row starts closed; opening a row loads its children on demand, level by level (AC-018-3.5). Pressing a name at any level opens that category, replacing the current one and keeping price and sort (AC-018-3.6); the list is then that category's sub-categories. No row is highlighted: the current category is the `h1` and the last breadcrumb level. All levels in file order (Catalog `position`).
       - **Price range** (PriceFilter), heading "Khoảng giá" / "Price range". Two `MoneyInput`s on one row, labels "Từ" / "From" and "Đến" / "To" (visually hidden; the placeholders "Từ" / "Đến" carry them visibly), an en-dash between; under them a full-width `Button variant="secondary"` "Áp dụng" / "Apply", and, when a bound is set, a `ghost` "Xóa" / "Clear" beside it. Apply writes the bounds to the URL and restarts from page 1 (AC-018-6.2); both empty clears the filter. Min above max: see *price range invalid*.
     - **Results**: ProductGrid of ResultCards. Beside the aside the columns are 2 below `sm`, 3 at `sm`, 4 at `md` (no aside yet), 3 at `lg`, 4 at `xl`, 5 at `2xl` (E-2: §3's grid assumes full width). Then the "Load more" block as on SCR-STF-001: "Đang hiển thị {shown} / {total} sản phẩm" / "Showing {shown} of {total} products" and "Xem thêm" / "Load more" (AC-018-2.6, BR-018-6).
- **ResultCard** (ProductCard, design.md §4.7, with E-1), shared with SCR-STF-001. One link to `/products/{productId}` (AC-018-5.4), no nested controls:
  1. Image placeholder: `aspect-square bg-bg-subtle`, radius xl on the top corners, a 32 px lucide `image` in `text-text-muted` centred, `aria-hidden` (BR-018-11).
  2. Title (`text-sm text-text-primary`, 2 lines) ← `title`, as written.
  3. Price (`text-md font-semibold text-commerce-price tabular-nums`) ← `price.min`, or "{min} – {max}" when `price.min.amount ≠ price.max.amount` (AC-018-5.2), each through the shared money formatter (vi `150.000 ₫`, en `₫150,000`). Long ranges wrap after the dash.
  4. Meta, `text-xs text-text-muted`: a 14 px lucide `star` outline and "Chưa có đánh giá" / "No reviews yet" (AC-018-5.1); under it the shop name ← `shop.name`, one line, truncated; omitted while `shop.name` is null (technical-design §3.1).
  5. Sold out (`soldOut: true`, AC-018-5.3): the placeholder icon at 60 % opacity and a neutral `Badge` "Hết hàng" / "Sold out" in the image's top-left corner, on `bg-bg-surface` with `border-border-default` so it reads on the `bg-bg-subtle` placeholder. Card position unchanged (BR-018-10). Neutral, not error (design.md §7; same tone as SCR-STF-003).
  - Hover `shadow-md` and a 1 px lift (none under reduced motion).
- **Content & data mapping** (technical-design §3.1, §5.5):
  - `GET /v1/search` (`searchProducts`) with `q` (keyword) or `categoryId` (browse) or neither (all products), plus `minPrice`, `maxPrice`, `currency=VND`, `sort`, `page`:
    - grid ← `items[]` (`productId`, `title`, `shop.name`, `price.min`, `price.max`, `soldOut`);
    - count and "Load more" ← `page.total`, `page.page`;
    - breadcrumb and title (browse) ← `category.name`, `category.path[]`; sub-categories (left list and chips) ← `category.children[]` (`id`, `name`, `isLeaf`); a leaf ← `category.children` is `[]`.
  - Deeper levels of the left list ← Catalog `GET /v1/categories?parentId={id}` (`listCategories`, `id`, `name`, `isLeaf`), called from the search feature's `api.ts` (technical-design §5.5). Loaded levels are cached for the session.
  - URL ⇄ state through `searchQuery.ts`: the page number is never in the URL (BR-018-12). Values a user did not type (a hand-edited link: blank `q`, `sort=relevance` without `q`, min above max, a non-integer price) are dropped and the URL replaced, with no message.
  - Errors: `400 search.price_range_invalid` → *price range invalid* (only reachable if the client check is bypassed); `404 common.not_found` → *category not found*; `503 common.dependency_unavailable` and network failures → *error*; any other `400` → *error*.
- **Conformance:** corrected; escalations E-1 to E-3 approved and applied (2026-12-07). FilterPanel's sections are reduced to the two in scope (attributes and rating are out of scope, feature-spec §4); its bottom-sheet button is labelled "Bộ lọc (n)" / "Filters (n)" as in design.md (the feature-spec's "Filter" panel). The category section is an expandable list, which design.md had no pattern for → **E-2**; narrowed on 2026-12-07 (feature-spec Q18) from the whole tree to the current category's sub-categories. Breadcrumb is specified for SEL only → **E-3**. ResultCard → **E-1**.
- **Mockup:** `Browse.dc.html`, `Keyword.dc.html`, `States.dc.html`, `Mobile.dc.html`.

### default
Browse and keyword as composed above, with results.

### loading
First load: breadcrumb (browse: a 200 × 16 px Skeleton until `category` arrives; keyword: real), title (keyword: real; browse: a Skeleton bar), count as a 80 px Skeleton, 12 Skeleton cards. The left list shows 6 Skeleton rows until `category` arrives (it comes with the results). A change of sort or price replaces the grid with Skeleton cards while header, chips and aside stay; the count region has `aria-busy="true"`. "Load more" in progress: the Button's loading state, cards stay.

### no results
`page.total: 0` (AC-018-6.1, AC-018-3.8, AC-018-8.6): breadcrumb, header ("0 sản phẩm"), sub-categories and aside (if any) stay; the grid area shows the §4.4 empty block, lucide `search-x`, "Không tìm thấy sản phẩm phù hợp" / "No matching products", then:
- keyword: "Thử từ khóa ngắn hơn hoặc khác đi, hoặc bỏ bớt bộ lọc nhé." / "Try shorter or different keywords, or remove some filters.";
- browse: "Danh mục này chưa có sản phẩm phù hợp. Thử bỏ bộ lọc giá hoặc xem danh mục khác." / "Nothing matches in this category yet. Try removing the price filter or another category.".

CTA: with a price bound set, `secondary` "Xóa bộ lọc giá" / "Clear price filter"; otherwise `secondary` "Về trang chủ" / "Go to home".

### price range invalid
Apply with min above max (AC-018-4.6, BR-018-9): no request; both MoneyInputs take the error border; under them, `role="alert"`, `text-xs text-feedback-error-fg` with `alert-circle`: "Giá tối thiểu phải nhỏ hơn hoặc bằng giá tối đa." / "The minimum price must not be above the maximum price." (technical-design §3.7). Results, URL and count stay as they were. Editing either field clears the error on the next Apply.

### category not found
`404` on browse: no breadcrumb trail beyond Home, no aside; centred §4.4 block, lucide `folder-x`, `h1` "Không tìm thấy danh mục" / "Category not found", "Danh mục này không tồn tại hoặc đã bị gỡ." / "This category doesn't exist or has been removed.", `primary` "Về trang chủ" / "Go to home". Document title "HiveSpace".

### error
`503` or a network failure: header stays; the left list needs `category`, so on a first load it is not shown until Retry succeeds (on a later failure, such as a sort change, the aside stays); the grid area shows the error Alert "Không tải được kết quả. Vui lòng thử lại." / "Couldn't load results. Please try again." with **Retry**. In browse mode with no `category` yet, the breadcrumb shows Home only and the title "Danh mục" / "Category". A failed "Load more" shows the Alert under the cards, which stay. A row failing to load its children shows `text-xs text-feedback-error-fg` "Không tải được." / "Couldn't load." with a `ghost` `sm` "Thử lại" / "Retry" under that node; the rest of the page is unaffected.

### rate-limited
Not in this feature: the rate limit belongs to natural-language search (FEAT-019). Recorded as a gap.

- **Responsive notes (Mobile, below `lg`; AC-018-3.7):**
  - Breadcrumb, header, sub-category chips (one level, no expanding) and the active filter chip stay on the page.
  - The header row holds `Button variant="secondary"` with a 20 px `sliders-horizontal` icon, "Bộ lọc" / "Filters", and "(n)" when a price bound is set, then the sort `Select` (full width share). The button opens the shared `Modal` (a bottom sheet below `sm`, design.md §4.3; a 560 px panel from `sm` to `lg`) titled "Bộ lọc" / "Filters", holding the price section only. The footer holds `secondary` "Xóa bộ lọc" / "Clear filters" and `primary` "Áp dụng" / "Apply" (applies the price, closes). A min-above-max error shows in the sheet, which stays open.
  - At 360 px: cards in 2 columns; chips wrap; no horizontal scroll.
- **Decisions:**
  - *Sub-category list as disclosure navigation, not ARIA `tree`.* Driver: every node is a link that navigates; `role="tree"` would need roving focus and hides links from the links list. Rejected: `role="tree"`; a nested accordion without links.
  - *Sub-categories only, not the whole tree (user, 2026-12-07, feature-spec Q18).* Driver: the buyer asked for the list to show what is below the current category. Consequences: no chips beside the list from `lg`; a leaf has no left panel and no price filter (BR-018-18), which the user chose knowingly. Rejected: the whole tree with the path open; chips and list both on desktop.
  - *Price applies on a button, not on blur.* Driver: two fields form one filter; applying on each field would run a search with a half-typed range. Rejected: debounce on typing.
  - *All products mode.* `/search` with no `q` is the home feed's data with this page's filters (technical-design D-1, FR-SRCH-012). It is reached only by a link (a cleared keyword with a price filter); the header never submits blank.

## Cross-screen decisions

- **One ResultCard for both screens**, built as the shared `ProductCard` in `web/packages/ui` (design.md §4: never a local copy), with E-1's changes. `ResultCard.vue` in technical-design §5.5 is the thin wrapper that maps `SearchResult` to its props.
- **Category names** always `name[locale]`; titles and shop names as written (AC-018-1.3, BR-018-14).
- **Prices** only through the shared money formatter; ranges use an en-dash with a space either side, as on SCR-STF-003 and SCR-SEL-003.
- **New strings** (vi and en, NFR-L10N-004) live in the `search` and `home` locale namespaces; `common.searchPlaceholder` changes to the keyword placeholder above.
- **Load more** behaves the same on both screens: append, drop duplicates by `productId`, count from `page.total`, not in the URL.

## Escalations & open items

- **E-1 → ux-foundations (design.md §4.7 ProductCard). Approved by the user 2026-12-07; applied to design.md §4.7 and recorded in §9.** design.md shows a variant range as "từ 199.000 ₫" / "from 199.000 ₫" and an out-of-stock card with "Hết hàng / Out of stock". AC-018-5.2 needs the full range (lowest – highest) and BR-018-10 "Sold out", the wording SCR-STF-003 already uses. Its meta row also assumes ratings, sold count and shop location, none of which exist yet. Proposed amendment: (a) a range shows "{min} – {max}"; (b) the badge reads "Hết hàng" / "Sold out", neutral tone on `bg-bg-surface` with `border-border-default`, top-left; (c) until images (FEAT-036) and reviews (FEAT-033) exist: the image placeholder (`bg-bg-subtle` with a 32 px `image` icon) and "Chưa có đánh giá" / "No reviews yet"; (d) the meta row may carry the shop name. Needed by SCR-STF-001 and SCR-STF-002. No token change.
- **E-2 → ux-foundations (design.md §4.7 FilterPanel; new CategoryTree). Approved by the user 2026-12-07; applied to design.md §4.7 and recorded in §9.** design.md's FilterPanel lists category as a section but has no pattern for an expandable category list. AC-018-3.5 and 3.6 need one (narrowed on 2026-12-07 to the current category's sub-categories, feature-spec Q18), and BR-018-7 says one category at a time, no counts. Proposed: a **CategoryTree** pattern (disclosure navigation: 44 px rows, a chevron toggle button with `aria-expanded` for non-leaves, the name as a link, 16 px indent per level, current node `bg-brand-50 text-brand-700` with `aria-current="page"`, lazy children with an inline Spinner and an inline retry). Also: the FilterPanel's category section is the tree and shows on category browse only; the sheet title is "Bộ lọc" / "Filters"; beside the 260 px panel the product grid drops to 3 columns at `lg`, 4 at `xl`, 5 at `2xl`. Needed by SCR-STF-002. No token change.
- **E-3 → ux-foundations (design.md §4.5 and §4.7: CategoryBar, HeroBanner, CategoryTile, Breadcrumb on STF). Approved by the user 2026-12-07; applied to design.md §4.5 and §4.7 and recorded in §9.** ux-foundations lists CategoryBar and HeroBanner as specified in design.md §4.7, but §4.7 has neither, and Breadcrumb is marked SEL only. Proposed additions: **CategoryBar** (one 44 px line, links, items that do not fit are hidden, never a scrollbar; AC-018-8.1, 8.2); **HeroBanner** (static, `bg-brand-950` with on-brand text, `text-title-lg` heading, one secondary `lg` CTA, decorative illustration from `md`); **CategoryTile** (bordered xl tile, 64/80 px image at radius md or the `bg-bg-subtle` placeholder, 2-line centred name); **Breadcrumb** for both surfaces (drop "(SEL)"; STF trails wrap). Needed by SCR-STF-001 and SCR-STF-002. No token change.
- **O-1 → ux-foundations (inventory, non-blocking).** The SCR-STF-002 row lists natural-language results, chips and the rate-limited state (FEAT-019) and lacks *category not found* and *price range invalid*. The SCR-STF-001 row's "category bar" is now the strip in the shell, on every page. Proposed: add the two states; note the strip as shell.
- **O-2 → design.md §4.7 SearchBar (with FEAT-019).** The natural-language placeholder and recent queries wait for FEAT-019; this feature uses "Tìm sản phẩm" / "Search products" and no dropdown.
- **For implementation:** `ProductCard`, `CategoryTree` and `Breadcrumb` do not exist in `web/packages/ui` yet; build them there in T11 (design.md §4: shared components only).
