# Feature Spec: FEAT-018 — Keyword search, category browse and home

> Feature from: docs/implementation-plan.md · Epic: E5 Search-AI
> Implements: FR-SRCH-001..012, FR-CAT-018, FR-CAT-021, FR-LOC-007 (category names) · Realizes: UC-007 · Screens: SCR-STF-001, SCR-STF-002
> Status: Agreed
> Signed off: 2026-12-07 · Amended: 2026-12-07 (Q18, agreed by the user at UI review)
> Date: 2026-12-07

## 1. Summary
Visitors and buyers can find products: they land on a home page with a banner, a grid of categories and the newest products, reach categories from a strip under the search bar, browse any category, or search by keyword, then narrow the results by price and sort them; on a category page they move through the category tree one category at a time. No sign-in is needed. It is the way into the product pages (FEAT-015) and, later, the cart.

## 2. User stories

### US-018-1: Land on the home page
As a visitor, I want a home page that shows the categories and the newest products, so that I can start shopping without knowing what to search for.
Traces: FR-SRCH-012, FR-CAT-021, FR-LOC-007, FR-SRCH-011, UC-007 (alt 1b)

Acceptance criteria:
- **AC-018-1.1** Given active products exist, when anyone opens the home page without signing in, then it shows the HiveSpace banner, below it a grid of every top-level category, and below that the first 20 active products, newest first.
- **AC-018-1.2** Given a top-level category with an image, when the home page shows the category grid, then its tile shows that image and the category name; a top-level category without one shows a placeholder image.
- **AC-018-1.3** Given the user's language is vi or en, then category names and the banner text show in that language; product titles and shop names show as the seller wrote them.
- **AC-018-1.4** Given more than 20 active products, when the user presses "Load more", then the next 20 newest are added below the first ones.
- **AC-018-1.5** Given no active products, when the home page opens, then the banner and category grid show and the feed says there are no products yet.
- **AC-018-1.6** Given the user presses the banner's call to action, then the page moves to the category grid.
- **AC-018-1.7** Given the user presses a tile in the category grid, then that category's browse results open (US-018-3).

### US-018-2: Search by keyword
As a visitor, I want to type words and see the products that match, so that I find what I have in mind quickly.
Traces: FR-SRCH-001, FR-SRCH-002, FR-SRCH-006, FR-SRCH-008, FR-SRCH-011, UC-007 (main, alt 1a)

Acceptance criteria:
- **AC-018-2.1** Given an active product titled "Áo khoác gió nam", when anyone searches "áo khoác", then the product is in the results.
- **AC-018-2.2** Given a product whose description, not title, contains the keyword, when the user searches it, then the product is in the results.
- **AC-018-2.3** Given an active product titled "Áo khoác gió nam", when the user searches "ao khoac" (no diacritics), then the product is in the results.
- **AC-018-2.4** Given an Inactive product whose title matches, when the user searches it, then it is not in the results.
- **AC-018-2.5** Given a keyword search, then results are ordered by relevance unless the user picks another sort order.
- **AC-018-2.6** Given more than 20 matches, then the first 20 show with the total number of matches, and "Load more" adds the next 20.
- **AC-018-2.7** Given the search box is empty or holds only spaces, when the user submits it, then no search happens and the page stays as it was.
- **AC-018-2.8** Given keyword results, then the breadcrumb shows `Home › Search for "<keyword>"`, and no category filter or category tree is shown.

### US-018-3: Browse a category
As a visitor, I want to open a category and see everything in it, so that I can look around a kind of product.
Traces: FR-SRCH-003, FR-SRCH-004, FR-SRCH-006, FR-SRCH-008, UC-007 (main)

Acceptance criteria:
- **AC-018-3.1** Given a category with sub-categories, when the user opens it, then the results hold the active products of that category and of every category below it.
- **AC-018-3.2** Given category browse with no keyword, then results are ordered newest first unless the user picks another sort order, and "relevance" is not offered.
- **AC-018-3.3** Given the user opens "Áo khoác" under "Thời trang nam", then the breadcrumb shows `Home › Thời trang nam › Áo khoác`, and pressing a level opens that level.
- **AC-018-3.4** Given a category with sub-categories, then all of its direct sub-categories are listed (on the left on a wider screen, above the results on a phone), and pressing one opens it; a category with no sub-categories shows no such list.
- **AC-018-3.5** Given the category browse page on a wider screen, then the left panel lists only the current category's direct sub-categories, each expandable to show its own sub-categories level by level; the rest of the category tree is not shown. Given a category with no sub-categories, then there is no left panel: no category list and no price filter.
- **AC-018-3.6** Given the user presses a category in the left list, at any level, then that category opens, replacing the current one; only one category applies at a time.
- **AC-018-3.7** Given a phone-sized screen, then the breadcrumb and the direct sub-categories stay on the page and the price filter is in a "Filter" panel; a category with no sub-categories has no "Filter" panel.
- **AC-018-3.8** Given a category with no active products in it or below it, when the user opens it, then the no-results message shows.

### US-018-4: Narrow and sort the results
As a buyer, I want to filter by price and pick a sort order, so that I see only what fits my need and budget.
Traces: FR-SRCH-005, FR-SRCH-006, FR-SRCH-007, UC-007 (main 3–4)

Acceptance criteria:
- **AC-018-4.1** (removed — no category filter on keyword results, Q16)
- **AC-018-4.2** (removed — replaced by AC-018-3.4..3.6, Q14)
- **AC-018-4.3** (removed — replaced by AC-018-3.3, Q14)
- **AC-018-4.4** Given a product whose variants cost 150,000 VND and 350,000 VND, when the user sets a maximum price of 200,000 VND, then the product is in the results.
- **AC-018-4.5** Given a product whose variants all cost more than the maximum price set, then it is not in the results.
- **AC-018-4.6** Given the user sets a minimum price above the maximum price, then the filter is refused with a message beside the price fields, and the current results stay.
- **AC-018-4.7** Given the sort order "price ascending", then products are ordered by their lowest variant price, lowest first; "price descending" orders by highest variant price, highest first; "newest" orders by when the product was listed, newest first.
- **AC-018-4.8** Given a keyword or a category, together with a price range and a sort order, then the results meet all of them.

### US-018-5: Read a result card
As a buyer, I want each result to tell me enough to decide whether to open it, so that I don't open products blindly.
Traces: FR-SRCH-010, UC-007

Acceptance criteria:
- **AC-018-5.1** Given any result, then its card shows a placeholder image, the title, the price, "No reviews yet" and the shop name.
- **AC-018-5.2** Given a product whose variants have different prices, then the card shows the price range (lowest – highest); with one price it shows that price. Prices show in VND.
- **AC-018-5.3** Given a product whose every variant is sold out, then it still appears in results, in its normal place, marked "Sold out".
- **AC-018-5.4** Given the user presses a card, then the product's page (FEAT-015) opens.

### US-018-6: No results, and coming back
As a visitor, I want to be told when nothing matches and to keep my search when I come back, so that I am never stuck.
Traces: FR-SRCH-009, UC-007 (exc 2a)

Acceptance criteria:
- **AC-018-6.1** Given a search or filter set with no matches, then the page says no products were found and suggests broadening the keywords or removing filters.
- **AC-018-6.2** Given results with a keyword, filters and a sort order, when the user refreshes the page, goes to a product and comes back, or opens a shared link to it, then the same keyword, filters and sort order apply and the first 20 results show.

### US-018-7: Results keep up with the catalogue
As a seller, I want changes to my products to show up in search and browse soon, so that buyers see what I actually sell.
Traces: FR-CAT-018

Acceptance criteria:
- **AC-018-7.1** Given a product is created, changed, deactivated or reactivated, then within 60 seconds browse and search results reflect it (it appears, changes or disappears).

### US-018-8: Reach categories from any page
As a visitor, I want a short row of categories under the search bar on every storefront page, so that I can jump to a category without going home first.
Traces: FR-SRCH-003, FR-LOC-007

Acceptance criteria:
- **AC-018-8.1** Given any storefront page, then under the search bar one line shows top-level category names, as many as fit the screen width, with no scrollbar and no wrapping to a second line.
- **AC-018-8.2** Given a narrower screen, then fewer categories show in that line; the ones that don't fit are reachable from the home page's category grid.
- **AC-018-8.3** Given the user presses a category in that line, then that category's browse results open.
- **AC-018-8.4** Given top-level categories holding 120, 85 and 3 active products (counting the categories below them), then the strip and the home grid show them in that order, highest first.
- **AC-018-8.5** Given two top-level categories with the same number of active products, then they keep their order from the category file.
- **AC-018-8.6** Given a top-level category with no active products in it or below it, then it still shows in the strip (if it fits) and in the home grid, after the categories that have products; opening it shows the no-results message.
- **AC-018-8.7** Given a product is created, deactivated or reactivated, then within 60 seconds the category order reflects the new counts.

## 3. Business rules
| ID | Rule | Source |
| :-- | :-- | :-- |
| BR-018-1 | Home, browse and search are public; no sign-in is needed. | FR-SRCH-011 |
| BR-018-2 | Only Active products appear anywhere in home, browse or search results. | FR-SRCH-001, FR-SRCH-003, FR-SRCH-012 |
| BR-018-3 | A keyword matches the product title or description; a query without diacritics also matches text with them. | FR-SRCH-001, FR-SRCH-002 |
| BR-018-4 | Browsing a category includes all categories below it. | FR-SRCH-003 |
| BR-018-5 | Default order: relevance for a keyword search; newest for category browse and the home feed. Relevance is offered only when there is a keyword. | FR-SRCH-006, FR-SRCH-012 / Q5 |
| BR-018-6 | Results come 20 at a time with the total count; "Load more" adds the next 20. | FR-SRCH-008 / Q4 |
| BR-018-7 | Only one category applies at a time, and only on the category browse page, picked from the breadcrumb or the list of the current category's sub-categories (each expandable to deeper levels, without counts). Keyword search has no category filter. | FR-SRCH-004 / Q14, Q15, Q16, Q18 |
| BR-018-18 | A category with no sub-categories has no left panel and no "Filter" panel: no category list and no price filter. A price range carried over from the previous page still applies and can be removed. | Q18 |
| BR-018-8 | A product matches a price range if at least one of its variants is priced in it. Prices are VND. | FR-SRCH-005 |
| BR-018-9 | An empty or spaces-only search is not submitted; a minimum price above the maximum is refused. | Q7 |
| BR-018-10 | A product whose every variant is sold out stays in results, in its normal place, marked "Sold out". Availability means on-hand minus reserved, as on the product page. | Q3, BR-015-4 |
| BR-018-11 | Until images (FEAT-036) and reviews (FEAT-033) exist, cards show a placeholder image and "No reviews yet". | FR-SRCH-010 / Q2, AC-015-1.6 |
| BR-018-12 | The keyword, filters and sort order are kept in the page link; pages added with "Load more" are not. | Q8 |
| BR-018-13 | The home page has one fixed HiveSpace banner in vi and en, with a call to action to browse categories; it is not editable. | Q9 |
| BR-018-16 | The home page shows every top-level category as a grid of image tiles below the banner; the strip under the search bar shows only the top-level categories that fit one line of the screen, with no scrollbar. | FR-CAT-021 / Q11, Q17 |
| BR-018-17 | Top-level categories in the strip and the home grid are ordered by their number of active products, counting all categories below them, highest first; ties, including all categories with none, keep the category file's order. The count is not shown. Every top-level category shows, even with no active products. | Q12, Q17, FR-CAT-018 |
| BR-018-14 | Category names and the banner show in the user's language; seller-written text shows as written. | FR-LOC-007 |
| BR-018-15 | Product changes reach browse and search within 60 seconds. | FR-CAT-018 |

## 4. Out of scope
- **Natural-language search** and its interpreted-constraint chips, the AI rate-limit notice (FR-NLS-*) — FEAT-019.
- **Product images and the shop logo** on cards — FEAT-036. **Rating figures** — FEAT-033.
- **Shop page** — FEAT-011; the shop name on a card is plain text for now.
- Filters on category attributes (size, colour…), shop filter, rating filter — not in the SRS.
- **Category filter on keyword search results** (Q16): category is chosen on the category browse page only.
- Search suggestions or autocomplete, spelling correction, search history — not in the SRS.
- Editing the banner, personalised or promoted products on the home page — not in the MVP.

## 5. Q&A log
| # | Asked by | Question | Answer | Date | Change made |
| :-- | :-- | :-- | :-- | :-- | :-- |
| Q1 | Agent | What does the home feed show? | Newest active products, 20 at a time with "Load more". | 2026-12-07 | US-018-1; FR-SRCH-012 added (Q10) |
| Q2 | Agent | Images and ratings come later; what does a card show now? | Placeholder image and "No reviews yet", as on the product page. | 2026-12-07 | BR-018-11; AC-018-5.1 |
| Q3 | Agent | How does a fully sold-out product appear in results? | Shown in its normal place, marked "Sold out". | 2026-12-07 | BR-018-10; AC-018-5.3 |
| Q4 | Agent | How does the buyer get the next 20? | "Load more" button. | 2026-12-07 | BR-018-6 |
| Q5 | Agent | Default sort for category browse? | Newest. | 2026-12-07 | BR-018-5; AC-018-3.2 |
| Q6 | Agent | Which categories does the filter offer? | User asked for an explanation of the drill-down; after it, chose: categories one level down that hold matches, with counts, and a breadcrumb. | 2026-12-07 | BR-018-7; AC-018-4.1..4.3 |
| Q7 | Agent | Empty search; minimum above maximum price? | "Not allowed", confirmed as: empty search not submitted; min > max refused with a message, results kept. | 2026-12-07 | BR-018-9; AC-018-2.7, 4.6 |
| Q8 | Agent | Keep query, filters and sort in the link? | Yes. | 2026-12-07 | BR-018-12; AC-018-6.2 |
| Q9 | Agent | What does the hero banner show? | One fixed HiveSpace banner, vi and en, with a call to browse categories. | 2026-12-07 | BR-018-13; AC-018-1.6 |
| Q10 | Agent | Add FR-SRCH-012 for the home feed? | Yes. | 2026-12-07 | SRS 0.26 |
| Q11 | User | At sign-off: change how categories are listed. The strip under the search bar should show only what fits the screen with no scrollbar (or be removed); the full list could be a left sidebar or a grid below the banner. | Strip: show only what fits. Full list: grid of image tiles below the banner. | 2026-12-07 | US-018-8 added; AC-018-1.1, 1.2, 1.5, 1.6 changed; AC-018-1.7 and BR-018-16 added |
| Q12 | User | At sign-off: how do we choose which categories show (the strip only fits a few)? | Agent explained ordering by active product count, including sub-categories. User chose that, with ties in category file order. | 2026-12-07 | BR-018-17; AC-018-8.4, 8.5, 8.7 |
| Q13 | Agent | Show top-level categories with no active products? | Hide them (superseded by Q17). | 2026-12-07 | BR-018-17; AC-018-8.6 |
| Q14 | User | At sign-off: only one category filter at a time; the page should show a breadcrumb, a list of sub-categories and an expandable category tree on the left. | Agreed. | 2026-12-07 | BR-018-7; AC-018-3.3..3.6; AC-018-4.1..4.3 removed |
| Q15 | Agent | What does the left tree hold, and what replaces it on phones? | The whole category tree; on phones a "Filter" panel with the tree and the price filter. | 2026-12-07 | BR-018-7; AC-018-3.5, 3.7 |
| Q16 | User | The category filter should not appear in keyword search; breadcrumb like `Home › Search for "xxx"`. | Agreed: keyword search has price filter and sort only; category is chosen on the browse page. FR-SRCH-004 reworded. | 2026-12-07 | AC-018-2.8; FR-SRCH-004 modified (SRS 0.26) |
| Q17 | User | At plan review: the home page should always show every category, even with no active products. | Agreed; supersedes Q13. Empty categories go after those with products. | 2026-12-07 | AC-018-8.6, BR-018-16, BR-018-17 changed |
| Q18 | User | At UI review: should the left panel show the whole tree or only the chosen category's children? | Only the direct sub-categories, each expandable to deeper levels; they replace the list above the results on wider screens (it stays on phones); a category with no sub-categories shows no left panel and no price filter (user confirmed, aware that leaf pages then have no price filter). Supersedes Q15's "whole tree". | 2026-12-07 | AC-018-3.4, 3.5, 3.6, 3.7, BR-018-7 changed; BR-018-18 added |

Open, deferred: none.

## 6. SRS amendments
| ID | Change | Before → after | SRS version |
| :-- | :-- | :-- | :-- |
| FR-SRCH-012 | Added | — → "When a user opens the home page, the system shall list the active products newest first, in pages of 20." (Should) | 0.26 |
| UC-007 | Modified | Adds alt 1b (user opens the home page); traces add FR-SRCH-012. Step 3: "User applies category and price filters and chooses a sort order." → "User applies a price filter and chooses a sort order; when browsing, the user may pick another category from the tree or sub-category list." | 0.26 |
| FR-SRCH-004 | Modified | "When a user applies a category filter to a result set, the system shall restrict the results to that category." → "When a user picks a category from the category tree or the sub-category list, the system shall show that category's results, one category at a time." | 0.26 |

The plan's FEAT-018 row lists FR-SRCH-001..011; FR-SRCH-012 and FR-CAT-021 belong to it too (the RTM row for FR-SRCH-012 already names FEAT-018).

## 7. For detailed design
- How relevance is scored, and how diacritic-insensitive matching works for Vietnamese.
- How the 60-second freshness (FR-CAT-018) is met, and what the results show if the search index is behind or down.
- How "newest" is defined for a product (first listed versus last activated).
- Response-time target for search (NFR-PERF-002).
- How "Sold out" is known for a result without slowing the list (availability lives in Inventory).
- Order of sub-categories and tree nodes (category file order assumed).
- Ties in sort order, and how "Load more" stays stable when products change between pages.
