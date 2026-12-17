# Acceptance Report: FEAT-039 — Catalog seed

> Verdict: **Accepted** · Date: 2026-12-17
> Standard: feature-spec.md (Agreed 2026-12-01, amended Q26 2026-12-17) and technical-design.md §6 @ `340a6d7` · Sources: srs.md (0.27), use-cases.md (UC-020)
> Repo state audited: `195d46c` (branch `feat/039-catalog-seed`, PR #74), after the two acceptance test corrections below

## Verdict summary
Every acceptance criterion (AC-039-1.1 to 5.3) and technical criterion (TAC-039-1 to 6) has at least one test that now asserts what the criterion says, and every suite was run fresh in this session and passed. The audit rejected the tests of eight criteria as too weak or missing (AC-039-1.1, 1.3, 1.4, 1.5, 1.6, 1.7, 2.4 for its stock-movement half, and 4.2) and corrected them; all of them pass against the unchanged production code, so no rework is owed. The full-size run on empty databases (10 shops, 1,000 products) passed with 990 products, 2,350 of 2,350 stock rows and a 247 MB peak for the products step. The feature is **verified**. The pending-environment items below are not blocking by default; the owner should read the first one.

## Standard (re-derived)
Derived from feature-spec.md, technical-design §6, and the SRS and use cases, not from tasks.md or the code review.

| Source | Statement (SRS, 0.27) | Criteria |
| :-- | :-- | :-- |
| FR-CAT-016 (Must) | The operator runs the seed command → at least 200 Vietnamese products, with sellers, categories, variants and stock. Notes: loads the category tree first; the full dataset is outside the repository and a loadable sample of at least 40 is inside. | AC-039-1.1 to 1.9, 4.1 to 4.6, 5.1, 5.2; TAC-039-1, 3, 6 |
| FR-CAT-017 (Should) | More than once → no duplicate records. Notes: a re-run adds only what is missing and never overwrites. | AC-039-2.1 to 2.5; TAC-039-4 |
| FR-CAT-024 (Must) | A shop or product that breaks a rule is skipped, the rest load, each skipped entry is reported with its reason. | AC-039-3.1 to 3.5, 1.7, 1.9 |
| NFR-LEG-002 (Must) | Seed data comes from a source whose terms permit its use, recorded in the repository. | AC-039-5.1 to 5.3 |
| NFR-REL-007 (Should, as amended) | Restore in 10 minutes or less, not counting seed products. | TAC-039-1 |
| UC-020 main 1, 2; alt 1a, 2a | Categories first; re-run after an interrupt; skip and report. | AC-039-1.1, 2.2, 3.1 |

Source check of the standard: every FR and the consequential UC-020 paths have criteria; the binding NFRs appear as TAC-039-1 and the legal-record criteria. No criterion misstates its FR. One reading is recorded, not a defect: FR-CAT-016's statement says "at least 200 products", while the repository sample is 40 (SRS 0.25, owner's export, Q25) and the full set is only checked at 1,000 generated products (Q26, owner-approved, 2026-12-17). Both follow the SRS notes and the owner's amendments. See Pending environment.

## Audit table
"Strengthened" means this audit rejected the earlier test as weak or missing and corrected it (commits at the end of this section). All results are from this session's runs.

| AC | Encodes | Test(s) | Audit | Observed |
| :- | :------ | :------ | :---- | :------- |
| AC-039-1.1 | FR-CAT-016, UC-020 main 1 | `CatalogSeedFlowTests`; `SeedCategoriesCommandTests` | was `count > 0`; strengthened: the stored categories equal the 5,266 in `categories.json` | green |
| AC-039-1.2 | FR-CAT-016, FR-CAT-024 | `CatalogSeedFullSizeTests` (10 shops, 1,000 products, 10 planted) | faithful; the empty-database guard stopped a seeded volume earlier; run on freshly reset volumes | green: 990 products, exactly the 10 planted reported, 2,350 of 2,350 stock rows |
| AC-039-1.3 | FR-CAT-016, UC-020 main 2 | `SeedSampleTests` (Catalog only); **new** `CatalogSeedSampleTests` | no end-to-end test used the committed sample; added: default dataset, shops in Identity, every product with variants, stock rows equal the sample, nothing skipped | green |
| AC-039-1.4 | FR-CAT-016 | `SeedProductsCommandTests` (first test) | was title, status, shop, category, prices only; strengthened: description, attribute value, option name and values | green |
| AC-039-1.5 | FR-CAT-016, FR-INV-001 | `CatalogSeedFlowTests`; `SeedProductsCommandTests` | was VND and reserved = 0 only; strengthened: stored (price, on-hand) pairs equal the dataset's | green |
| AC-039-1.6 | FR-CAT-016, BR-039-14 | `SeedProductsCommandTests` (first test) | no assertion existed although the dataset line holds `imageUrls`; added: no table row or outbox envelope contains the link (scan seen to fail when the text is present) | green |
| AC-039-1.7 | FR-CAT-016 | `SeedProductsCommandTests`; `SeedShopsCommandTests` (counts via `Shops()`) | Identity faithful; Catalog asserted a word in the output only; strengthened: count rows for products and variants on a fresh run, a re-run and a run with a skip | green |
| AC-039-1.8 | FR-CAT-016 | `SeedShopsCommandTests`, `SeedProductsCommandTests`, `SeedDatasetReaderTests`; flow step 1 | faithful: exit 1, each problem with file and line, no rows | green |
| AC-039-1.9 | FR-CAT-016, FR-CAT-019 | `SeedCategoriesCommandTests`; flow step 2 | faithful: exit 2, problems listed, shops and products 0 | green |
| AC-039-2.1 | FR-CAT-017 | `SeedShopsCommandTests`; `SeedProductsCommandTests` | faithful (counts and row counts unchanged; outbox unchanged) | green |
| AC-039-2.2 | FR-CAT-017, UC-020 alt 1a | cancel-then-rerun (Catalog); fault after shop N (Identity) | faithful: final rows equal an uninterrupted run | green |
| AC-039-2.3 | FR-CAT-017 | `A_product_edited_through_the_seller_handlers_is_left_as_changed` | faithful: title and price stay changed | green |
| AC-039-2.4 | FR-CAT-017 | `CatalogSeedFlowTests` step 7 | on-hand 777 survived; the design's "no new `stock_movements` row" check was missing; added for the seeded variants (a first attempt counted all variants and raced the seller's new product, fixed) | green |
| AC-039-2.5 | FR-CAT-017 | `A_changed_shop_address_payout_and_password_are_kept_and_the_new_password_signs_in` | faithful: all changes kept, the new password signs in, the pattern's fails | green |
| AC-039-3.1 | FR-CAT-024, UC-020 alt 2a | `Ac_3_1_…`; integration skip test | faithful: title limit and key in the report, others load | green |
| AC-039-3.2 | FR-CAT-024 | `Ac_3_2_…` | faithful: the attribute named with its Vietnamese name | green |
| AC-039-3.3 | FR-CAT-024 | `Ac_3_3_…`; `Every_reason_is_reported_at_once` | faithful | green |
| AC-039-3.4 | FR-CAT-024 | `A_real_shop_holding_a_seed_name_is_skipped_and_stays_unchanged`; `A_shop_whose_snapshot_never_arrived…` | faithful, both sides | green |
| AC-039-3.5 | FR-CAT-024 | `A_corrected_entry_is_added_on_the_next_run` (both services) | faithful | green |
| AC-039-4.1 | FR-CAT-016 (sellers), FR-SHOP-011 | flow step 5; `A_seeded_shop_is_complete…` (verified flag) | faithful: sign-in with the pattern's password, BFF login, no verification step | green |
| AC-039-4.2 | FR-CAT-016 (sellers) | flow step 5 | was "list not empty"; strengthened: total, item count, variant count and available stock equal the seller's own shop in the dataset | green |
| AC-039-4.3 | FR-SHOP-011 | `A_seeded_shop_is_complete…`; flow step 6 | faithful: made-up address and payout, create and reactivate succeed | green |
| AC-039-4.4 | BR-039-6 | `The_seed_writes_only_the_two_shop_events…`; flow step 8 | faithful; the Mailpit `to:` query was checked on a standalone Mailpit and finds a message sent to `seed.hivespace.test`, so it can fail | green |
| AC-039-4.5 | BR-039-7 | `An_unreadable_dataset_or_a_missing_pattern…`; flow step 1 | faithful: exit 1, `seed.password_pattern_missing/_invalid`, no rows, later steps not run | green |
| AC-039-4.6 | NFR-SEC-008 | `Stdout_stderr_and_the_logs_hold_neither…`; `The_stop_messages_never_hold_the_pattern` | faithful; repo scan: no pattern file tracked, `.local/` ignored, tests use a test-only pattern | green |
| AC-039-5.1 | NFR-LEG-002 | `data/catalog-seed/SOURCE.md`; `check_seed_sample.py` | SOURCE.md names Tiki, the owner's acceptance and BR-039-10 to 14 (read) | ok |
| AC-039-5.2 | NFR-LEG-002 | `check_seed_sample.py` | 40 products, 3 shops, no other dataset | ok |
| AC-039-5.3 | NFR-LEG-002 | `check_seed_sample.py` and its 46 pytest tests (a planted case per pattern) | faithful | ok |
| TAC-039-1 | NFR-REL-007 | `CatalogSeedFullSizeTests` | migrations, categories and shops took about 17 s; the command 40.8 s | green |
| TAC-039-2 | NFR-SEC-002, NFR-SEC-008 | `The_password_is_an_argon2id_hash_and_the_payout_number_is_encrypted…` | faithful | green |
| TAC-039-3 | BR-039-8 | `CatalogSeedFullSizeTests` | peak 247 MB for the products step (limit 500 MB) | green |
| TAC-039-4 | ADR-0002, FEAT-012 D-9 | `Running_twice_adds_no_rows_and_no_events`; flow re-run | faithful | green |
| TAC-039-5 | FEAT-014 D-7, D-8 | `Tac_039_5_a_category_load_waits_…` | faithful | green |
| TAC-039-6 | §3.1, D-1 | `CatalogSeedFlowTests` steps 1 to 3 | faithful: "exited 1", "exited 2", "already in progress" | green |

## Anti-fake-green review
- **Range.** FEAT-039's production code and tests reached `main` as squashed merges #19 and #23, so the per-task commits are not in history. The review used the two squash diffs and the branch's commits (`340a6d7` to `e989e86`).
- **Test edits found:** `ProductCreationFlowTests.LeafAsync` no longer inserts a fallback category (the fixture now loads the real tree; stated in the commit). `InventoryClientTests` TAC-015-3 times only the availability call; the 400 to 1,900 ms range is unchanged (stated in the commit). The Identity `Rig` and `StackFixture` changes add a port method and the tree load. No assertion was loosened, no case deleted.
- **Skips and mocks:** the only skip is `CatalogSeedFullSizeTests` without its dataset variable, listed in `check_test_skips.py` with its reason (the script passes). The unit tests use fakes for ports, as designed; the integration and system tests use real Postgres and the real stack.
- **Coverage configuration:** none changed. `.gitleaks.toml` gained an allowlist for the sample's product keys, limited to one path and a bare UUID.
- **Code review's own notes:** its reviewer 2 ran inline, and the seed's production code (#19, #23) was never in a review range. See Findings.

## Corrected tests
All corrections move a test toward its criterion; production code is unchanged and all pass.
- `0fa6bb1` FEAT-039 acceptance: correct test for AC-039-1.4, AC-039-1.6, AC-039-1.7 (`SeedProductsCommandTests`): description, attribute value and option now compared; no table or outbox row holds the image link (checked to fail when the text is present); the count rows printed for products and variants are asserted on a fresh run, a re-run and a skip.
- `195d46c` FEAT-039 acceptance: correct test for AC-039-1.1, AC-039-1.3, AC-039-1.5, AC-039-2.4, AC-039-4.2 (`CatalogSeedFlowTests`, new `CatalogSeedSampleTests`): category count equals the tree file; stored (price, on-hand) pairs equal the dataset's; the seller's list equals their own shop in the dataset; no stock movement on a re-run; the committed sample is seeded end to end. The three seed test classes share one xunit collection, because the dashboard command refuses a second run and the settings are shared (the first attempt failed without it).

## Independent execution
Cold start throughout: the persistent `hivespace-postgres` and `hivespace-mongo` volumes (and their containers) were removed before the full-size run and before the solution run; no process or container started by another session was reused. The AppHost used for E2E was started by this run and stopped with SIGTERM (SIGINT is ignored for a background process), and the Aspire children exited.

| Check | Command | Observed |
| :-- | :-- | :-- |
| Feature suites | `dotnet test --project` on Catalog unit (232), architecture (5), integration (142), Identity unit (226), integration (232), `Identity.Tests` (4) | all passed, 0 failed (before the test corrections; Catalog integration 10 of 10 `SeedProductsCommandTests` after) |
| Sample check and script tests | `python -I tools/scripts/check_seed_sample.py .`; `pytest tools/scripts/tests` | ok; 46 passed |
| Full-size run | `HIVESPACE_FULL_SEED_DATASET=<fresh 10-shop, 1,000-product dataset> dotnet test --project tests/system/HiveSpace.SystemTests --filter-class "*CatalogSeedFullSizeTests"` on empty volumes | passed; command 40.8 s (check 0.7, categories 7.6, shops 8.6, products 21.8); 990 products, 10 planted reported; last stock row 246 s after the command (2,350 of 2,350); products step peak 247 MB; `catalogdb` 19 MB, `inventorydb` 11 MB, `identitydb` 8 MB |
| Seed system tests | `--filter-class` flow and sample classes | passed (2 of 2) after the corrections |
| Whole solution, fresh volumes | `dotnet build HiveSpace.slnx` (0 warnings, 0 errors); `dotnet test --solution HiveSpace.slnx` | 1,004 total, 1,003 passed, 0 failed, 1 skipped (the full-size test, run above) |
| Go | `go test -short ./libs/go/... ./services/inventory/... ./services/cart/...` | all ok |
| Python | `uv run pytest`, `mypy`, `lint-imports` in `services/notification` | 98 passed; no issues; 2 contracts kept |
| Web | `pnpm turbo run lint typecheck test build` | 13 of 13 tasks successful |
| Contract tests | `tests/contract` `pnpm test` | 306 scenarios, 2,268 steps passed |
| E2E | `tests/e2e` `pnpm test` against a built AppHost started by this run | 31 passed, 1 skipped (not a FEAT-039 test); no E2E path is owed by this feature (UC-020 is not a hero flow) |
| Test integrity | `python -I tools/scripts/check_test_skips.py .` | exit 0 |
| Migrations | fresh Postgres volumes in the full-size and solution runs | applied in each service; no schema change in this feature |

Flaky behaviour: none in the pre-existing tests. The first run of the corrected flow test failed twice, both from the audit's own test code (two classes seeding in parallel; a stock-movement count racing the seller's new product), and both were fixed in the test.
`dotnet run` stalled in the Playwright web server (600 s), as scaffold-notes §7 records; the built AppHost executable was used instead.

## Direct verification
- **Side effects:** no email to `*@seed.hivespace.test` (Mailpit search, after the run, with the query validated); the Identity outbox holds only `ShopRegistered` and `ShopChanged` (integration test); the stored payout is encrypted with the active key id and the password is argon2id (TAC-039-2 test).
- **Re-run behaviour on the real stack:** a stock edit to 777 survived a re-run, 41 products stayed 41, and no movement row was added.
- **NFR measurements (indicative, local sandbox):** NFR-REL-007 as amended: migrations, categories and shops 17 s for the 1,000-product set. The products step takes 22 s for 1,000 products with a 247 MB peak.
- **Contracts:** no HTTP, gRPC or event contract changed; the 306 contract scenarios pass.
- **Written rules** (`docs/repo-structure.md`, `docs/dev-standards.md`): the added files follow the .NET rich layout (one port per file; `PortLayoutTests` and NetArchTest pass; adapters one per file, in concern folders); the seed steps are excluded from the deployed manifest (`ExcludeFromManifest`); no secret is committed. Two documentation gaps already escalated in design §8 remain, see Findings (minor).
- **Screens:** none (operator command); `ui-design.md` states so.

## Pending environment (not blocking by default)
1. **The real full dataset was never seeded.** Acceptance of AC-039-1.2 and TAC-039-1 and 3 is at 10 shops and 1,000 generated products, as the owner decided on 2026-12-17 (Q26). The 100-shop, about 30,000-product run overflowed the local Service Bus emulator topic on 2026-12-06, and that behaviour at full size is not retested. FR-CAT-016's "at least 200 Vietnamese products" is shown with generated products, not the owner's crawled set, whose preparation is outside the feature (Q19). Verifying the full set needs the owner's dataset and a broker that holds about 100,000 messages (FEAT-037).
2. **gitleaks** is not installed in the sandbox; it runs in CI (`.github/workflows/security.yml`). The `.gitleaks.toml` allowlist for the sample's keys was not run here.
3. **The real password pattern** is secret and was not seen or tested; the tests use a test-only pattern.

## Findings

### Rework
None.

### Design defect
None.

### Minor
- **M-1 (process).** The code review (`code-review.md` Notes) says FEAT-039's production code (Identity and Catalog seed commands, handlers, readers, `Seed.cs`, `tools/datagen`, `check_seed_sample.py`) reached `main` in #19 and #23 before review-feature existed and has never been reviewed, and that reviewer 2 ran inline. This audit exercised that code through the tests and found no failure, but it is not a code review. The user may want a separate review.
- **M-2 (documentation, existing escalation).** `docs/repo-structure.md` does not list `data/`, and `docs/repo-structure.md` / `docs/dev-standards.md` still say the seed lives in `tools/` and runs locally only, while the seed is a set of service subcommands that also run on the demo (design §8). Owner: architecture / dev-standards update.
- **M-3 (documentation).** technical-design TAC-039-3 still quotes the stopped 30,000-product run (95 MB), which the code review says was measured before the CR-3 fix and is not used. The measured figure is 247 MB at 1,000 products (`seed-run.md`: 245 MB).
- **M-4 (traceability).** Many seed test names do not carry AC ids; the AC-to-test mapping above was made by behaviour. Not blocking.
- **M-5 (test practice).** `CatalogSeedFullSizeTests` needs empty databases and must be run alone with `--filter-class`; it stops with a reset message otherwise. The AppHost's persistent containers are left in place by the system and E2E runs, so the next such run needs the reset in scaffold-notes §7.

## RTM
Test ref appended (the report path, no `(partial)` marker, since the plan lists these FRs whole for FEAT-039): FR-CAT-016, FR-CAT-017, FR-CAT-024, NFR-LEG-002 → `features/FEAT-039-catalog-seed/acceptance-report.md`.

FEAT-039 is verified: the loop's position is computed from accepted reports against the plan, not stored here.
