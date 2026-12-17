# Feature Spec: FEAT-039 — Catalog seed

> Feature from: docs/implementation-plan.md · Epic: E3 Catalog
> Implements: FR-CAT-016, FR-CAT-017, FR-CAT-024, NFR-LEG-002 · Uses: FR-CAT-001..005, FR-CAT-019..023 (category and product rules), FR-SHOP-011, FR-INV-001, FR-CUR-003, NFR-REL-007 · Realizes: UC-020 (main 1, 2; alt 1a, 2a) · Screens: none (operator command)
> Status: Agreed
> Signed off: 2026-12-01
> Amended: 2026-12-17 (Q26: AC-039-1.2 is checked with a generated dataset of 10 shops and 1,000 products, not the full set)
> Date: 2026-12-01

## 1. Summary
The operator runs one command and gets a marketplace that looks real: the category tree, made-up shops with seller accounts, and their products with variants, prices and stock. The products come from a dataset the operator prepares from crawled Tiki products. Browse, the product page, search and the demo all need this catalog.

## 2. User stories

### US-039-1: Fill the marketplace with one command
As the operator, I want one command to load categories, shops, products and stock, so that I get a working catalog without entering anything by hand.
Traces: FR-CAT-016, FR-CAT-019, NFR-REL-007, UC-020 main 1–2

Acceptance criteria:
- **AC-039-1.1** Given an empty environment, when the operator seeds it, then the category tree exists as FEAT-014 defines it, without the operator loading it separately.
- **AC-039-1.2** Given a generated dataset of 10 shops and 1,000 products with some entries that break a rule, when the operator seeds an empty environment, then every shop and product in it that breaks no rule exists, with its stock. The full set is not seeded for acceptance (Q26).
- **AC-039-1.3** Given only what is in the repository, when the operator seeds an empty environment with the sample, then at least 40 products exist, with their shops, variants and stock.
- **AC-039-1.4** Given a seeded product, then it is Active in the dataset's shop and leaf category, with the dataset's title, description, attribute values, options and variants.
- **AC-039-1.5** Given a seeded variant, then it has the dataset's price in VND, its on-hand and available stock equal the dataset's stock, and its reserved stock is 0.
- **AC-039-1.6** Given a seeded product, then it has no images, even when the dataset holds image links for it.
- **AC-039-1.7** Given the seed finished, then the operator is told how many shops, products and variants were added, were already there, and were skipped.
- **AC-039-1.8** Given the chosen dataset is missing or cannot be read, when the operator seeds, then the command stops and says so, and no shop or product is added.
- **AC-039-1.9** Given the category load is refused (FR-CAT-019), when the operator seeds, then the command stops, every category problem is listed, and no shop or product is added.

### US-039-2: Run the seed again safely
As the operator, I want to run the seed again without duplicates or lost changes, so that I can finish an interrupted load or run it against a catalog already in use.
Traces: FR-CAT-017, UC-020 alt 1a

Acceptance criteria:
- **AC-039-2.1** Given a completed seed, when the operator runs it again with the same dataset, then no category, shop, account, product or variant is added or duplicated, and the report counts the shops, products and variants as already there.
- **AC-039-2.2** Given a seed that was interrupted, when the operator runs it again, then what is missing is added, including anything left half-loaded, and the result is the same as an uninterrupted run.
- **AC-039-2.3** Given a seeded product whose title, description, price, variants or Active state someone has since changed, when the seed runs again, then the product stays as changed.
- **AC-039-2.4** Given a seeded variant whose stock has changed, through a seller's edit or through orders, when the seed runs again, then its stock stays as it is.
- **AC-039-2.5** Given a seeded shop or seller account that has since been changed, when the seed runs again, then the changes, including a new password, are kept.

### US-039-3: Know what was left out
As the operator, I want a bad entry to be skipped and named, so that a few bad rows among thousands do not block the catalog and I can fix them.
Traces: FR-CAT-024, UC-020 alt 2a

Acceptance criteria:
- **AC-039-3.1** Given a dataset where one product breaks a product rule (for example a 5-character title), when the operator seeds, then that product does not exist, the others load, and the report names it with the reason.
- **AC-039-3.2** Given a product that lacks an attribute its category requires, when the operator seeds, then it is skipped and the report names the attribute.
- **AC-039-3.3** Given a product that breaks several rules, then the report names it with every reason.
- **AC-039-3.4** Given a seed shop whose name is already used by a shop the seed did not create, when the operator seeds, then that shop and its products are skipped, the report says why, and the existing shop is unchanged.
- **AC-039-3.5** Given a skipped entry that has since been corrected in the dataset, when the operator seeds again, then it is added.

### US-039-4: Sign in as a seeded seller
As the operator, I want to sign in as any seeded seller, so that I can show and test the seller centre with a full shop.
Traces: FR-CAT-016 (sellers), FR-SHOP-011, UC-020 main 2

Acceptance criteria:
- **AC-039-4.1** Given a seeded shop, when the operator signs in with its seller's email address and the password the private pattern gives for that shop, then they reach the seller centre without verifying an email address.
- **AC-039-4.2** Given a signed-in seeded seller, then the product list shows their own seeded products with variants and stock.
- **AC-039-4.3** Given a seeded shop, then it has a made-up name, pickup address and payout details, so its seller can create and reactivate products at once.
- **AC-039-4.4** Given a seed run, then no email is sent to any seeded address.
- **AC-039-4.5** Given the private password setting is missing, when the operator seeds, then the command stops, says what is missing, and adds nothing.
- **AC-039-4.6** Given the repository and the seed's report and messages, then neither the password pattern nor any seeded password appears in them.

### US-039-5: Show where the data comes from
As the owner, I want the data's source and the terms I accepted recorded in the repository, so that the project's use of it is on record.
Traces: NFR-LEG-002, FR-CAT-016

Acceptance criteria:
- **AC-039-5.1** Given the repository, then it records that the seed data comes from crawled Tiki products, what the owner accepted (BR-039-9), and how the dataset is to be prepared (BR-039-10 to BR-039-13).
- **AC-039-5.2** Given the repository, then it holds a sample of at least 40 products and not the full dataset.
- **AC-039-5.3** Given the sample's shop and product text, then it contains no phone number, email address, link, real shop name or "Tiki" mention. Image links, which are kept as data and not shown, are not part of this text.

## 3. Business rules

### Rules the seed command applies
| ID | Rule | Source |
| :-- | :-- | :-- |
| BR-039-1 | One command loads the category tree first, under FEAT-014's rules, then shops, seller accounts, products, variants and stock. | FR-CAT-016, FR-CAT-019 / Q22 |
| BR-039-2 | The command can load the full dataset, which is kept outside the repository, or the sample inside it. Full loads are meant for both the operator's machine and the deployed demo. | Q3, Q7, Q14, Q20 |
| BR-039-3 | A seeded shop or product follows the same rules as one a seller creates (FEAT-009, FEAT-010, FEAT-012). The seed makes no exception. | FR-CAT-024 / Q19, Q21 |
| BR-039-4 | An entry that breaks a rule is skipped and reported with its reasons; the rest loads. A skipped shop's products are skipped too. A refused category file stops the whole seed. | FR-CAT-024, FR-CAT-019 / Q21 |
| BR-039-5 | A re-run adds only what is missing. It never overwrites or restores anything changed since. Returning to a clean seeded state means starting from an empty environment. | FR-CAT-017 / Q13 |
| BR-039-6 | Seeded seller accounts are verified, have the Seller role, use made-up email addresses, and own a shop with a made-up pickup address and payout details. Seeding sends no email. | Q4, Q17 |
| BR-039-7 | Each seller's password follows a pattern based on the shop name. The whole pattern is private: it is kept in a place that is not pushed and is written in no repository file or spec. The seed stops if it is missing. | Q4, Q17, Q18 |
| BR-039-8 | Loading seed products has no time limit; the 10-minute restore target does not count it. | NFR-REL-007 / Q15 |
| BR-039-9 | The owner accepts reusing the crawled Tiki product titles and descriptions for this project, with phone numbers, email addresses, links, real shop names and "Tiki" mentions removed. This acceptance is recorded in the repository. | NFR-LEG-002 / Q1, Q12 |

### How the owner prepares the dataset
Preparing the dataset is the owner's work outside this feature (Q19). The seed does not check these rules, except where one is also a shop or product rule (BR-039-3). AC-039-5.3 checks the sample's text.

| ID | Rule | Source |
| :-- | :-- | :-- |
| BR-039-10 | The full dataset uses all the crawled products that can be made to follow the product rules (about 32,070 crawled), grouped into 100 made-up shops. Real seller names are not used. | Q2, Q3, Q8 |
| BR-039-11 | Where a product lacks a required attribute, AI fills it: from the product's own text where possible, otherwise with its most likely value. Values filled by AI are marked in the data. Some will be wrong; this is accepted for demo data. | Q9, Q10 |
| BR-039-12 | HTML is removed and over-long titles and descriptions are shortened. A product that would need invented or dropped data to follow the rules (short text, bad options, missing combinations, price out of range) is left out. Contacts, links, real shop names and "Tiki" mentions are removed. | Q6, Q12, Q24 |
| BR-039-13 | Prices are the crawled ones. Stock is the crawled quantity, except that most variants with zero stock are given a quantity; a small share stays sold out. | Q16 |
| BR-039-14 | The data keeps the crawled image links. | Q11 |

## 4. Out of scope
- **Preparing the dataset**: AI filling, scrubbing, fixing text, grouping into shops and building the sample (Q19). The owner does this; the feature loads the result.
- **Showing product images**: FEAT-036 decides how the kept links, or other images, appear.
- **Search embeddings** for seeded products (UC-020 step 3, FR-NLS-008): FEAT-019.
- **Showing seeded products** in browse and search (FEAT-018), on the product page (FEAT-015) and on shop pages (FEAT-011).
- **Running the seed on the deployed demo** as part of the release: FEAT-037.
- **Resetting or removing seed data.** The seed never deletes or restores (BR-039-5).
- **Buyers, orders and reviews** in the seed data. Large synthetic data is FEAT-038.

## 5. Q&A log
All questions were asked and answered on 2026-12-01.

| # | Asked by | Question | Answer | Change made |
| :-- | :-- | :-- | :-- | :-- |
| Q1 | Agent | Where do the seeded products come from (OQ-1)? | Crawled Tiki products. | BR-039-9; OQ-1 resolved |
| Q2 | Agent | Who are the sellers? | Invented demo shops. | BR-039-10 |
| Q3 | Agent | How big is the seeded catalog? | All the crawl data. | BR-039-2, BR-039-10 |
| Q4 | Agent | Can the operator sign in as seeded sellers? | Yes; the password is set in a place that is not pushed. | US-039-4; BR-039-6, BR-039-7 |
| Q5 | Agent | About 9,850 crawled products lack a required attribute. What happens to them? | "Can we use AI to fill value" (see Q9, Q10). | — |
| Q6 | Agent | Some products break other product rules. What happens? | Fix text, skip the rest (applied in preparation, Q19). | BR-039-12 |
| Q7 | Agent | Does "all crawl data" also apply to the deployed demo, given the free database limit (R-3)? | "We use Azure Database for PostgreSQL with 32 GB total, no need to scare." Taken as the full set in both places. | BR-039-2; §7 |
| Q8 | Agent | How many made-up shops? | 100. | BR-039-10 |
| Q9 | User | Can we use AI to fill the missing values? | Yes. Where the product's text says nothing the value is a guess (often origin), and each AI pass is a paid run within CON-2; the cost is not estimated. | Led to Q10 |
| Q10 | Agent | When the text does not give the answer, what does AI do? | AI always picks. | BR-039-11 |
| Q11 | Agent | What about the crawled images? | Keep the links, add images later. | BR-039-14; AC-039-1.6 |
| Q12 | Agent | What do you accept for reusing sellers' titles and descriptions (NFR-LEG-002)? | Accept, with scrubbing. | BR-039-9; US-039-5 |
| Q13 | Agent | On a re-run, what happens to changed products and stock? | Leave them, add what is missing. | BR-039-5; US-039-2 |
| Q14 | Agent | Where is the prepared dataset kept? | Outside the repository. | BR-039-2; AC-039-5.2 |
| Q15 | Agent | Does the 10-minute restore target (NFR-REL-007) cover the full seed? | No time limit for the seed. | BR-039-8; NFR-REL-007 |
| Q16 | Agent | What stock do seeded variants get? | Crawled, mostly in stock. | BR-039-13 |
| Q17 | Agent | One shared password, made-up addresses, no email from seeding, stop without the password? | "Password, have pattern based on shop name." The other points were not changed. | BR-039-6, BR-039-7 |
| Q18 | Agent | Shop names are public. How is the pattern protected? | The whole pattern is kept private. The option stated the risk: if someone works out the pattern from one password, they can sign in to every seeded shop. | BR-039-7; AC-039-4.6 |
| Q19 | Agent | Is preparing the dataset part of this feature? | No, outside, as in FEAT-014. | §3 preparation rules; §4 |
| Q20 | Agent | What is the sample in the repository? | At least 200 products, loadable. Lowered to at least 40 on 2026-12-06 (Q25). | AC-039-1.3, AC-039-5.2 |
| Q21 | Agent | What does the seed do with an entry that breaks a rule? | Skip it and report. | BR-039-4; US-039-3; FR-CAT-024 |
| Q22 | Agent | On an empty environment, does the seed load the categories too? | Yes. | BR-039-1; AC-039-1.1 |
| Q23 | Agent | Apply the SRS changes (0.23)? | Apply them. | §6 |
| Q24 | Agent | Should the seed also check product text for contacts, links and "Tiki"? | No, preparation only; the sample is checked. | §3 preparation rules; AC-039-5.3 |
| Q25 | User | (2026-12-06, T8) The exported sample has 3 shops and 40 products. | Change the docs to fit the file: the sample holds at least 40 products. | AC-039-1.3, AC-039-5.2; SRS 0.25 |
| Q26 | User | (2026-12-17, T10) The 30,000-product run overflowed the local Service Bus emulator twice and was stopped. Test the full data? | No: a small generated dataset (10 shops, 1,000 products) is enough. Keep the time and memory limits, measured at that size. | AC-039-1.2; design §6 AC-039-1.2, TAC-039-1, TAC-039-3, §8; tasks T10 |

Open, deferred: none.

## 6. SRS amendments
| ID | Change | Before → after | SRS version |
| :-- | :-- | :-- | :-- |
| FR-CAT-016 | Notes modified | "One command; data source OQ-1." → one command that loads the category tree first; prepared dataset from crawled Tiki products with made-up shops; full dataset outside the repository, a loadable sample of at least 200 inside. | 0.23 |
| FR-CAT-016 | Notes modified (Q25) | a loadable sample of at least 200 inside → at least 40 inside. | 0.25 |
| FR-CAT-017 | Notes modified | — → a re-run, including after an interrupted run, adds only what is missing and never overwrites later changes. | 0.23 |
| FR-CAT-024 | Added (Must) | — → skip a seed shop or product that breaks a rule, load the rest, report each skipped entry with its reason. | 0.23 |
| NFR-REL-007 | Modified | Restorable in 10 minutes or less → the same, not counting the time to load seed products, which has no limit. | 0.23 |
| OQ-1 | Resolved | Open → crawled Tiki products, with the owner's acceptance and scrubbing. | 0.23 |
| UC-020 | Modified | Categories load first; alt 1a extended (interrupted run, no overwrite); alt 2a added (skip and report); traces FR-CAT-024. | 0.23 |
| RTM | New row | FR-CAT-024 → UC-020, FEAT-039. | — |

Impact for downstream documents (not changed by this step): `docs/implementation-plan.md` (the FEAT-039 entry needs FR-CAT-024; risk P-2 is answered); `docs/architecture.md` and `docs/dev-standards.md` state the 10-minute restore without the seed exception.

## 7. For detailed design
- The plan says seeded products go through FEAT-012's create path and stock goes to Inventory. Decide how this holds for about 30,000 products, and how a product whose stock did not arrive is completed on a re-run (AC-039-2.2).
- The dataset's format, where the full dataset lives, how a machine gets it, and how the operator chooses full or sample.
- How a re-run recognises what it already created (including renamed shops and edited products) and tells it apart from a real shop with the same name (AC-039-2.3 to 2.5, AC-039-3.4).
- Where the private password pattern is supplied, locally and for the deployed demo. Its passwords must meet the account password rules.
- How seeding avoids sending email (AC-039-4.4), including anything normally triggered by registering a shop, now or after FEAT-032.
- How seeded shops count as ready to sell (FR-SHOP-011).
- How AI-filled values and image links are kept in the data (BR-039-11, BR-039-14).
- The owner's category file is already in the repository; confirm the sample's categories and attributes agree with it.
- **Hosting mismatch:** the owner states the demo uses Azure Database for PostgreSQL with 32 GB (Q7). Architecture risk R-3 and the plan's FEAT-037 entry still say Neon. This needs an architecture decision record before the demo release, including its cost against NFR-COST-001. Neither the 32 GB figure nor the cost has been checked.
