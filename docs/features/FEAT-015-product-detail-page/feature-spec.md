# Feature Spec: FEAT-015 — Product detail page

> Feature from: docs/implementation-plan.md · Epic: E3 Catalog
> Implements: FR-CAT-012, FR-CAT-013, FR-CAT-014, FR-CAT-015 · Uses: FR-CUR-002, FR-LOC-006, FR-LOC-007, FR-CAT-008 · Realizes: UC-009 (main 1, 2, 3; exc 1a, 2b, 3a) · Screens: SCR-STF-003, SCR-SEL-003 (one link)
> Status: Agreed
> Signed off: 2026-12-04
> Date: 2026-12-04

## 1. Summary
A visitor or buyer can open a product's page, read what is being sold and by whom, pick a variant and see its price and whether it can be had. It is the first page on which a listed product is visible to buyers, and the place the cart (FEAT-021), reviews (FEAT-033) and images (FEAT-036) later attach to.

## 2. User stories

### US-015-1: Understand the product and who sells it
As a visitor or buyer, I want to see everything about a product on one page, so that I can decide whether I want it.
Traces: FR-CAT-012, FR-CAT-015, UC-009 main 1, 2

Acceptance criteria:
- **AC-015-1.1** Given an Active product, when anyone opens its page without signing in, then it shows the title, description, category attributes with their values, the variants, the shop name, the shop's seller type, the return window and the rating summary.
- **AC-015-1.2** Given a description with several paragraphs and the text "<b>giảm giá</b>", then the page keeps the line breaks and shows that text as typed, not as formatting.
- **AC-015-1.3** Given the visitor's language is vi or en, then category and attribute names, page labels and seller type show in that language, while seller-entered text shows as written.
- **AC-015-1.4** Given an optional attribute the seller left blank, then it is not listed.
- **AC-015-1.5** Given any product page, then it states that the return window is 7 days.
- **AC-015-1.6** Given a product in this feature, then the page shows a placeholder image and "No reviews yet" where the rating summary goes.
- **AC-015-1.7** Given any product page, then it shows no "Add to cart" or "Buy now" button.

### US-015-2: See the price and availability of the variant I want
As a visitor or buyer, I want to pick options and see that variant's price and availability, so that I know what I would pay and whether I can get it.
Traces: FR-CAT-013, FR-CAT-014, FR-CUR-002, UC-009 main 3, exc 2b, 3a

Acceptance criteria:
- **AC-015-2.1** Given a product with options, when the page opens, then nothing is preselected, the price range (or the single price when all are equal) shows, and the buyer is asked to choose.
- **AC-015-2.2** Given a product with the options "Màu" and "Size", when only one of them is chosen, then the price range stays and no availability is claimed for a variant.
- **AC-015-2.3** Given every option is chosen, then that variant's price and availability show; choosing another value updates both.
- **AC-015-2.4** Given a product with no options, then its price and availability show at once, with nothing to choose.
- **AC-015-2.5** Given a variant with more than 10 available, then it shows "In stock".
- **AC-015-2.6** Given a variant with 1 to 10 available, then it shows "Only N left" with the number.
- **AC-015-2.7** Given a variant with 0 available (including all its stock reserved), then it shows "Sold out".
- **AC-015-2.8** Given a sold-out variant, then its option value is marked as sold out for the current choice of the other option, and it can still be selected to see its price.
- **AC-015-2.9** Given every variant is sold out, then the page still shows the product and says it is sold out.
- **AC-015-2.10** Given a variant priced 150,000 VND, then it shows "150.000 ₫" in vi and "₫150,000" in en.
- **AC-015-2.11** Given availability cannot be checked, then the details and prices still show, no variant is shown as in stock or sold out, and the page says availability can't be checked right now and offers a retry.
- **AC-015-2.12** Given a variant the seller has removed, then it is not offered.

### US-015-3: Be told when a product is not available
As a visitor, I want a clear message when a product cannot be shown, so that I am not left on a broken page.
Traces: FR-CAT-008, UC-009 exc 1a

Acceptance criteria:
- **AC-015-3.1** Given an Inactive product, when anyone opens its page, including its own seller, then they are told the product is not available and offered a way back to the home page.
- **AC-015-3.2** Given an address that matches no product, then the same message shows.

### US-015-4: Check my listing as a buyer sees it
As a seller, I want to open a product's page from my product list, so that I can check how it looks.
Traces: FR-CAT-012 / Q10

Acceptance criteria:
- **AC-015-4.1** Given an Active product in the seller's product list, when the seller chooses "View on storefront", then that product's page on the storefront opens.
- **AC-015-4.2** Given an Inactive product, then "View on storefront" is not offered.

## 3. Business rules
| ID | Rule | Source |
| :-- | :-- | :-- |
| BR-015-1 | The product page is public; no sign-in is needed. | FR-CAT-012, UC-009 |
| BR-015-2 | Only an Active product has a page; an Inactive or unknown one shows "not available", to everyone. | FR-CAT-008, UC-009 / Q6 |
| BR-015-3 | The return window is 7 days, one platform-wide configurable value. | FR-CAT-015 / Q3 |
| BR-015-4 | Availability is on-hand minus reserved. More than 10 shows "In stock", 1 to 10 shows "Only N left", 0 shows "Sold out". | FR-INV-001, FR-CAT-014 / Q4 |
| BR-015-5 | With options, nothing is preselected; price and availability of a variant show only once every option is chosen. | FR-CAT-013 / Q5 |
| BR-015-6 | A sold-out variant is marked and can still be selected. | FR-CAT-014 / Q9 |
| BR-015-7 | When availability cannot be checked, the page never claims a variant is in stock or sold out. | Q7 |
| BR-015-8 | The shop card shows the shop name and seller type only; never the pickup address or payout details. | FR-CAT-012, FR-SHOP-009 / Q8 |

## 4. Out of scope
- **Add to cart and Buy now**, quantity choice, and preventing a sold-out variant from being added (the second half of FR-CAT-014) — FEAT-021.
- **Product images** and the shop logo (FR-CAT-011, FR-MEDIA-003) — FEAT-036. Image links kept by the seed data are not shown.
- **Rating summary figures and the review list** (FR-REV-005, FR-REV-006) — FEAT-033. **AI review summary** (FR-REV-008..010) — FEAT-034.
- **Public shop page** and the link to it from the shop card — FEAT-011.
- **Reaching the page from search, browse or home** — FEAT-018.
- **Returning an item** — FEAT-028. This feature only states the window.
- **Seller preview of an Inactive product** — not in the MVP (Q6).

## 5. Q&A log
All questions were asked and answered on 2026-12-04.

| # | Asked by | Question | Answer | Change made |
| :-- | :-- | :-- | :-- | :-- |
| Q1 | Agent | What shows for "Add to cart" / "Buy now" before FEAT-021? | No buttons yet. | AC-015-1.7; §4 |
| Q2 | Agent | Images and rating summary come later; what shows now? | Placeholder image and "No reviews yet". | AC-015-1.6 |
| Q3 | Agent | How many days is the return window (OQ-12)? | 7 days. | BR-015-3; AC-015-1.5 |
| Q4 | Agent | How much stock information does a buyer see? | Exact number only when low (10 or fewer). | BR-015-4; AC-015-2.5 to 2.7 |
| Q5 | Agent | What shows before the buyer picks options? | Nothing preselected; price range. | BR-015-5; AC-015-2.1, 2.2 |
| Q6 | Agent | What does a link to a deactivated product show? | Not found, for everyone. | BR-015-2; US-015-3 |
| Q7 | Agent | What if stock information is briefly unavailable? | Page without stock, with retry. | BR-015-7; AC-015-2.11 |
| Q8 | Agent | What is on the shop card? | Name and seller type. | BR-015-8 |
| Q9 | Agent | Can a sold-out variant be selected? | Yes, marked. | BR-015-6; AC-015-2.8 |
| Q10 | Agent | Add a way to reach the page before search exists? | "View on storefront" in the seller's product list. | US-015-4 |
| Q11 | Agent | Apply the SRS and use-case updates? | Apply. | §6 |

Open, deferred: none.

## 6. SRS amendments
| ID | Change | Before → after | SRS version |
| :-- | :-- | :-- | :-- |
| FR-CAT-015 | Notes modified | "Single platform-wide value (OQ-12)." → "Single platform-wide value, 7 days, configurable (OQ-12)." | 0.24 |
| OQ-12 | Resolved | Open → 7 days, platform-wide, configurable | 0.24 |
| UC-009 | Modified | Adds exc 1a (product inactive or unknown) and exc 2b (availability cannot be checked). Numbered 2b because alt 2a already exists. | 0.24 |

Impact for downstream documents (not changed by this step): `docs/ux-foundations.md` SCR-STF-003 lists add to cart, buy now and reviews, which arrive with FEAT-021 and FEAT-033; it has no "availability unknown" state.

## 7. For detailed design
- How the page gets live availability and what "briefly unavailable" means (AC-015-2.11); the plan names a Catalog → Inventory availability check, still a stub, and FEAT-013 expects retired variants to report 0.
- Where the 7-day return window is configured, so that FEAT-028 can use the same value.
- Where the page gets the shop name and seller type.
- The page's address (and whether it contains a readable title).
- NFR-PERF-001: 95% of product-page requests within 300 ms at 50 concurrent users with the seed data.
- In which language values picked from a category's attribute list show, based on what the category data holds (FR-LOC-007 names only category and attribute names).
