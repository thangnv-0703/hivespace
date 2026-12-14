# Feature Spec: FEAT-011 — Public shop page

> Feature from: docs/implementation-plan.md · Epic: E2 Shop
> Implements: FR-SHOP-009, FR-SHOP-012, FR-SHOP-013, FR-SHOP-014, FR-SHOP-015 · Uses: FR-CAT-018, FR-CUR-002, FR-LOC-006, FR-SRCH-010, FR-SRCH-011 · Realizes: UC-030, UC-004 (main 2, 4) · Screens: SCR-STF-004 (new); SCR-SEL-008 (province/city field); links added on SCR-STF-001, SCR-STF-002, SCR-STF-003 and in the seller centre
> Status: Agreed
> Signed off: 2026-12-14
> Date: 2026-12-14

## 1. Summary
Anyone can open a shop's public page, see who the seller is and look through everything the shop sells. Buyers reach it from a product or a result card, and sellers can check how their shop looks to buyers. Sellers now pick their pickup province/city from a list, because it becomes public. It completes phase 1 of the plan: a seller sets up a shop and lists products, and a visitor finds and views them.

## 2. User stories

### US-011-1: Know who the seller is
As a visitor or buyer, I want to see a shop's public profile, so that I can judge who I would be buying from.
Traces: FR-SHOP-009, FR-SHOP-004, UC-030 (main 1, 2; exc 1b)

Acceptance criteria:
- **AC-011-1.1** Given a registered shop, when anyone opens its page without signing in, then it shows the shop name, description, seller type, number of active products and when the shop joined.
- **AC-011-1.2** Given a shop registered in November 2026, then the page shows "Tham gia tháng 11, 2026" in vi and "Joined November 2026" in en.
- **AC-011-1.3** Given a shop without a logo and cover image, then the page shows the first letter of the shop name in place of the logo and a plain cover band in the brand colour.
- **AC-011-1.4** Given a shop with no description, then no description area shows.
- **AC-011-1.5** Given a description with several paragraphs and the text "<b>giảm giá</b>", then the page keeps the line breaks and shows that text as typed, not as formatting.
- **AC-011-1.6** Given any shop page, then the pickup address's contact name, phone, district, ward and street, and the bank details, appear nowhere on it, including to the shop's own seller.
- **AC-011-1.7** Given the visitor's language is vi or en, then labels, the seller type, the province/city and the joined date show in that language, while the shop name and description show as the seller wrote them.
- **AC-011-1.8** Given an address that matches no shop, then the visitor is told the shop is not available and offered a way back to the home page.
- **AC-011-1.9** Given a shop whose pickup address is in Hà Nội, then the page's header shows "Hà Nội" in vi and "Hanoi" in en as the shop's location.
- **AC-011-1.10** Given a shop with no pickup address yet, then no location shows in the header.

### US-011-2: Look through the shop's products
As a visitor or buyer, I want to browse and sort a shop's products, so that I can find more from a seller I like.
Traces: FR-SHOP-009, FR-SHOP-012, UC-030 (main 2, 3, 4; alt 2a, 3a)

Acceptance criteria:
- **AC-011-2.1** Given a shop with active and inactive products, when its page opens, then only that shop's active products are listed, newest first.
- **AC-011-2.2** Given a shop with more than 20 active products, then the first 20 show, and "Load more" adds the next 20.
- **AC-011-2.3** Given the visitor picks "price ascending", then products are ordered by their lowest variant price, lowest first; "price descending" orders by highest variant price, highest first; "newest" returns to the default order.
- **AC-011-2.4** Given any product on the page, then its card shows what a result card shows elsewhere (image or placeholder, title, price or price range in VND, rating summary or "No reviews yet"), and pressing it opens the product's page.
- **AC-011-2.5** Given a product whose every variant is sold out, then it stays in its normal place, marked "Sold out".
- **AC-011-2.6** Given a shop with no active products, then its profile shows with 0 products and the message "This shop has no products yet" (in the visitor's language), and no sort control.
- **AC-011-2.7** Given a chosen sort order, when the visitor refreshes, opens a product and comes back, or shares the link, then the same sort order applies and the first 20 products show.

### US-011-3: Reach the shop from a product
As a buyer, I want to go from a product to the shop that sells it, so that I can check the seller before I buy.
Traces: FR-SHOP-009, UC-030 (main 1)

Acceptance criteria:
- **AC-011-3.1** Given a product page, when the visitor presses the shop card, then that shop's page opens.
- **AC-011-3.2** Given a product card on the home page, a category page or the search results, when the visitor presses the shop name, then that shop's page opens.
- **AC-011-3.3** Given the same card, when the visitor presses anywhere else on it, then the product's page opens, as before.

### US-011-4: Check my shop as buyers see it
As a seller, I want to open my shop's public page from the seller centre, so that I can check how it looks.
Traces: FR-SHOP-009, UC-030 (alt 1a), UC-004 (main 4)

Acceptance criteria:
- **AC-011-4.1** Given a signed-in seller with a shop, when they choose "View my shop" in the seller centre, then their shop's page on the storefront opens.
- **AC-011-4.2** Given a seller whose shop setup is not complete, then "View my shop" is still offered and opens the page with no products.

### US-011-5: See my changes soon
As a seller, I want my shop and product changes to show on my shop page soon, so that buyers see what is true now.
Traces: FR-SHOP-013, FR-CAT-018

Acceptance criteria:
- **AC-011-5.1** Given a seller changes the shop's name or description, then within 60 seconds the shop page shows the new text.
- **AC-011-5.2** Given a product of the shop is created, changed, deactivated or reactivated, then within 60 seconds the shop page's product list and product count reflect it.
- **AC-011-5.3** Given a shop has been renamed, when someone opens a link to its page shared before the change, then the same shop's page opens.
- **AC-011-5.4** Given a seller changes the pickup address to another province/city, then within 60 seconds the shop page shows the new one.

### US-011-6: Pick my province/city from a list
As a seller, I want to pick my pickup province/city from a list and know that it is public, so that buyers see a correct location and I am not surprised by it.
Traces: FR-SHOP-014, FR-SHOP-015, UC-004 (main 2)

Acceptance criteria:
- **AC-011-6.1** Given a seller edits the pickup address, then the province/city is picked from the 34 official provinces and cities, named in the seller's language, and cannot be typed freely.
- **AC-011-6.2** Given a pickup address submitted without a province/city from the list, then it is refused with a message on that field, and the saved address stays as it was.
- **AC-011-6.3** Given the pickup address form, then a hint at the province/city field says, in vi or en, that it is shown on the public shop page and the rest of the address stays private.
- **AC-011-6.4** Given a saved province/city, when the seller opens the form again, then it is preselected.

## 3. Business rules
| ID | Rule | Source |
| :-- | :-- | :-- |
| BR-011-1 | The shop page is public; no sign-in is needed. | FR-SHOP-009 |
| BR-011-2 | The page shows the shop name, logo, cover image, description, seller type, province/city, number of active products and joined date. It never shows any other part of the pickup address (contact name, phone, district, ward, street) or the bank details, to anyone. | FR-SHOP-009 / Q3, Q9 |
| BR-011-3 | The joined date is the date the shop was registered, shown as month and year. | FR-SHOP-009 / Q7 |
| BR-011-4 | Every registered shop has a page, also with no active products or an unfinished setup. An unknown shop shows "not available". | Q6, UX foundations SCR-STF-004 |
| BR-011-5 | Only Active products are listed and counted. | FR-SHOP-009 |
| BR-011-6 | Products come 20 at a time, newest first; the visitor can sort by newest, price ascending or price descending, with the same meaning as on category pages. | FR-SHOP-012 / Q1, AC-018-4.7 |
| BR-011-7 | Until a shop has a logo and a cover image, the page shows the first letter of its name and a plain cover band. This stays the fallback after FEAT-036. | Q5 |
| BR-011-8 | Shop name, description and province/city changes, and product changes, reach the shop page within 60 seconds. | FR-SHOP-013, FR-CAT-018 / Q4 |
| BR-011-9 | A link to a shop's page keeps working when the shop is renamed. | Proposed by the agent, agreed at sign-off |
| BR-011-10 | The seller type shows as the seller declared it; the page does not present it as verified. | FR-SHOP-004 |
| BR-011-11 | The location is the province/city of the shop's pickup address. A shop without a pickup address shows no location. | FR-SHOP-009 / Q10, Q11 |
| BR-011-12 | The province/city is one of the 34 official provinces and cities in force since 2025-07-01, each with a vi and an en name. District, ward and street stay free text. | FR-SHOP-014 / Q13, Q15 |
| BR-011-13 | Sellers are told next to the field that the province/city is public and the rest of the address is not. | FR-SHOP-015 / Q14 |
| BR-011-14 | Province/city values typed before this feature are not converted; development data is seeded again. | Q16 |

## 4. Out of scope
- **Uploading and showing the real logo and cover image** (FR-MEDIA-002) and product images — FEAT-036.
- **Rating figures** on product cards — FEAT-033. A rating for the shop itself is not in the SRS.
- **Price filter, category filter and keyword search inside a shop** (Q1) — not in the SRS.
- Following a shop, contacting the seller, reporting a shop — not in the SRS.
- **A province/city list for buyer delivery addresses** (FR-ADDR-001) — FEAT-008 decides. **Lists for district and ward**, or removing the District field after the 2025 reform — not in the SRS.
- **Filtering products or shops by location** — not in the SRS.
- Closing or suspending a shop — not in the SRS, so no such state shows here.

## 5. Q&A log
| # | Asked by | Question | Answer | Date | Change made |
| :-- | :-- | :-- | :-- | :-- | :-- |
| Q1 | Agent | How can a visitor work through the shop's products? | Newest first, with sort by price ascending or descending; no filter or search. | 2026-12-14 | BR-011-6; AC-011-2.1..2.3; FR-SHOP-012 |
| Q2 | Agent | From where can people open the page? | Product page shop card, shop name on product cards, and a seller centre link. | 2026-12-14 | US-011-3, US-011-4 |
| Q3 | Agent | Should the header show more than the SRS lists? | Yes: active product count and joined date. | 2026-12-14 | BR-011-2; AC-011-1.1; FR-SHOP-009 |
| Q4 | Agent | How soon must shop name and description changes show? | Within 60 seconds. | 2026-12-14 | BR-011-8; AC-011-5.1; FR-SHOP-013 |
| Q5 | Agent | What shows in place of the logo and cover until FEAT-036? | The name's first letter and a plain cover band. | 2026-12-14 | BR-011-7; AC-011-1.3 |
| Q6 | Agent | What shows for a shop with no active products? | The page with its profile and an empty message. | 2026-12-14 | BR-011-4; AC-011-2.6, 4.2 |
| Q7 | Agent | How does the joined date appear? | Month and year. | 2026-12-14 | BR-011-3; AC-011-1.2 |
| Q8 | Agent | Apply the SRS and use-case changes? | Apply all. | 2026-12-14 | §6 |
| Q9 | User | At sign-off: the header should also show the shop's province/city. | Agreed. FR-SHOP-009 kept the whole pickup address private, so it is changed to allow the province/city only. | 2026-12-14 | BR-011-2; AC-011-1.6, 1.9; FR-SHOP-009 |
| Q10 | Agent | Where does the province/city come from? | The pickup address; no separate public field. | 2026-12-14 | BR-011-11; AC-011-5.4 |
| Q11 | Agent | What shows when a shop has no province/city yet? | Leave it out. | 2026-12-14 | AC-011-1.10 |
| Q12 | Agent | Apply the new wording of FR-SHOP-009 and FR-SHOP-013? | Apply. | 2026-12-14 | §6 |
| Q13 | Agent | The province/city is free text today, so spellings vary. What should the page show? | Sellers pick from a fixed list. This reverses FEAT-010's free-text choice (its D-2) for the province/city only. | 2026-12-14 | US-011-6; BR-011-12; FR-SHOP-014 |
| Q14 | Agent | Tell sellers that the province/city becomes public? | Yes, a short hint by the field. | 2026-12-14 | BR-011-13; AC-011-6.3; FR-SHOP-015 |
| Q15 | Agent | Which list: the current 34 or the former 63? | The current 34. | 2026-12-14 | BR-011-12; AC-011-6.1 |
| Q16 | Agent | What happens to values typed before? | Re-seed, no conversion. | 2026-12-14 | BR-011-14 |
| Q17 | Agent | Add FR-SHOP-014 and FR-SHOP-015 and update UC-004? | Apply all. | 2026-12-14 | §6 |

Open, deferred: none.

## 6. SRS amendments
| ID | Change | Before → after | SRS version |
| :-- | :-- | :-- | :-- |
| FR-SHOP-009 | Modified | "…description, seller type and active products…" → "…description, seller type, province/city, joined date, number of active products and active products…"; "shall not show the pickup address or bank details" → "shall not show any other part of the pickup address, or the bank details"; notes define the joined date and the province/city | 0.27 |
| FR-SHOP-012 | Added | — → "When a user opens a shop page, the system shall list the shop's active products newest first, in pages of 20, and shall order them by newest, price ascending or price descending as the user selects." (Should) | 0.27 |
| FR-SHOP-013 | Added | — → "When a shop's name, description or pickup province/city is changed, the system shall reflect the change on its shop page within 60 seconds." (Should) | 0.27 |
| FR-SHOP-014 | Added | — → "When a shop owner submits a pickup address, the system shall accept only a province/city from the official list, and shall show its name in the user's language." (Should) | 0.27 |
| FR-SHOP-015 | Added | — → "The system shall tell the shop owner, next to the province/city field, that it is shown on the public shop page and the rest of the address is not." (Should) | 0.27 |
| UC-030 | Added | — → View a shop page | 0.27 |
| UC-004 | Modified | Step 2: the seller picks the province/city from the list. Step 4: "Public shop page shows profile only." → "Public shop page shows the profile and the pickup address's province/city only." | 0.27 |

Impact for downstream documents (not changed by this step): the plan's FEAT-011 row lists only FR-SHOP-009 and no use case; FR-SHOP-012..015, UC-030, UC-004 and screen SCR-SEL-008 belong to it too. `docs/ux-foundations.md` SCR-STF-004 traces only FR-SHOP-009. FEAT-010's design keeps the whole pickup address inside the service that owns shops (its §3 event rules and D-6, citing FR-SHOP-009); the province/city is now public, so detailed-design has to revisit that rule. FEAT-010's D-2 (free-text address fields) no longer holds for the province/city.

## 7. For detailed design
- Where the shop page gets the profile, the joined date and the product list (the plan names the Catalog shop snapshot and a Search-AI product list by shop), and whether shops registered before this feature already have a joined date there.
- How the province/city alone gets from the private pickup address to the shop page without the other address fields.
- The address of a shop page, so that links survive a rename (BR-011-9), and whether it contains a readable name.
- What product cards and the product page need in order to link to the shop (today they carry the shop name, not which shop it is; see TAC-015-1).
- How "newest" is defined and how ties are broken, the same as in FEAT-018.
- What the page shows when the product list is briefly unavailable but the profile is not.
- Whether the shop name on product cards follows a rename within the same 60 seconds.
- Where the list of 34 provinces and cities and their vi and en names is kept, its official source, and what is stored for a shop.
- What the catalog seed (FEAT-039, which uses Hà Nội, TP Hồ Chí Minh, Đà Nẵng, Hải Phòng and Cần Thơ) and the shop-settings browser test (which types "Ha Noi") must change to use list values.
- Where "View my shop" sits in the seller centre (ui-design).
