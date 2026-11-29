# UI Design: FEAT-012 — Create a product with variants and stock

> Feature from: docs/implementation-plan.md · Pairs with: technical-design.md
> Screens: SCR-SEL-004 (new, create mode; FEAT-013 adds edit mode) · Mode: per-feature · Status: Verified · Date: 2026-11-29 (re-verified after the design.md amendment of the same day)
> Strategy: **code-native**, an adapt spec of `references/hivespace.web/apps/seller/src/pages/Products/UpsertProductPage.vue` (reference plus the delta below). No design tool is connected and the manifest policy is `code-native`.
> Inputs decided with the user on 2026-11-29: a cascading-column category picker, a searchable combobox for list attributes, and a "set for all" row on the variant table.
> **Visual mockups (reference for implementation; the spec below wins on any difference):** committed copies in [mockups/](mockups/) and the live canvas https://claude.ai/artifact/4XnnBDYApJhdbXLRb6sVbi (private to the owner).
> - `Main.dc.html`: filled form with two options and the variant table, desktop, in the seller shell.
> - `Picker.dc.html`: the category picker dialog, three levels open.
> - `Combobox.dc.html`: the combobox (design.md §4.2): an open list with the "Use" item, multiple values as chips, no matches.
> - `Errors.dc.html`: the summary alert, field, attribute and table-cell errors, and the over-50 warning.
> - `NotReady.dc.html`: the shop-not-ready alert with Publish disabled.
> - `Published.dc.html`: the confirmation.
> - `Mobile.dc.html`: 390 px, variants as stacked cards.
> - `canvas.json`: layout index.
>
> Light theme and English only. States not drawn: Vietnamese copy, dark mode, saving (button loading), the attribute loading and error states, the category with no attributes, the leave-guard and category-change dialogs (standard ConfirmModal), and the category picker below `sm`.

## SCR-SEL-004 — Product editor

- **Strategy & source:** code-native (this section is the design), adapted from the reference page.
- **Route:** `/products/new` inside `SellerLayout`, where the sidebar's "Products › Add product" item already points.
- **Reference delta** (from `UpsertProductPage.vue`):
  - **Kept:**
    - grouped cards;
    - dynamic attribute fields by kind;
    - the option groups with their value lists;
    - the variant table with price and stock per combination;
    - single price and stock fields when there are no options.
  - **Dropped:**
    - the currency select (VND is the only enabled currency, FR-CUR-002);
    - the SKU column (no SKU in FR-CAT-002);
    - the Quill rich-text editor (the description is plain text, BR-012-12);
    - the image cards, both "images by SKU" and product images (FEAT-036);
    - the two-column layout (U-15).
  - **Changed:**
    - the flat category select becomes the column picker (U-17);
    - attribute selects become comboboxes (U-18);
    - the footer has one primary action, "Publish product" (U-16).

- **Composition** (desktop, `lg` and up). Content area `p-4 md:p-6`, one column `max-w-5xl`, cards 24 px apart:
  1. **`PageHeader`:** breadcrumb "Home / Products / Add product", title "Add product".
  2. **Shop-readiness `Alert`** (warning), only when the shop is not ready (see *shop not ready*).
  3. **Card "Category"** (header: title). Body:
     - **When none is chosen:** muted text "No category chosen yet." and a `primary-outline` `Button` "Choose category".
     - **When chosen:** the path as text, `text-sm text-text-primary`, with the levels separated by a `chevron-right` icon (16 px), for example "Thời trang nữ › Áo › Áo thun", and a `secondary` `Button` "Change".
     - Help text: "Pick the most specific category. It decides which attributes you fill in."
     - Field error slot below.
  4. **Card "Basic information"**:
     - `Input` "Product name" (required, `maxlength` 120). Help text: "10–120 characters. Buyers see it exactly as you write it." A live counter "{n} / 120" sits right-aligned on the help line.
     - `TextArea` "Description" (required, `rows` 8, `maxlength` 5000, `hint`). Help text: "20–5,000 characters. Plain text; line breaks are kept." Counter "{n} / 5,000".
  5. **Card "Attributes"** (header: title, then muted "Fields marked * are required."). Body: a grid of fields, 2 columns from `md`, in the category's attribute order (`getCategory` `attributes[]`). By kind:
     - **`kind: text`:** `Input` (`maxlength` 100). Help text: "Up to 100 characters."
     - **`kind: list`, `selection: single`:** `Combobox` single (U-18; design.md §4.2 Combobox).
     - **`kind: list`, `selection: multiple`:** `Combobox` multiple. Chosen values show as removable chips inside the control. Help text: "Choose up to {maxValues}." The chip count is part of the help line: "2 of 5 chosen".
     - **`allowsCustomValue: true`:** the combobox list ends with an option 'Use "{typed text}"' whenever the typed text (cleaned) matches no value ignoring case. Choosing it adds the typed text as a chip, or as the value for single selection. Help text gains: "Pick from the list or type your own."
     - Value labels use `name.vi` or `name.en` by the UI locale (FR-LOC-007). Seller-typed text shows as typed.
  6. **Card "Price and stock"** (header: title):
     - **Option editor:** for each option (0–2), a bordered block (`border border-border-default rounded-lg p-4`) with:
       - `Input` "Option name" (`maxlength` 20, placeholder "e.g. Colour") and a `ghost` `iconOnly` `Button` "Remove option" (`trash-2`);
       - the values: a vertical list of `Input`s (`maxlength` 30). Each has a `ghost` `iconOnly` "Remove value" (`x`). The list always ends with one empty input, placeholder "Add a value", and typing into it adds a new empty one below (the reference pattern, U-19). Help text: "Up to 20 values."
     - Below the blocks: a `secondary` `Button` "Add option" (`plus`). It is disabled at 2 options, with the help text "Up to 2 options, such as colour and size." (AC-012-3.7).
     - **No options:** two fields side by side: `MoneyInput` "Price" (required, `₫` suffix) and `Input` "Stock" (required, `inputmode="numeric"`). Help texts: "1.000 ₫ – 100.000.000 ₫" (the locale's own format) and "0–999,999. 0 shows as sold out."
     - **With options:** the `VariantMatrix` (design.md §4.8):
       - Columns: one per option (header = option name), "Price (₫)", "Stock".
       - Rows: one per combination in grid order, first option outer.
       - The header has a second row, labelled "Set for all", with a `MoneyInput` and a stock `Input` (`control-sm`) and a `secondary` `sm` `Button` "Apply" (U-21). Apply fills every row's price and/or stock from the non-empty bulk fields, then clears the bulk fields. Rows stay editable.
       - Cells use `MoneyInput` and `Input` at `control-sm`. Each cell's accessible name is "{combination} price" / "{combination} stock".
       - Under the table: muted "{n} variants · up to 50".
  7. **Sticky footer bar** (`sticky bottom-0`, `bg-bg-surface border-t border-border-default`, `p-4`, the full width of the content area):
     - left: muted "Your product goes live as soon as you publish it." (BR-012-1);
     - right: a `secondary` `Button` "Cancel" (goes to the dashboard, through the leave guard) and a `primary` `Button` "Publish product".
- **Category picker** (opened by "Choose category" or "Change"): `Modal` 720 px through `useModal()`, title "Choose a category".
  - **Body:** a row of columns, each 220 px wide, `max-h-[420px]` and scrolling on its own. The row scrolls horizontally when deeper than three levels.
  - **Columns:** column 1 lists the roots (`listCategories()`). Choosing an item loads its children (`listCategories(parentId)`) into the next column and removes any columns to the right.
  - **Items:** 40 px `button`s at radius lg, `text-sm`. A non-leaf shows a trailing `chevron-right`; the chosen item in each column is `bg-brand-50 text-brand-600` (dark `bg-brand-950 text-brand-300`) with `aria-pressed="true"`.
  - **Above the columns:** the breadcrumb of the current choice.
  - **Footer:** muted "Selected: {path}" (or "Choose down to the last level."), a `secondary` "Cancel" and a `primary` "Use this category". The primary is enabled only when the last chosen item is a leaf (`isLeaf`, FR-CAT-003, AC-012-1.3).
  - **Loading and errors:** a column that is loading shows a 20 px `Spinner` (an area under 120 px, design.md §4.4). A column that fails shows an inline error `Alert` with **Retry**.
  - **Re-opening:** the picker re-opens on the current choice, with its columns restored.
- **Content & data mapping** (technical-design §3):
  - **Categories:** `GET /v1/categories?parentId=` (`listCategories`) for the picker columns: `name`, `isLeaf`, `position`.
  - **Attributes:** `GET /v1/categories/{id}` (`getCategory`) on confirming a leaf. Its `path` feeds the Category card text; `attributes[]` (`required`, `kind`, `selection`, `maxValues`, `allowsCustomValue`, `values[]`) drive the Attributes card.
  - **Shop readiness:** `GET /v1/shops/me` (`getMyShop`, FEAT-010) on page load → `setup.pickupAddress`, `setup.payout` for the readiness alert (U-20).
  - **Publish:** `POST /v1/seller/products` (`createProduct`) with `Idempotency-Key`, which is generated once per form session and reused on a retry after a network error or 5xx. The body is built as follows:
    - `categoryId`;
    - `title` and `description` as typed;
    - `attributes[]`: for each filled attribute, `attributeId`, `valueIds` (picked) and `texts` (typed text, or the free-text value); empty attributes are omitted;
    - `options[]` as `{name, values}`, empty trailing inputs dropped;
    - `variants[]` in grid order: `optionValues`, `price {amount, currency: "VND"}`, `stock`. With no options, there is one variant with `optionValues: []`.
  - **`201 ProductCreated`** → the *published* state: `title`, `variantCount`, `totalStock`.
  - **`400 common.validation_failed`** → `details[].field` mapped to inputs:
    - `categoryId` → the Category card;
    - `title`, `description`;
    - `attributes[{id}]` → that attribute's field;
    - `options` → the "Add option" row;
    - `options[i].name`, `options[i].values` and `options[i].values[j]` → those inputs;
    - `variants` → an error line under the table;
    - `variants[k].price` and `variants[k].stock` → those cells (row k in grid order);
    - `Idempotency-Key` → the page-level error (not user-fixable).

    The message comes from `details[].message` (server-localized, with the limit filled in).
  - **`409 catalog.shop_not_ready`** → the *shop not ready* state, from `details` codes.
  - **`401` / `403`:** as the other seller pages (`/bff/login?returnUrl=/products/new`; `403` → `session.refresh()`, and the guard reroutes).
- **Conformance:** pass, with one correction (re-verified 2026-11-29 after design.md adopted E-1 to E-3):
  - **Corrected:** none of the reference's raw palette classes (`text-gray-700`, `border-gray-300`, `border-l-blue-500`) are carried over; all colour uses role tokens.
  - **Escalations resolved:** E-1 `Combobox` (now design.md §4.2), E-2 `ProductForm` and E-3 `VariantMatrix` (now design.md §4.8) were adopted as proposed, so this spec conforms as written.
  - **Built in this feature** (specified in design.md, absent from `web/packages/ui` so far): `Modal`/`ConfirmModal` with `useModal()` (ADR-0022 native dialog), `MoneyInput`, `VariantMatrix`, `Skeleton`.
- **Mockup:** `Main.dc.html` (filled form, desktop), `Picker.dc.html` (category picker), `Errors.dc.html` (validation errors), `NotReady.dc.html` (shop not ready), `Published.dc.html` (confirmation), `Mobile.dc.html` (390 px).

### default
- Empty form, with the Category card in its "none chosen" form. The Attributes card shows a muted "Choose a category to see its attributes." The Price and stock card starts with no options (single price and stock).
- "Publish product" is enabled; client checks run on submit.
- Focus goes to the `h1` (router focus rule).

### category chosen
The Category card shows the path and "Change". The Attributes card loads (`Skeleton`: two rows of two 44 px fields) and then renders the fields. If the leaf has no attributes (its own or inherited, FR-CAT-023), it shows a muted "This category has no attributes to fill." and the card stays.

### changing category
"Change" opens the picker directly when no attribute has a value. When any attribute has a value, confirming a different leaf first opens a `ConfirmModal` (400 px):
- title "Change category?";
- body 'The attributes you filled for "{current leaf name}" will be cleared. Name, description, price and stock stay.';
- buttons `secondary` "Keep category" and `danger` "Change category".

Keep: the old category and values stay (AC-012-1.19). Change: the attributes are cleared and the new leaf's fields render blank. Confirming the same leaf changes nothing.

### options and variants
- Adding the first option replaces the single price and stock fields with the table. A price and stock already entered move into every row.
- Adding or removing a value or an option rebuilds the grid at once (AC-012-2.3).
- A row whose combination still exists keeps its price and stock, matched by the option values ignoring case (U-19). New rows start empty.
- Removing the last option returns to the single fields, keeping the first row's values.
- Two values that are equal ignoring case show "This value is already used." on the second one, and the grid treats it as a duplicate. Client and server agree on this (AC-012-3.4).
- More than 50 combinations: the table is replaced by a warning `Alert`, "{a} × {b} = {n} combinations. A product can have at most 50 variants. Remove some values." (AC-012-3.5). Publish is still allowed, and the server's error is shown at the same place.

### error
- **Client checks** run on blur and on submit (design.md §4.2) and mirror technical-design §3.2:
  - the required category;
  - title 10–120 and description 20–5,000, counted as code points after NFC (technical-design D-6), so the counters match the server;
  - required attributes, the multi-value maximum and the 100-character text limit;
  - option name and value limits;
  - price 1,000–100,000,000;
  - stock 0–999,999.

  Messages use the same wording as the server catalogue, for example "Enter at least 10 characters." and "Choose up to 5."
- **Server field errors** appear on their fields. With 3 or more errors, a summary error `Alert` titled "Fix {n} problems to publish" sits at the top of the form; each item is a link that focuses its field. Otherwise the first invalid field is focused. Table cell errors outline the cell and show the message under the table row, in `text-xs text-feedback-error-fg`.
- **Network or 5xx:** an error `Alert` above the form, "We couldn't publish your product. Try again.", with the muted support-code line. Values are kept, and the retry reuses the same `Idempotency-Key`.

### shop not ready
- **On load**, when `getMyShop` says a part is missing, a warning `Alert` shows under the header:
  - title "Finish shop setup to publish products";
  - body listing what is missing: "Pickup address", "Payout details", or both;
  - action link "Go to pickup and payout" → `/settings/pickup-payout` (AC-012-4.4).
- The form stays fillable. "Publish product" is disabled with the help line "Finish shop setup first." (U-20).
- **A `409 catalog.shop_not_ready` on publish** (snapshot lag, technical-design §8) shows the same `Alert`, built from the `409` details. Publish stays enabled so the seller can retry once Catalog has caught up.

### saving
"Publish product" is `loading` (`aria-busy`, width kept); the form `fieldset` is disabled until the response. A repeat click is blocked (design.md §4 Loading).

### published
- The form is replaced by a centred `Card`, `max-w-xl`:
  - a 48 px `check-circle` in `text-feedback-success-icon`;
  - title "Product published" (`text-lg font-semibold`);
  - the product's `title` (`text-sm text-text-primary`, shown as entered);
  - the line "{variantCount} variants · {totalStock} in stock" (with plural forms through i18n);
  - actions: a `secondary` "Back to dashboard" (→ `/`) and a `primary` "Create another product", which resets the form and generates a new `Idempotency-Key` (AC-012-1.2).
- The URL stays `/products/new`. A reload shows an empty form.

### leaving with unsaved changes
- **When the guard applies:** while the form is dirty (any field changed from its initial value) and the product is not published.
- **Router navigation** (sidebar, Cancel, breadcrumb) opens a `ConfirmModal`:
  - title "Leave this page?";
  - body "What you entered will be lost. Nothing has been saved.";
  - buttons `secondary` "Stay" and `danger` "Leave".
- **Closing or reloading the tab** triggers `beforeunload` (the browser's own dialog).
- Behaviour follows AC-012-1.18.

- **Responsive notes:**
  - **Below `lg`:** the shell is the off-canvas sidebar; the cards are full width.
  - **Below `md`:**
    - attribute fields are one column;
    - the `VariantMatrix` becomes stacked cards, one per combination, headed by the combination ("Đỏ / M") with price and stock fields below;
    - the "Set for all" row becomes a card at the top.
  - **Below `sm`:** footer buttons are full width, stacked ("Publish product" first) and 44 px tall. The category picker becomes a bottom sheet that shows one column at a time: a "Back" `ghost` button and the breadcrumb on top, and tapping a non-leaf slides to its children.
  - **Touch:** table and bulk controls use 44 px (`control-sm` only on desktop, design.md §3).
- **Accessibility notes:**
  - The picker columns are `role="group"` with `aria-label` "Level {n}"; their items are buttons in tab order, and arrow keys move within a column.
  - The combobox follows the WAI-ARIA combobox pattern (`role="combobox"`, `aria-expanded`, `aria-activedescendant`, listbox options). Chips have a remove button labelled "Remove {value}".
  - The counters are `aria-live="polite"` only when within 10 of the limit.
  - The variant count line is `aria-live="polite"`.

## Cross-screen decisions
- **U-15. One column of cards, not the reference's two columns.** Driver: the variant table needs the full width (up to 2 option columns plus price and stock with the "Set for all" row), and a single column reads top-down in the order the seller works: category, then information, then attributes, then price. Rejected: the reference's `sm:grid-cols-2`, which squeezes the table into half the page.
- **U-16. One primary action: "Publish product"; no "Save draft".** Driver: BR-012-1 (creating is publishing, no drafts). design.md §4.8 lists "Save draft" in `ProductForm`; that conflicts with the spec, hence E-2.
- **U-17. Cascading columns for the category.** Driver: about 6,000 categories up to 8 levels deep, read one level at a time (FEAT-014 D-4); the user's choice of 2026-11-29. Below `sm` it degrades to one column at a time. Rejected: a flat select (unusable at this size); a single drill-down list on desktop (hides the sibling levels).
- **U-18. A searchable combobox for every list attribute.** Driver: lists of up to 1,000 values (BR-014-14), open lists that accept typed text (FR-CAT-022), and multi-value maxima (FR-CAT-020); the user's choice of 2026-11-29. One pattern for every list, short or long, so the seller never meets two controls for the same thing. Filtering is client-side over `getCategory`'s values, matched ignoring case and accents on the vi or en name.
- **U-19. Option values as a growing list of inputs; the grid keeps values by combination.** Driver: the reference pattern composes existing `Input`s, so no chip-input component is needed. Keeping prices when the grid changes avoids retyping 50 rows after adding one size.
- **U-20. Shop readiness shown up front.** Driver: FR-SHOP-011 and the UC-005 precondition. Telling the seller before they fill a long form respects their time. `getMyShop` is already used by the dashboard checklist. The `409` path covers the rare lag.
- **U-21. "Set for all" lives in the table header (design.md §4.8 `VariantMatrix`).** Driver: the user's choice of 2026-11-29 to add bulk fill, placed where design.md's matrix already specifies it. It is UI-only: it fills inputs and sends nothing by itself; no spec or contract change.
- **U-22. Confirmation in place, not a redirect.** Driver: no product list or product page exists yet (FEAT-013, FEAT-015). The spec's two actions are the only exits. FEAT-013 may lead to the list instead (feature-spec §4).
- **U-23. The FEAT-010 U-13 revisit:** the leave guard arrives here with `ConfirmModal`, which this feature builds.

## Escalations & open items
**Resolved 2026-11-29:** the user chose to amend design.md first, and all three amendments below were applied there as proposed (design.md §4.2, §4.8 and §9 "Amendments"). They are kept here as the record of why.
- **E-1 `Combobox` (new component, design.md §4.2).**
  - What: a searchable select, single or multiple (chips), with an optional "Use typed text" item.
  - Why: the system has `Select` and `MultipleSelect`, neither searchable, and no pattern lets a seller type a value outside the list.
  - Needed by: SCR-SEL-004 (attributes). Likely also by the STF FilterPanel attributes (FEAT-018).
  - Proposed anatomy: the `Input` shell (44 px, radius lg, `border-border-control`) with a chevron-down. A `shadow-lg` listbox panel, radius xl, max 8 visible options at 40 px, scrolling. The active option is `bg-bg-subtle`; the selected one has a check icon. Chips are `bg-bg-subtle text-text-primary`, radius sm, 24 px, with an `x` button. The empty filter result reads "No matches" in `text-text-muted`. The "Use …" item sits last, after a divider, with a `plus` icon.
- **E-2 `ProductForm` (design.md §4.8).** Change it to: cards Category, Basic information, Attributes, Price and stock (Images joins with FEAT-036); the sticky footer has "Publish product" only. Drop "Save draft" (BR-012-1) and the "Shipping" card, since no shipping fields exist in the SRS for products (shipping is per order, FR-SHIP).
- **E-3 `VariantMatrix` (design.md §4.8).** Drop the SKU column: FR-CAT-002 defines no SKU code. Keep the bulk row.
- **Implementation scope note:** `Modal`, `ConfirmModal` and `useModal()`, `MoneyInput`, `VariantMatrix` and `Skeleton` are specified in design.md but do not exist in `web/packages/ui` yet. Building them is part of FEAT-012 T12 (tasks.md), in `web/packages/ui`, never as app-local copies.
- **Route:** `/products/new` (the existing sidebar link) replaces technical-design §5.11's `/product/new` from ux-foundations' reference column. Technical-design §5.11 and tasks T12 are updated to match.
