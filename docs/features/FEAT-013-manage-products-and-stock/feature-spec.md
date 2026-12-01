# Feature Spec: FEAT-013 — Manage products and stock

> Feature from: docs/implementation-plan.md · Epic: E3 Catalog
> Implements: FR-CAT-006, FR-CAT-007, FR-CAT-008, FR-CAT-009, FR-CAT-010, FR-INV-010, FR-INV-011 · Uses: FR-CAT-002..005, FR-CAT-020, FR-CAT-022, FR-CAT-023 (same product rules as create, FEAT-012), FR-SHOP-011 (reactivation), FR-ROLE-003, FR-ROLE-004, FR-INV-001, FR-CUR-002, FR-LOC-004 · Realizes: UC-006 (main 1, 2, 3; alt 2a, 2b; exc 1a, 3a, 3b, 3c) · Screens: SCR-SEL-003, SCR-SEL-004 (edit mode)
> Status: Agreed
> Signed off: 2026-11-30
> Date: 2026-11-30

## 1. Summary
A seller who has listed products (FEAT-012) can find them in their own product list, edit everything they entered at creation (category, title, description, attributes, options, variants, prices), keep each variant's stock right, and take a product off sale and put it back. Without this, a listing can never be corrected, restocked or withdrawn, so stock and prices drift away from reality as soon as the first order comes in.

## 2. User stories

### US-013-1: See my products
As a seller, I want a list of my own products with their status, prices and stock, so that I can see at a glance what I sell and what needs attention.
Traces: FR-CAT-010, FR-ROLE-004, UC-006 main 1

Acceptance criteria:
- **AC-013-1.1** Given a seller with products, when they open the product list, then it shows only their own shop's products, 20 per page, the most recently updated first.
- **AC-013-1.2** Given the product list, then each row shows the title, the category name (in the seller's language), the status (Active or Inactive), the price range, the total available stock and the number of variants.
- **AC-013-1.3** Given a product whose variants cost 150,000 ₫ and 220,000 ₫, then its price range shows "150.000 ₫ – 220.000 ₫" in vi and "₫150,000 – ₫220,000" in en; when all variants cost the same, a single price shows.
- **AC-013-1.4** Given products titled "Áo thun cotton" and "Quần jean", when the seller searches "áo thun", then only "Áo thun cotton" is listed; the search ignores case.
- **AC-013-1.5** Given the status filter, when the seller picks Active, Inactive or Out of stock, then only products in that group are listed; All lists every product.
- **AC-013-1.6** Given a product whose every variant has 0 available, then it is listed under Out of stock; a product with at least one variant in stock is not.
- **AC-013-1.7** Given a seller with no products, then the list says they have no products yet and offers "Create product".
- **AC-013-1.8** Given a search or filter that matches nothing, then the list says nothing matches and offers to clear the search and filter.
- **AC-013-1.9** Given a seller with 45 products, then the list has 3 pages and the seller can move between them.
- **AC-013-1.10** Given a product was just created, when the confirmation appears, then it also offers "View my products", which opens the product list (FEAT-012 AC-012-1.2, amended).

### US-013-2: Edit a product
As a seller, I want to change anything I entered when I created a product, so that the listing stays correct.
Traces: FR-CAT-006, FR-CAT-002..005, FR-CAT-020, FR-CAT-022, FR-CAT-023, FR-ROLE-004, UC-006 main 1, 2, 3; exc 1a, 3b, 3c

Acceptance criteria:
- **AC-013-2.1** Given a seller's own product, when they open it from the product list, then the editor shows its current category, title, description, attribute values, options, variants with price and stock, and its status.
- **AC-013-2.2** Given the editor, when the seller changes the title, description, attribute values or a variant's price and saves, then the changes are kept and the product list shows them.
- **AC-013-2.3** Given an edit that breaks any product rule from FEAT-012 (BR-012-3, BR-012-4, BR-012-5, BR-012-7, BR-012-12), when the seller saves, then nothing is saved and each problem is named at its own field, in the seller's language.
- **AC-013-2.4** Given a product with the option "Màu" (Đỏ, Xanh), when the seller adds the value "Vàng" and saves with a price and stock for it, then the product has three variants and Đỏ and Xanh keep their price and stock.
- **AC-013-2.5** Given a product with the option "Màu" (Đỏ, Xanh, Vàng) and no stock reserved for Vàng, when the seller removes Vàng and saves, then the product has two variants and Vàng is no longer offered to buyers.
- **AC-013-2.6** Given a variant with 3 units reserved, when the seller removes it and saves, then nothing is saved and the seller is told the variant has 3 units reserved.
- **AC-013-2.7** Given a product with only the option "Màu", when the seller adds the option "Size", then every existing variant is replaced by the new combinations, each needing its own price and stock, and the seller is told the old variants' price and stock will not carry over before saving.
- **AC-013-2.8** Given a product whose options are being replaced (an option added or removed), when any old variant has reserved stock, then nothing is saved and the reserved quantity is stated.
- **AC-013-2.9** Given a removed variant that was on an earlier order, when the buyer or seller views that order, then the order still shows the variant as bought, with its price at the time.
- **AC-013-2.10** Given the seller has entered attribute values, when they pick a different category, then they are asked to confirm that the attributes will be cleared; if they confirm, the new category's attribute fields show blank and its required ones must be filled before saving; if they cancel, nothing changes.
- **AC-013-2.11** Given the seller has unsaved changes in the editor, when they try to leave it, then they are asked to confirm losing their changes; if they confirm, the product stays as it was.
- **AC-013-2.12** Given the seller opened a product and it was changed elsewhere afterwards (for example in another tab), when they save, then nothing is saved, they are told the product changed meanwhile, and they are offered to reload its latest version.
- **AC-013-2.13** Given a product of another shop, when a seller tries to open or change it, then they are refused and nothing changes; a signed-in user without the Seller role is refused the same way.
- **AC-013-2.14** Given an Inactive product, when the seller edits it and saves, then the changes are kept and it stays Inactive.

### US-013-3: Keep my stock right
As a seller, I want to set the stock of each variant, from the editor or straight from the product list, so that buyers can only buy what I really have.
Traces: FR-CAT-007, FR-INV-010, FR-INV-001, FR-INV-011, UC-006 main 2, 3; exc 3a

Acceptance criteria:
- **AC-013-3.1** Given a variant with on-hand 10 and nothing reserved, when the seller sets its stock to 40, then its on-hand is 40 and its available is 40.
- **AC-013-3.2** Given the editor, then each variant shows its on-hand, reserved and available quantities.
- **AC-013-3.3** Given a variant with on-hand 10 and 4 reserved, when the seller sets its stock to 3, then nothing changes and the seller is told 4 units are reserved.
- **AC-013-3.4** Given a variant with on-hand 10 and 4 reserved, when the seller sets its stock to 4, then its on-hand is 4 and its available is 0, so it shows as sold out.
- **AC-013-3.5** Given the product list, when the seller opens a product's quick stock edit, then they can set each variant's stock there without opening the editor, under the same rules.
- **AC-013-3.6** Given a stock value outside 0–999,999 whole units, when the seller saves it, then it is refused with the limit stated.
- **AC-013-3.7** Given the seller set a variant's stock from 10 to 40, then a stock movement is recorded with the time, the change (+30) and that it was a seller adjustment.
- **AC-013-3.8** Given an Inactive product, when the seller sets a variant's stock, then the change is kept.

### US-013-4: Take a product off sale and back
As a seller, I want to deactivate a product and later reactivate it, so that I can stop selling it without losing it or my order history.
Traces: FR-CAT-008, FR-CAT-009, FR-SHOP-011, UC-006 alt 2a, 2b

Acceptance criteria:
- **AC-013-4.1** Given an Active product, when the seller chooses Deactivate, then they are asked to confirm; if they confirm, it is Inactive; if they cancel, it stays Active.
- **AC-013-4.2** Given an Inactive product, then buyers no longer find it in browse or search and cannot add it to a cart.
- **AC-013-4.3** Given an Inactive product that is on an existing order, then the order still shows it and can be completed as usual.
- **AC-013-4.4** Given an Inactive product and a shop with a pickup address and payout details, when the seller chooses Reactivate, then it is Active and buyers can find it again.
- **AC-013-4.5** Given an Inactive product and a shop missing its pickup address or payout details, when the seller chooses Reactivate, then it stays Inactive and the seller is told what is missing, with a link to the shop settings.
- **AC-013-4.6** Given the product list, then Deactivate or Reactivate can be chosen from a product's row as well as from the editor.

## 3. Business rules
| ID | Rule | Source |
| :-- | :-- | :-- |
| BR-013-1 | A seller sees and changes only their own shop's products; anyone else (another seller, a user without the Seller role) is refused. | FR-ROLE-003, FR-ROLE-004, UC-006 exc 1a |
| BR-013-2 | Every product rule that applies at creation applies to an edit too: limits, options and the full grid of variants, value uniqueness, category and attribute rules, the plain-text description (BR-012-3..5, BR-012-7, BR-012-12, BR-012-14). | FR-CAT-005, FR-CAT-006 / Q1, Q2 |
| BR-013-3 | Within an existing option, the seller may add and remove values; added combinations need their own price and stock, kept combinations keep theirs. | FR-CAT-006 / Q1 |
| BR-013-4 | Adding or removing a whole option replaces all variants: the old ones are removed and the seller enters price and stock for each new combination. | Q5 |
| BR-013-5 | A variant cannot be removed while it has reserved stock; the reserved quantity is stated. A removed variant is no longer offered to buyers but stays on the orders that contain it, with the price paid. A removed value added back later is a new variant with no carried-over price or stock. | FR-INV-010 (same reasoning) / Q1, Q5 |
| BR-013-6 | Stock is set as a new on-hand total, from the editor or the product list's quick stock edit, within 0–999,999 whole units, and never below the variant's reserved quantity. Available = on-hand − reserved. | FR-CAT-007, FR-INV-001, FR-INV-010 / Q3 |
| BR-013-7 | Every stock change (seller adjustment, reserve, release, consume) is recorded with time, change and reason; the seller sees only the current on-hand, reserved and available numbers, not the history. | FR-INV-011 / Q7 |
| BR-013-8 | Deactivating needs the seller's confirmation; an Inactive product is hidden from browse and search and cannot be added to a cart, but stays on existing orders. There is no hard delete. | FR-CAT-008 / Q6 |
| BR-013-9 | Reactivating is publishing: it needs the shop's pickup address and payout details, otherwise it is refused and the missing parts are named. | FR-CAT-009, FR-SHOP-011 / Q6 |
| BR-013-10 | An Inactive product can be edited and have its stock set like an Active one; only Deactivate and Reactivate change the status. | Q9 |
| BR-013-11 | A save based on an out-of-date view of the product is refused: nothing is saved and the seller is offered the latest version. | Q8 |
| BR-013-12 | The product list shows the seller's own products, 20 per page, most recently updated first; it searches titles ignoring case and filters by All, Active, Inactive or Out of stock. A product is Out of stock when none of its variants has stock available. The price range is the lowest to the highest variant price (a single price when they are equal); stock is the total available. | FR-CAT-010 / Q4 |
| BR-013-13 | Changing a price affects only future purchases; orders already placed keep the price they were placed at. | FR-CUR-003, FR-CAT-006 |

## 4. Out of scope
- **Showing changes in browse and search within 60 s** (FR-CAT-018, FR-NLS-007, UC-006 main 3 "search and embedding refreshed") — FEAT-018 and FEAT-019. FEAT-013 makes the change; those features make search follow it.
- **Product images** (FR-CAT-011, FR-MEDIA-003, FR-MEDIA-005) — FEAT-036.
- **What a cart shows** when a product is deactivated, a variant removed or a price changed — FEAT-021 (FR-CART). FEAT-013 only prevents new cart additions (AC-013-4.2).
- **Reserve, release and consume** themselves — FEAT-017 and the order features; FEAT-013 records the seller's adjustments and honours reserved quantities.
- **A stock history screen** — not in the MVP (Q7).
- **Bulk actions, sort by price or stock, category filter** on the product list — not in the MVP (Q4).
- **Low-stock list on the dashboard** (SCR-SEL-002) — not assigned to a feature yet.
- **Deleting a product** — no hard delete in the MVP (FR-CAT-008 notes).
- **Notifications** — no one is notified when a product is edited, restocked, deactivated or reactivated.

## 5. Q&A log
| # | Asked by | Question | Answer | Date | Change made |
| :-- | :-- | :-- | :-- | :-- | :-- |
| Q1 | Agent | After creation, can the seller change the variant structure (add or remove option values or options)? | Add and remove, same limits as create; a removed variant stays on orders; removal is refused while it has reserved stock. | 2026-11-30 | BR-013-3, BR-013-5; AC-013-2.4–2.6, 2.9 |
| Q2 | Agent | Can the seller move a product to a different category? | Yes, with the same confirm-and-clear as create (BR-012-14). | 2026-11-30 | BR-013-2; AC-013-2.10 |
| Q3 | Agent | How and where does the seller change stock? | Set the new on-hand total, in the editor or as a quick edit from the list; refused below reserved (FR-INV-010). | 2026-11-30 | BR-013-6; US-013-3 |
| Q4 | Agent | What does the product list offer? | 20 per page, last updated first, title search, status filter (All / Active / Inactive / Out of stock); rows show title, category, status, price range, total stock, variant count. | 2026-11-30 | BR-013-12; US-013-1 |
| Q5 | Agent | Adding or removing a whole option: what happens to existing variants? | Replace the grid: old variants removed (refused while any has reserved stock), seller enters price and stock for the new combinations. | 2026-11-30 | BR-013-4; AC-013-2.7, 2.8 |
| Q6 | Agent | Which checks apply to deactivate and reactivate? | Confirm on deactivate; reactivation counts as publishing and is refused when the shop is not ready (FR-SHOP-011). | 2026-11-30 | BR-013-8, BR-013-9; US-013-4 |
| Q7 | Agent | Does the seller see the stock movement history (FR-INV-011)? | Recorded, not shown. | 2026-11-30 | BR-013-7; AC-013-3.7 |
| Q8 | Agent | If the product changed after the seller opened it, what happens on save? | Refuse and offer to reload; no silent overwrite. | 2026-11-30 | BR-013-11; AC-013-2.12 |
| Q9 | Agent | Can an Inactive product be edited and restocked? | Yes; status changes only through deactivate and reactivate. | 2026-11-30 | BR-013-10; AC-013-2.14, 3.8 |
| Q10 | Agent | Should FEAT-012's create confirmation also offer "View my products"? | Yes; amend FEAT-012 AC-012-1.2 (needs a new FEAT-012 sign-off). | 2026-11-30 | AC-013-1.10; FEAT-012 AC-012-1.2 amended, FEAT-012 spec back to Draft |
| Q11 | Agent | Amend UC-006 with alt 2b (reactivate, shop check), exc 3b (variant with reserved stock) and exc 3c (changed meanwhile)? | Amend UC-006. | 2026-11-30 | UC-006 updated; SRS 0.22 (§6) |

Open, deferred: none.

## 6. SRS amendments
| ID | Change | Before → after | SRS version |
| :-- | :-- | :-- | :-- |
| UC-006 | Modified | Adds alt 2b (reactivate; refused when the shop has no pickup address or payout details), exc 3b (removing a variant, or replacing all variants, while a removed variant has reserved stock is refused with the reserved quantity), exc 3c (the product changed since it was opened: nothing saved, reload offered); traces add FR-INV-011 and FR-SHOP-011. No FR text changed. | 0.22 |

## 7. For detailed design
- How Catalog knows a variant's reserved quantity when the seller removes it or sets its stock (Inventory owns it), and what the seller sees if that check is briefly unavailable.
- Whether a quick stock edit from the list counts as "the product changed" for AC-013-2.12, or stock and product details are checked separately.
- A stock change racing a buyer's reservation: the rule is never below reserved (FR-INV-004, FR-INV-010); how the check and the write stay together.
- What "removed" means for a variant in storage (kept for order history, AC-013-2.9) and how Inventory's stock row for it is retired.
- How title search matches Vietnamese text (accents typed or not) — AC-013-1.4 asks only for ignoring case.
- Protection against applying the same save twice on a double submit or retry.
