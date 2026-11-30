# UI Design: FEAT-013 — Manage products and stock

> Feature from: docs/implementation-plan.md · Pairs with: technical-design.md · Business spec: feature-spec.md (Agreed 2026-11-30)
> Screens: SCR-SEL-003 (new), SCR-SEL-004 (edit mode added to FEAT-012's create mode) · Mode: per-feature · Status: Verified · Date: 2026-11-30
> Strategy: **code-native** for both screens. No design tool is connected and the manifest policy is `code-native`. SCR-SEL-003 adapts `references/hivespace.web/apps/seller/src/pages/Products/ProductListPage.vue`; SCR-SEL-004 extends [FEAT-012's spec](../FEAT-012-create-a-product-with-variants-and-stock/ui-design.md#scr-sel-004--product-editor), which stays the base for everything not restated here.
> **Visual mockups (reference for implementation; the spec below wins on any difference):** committed copies in [mockups/](mockups/) and the live canvas https://claude.ai/artifact/H7WRrAXMuYBJfhT5j248Bw (private to the owner).
> - `Main.dc.html`: SCR-SEL-003 populated list, desktop, in the seller shell (one row Inactive, one out of stock).
> - `ListStates.dc.html`: loading, no products, nothing matches, error, Out of stock filter unavailable.
> - `QuickStock.dc.html`: the quick stock modal with a below-reserved error.
> - `ListMobile.dc.html`: 390 px, rows as stacked cards.
> - `Edit.dc.html`: SCR-SEL-004 edit mode, Price and stock card with on hand, reserved and available, a new row and the removal note.
> - `EditErrors.dc.html`: changed elsewhere, reserved-stock refusal, Inventory unavailable.
> - `Dialogs.dc.html`: the deactivate confirm, the replace-variants confirm, and the reactivate refusal (shop not ready).
> - `canvas.json`: layout index.
>
> Light theme and English only. States not drawn: Vietnamese copy, dark mode, saving (button loading), the editor's loading skeleton and not-found state, the quick stock loading and stock-unavailable states, the leave-guard and category-change dialogs (FEAT-012, unchanged copy apart from the body line given below), success toasts, and the FEAT-012 confirmation with "View my products" (one added button, described below).

## SCR-SEL-003 — Product list

- **Strategy & source:** code-native (this section is the design), adapted from the reference page.
- **Route:** `/products` (`product-list`) inside `SellerLayout`. The sidebar's "Products › Product list" item points here (technical-design §2 divergence 4: not `/product/list`). `page`, `q` and `status` live in the route query, so the back button and a reload keep the view.
- **Reference delta** (from `ProductListPage.vue`):
  - **Kept:** a search input and a status filter above one table; price range and stock columns; edit and row actions; a footer with "Showing x–y of n" and the pager.
  - **Dropped:**
    - the delete (trash) action: there is no hard delete (BR-013-8); Deactivate replaces it;
    - the "Refresh" button: the list refetches on every query change and after each row action;
    - the full-area spinner for loading: a skeleton table replaces it (design.md §4.4);
    - the `Select` for status: `Tabs` replace it (U-24).
  - **Added:** the category under the title, the status badge, the variant count, the quick stock action, the two empty states, and the error states.
  - **Changed:** page size 10 → 20 (BR-013-12); all raw palette classes (`gray-*`, `blue-500`) become role tokens.
- **Composition** (desktop, `lg` and up). Content area `p-4 md:p-6`, full width of the content area (no `max-w`; the table uses it):
  1. **`PageHeader`:** breadcrumb "Home / Products", title "Products", right: a `primary` `Button` "Create product" (`plus` icon) → `/products/new`.
  2. **Notice slot** (one at a time, above the card; each is an inline `Alert`, see the states below): reactivation refused, a row action failed, or stock unavailable.
  3. **`Card`**, `p-0` with the table flush to its edges:
     - **Toolbar** (`p-4`, `border-b border-border-default`), one row, wrapping below `md`:
       - `Tabs` (design.md §4.5), labelled "Status": **All**, **Active**, **Inactive**, **Out of stock**. No counts (the API returns none; design.md allows counts only "when known").
       - Right-aligned: `Input` type `search`, 280 px from `md`, `control-sm` on desktop, with a leading `search` icon (16 px), placeholder "Search by product name", `maxlength` 120, accessible name "Search products". Typing is debounced 300 ms; Enter applies at once. A `ghost` `iconOnly` "Clear search" (`x`) shows inside the field while it has text.
     - **Table** (design.md §4.5 Table; header `bg-bg-subtle text-xs font-medium uppercase text-text-muted`, rows 56 px min, `border-b border-border-default`, hover `bg-bg-subtle`). Columns:

       | Column | Content | Width / align |
       | :-- | :-- | :-- |
       | Product | the title as a `Link` (`text-sm font-medium text-text-primary`, hover `text-text-link`) → `/products/{productId}`; below it the category name in `text-xs text-text-muted` | flexible, min 280 px, left |
       | Status | `Badge`: Active `success`, Inactive `neutral` (U-25) | 120 px, left |
       | Price | the price range, `tabular-nums`, `text-text-primary` (not `commerce-price`: this is the seller's own data, not a sale price) | 200 px, right |
       | Stock | total available, `tabular-nums`; `0` shows as "0" plus a `warning` `Badge` "Out of stock"; `null` shows "—" | 140 px, right |
       | Variants | `variantCount`, `tabular-nums` | 96 px, right |
       | (actions, header visually hidden "Actions") | a `secondary` `sm` `Button` "Stock" (`package` icon) and a `ghost` `iconOnly` `sm` `Button` "More actions for {title}" (`more-horizontal`) opening a `DropdownMenu` | 140 px, right |

       The `DropdownMenu` items: **Edit** (`pencil`) → `/products/{productId}`; **Deactivate** (`eye-off`) for Active, or **Reactivate** (`eye`) for Inactive. Deactivate is not styled destructive: it is reversible (design.md §4.6 reserves the error tone for destructive items).
     - **Footer** (`p-4`, `border-t border-border-default`): left, muted "Showing {from}–{to} of {total}"; right, `Pagination` (design.md §4.5; current page `bg-action-primary-bg`). Hidden when `total` ≤ 20 (one page) apart from the count line, which stays.
- **Quick stock modal** (opened by "Stock"): `Modal` 560 px through `useModal()`, title "Set stock", subtitle the product title in `text-sm text-text-muted`.
  - **Body:**
    - Help line: "Enter the new total on hand for each variant. It can't go below what's reserved. 0–999,999."
    - A compact table (Table rules, `control-sm` inputs on desktop): **Variant** (the combination "Đỏ / M", or "Default" for a product with no options), **Reserved**, **Available**, **On hand** (an `Input`, `inputmode="numeric"`, right-aligned, accessible name "{combination} on hand"). Reserved and available are `text-text-muted tabular-nums` and recompute available as the seller types (on hand − reserved, not below 0, shown in `text-feedback-warning-fg` when it reaches 0).
    - Up to 50 rows; the body scrolls within `max-h-[60vh]`, with the header row sticky.
  - **Footer:** a `secondary` "Cancel" and a `primary` "Save stock". "Save stock" is disabled until at least one on-hand value differs from what was loaded; it sends only the changed rows.
  - **States:**
    - *loading:* three `Skeleton` rows while `getMyProduct` runs.
    - *stock unavailable* (`variants[].stock` is `null`): an inline warning `Alert` "Stock can't be loaded right now." with **Retry**, and the inputs are disabled.
    - *saving:* "Save stock" is `loading`; the inputs are disabled; Esc and the scrim do not close it (design.md §4.3).
    - *error:* a `409 catalog.stock_reserved` shows each detail under its row's input (`variants[k].onHand` maps to the k-th sent entry), with the server message ("4 units are reserved; stock cannot be set below that."). A `400` shows the range message the same way. A `409 catalog.product_changed` (a variant was removed meanwhile) shows an error `Alert` "This product changed meanwhile." with **Reload**, which refetches the product into the modal. A `503` or network error shows an error `Alert` "We couldn't save the stock. Try again." and keeps the values.
    - *saved:* the modal closes, a success `Toast` reads "Stock saved", and the list refetches its current page (the row's Stock column updates; the row does not move, technical-design D-12).
- **Content & data mapping** (technical-design §3):
  - **List:** `GET /v1/seller/products?page&q&status` (`listMyProducts`) → `items[]`:
    - Product ← `title`; category line ← `category.name.vi` or `.en` by the UI locale (AC-013-1.2);
    - Status ← `status`;
    - Price ← `priceRange.min` and `.max` through the shared money formatter: "150.000 ₫ – 220.000 ₫" (vi) or "₫150,000 – ₫220,000" (en), one price when `min.amount = max.amount` (AC-013-1.3). The en-dash has a space either side;
    - Stock ← `availableStock` (`null` → "—", AC-013-1.2, technical-design D-7);
    - Variants ← `variantCount`;
    - footer ← `page.page`, `page.pageSize`, `page.total`; the page count is `ceil(total / 20)` (AC-013-1.9).
  - **Tabs** → `status` = `all` | `active` | `inactive` | `out_of_stock` (AC-013-1.5). Changing a tab or the search resets `page` to 1.
  - **Search** → `q`, trimmed; an empty value removes the parameter (AC-013-1.4).
  - **Quick stock:** `GET /v1/seller/products/{productId}` (`getMyProduct`) → `variants[].optionValues`, `.stock {onHand, reserved, available}`; save → `PUT /v1/seller/products/{productId}/stock` (`setMyProductStock`) `{variants: [{variantId, onHand}]}` for changed rows → `200 StockList` (AC-013-3.5).
  - **Deactivate / Reactivate:** `PUT /v1/seller/products/{productId}/status` (`setMyProductStatus`) `{status: "inactive" | "active"}` → `200 ProductStatusResult`; the list refetches. `409 catalog.shop_not_ready` → the *reactivation refused* notice from its `details` codes (AC-013-4.5).
  - **`401` / `403`:** as the other seller pages (`/bff/login?returnUrl=/products…`; `403` → `session.refresh()`, and the guard reroutes).
- **Conformance:** corrected (the reference's raw palette classes, its spinner loading and its delete action; see the reference delta). Composes `PageHeader`, `Card`, `Tabs`, `Input`, `Table`, `Badge`, `Button`, `DropdownMenu`, `Pagination`, `Modal`/`ConfirmModal`, `Alert`, `Toast`, `Skeleton`, all specified in design.md. One non-blocking open item (O-1, the product status badge tones).
- **Built in this feature:** `Table` is specified in design.md §4.5 but absent from `web/packages/ui`. It is built there in T12, never as an app-local copy (design.md §4).
- **Mockup:** `Main.dc.html`, `ListStates.dc.html`, `QuickStock.dc.html`, `ListMobile.dc.html`, and the deactivate and refusal parts of `Dialogs.dc.html`.

### default
- The populated table on `status=all`, page 1, as composed above. The "All" tab is selected (`aria-selected="true"`).
- Focus goes to the `h1` (router focus rule). The query string changes are `router.replace` for the search (no history entry per keystroke) and `router.push` for tabs and pages.

### loading
The toolbar renders at once; the table body shows 5 `Skeleton` rows in the column shape (a 60 % title bar with a 30 % category bar under it, a 64 px badge, number bars right-aligned). The footer is hidden. On a refetch after a tab, search or page change, the old rows stay at `opacity-60` with `aria-busy="true"` on the table instead of collapsing to skeletons, so the page does not jump.

### no products
When `total` is 0 and no `q` and `status=all`: the toolbar is hidden and the card body is the design.md §4.4 empty block:
- 48 px `package` icon in `text-text-muted`;
- title "No products yet";
- line "Products you create appear here, with their price and stock.";
- a `primary` `Button` "Create product" → `/products/new` (AC-013-1.7).

### filtered empty
When `total` is 0 with a `q` or a `status` other than `all`: the toolbar stays; the card body shows the empty block with a `search-x` icon, title "No products match", the line 'Nothing matches "{q}" in {tab name}.' (or "Nothing is in {tab name}." without `q`), and a `secondary` `Button` "Clear search and filter", which removes `q` and sets `status=all` (AC-013-1.8). A page past the last (an old link) shows the same block with the line "This page is empty." and the button "Go to page 1".

### error
- **List failed** (network, `5xx`): an error `Alert` in the card body, "We couldn't load your products." with the muted support-code line and **Retry**. The toolbar stays usable.
- **Out of stock filter unavailable** (`503 common.dependency_unavailable` on `status=out_of_stock`, technical-design TAC-013-5): an error `Alert` "Stock can't be checked right now, so the Out of stock filter isn't available. Try again, or choose another filter." with **Retry**. The tab stays selected.
- **Stock unavailable on a page** (any item has `availableStock: null`): an info `Alert` in the notice slot, "Stock numbers are unavailable right now. They show as — until they're back." No Retry button; the next refetch clears it.
- **`400`** (a hand-edited query such as `status=sold`): the SPA drops the invalid parameter and reloads with the default; no message.

### row action states
- **Deactivate:** a `ConfirmModal` (400 px):
  - title 'Deactivate "{title}"?';
  - body "Buyers won't find it in browse or search and can't add it to a cart. Orders already placed aren't affected. You can reactivate it at any time.";
  - buttons `secondary` "Keep active" and `danger` "Deactivate" (AC-013-4.1). Cancel sends nothing.
  - On success: a success `Toast` "Product deactivated"; the row's badge turns Inactive (the list refetches).
- **Reactivate:** no confirmation (it only publishes again). On success: a success `Toast` "Product is active again".
- **Reactivation refused** (`409 catalog.shop_not_ready`): a warning `Alert` in the notice slot:
  - title "Finish shop setup to reactivate products";
  - body listing what is missing from the `details` codes: "Pickup address", "Payout details", or both;
  - action link "Go to pickup and payout" → `/settings/pickup-payout` (AC-013-4.5).

  It stays until dismissed or the next successful action. The row stays Inactive.
- **Action failed** (network, `5xx`, or a `404` for a product removed meanwhile): an error `Alert` in the notice slot, "We couldn't update "{title}". Try again." The list refetches.
- While a status call runs, that row's actions are disabled and its "More actions" button shows a 16 px `Spinner`.

- **Responsive notes:**
  - **Below `lg`:** the shell's off-canvas sidebar; the table keeps its columns and scrolls horizontally inside the card from `md` to `lg` if needed (Product keeps its 280 px minimum).
  - **Below `md`:** each row becomes a stacked card (design.md §4.5 Table rule), `p-4`, `border-b`:
    - the title link and the status badge on the first line;
    - the category in muted text;
    - a definition list in two columns: "Price" / value, "Stock" / value, "Variants" / value;
    - the actions on the last line: "Stock" (`secondary`, 44 px) and "More actions" (44 px).

    The toolbar stacks: the tabs (scrolling horizontally) above a full-width search. The footer stacks the count above the pager.
  - **Below `sm`:** "Create product" moves under the title, full width (design.md §3 page shell). The quick stock modal becomes a bottom sheet (design.md §4.3), and its table becomes one block per variant: the combination as a heading, "Reserved {n} · Available {n}" in muted text, and the on-hand input at 44 px.
  - **Touch:** `control-sm` (36 px) is desktop only; on touch layouts the search, the row buttons and the pager are 44 px (design.md §3).
- **Accessibility notes:**
  - The table has a visually hidden `caption` "Your products, page {n} of {m}". The price, stock and variants headers are right-aligned with their cells.
  - The tabs are `role="tablist"` with arrow-key movement; the table region is their `tabpanel`.
  - The result count line is `aria-live="polite"`, so a search announces "Showing 1–3 of 3".
  - The "Out of stock" stock badge is text, not colour only; "—" has a visually hidden "unknown".
  - Row action buttons name their product ("Set stock for {title}", "More actions for {title}").

## SCR-SEL-004 — Product editor (edit mode)

- **Strategy & source:** code-native. Edit mode extends [FEAT-012's spec](../FEAT-012-create-a-product-with-variants-and-stock/ui-design.md#scr-sel-004--product-editor): the same page, cards, picker, combobox, matrix, client checks, error mapping and responsive rules. Only the differences are specified here.
- **Route:** `/products/:productId` (`product-edit`). The list's title link and its "Edit" item open it.
- **Composition** (differences from create mode):
  1. **`PageHeader`:** breadcrumb "Home / Products / {title}" ("Products" links to `/products`, keeping the list's last query), title "Edit product" with the status `Badge` (Active `success`, Inactive `neutral`) beside it. Right: a `secondary` `Button` "Deactivate" (`eye-off`) when Active, or "Reactivate" (`eye`) when Inactive (AC-013-4.6).
  2. **Notice slot** under the header, one `Alert` at a time: shop not ready (on reactivate), changed elsewhere, save failed, stock unavailable.
  3. **Card "Category", "Basic information", "Attributes":** unchanged, filled from the product (AC-013-2.1). The shop-readiness alert of create mode does **not** show on load: an edit saves without the shop check (only reactivation is publishing, BR-013-9).
  4. **Card "Price and stock":**
     - **The option editor** is unchanged, filled from `options[]`.
     - **`VariantMatrix` in edit mode.** Columns: one per option, then "Price (₫)", "On hand", "Reserved", "Available".
       - "On hand" is the editable stock `Input` (`control-sm`), filled from `stock.onHand`.
       - "Reserved" and "Available" are read-only text, `text-text-muted tabular-nums`, right-aligned. Available recomputes as on hand − reserved while typing, and shows in `text-feedback-warning-fg` with the word "Sold out" when it is 0 (AC-013-3.2, 3.4).
       - A **new** row (a combination not yet saved) shows an `info` `Badge` "New" after its option values, and "—" for reserved and available. Its price and on-hand start empty and are required.
       - A kept row whose on-hand input differs from the loaded value shows a 6 px `bg-action-primary-bg` dot before its input and the visually hidden text "changed" (only changed stock is sent, technical-design D-4).
       - The "Set for all" header row works as in create mode: Apply fills price and/or on hand into every row.
     - **No options:** the single "Price" and "On hand" fields, with the muted line "Reserved {n} · Available {n}" under On hand.
     - **Removal note:** when the grid no longer contains some saved variants, a muted line under the table with a `minus-circle` icon: "{n} variants will be removed when you save: {list}." (up to 5 combinations, then "and {k} more"). It reads `aria-live="polite"`.
     - **Replacement warning:** after the seller confirms an option change (see *replacing all variants*), a warning `Alert` at the top of the card: "All {n} current variants will be replaced when you save. Enter a price and stock for each new combination." It stays until the save, or until the options are back to the saved ones.
     - Under the table: muted "{n} variants · up to 50" (unchanged).
  5. **Sticky footer bar:**
     - left, muted: Active → "Changes go live as soon as you save."; Inactive → "This product is inactive. Saving keeps it inactive." (AC-013-2.14);
     - right: `secondary` "Cancel" (→ `/products`, through the leave guard) and `primary` "Save changes".
- **Content & data mapping** (technical-design §3):
  - **Load:** `GET /v1/seller/products/{productId}` (`getMyProduct`) → `ProductDetail`: `categoryId` and `category` for the Category card (its path from `GET /v1/categories/{id}`, `getCategory`, as in create mode, which also gives the attribute definitions); `title`, `description`; `attributes[]` (`attributeId`, `valueIds`, `texts`) into the attribute fields; `options[]`; `variants[]` (`variantId`, `optionValues`, `price`, `stock`); `status`; `version`.
  - **Save:** `PUT /v1/seller/products/{productId}` (`updateMyProduct`) with the header `Idempotency-Key` (one per editing session, reused on a retry after a network error or `5xx`, renewed after a `200`) and the body built as for create, plus:
    - `version` = the version loaded (or the last `ProductStatusResult.version`);
    - `variants[k].variantId` for each row whose combination was loaded (kept), none for new rows; after a confirmed option change, no ids at all (AC-013-2.7);
    - `variants[k].stock`: new rows always; kept rows only when their on-hand input changed.
  - **`200 ProductDetail`** → the form reloads from the response; a success `Toast` "Changes saved". The page stays on the editor.
  - **`400`** → the FEAT-012 field mapping, plus `version` and `Idempotency-Key` → the page-level error; `variants[k].variantId` and `variants[k].optionValues` (`catalog.variant_not_found`, `catalog.variant_combination_changed`) → the *changed elsewhere* notice, because they only happen when the stored product moved.
  - **`409 catalog.stock_reserved`** → per detail: `variants[k].stock` (`catalog.stock_below_reserved`) on that row's On hand cell; `variants[{variantId}]` (`catalog.variant_has_reservations`) in the *reserved stock* alert, named by the removed row's combination (kept from the loaded product).
  - **`409 catalog.product_changed`** → the *changed elsewhere* notice (AC-013-2.12).
  - **`503 common.dependency_unavailable`** → the *stock unavailable on save* notice.
  - **Status:** `PUT …/status` (`setMyProductStatus`), as on the list; the `version` from `ProductStatusResult` replaces the held one, so the next save is not a false conflict.
- **Conformance:** pass. Edit mode composes design.md components only (`VariantMatrix` gains read-only columns, an arrangement of existing cells, not a new component; `Badge`, `Alert`, `ConfirmModal`). Open item O-1 applies to the header badge.
- **Mockup:** `Edit.dc.html`, `EditErrors.dc.html`, and the replace and refusal parts of `Dialogs.dc.html`.

### default (edit)
The form filled from the product, not dirty. "Save changes" is enabled; client checks run on submit as in create mode. Focus goes to the `h1`.

### loading (edit)
`Skeleton` blocks in the shape of the four cards (a 44 px bar for the category, two field bars, a 2 × 2 attribute grid, 4 table rows). The header shows the breadcrumb "Home / Products" and the title "Edit product" without the badge or the status button.

### not found
`404 common.not_found` (another shop's product, a removed id or a malformed link, AC-013-2.13): the design.md §4.4 empty block inside the shell: `package-x` icon, title "Product not found", line "It may have been removed, or it belongs to another shop.", a `secondary` "Back to products" → `/products`. No product data is shown.

### stock unavailable
- **On load** (`variants[].stock` is `null`): a warning `Alert` at the top of the Price and stock card, "Stock can't be loaded right now. You can still save other changes." with **Retry** (refetches `getMyProduct`). The kept rows' On hand inputs are disabled and Reserved and Available show "—". New rows stay editable (their save needs Inventory and may then be refused, below).
- **On save** (`503`): an error `Alert` in the notice slot, "We couldn't save because stock is unavailable right now. Nothing was saved. Try again." The form keeps every value and the key (a retry is safe, technical-design D-3).

### replacing all variants
In edit mode, when saved variants exist, **"Add option"** and **"Remove option"** first open a `ConfirmModal` (400 px):
- title "Replace all variants?";
- body "Adding an option replaces all {n} current variants. Their price and stock won't carry over; you'll enter them for each new combination. Variants with reserved stock can't be removed." ("Removing an option …" for remove);
- buttons `secondary` "Keep variants" and `danger` "Replace variants".

Keep: nothing changes. Replace: the option is added (or removed), the grid rebuilds with every row new and empty, the variant ids are dropped, and the replacement warning shows (AC-013-2.7). Renaming an option or adding and removing values inside an existing option does not ask: kept combinations keep their ids, price and stock (BR-013-3, AC-013-2.4). The create-mode rule that moves a single price into every row on the first option (FEAT-012 *options and variants*) does not apply in edit mode once saved variants exist; the confirm replaces it.

### error (edit)
- **Client and `400` errors:** as create mode (summary `Alert` titled "Fix {n} problems to save" at 3 or more).
- **Below reserved** (`catalog.stock_below_reserved`): the On hand cell is outlined in error and the message shows under the row: "4 units are reserved; stock cannot be set below that." (AC-013-3.3).
- **Reserved stock on a removed variant** (`catalog.variant_has_reservations`): an error `Alert` at the top of the Price and stock card, titled "Some variants can't be removed yet", listing one line per detail, "{combination}: {server message}" (for example "Vàng: This variant has 3 units reserved and can't be removed yet."), and the line "Add the value back, or try again after the reservations end." Nothing was saved (AC-013-2.6, 2.8).
- **Changed elsewhere** (`409 catalog.product_changed`): an error `Alert` in the notice slot, titled "This product was changed elsewhere", body "Your changes weren't saved. Reload to see the latest version; the changes you made here will be discarded.", and a `secondary` `sm` `Button` **Reload**. Reload refetches the product, resets the form and the dirty state (no leave guard), and keeps the key. Focus moves to the alert (AC-013-2.12).
- **Network or other `5xx`:** an error `Alert` "We couldn't save your changes. Try again." with the support-code line; values and key kept.

### saving (edit)
"Save changes" is `loading`; the form `fieldset` and the header status button are disabled until the response.

### status change
- **Deactivate:** the same `ConfirmModal` as the list. On success the badge turns Inactive, the button becomes "Reactivate", the footer note changes, and a success `Toast` "Product deactivated" shows. Unsaved form edits are kept (status and form are separate requests).
- **Reactivate:** no confirm; on success the badge turns Active and a `Toast` "Product is active again" shows.
- **Reactivation refused** (`409 catalog.shop_not_ready`): a warning `Alert` in the notice slot, title "Finish shop setup to reactivate this product", the missing parts, and the link "Go to pickup and payout" → `/settings/pickup-payout` (AC-013-4.5).

### leaving with unsaved changes (edit)
The FEAT-012 leave guard applies with the body "Your changes will be lost. The product stays as it was." (AC-013-2.11). The category-change confirm applies unchanged (AC-013-2.10).

- **Responsive notes:** as create mode. Below `md`, each variant card shows the combination heading (with the "New" badge), Price and On hand fields, and the muted line "Reserved {n} · Available {n}". Below `sm` the header status button moves under the title next to the badge, full width.
- **Accessibility notes:** the Reserved and Available cells are plain text in the row; each On hand input's description (`aria-describedby`) is "Reserved {n}, available {n}", so a screen-reader user hears the limit while typing. The removal note and the replacement warning are announced politely; the error alerts use `role="alert"`.

### published (FEAT-012 create confirmation, amended)
The FEAT-012 *published* card gains a third action, in this order: `secondary` "Back to dashboard", `secondary` "View my products" (→ `/products`), `primary` "Create another product" (AC-012-1.2 amended, AC-013-1.10). The buttons wrap to two lines below `sm` (full width, primary first).

## Cross-screen decisions
- **U-24. Status filter as `Tabs`, not a `Select`.** Driver: four fixed, mutually exclusive groups that a seller switches between often; design.md §4.5 Tabs is the system's filter pattern for SEL lists (the order list, SCR-SEL-005, uses the same). Rejected: the reference's `Select`, which hides the choices behind a click.
- **U-25. Product status tones: Active `success`, Inactive `neutral`; Out of stock `warning` on the stock cell, not a status.** Driver: Out of stock is a stock condition across both statuses (BR-013-12, technical-design §3.2), so it marks the number, not the product's status. Same tints as design.md's order status table. Recorded as open item O-1.
- **U-26. Quick stock in a modal, not inline cells in the list.** Driver: a product has up to 50 variants and each row of the list is a product; the modal shows reserved and available beside the input (BR-013-6) and saves all changes atomically (technical-design §3.6). Rejected: an inline single field per row (only works for products without options); a drawer (design.md has no drawer component beyond the sidebar).
- **U-27. Status changes are immediate actions, outside "Save changes".** Driver: the status has its own endpoint and the form never sends it (BR-013-10, AC-013-2.14); a header button makes that visible. Deactivate confirms; reactivate does not (AC-013-4.1 asks only for the former).
- **U-28. Replacing variants asks first, when the option is added or removed.** Driver: AC-013-2.7 wants the seller told before saving that price and stock will not carry over; asking at the moment of the change, with the warning kept on the card, is earlier and more reversible than a confirm on save. Rejected: a confirm on save only (the seller would have typed 20 new prices before learning it).
- **U-29. After a save the seller stays in the editor.** Driver: technical-design §5.8 renews the key and keeps the version from the response; staying lets the seller keep correcting. The breadcrumb and Cancel lead back to the list.
- **U-30. FEAT-012's U-22 revisited:** the confirmation now also leads to the list, as FEAT-012 foresaw.

## Escalations & open items
- **Escalations:** none. Every element composes design.md components; no token, colour or component outside the system is used.
- **O-1 (toward ux-foundations, non-blocking):** design.md §4.3 maps Badge tones for order status only. This feature uses Active `success`, Inactive `neutral`, and a `warning` "Out of stock" stock badge (U-25). Proposed: add a "Product status" row set beside the order status mapping in §4.3. Implementation proceeds with U-25 meanwhile.
- **O-2 (implementation scope):** `Table` (design.md §4.5) is not yet in `web/packages/ui`; T12 builds it there.
- **O-3 (manifest correction):** SCR-SEL-002's gap "low-stock variants" was attributed to FEAT-013; feature-spec §4 leaves it unassigned. The manifest gap now says "not assigned to a feature".
