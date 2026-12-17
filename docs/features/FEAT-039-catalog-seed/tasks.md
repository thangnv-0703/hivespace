# Tasks: FEAT-039 — Catalog seed

> Executes: docs/features/FEAT-039-catalog-seed/technical-design.md
> Status: pending · Last updated: 2026-12-17 (T10 reduced to 10 shops and 1,000 products, feature-spec Q26)
> Order: dataset contract → Identity (domain, handler, command) → Catalog (reader, categories step, products handler, command) → AppHost command → sample → system test → full-size run → verify. No UI tasks (no screens). No E2E task: UC-020 is not among architecture §8.6's hero flows.

- [x] T1 — Dataset contract and sample check (design §3.2, §3.3 codes, §5.5, §5.6; NFR-LEG-002, AC-039-5.1..5.3)
      - `data/catalog-seed/README.md`: format, email rule, `Seed:Dataset`, report and the `seed.*` reason codes. It must not contain the pattern.
      - `data/catalog-seed/SOURCE.md`: origin, BR-039-9 acceptance, preparation rules BR-039-10..14.
      - `data/catalog-seed/sample/README.md` placeholder until the owner's sample arrives (T8).
      - `tools/scripts/check_seed_sample.py`, its pytest with planted fixtures (a phone, an email, a link, "Tiki", "tikì"), and a CI step beside `i18n_parity.py`. Until T8 the script runs in `--allow-missing-sample` mode.
      - A dataset generator for tests (`tools/datagen/catalog_seed.py`, repo-structure's `tools/datagen/`). It writes a valid dataset of N shops and M products against a given category tree (default `data/category-tree/test/`), with optional planted bad entries. T3–T10 use it.
      Done when: the script's tests pass (each planted pattern caught, the clean fixture passes, `imageUrls` ignored); the generator's output passes the script.

- [x] T2 — Identity domain and seed logic (design §3.3 shops, §3.4, §5.2 Domain/Application; FR-CAT-016, FR-CAT-024, BR-039-6, BR-039-7)
      - `Shop.Register(Guid id, …)` overload.
      - `SeedPasswordPattern` (`{name}`, `{ascii}`, missing/invalid, hidden `ToString`).
      - `SeedSellerDetails.For(position, name)`.
      - `CheckSeedShopsHandler` and `SeedShopsHandler`, with ports `ISeedShopReader` and `IShopStore.FindByIdAsync`.
      Done when: unit tests pass for the pattern (both placeholders, Vietnamese marks and `đ`, missing, empty, no placeholder, `ToString` hides it), the generated details (pass every domain factory; email from key), and the handler with fakes. The handler cases: added, already there by id after a rename, `identity.email_in_use`, `identity.shop_name_taken`, `identity.password_*`, all reasons at once, duplicates in the file, and outbox rows limited to `ShopRegistered` + one `ShopChanged` with both flags true (AC-039-3.3, 3.4, 4.4, 4.5).

- [x] T3 — Identity `seed-shops` command and adapters (design §3.1 steps 1 and 3, §3.5, §5.2 Infrastructure/Api; AC-039-1.7, 1.8, 2.1, 2.2, 2.5, 3.4, 3.5, 4.3, 4.5, 4.6; TAC-039-2)
      `JsonSeedShopReader`, `EfShopStore.FindByIdAsync`, `SeedShopsCommand` (with `--check`), `SeedReportPrinter`, and `Program.cs` dispatch.
      Done when: Identity integration tests (Testcontainers) pass for all of these:
      - unreadable dataset and missing pattern → exit 1 with no rows;
      - run twice → all already there;
      - fault after shop N, then a re-run → same as one run;
      - a changed shop, address, payout and password are kept, and sign-in works with the new password;
      - a real shop holding a seed name → skipped, and that shop is unchanged;
      - a corrected entry is added;
      - `SetupComplete` and the §3.4 values;
      - argon2id hash and encrypted payout (TAC-039-2);
      - stdout, stderr and logs hold neither the pattern nor any password (AC-039-4.6).

- [x] T4 — Catalog dataset reader and `seed-categories` step (design §3.1 step 2, §3.2 "cannot be read", §5.3 `SeedCategoriesHandler`, `JsonlSeedDatasetReader`; AC-039-1.1, 1.8, 1.9)
      Port `ISeedDatasetReader`, adapter `JsonlSeedDatasetReader` (streamed, line numbers, ignores `aiFilled`/`imageUrls`, unknown key → entry invalid), `SeedCategoriesHandler`, `SeedCategoriesCommand`, `Program.cs` dispatch.
      Done when: unit tests for the reader pass (each "cannot be read" case with its file and line; field type errors skip only the entry; mapping to `ProductDraft` with decimals). Catalog integration tests pass for three cases:
      - an empty database plus `data/category-tree/test` → `APPLIED`, exit 0;
      - a refused file → exit 2 with every problem;
      - a broken dataset → exit 1 before any category is written.

- [x] T5 — Catalog `SeedProductsHandler` (design §3.3 products, §5.3 Application; FR-CAT-016, FR-CAT-017, FR-CAT-024, BR-039-3, BR-039-4)
      Ports `ICategoryTreeHold` and `IProductStore.FindIdempotencyKeysAsync`; the handler with the snapshot wait, the per-category facts cache and one transaction per product through `ProductValidator`, `Product.Create` and `ProductEventStager`.
      Done when: unit tests with fakes pass for:
      - added;
      - already there (and its variants counted);
      - `seed.shop_unknown`, `seed.shop_not_loaded` and `catalog.shop_not_ready` skipping all of a shop's products;
      - a 5-character title (AC-039-3.1);
      - a missing required attribute named with its vi name (AC-039-3.2);
      - several reasons on one line (AC-039-3.3);
      - a duplicate key;
      - the wait stops on all ready, on idle and at the cap;
      - facts read once per category.

- [x] T6 — Catalog `seed-products` command and adapters (design §3.1 step 4, §3.5, §5.3 Infrastructure/Api; AC-039-1.4, 1.6, 1.7, 2.1, 2.2, 2.3, 3.5; TAC-039-4, TAC-039-5)
      `NpgsqlCategoryTreeHold`, `EfProductStore.FindIdempotencyKeysAsync`, `SeedProductsCommand`, report printing, `Program.cs` dispatch.
      Done when: Catalog integration tests pass for all of these:
      - a seeded product matches its entry and is Active in its shop and leaf, with no image data;
      - the outbox holds `ProductChanged` plus one `VariantCreated` per variant with the dataset stock;
      - run twice → no new rows and no new outbox rows;
      - cancel after N products, then a re-run → equal to one uninterrupted run;
      - a product edited through FEAT-013's handlers is left as changed;
      - a corrected entry is added;
      - a concurrent `load-categories` waits until the step ends (TAC-039-5).

- [x] T7 — AppHost steps and **Seed catalog** command (design §3.1, §5.4; BR-039-1, BR-039-2; D-1, D-10; TAC-039-6)
      - `Resources/Seed.cs` with the four step resources and `DevSecrets.LoadSeedPasswordPattern`.
      - `Seed:Dataset` in AppHost `appsettings.json` (default `sample`).
      - The `seed-catalog` command on `catalog`.
      - The steps are excluded from the deployed profile.
      - A note in `docs/scaffold-notes.md` on how to create `.local/dev-secrets/seed-password-pattern.txt`, without any pattern.
      Done when: on the local stack with the T1 fixture as dataset, the command runs the four steps in order and reports success, and three failure cases behave as designed:
      - no pattern file → it stops at step 1;
      - a broken dataset → it stops at step 1 or 2;
      - a refused category file → it stops at step 2.

      A second run is refused while a step is running. The command's behaviour is covered by the T9 system test.

- [x] T8 — Commit the owner's sample (design §3.2, §5.5; AC-039-1.3, 5.2, 5.3; feature-spec §7 "categories agree")
      Depends on the owner's export (design §8). Replace the placeholder with `data/catalog-seed/sample/` and drop `--allow-missing-sample` from CI.
      Done when: `check_seed_sample.py` passes, and a Catalog integration test loads `data/category-tree` plus the sample with 0 products skipped and ≥ 40 added. If the owner's sample is not yet available, stop here and report T8 as blocked, not done.

      > Done 2026-12-06. The owner's export has 3 shops and 40 products (103 variants), so the sample minimum was lowered from 200 to 40 (feature-spec Q25, SRS 0.25). `check_seed_sample.py .` (no flag) passes; `SeedSampleTests` loads `data/category-tree` plus the sample: 40 added, 0 skipped.

- [x] T9 — System test across the stack (design §6 rows marked "System test"; AC-039-1.1, 1.3, 1.5, 1.9, 2.4, 4.1, 4.2, 4.3, 4.4, 4.5; TAC-039-6)
      `tests/system/HiveSpace.SystemTests/CatalogSeedFlowTests.cs`, which runs **Seed catalog** through `Aspire.Hosting.Testing` with a test pattern.
      Done when the system test shows all of these:
      - categories, shops, products and stock rows are present, with `reserved = 0` and VND prices;
      - sign-in as a seeded seller works with no verification step;
      - FEAT-013's list shows the products with stock;
      - create and reactivate succeed;
      - a stock change survives a re-run;
      - Mailpit holds no message to `*@seed.hivespace.test`;
      - a missing pattern or a refused category file leaves `shops` and `products` empty.

- [x] T10 — Reduced-size run and measurements (design §6 AC-039-1.2, TAC-039-1, TAC-039-3; §8; amended 2026-12-17, feature-spec Q26)
      Generate 10 shops and 1,000 products with T1's generator against the real `data/category-tree`, including about 10 planted bad entries (`python -I tools/datagen/catalog_seed.py .local/seed-1k/dataset --shops 10 --products 1000 --bad-products 10 --tree data/category-tree --seed 39 --planted-out .local/seed-1k/planted.json`), and run **Seed catalog** on a clean local stack through `CatalogSeedFullSizeTests` with `HIVESPACE_FULL_SEED_DATASET` set to the absolute path of `.local/seed-1k/dataset` (the test reads `planted.json` from the dataset's parent folder). The dataset is generated, not committed (`.local/` is ignored); the category tree and the generator are in the repository. The full 30,000-product run is no longer required.
      Done when:
      - every valid entry exists and only the planted entries are in the reports (AC-039-1.2);
      - migrations, categories and shops finish within 10 minutes (TAC-039-1);
      - the products step's peak working set stays under 500 MB (TAC-039-3);
      - all stock rows arrive.

      Record the dataset size, the step times, the time until the last stock row, and the `catalogdb`/`inventorydb` sizes in this feature's folder (`seed-run.md`). `CatalogSeedFullSizeTests` takes the dataset from `HIVESPACE_FULL_SEED_DATASET`, so it runs against this dataset; update its comment to the new size.

      > **Skipped at the owner's request (2026-12-02), not done.** The run was started and stopped before it produced a result; the owner asked to test with a small sample instead. `CatalogSeedFlowTests` (generated data) passed 1/1 that day; it does not cover this task.
      > Unverified: AC-039-1.2 at full size, TAC-039-1, TAC-039-3, and the arrival of all stock rows. No `full-size-run.md`, so the hosting ADR (§8) has no measured sizes.
      > To run it later: `tests/system/HiveSpace.SystemTests/CatalogSeedFullSizeTests.cs`, on empty databases.

      > **Second run (2026-12-06), stopped by the owner, not done.** Dataset: `tools/datagen/catalog_seed.py --shops 100 --products 30000 --bad-products 50 --tree data/category-tree --seed 39`, in `.local/full-seed/`.
      > Measured before the stop: the **Seed catalog** command took 288 s, and all 29,950 valid products were in `catalogdb`. The products step's peak working set was 95 MB (TAC-039-3 met), as on 2026-12-02.
      > Not met: stock rows arrived at about 430 a minute (21,350 of 70,451 after about 52 minutes). From about 15:00 UTC, Catalog's outbox relay was refused by the Service Bus emulator: "The maximum entity size has been reached or exceeded" on topic `hivespace-events`, then namespace throttling (error 50002). Its last send was at 15:18, with 53,157 events still unsent.
      > The backlog of about 100,000 events (one `ProductChanged` per product, one `VariantCreated` per variant) fills the emulator topic. Each of its three subscriptions keeps every event, and Inventory's consumer (`libs/go/eventbus`: one receiver, 10 messages per receive, handled one at a time) drains them too slowly.
      > Still unverified: AC-039-1.2 (all stock rows) and TAC-039-1. No `full-size-run.md` was written.

      > **Done 2026-12-17 at the reduced size (feature-spec Q26); the two notes above are history.** Recorded run in `seed-run.md`, on empty databases: 990 products added, only the 10 planted entries reported, 2,350 of 2,350 stock rows 260 s after the command, products step peak 245 MB. The first two runs that day do not count: one peaked at 512 MB, the other re-ran on seeded data (code review CR-1, CR-3).

- [x] T11 — Verify (design §6 all rows, TAC-039-1..6)
      Done when all of these pass:
      - every AC and TAC check;
      - `dotnet build HiveSpace.slnx && dotnet test --solution HiveSpace.slnx` (NetArchTest layer rules and `PortLayoutTests` included);
      - `go test -short ./services/inventory/...` (unchanged service, regression);
      - `check_seed_sample.py`;
      - gitleaks;
      - the system tests.

      Also: the RTM Design ref is present, and the §8 obligations for FEAT-018/019/032/036/037 are noted for those designs. Any check that needs T8's sample stays open until T8 is done.

      > Done 2026-12-06, with exceptions the owner accepted: T10 was skipped at the owner's request, so **AC-039-1.2** (all stock rows at full size) and **TAC-039-1** stay unverified. TAC-039-3 was measured in T10's stopped run (95 MB).
      > Results:
      > - `dotnet build` passed (0 warnings). `dotnet test --solution HiveSpace.slnx` passed: 1,008 tests, 0 failed. The 1 skipped test is `CatalogSeedFullSizeTests`, which skips unless its dataset is set. NetArchTest, `PortLayoutTests` and the system tests are included.
      > - `go test -short ./services/inventory/...` passed: 73 tests.
      > - `check_seed_sample.py .` is ok, and its pytest passed: 18 tests.
      > - The RTM Design refs for FR-CAT-016, FR-CAT-017 and FR-CAT-024 are present. The design's §8 holds the obligations for FEAT-018, 019, 032, 036 and 037.
      > - gitleaks is not installed locally; it runs in CI (`.github/workflows/security.yml`) on push.
      >
      > Update 2026-12-17: T10 is now done at the reduced size (feature-spec Q26), so AC-039-1.2 and TAC-039-1 are covered by its run, and TAC-039-3 by its 245 MB peak. The 95 MB above was measured before the code review's CR-3 fix and is not used. The other checks above were not re-run.
