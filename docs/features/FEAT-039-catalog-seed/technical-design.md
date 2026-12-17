# Technical Design: FEAT-039 — Catalog seed

> Feature from: docs/implementation-plan.md · Epic: E3 Catalog
> Business spec: [feature-spec.md](feature-spec.md) (Agreed 2026-12-01)
> Implements: FR-CAT-016, FR-CAT-017, FR-CAT-024, NFR-LEG-002 · Uses: FR-CAT-001..005, FR-CAT-019..023, FR-SHOP-001..011, FR-ROLE-002, FR-INV-001, FR-CUR-003, NFR-REL-007, NFR-SEC-002, NFR-SEC-008 · Realizes: UC-020 (main 1, 2; alt 1a, 2a) · Screens: none (operator command)
> Depends on: FEAT-009, FEAT-010 (shop and its setup), FEAT-012 (create path, `VariantCreated` → Inventory), FEAT-013 (product list with stock), FEAT-014 (category load)
> Status: Verified · Date: 2026-12-01
> Amended: 2026-12-17 — T10 and its criteria use a generated dataset of 10 shops and 1,000 products instead of 100 and 30,000 (feature-spec Q26).
> Diagram: [design-flow.html](design-flow.html) (interactive flow diagram, html-flow-diagram)

## 1. Intent
Each service seeds only its own data, through operator subcommands on its own executable, as FEAT-014 did for the category tree. Identity creates the seller accounts and shops. Catalog loads the category tree and then the products. Stock reaches Inventory through FEAT-012's existing `VariantCreated` events. One AppHost dashboard command, **Seed catalog**, runs the four steps in order and stops at the first step that fails. The dataset is a directory holding `shops.json` and `products.jsonl`. The shop ids and product keys it carries make every re-run recognise what it already created, so no table changes.

Answers to feature-spec §7 "For detailed design":
- **FEAT-012's create path at about 30,000 products, and stock on a re-run:**
  - Each product goes through the same validator (`ProductValidator`), factory (`Product.Create`), event stager and shop-readiness rule as `POST /v1/seller/products`, one transaction per product (D-4).
  - The products step holds the shared category-tree lock for its whole run, so each category's rules are read once (D-8).
  - Stock is not written by the seed. Each product commits with one `VariantCreated` per variant in its outbox, and Inventory creates the stock row from it (FEAT-012 D-9). A committed product therefore always gets its stock: the outbox retries until the broker accepts the event, and Inventory's handler is idempotent. A re-run has no stock to repair (D-5).
  - Volume: the crawl holds 33,133 products with 35,980 variants. That is about 69,000 events, which the outbox relay sends at 50 a second, so about 25 minutes. BR-039-8 sets no time limit, so the relay is not changed (§8).
- **Dataset format, where the full dataset lives, and how the operator chooses:**
  - Format: §3.2 (D-2).
  - The committed sample is `data/catalog-seed/sample/`. The full dataset is a directory of the same layout kept outside the repository; locally it goes in the git-ignored `.local/catalog-seed/`.
  - The AppHost setting `Seed:Dataset` picks it: `sample` (the default) or a directory path (D-10).
  - Another machine gets the full dataset by a private copy from the owner. The deployed demo reads it from private storage that FEAT-037 sets up (§8).
- **How a re-run recognises what it created:**
  - A shop by the `id` the dataset gives it, which becomes the shop's id. A rename does not change it.
  - A seller account by its email address, `<key>@seed.hivespace.test`, derived from the shop's `key`.
  - A product by the dataset `key`, stored as the product's FEAT-012 `IdempotencyKey`. Edits never change that key (FEAT-013 keeps edit keys in `LastEditKey`).
  - A shop the seed did not create has another id. Its name blocks a seed shop only through the unique-name rule, and then the seed shop is skipped (D-3, AC-039-3.4).
- **Password pattern:**
  - It is a secret setting, `Seed:PasswordPattern`, with the placeholders `{name}` and `{ascii}` (§3.4).
  - Locally the owner writes it to `.local/dev-secrets/seed-password-pattern.txt`, which is git-ignored and never generated. In the deployed demo it is a vault secret (FEAT-037).
  - Each generated password must pass `PasswordPolicy` (FR-AUTH-003), or that shop is skipped (D-6).
- **No email:**
  - The shop step writes only `ShopRegistered` and one `ShopChanged` per shop. These are not among Notification's email events.
  - It never writes `UserRegistered` or `VerificationEmailRequested`, which are the verification-email events.
  - The addresses are on the reserved `.test` domain, which can never receive mail.
  - FEAT-032 gets an obligation for emails that orders trigger later (D-7, §8).
- **Shops ready to sell (FR-SHOP-011):** the seed sets a made-up pickup address and payout through `Shop.SetPickupAddress` and `Shop.SetPayout`. The `ShopChanged` it writes therefore carries `pickupAddressSet` and `payoutSet` as true, and Catalog's snapshot becomes ready. The products step waits for those snapshots before it adds any product (D-9).
- **AI-filled values and image links:** they are kept in the dataset only. An attribute entry may carry `aiFilled: true`, and a product may carry `imageUrls`. The seed reads neither and stores neither (AC-039-1.6, BR-039-11, BR-039-14).
- **Categories:** the seed loads the committed owner's file `data/category-tree/` through FEAT-014's `LoadCategoryTreeHandler`. Task T8 proves the sample agrees with it: the sample loads with nothing skipped.
- **Hosting mismatch (Azure Database for PostgreSQL versus Neon):** this is an architecture decision, not this feature's. It is escalated with a size estimate (§8).

## 2. Codebase context
Surveyed on 2026-12-01 on `feat/013-manage-products-and-stock` at `2f50f3c` (FEAT-001..006, 009, 010, 012, 013, 014 built).

- **Catalog** (rich, .NET; migrations up to `ManageProducts`, PascalCase columns):
  - `Program.cs` dispatches `args[0] == "load-categories"` to `LoadCategoriesCommand`. It builds the same host without Kestrel or hosted services, migrates, runs the handler, and prints the report with exit codes 0, 1 and 2. This feature copies that pattern.
  - `CreateProductHandler` composes these parts, which the seed reuses unchanged:
    - `ShopReadiness.Violations`;
    - `ICatalogUnitOfWork` (`ExecuteInTransactionAsync`, `LockCategoryTreeSharedAsync`, `SaveChangesAsync` with `DuplicateIdempotencyKeyException`);
    - `CategoryFactsReader` (internal);
    - `ProductValidator.Validate`;
    - `Product.Create(valid, shopId, idempotencyKey, newId, now)`;
    - `ProductEventStager.ProductChanged` and `VariantsCreated`;
    - `StoredClock`.
  - `IProductStore.FindByIdempotencyKeyAsync(shopId, key)` exists. The unique index is `IX_products_ShopId_IdempotencyKey`.
  - `IShopSnapshotStore.FindAsync(shopId)` exists. `ShopSnapshot.MissingParts()` exists.
  - `ProductDraft` takes amounts and stock as `decimal` (FEAT-012 D-14).
- **Identity** (rich, .NET):
  - `User.Register` (UUID v7, Buyer role), `VerifyEmail`, `GrantRole(Role.Seller)`; `Credential.Create` with `IPasswordHasher` (argon2id); `IUserRepository.Add(user)`, `AddCredential` and `SaveChangesAsync`. The last one maps unique conflicts to `EmailInUseException`, `ShopAlreadyOwnedException` and `ShopNameTakenException`.
  - `Shop.Register(ownerUserId, name, type, now)` always makes a new v7 id. `IShopStore` has `FindByOwnerAsync`, `NameExistsAsync` and `Add`, but no find by id.
  - `PickupAddress.Create(...)` requires a phone in Vietnamese form (`+84` then 9 digits starting with 2, 3, 5, 7, 8 or 9). `BankName`, `AccountHolder` and `BankAccountNumber` (6–19 digits) are protected by `IBankAccountProtector`.
  - `ShopSettings.QueueShopChanged` writes `ShopChanged` with the current version and both readiness flags. `RegisterShopHandler` writes `ShopRegistered` and an audit row `SellerRoleGranted`.
  - `Program.cs` has no subcommand yet.
- **Notification:** emails are sent only for `UserRegistered`, `VerificationEmailRequested`, `PasswordChanged`, `ExternalLoginLinked` and `SignInCodeRequested`. Contacts are projected from the same events, so a seeded seller has no contact row (§8).
- **Inventory:** creates `stock` from `VariantCreated` (inbox and insert in one transaction, `ON CONFLICT DO NOTHING`); `reserved` defaults to 0. No change here.
- **Messaging:** `OutboxRelay` sends at most 50 rows per 1-second tick, one `PublishAsync` each.
- **AppHost:** `DotnetServices.cs` registers `catalog-load-categories` as a manual-start project resource. `DevSecrets` keeps local secrets in `.local/dev-secrets/`; `.local/` is git-ignored. No dashboard command exists yet.
- **Data:** `data/category-tree/` holds the owner's tree (5,266 categories, 349 attributes, `owner-ids.json` for brand ids from 100,000,000 up). `references/hivespace.crawler/crawler-state/tiki-v2/bundles/` holds 666 crawled bundles (33,133 products, 35,980 variants, 2,158 Tiki sellers). That is raw crawl, not the prepared dataset. `.local/tiki/` is an older local merge marked "never seed"; it is not used.
- **Tests:** `tests/system` boots the AppHost through `Aspire.Hosting.Testing` and reads the databases with Npgsql (`ProductCreationFlowTests`). The service integration tests use Testcontainers Postgres.
- **Divergences recorded:**
  1. dev-standards §2 and repo-structure put the seed under `tools/seed/` and run `tools/` locally only (NFR-COST-003). Here the seed is a set of service subcommands, as FEAT-014 D-3 did, because no outside tool may write a service's database. The full seed also runs on the demo (BR-039-2, via FEAT-037). Both rules need a wording update (§8).
  2. Architecture §5.2 lists FR-CAT-016 under Catalog only. Shops and accounts belong to Identity, so Identity seeds them. This is no ownership change: each service writes only its own data.
  3. Architecture R-3 and the plan's FEAT-037 entry assume Neon; the owner states Azure Database for PostgreSQL (feature-spec Q7, §8).
  4. The plan row for FEAT-039 lists FR-CAT-016 and FR-CAT-017 only; the spec adds FR-CAT-024 (§8).

## 3. API contracts
No HTTP endpoint, gRPC method or event changes. The operator interface is four subcommands, the dataset format and the report.

### 3.1 Commands (operator interface)
The steps below run in this order. **Seed catalog** runs them; each step can also be started alone.

| # | AppHost resource | Command | Writes | Exit codes |
| :-- | :-- | :-- | :-- | :-- |
| 1 | `seed-1-check` | `Identity.Api seed-shops --source <dataset> --check` | nothing | `0` ready · `1` stopped |
| 2 | `seed-2-categories` | `Catalog.Api seed-categories --source <dataset> --categories <data/category-tree>` | category tree | `0` applied or unchanged · `1` stopped · `2` category load refused |
| 3 | `seed-3-shops` | `Identity.Api seed-shops --source <dataset>` | accounts, shops, outbox | `0` finished (skips allowed) · `1` stopped |
| 4 | `seed-4-products` | `Catalog.Api seed-products --source <dataset>` | products, variants, outbox | `0` finished (skips allowed) · `1` stopped |

**What each step does:**
- **Step 1** reads `shops.json` and the password setting, and writes nothing. It stops with exit 1 in these cases:
  - the dataset directory or `shops.json` is missing or not readable (AC-039-1.8);
  - `Seed:PasswordPattern` is missing or empty → `seed.password_pattern_missing` (AC-039-4.5);
  - the pattern has no placeholder → `seed.password_pattern_invalid`.
- **Step 2** first reads every file of the dataset in full. It stops with exit 1 if any file cannot be read, before it loads anything (AC-039-1.8). Then it runs FEAT-014's `LoadCategoryTreeHandler` on `--categories`. A refused load prints FEAT-014's problem list and exits 2, before any shop or product exists (AC-039-1.9).
- **Step 3** repeats step 1's checks, then adds the missing shops (§3.3).
- **Step 4** waits for the shop snapshots, then adds the missing products (§3.3).
- **"Stopped"** means the step prints its reason and writes nothing. A stopped or refused step ends the whole run. Messages never contain the pattern or a password (AC-039-4.6).

**How the operator runs it:**
- **Locally:** **Seed catalog** is a dashboard command on the `catalog` resource (D-1). Each step's report is in that resource's console log. While a step is running, the command refuses to start a second run.
- **Without the dashboard:** run each step with `dotnet run --project <service> -- <args>` and that service's connection string, in the order above.
- **Deployed demo:** FEAT-037 runs the same four commands as one-off jobs on the service images.

### 3.2 Dataset format (`data/catalog-seed/README.md` documents it)
A dataset is a directory with two files. The committed sample is `data/catalog-seed/sample/`, and the full set uses the same layout (D-2).

**`shops.json`**
```json
{ "formatVersion": 1,
  "shops": [ { "id": "0193…(UUID v7)", "key": "s001", "name": "Nhà Sách Mộc", "description": "…", "sellerType": "business" } ] }
```
- `id`: UUID v7 (ADR-0009). It becomes the shop's id, and it must not change between exports.
- `key`: `^[a-z0-9][a-z0-9-]{0,39}$`, unique in the file. The seller's email is `<key>@seed.hivespace.test`.
- `name`, `description` (optional) and `sellerType` (`individual` or `business`) follow FEAT-009 and FEAT-010's rules.
- File order is the shop's position, which the generated details use (§3.4).

**`products.jsonl`** has one product per line. The shape is FEAT-012's `CreateProductRequest` plus four seed fields:
```json
{ "key": "UUID", "shopId": "UUID from shops.json", "categoryId": 8322,
  "title": "…", "description": "…",
  "attributes": [ { "attributeId": 603, "valueIds": [100000008], "texts": [], "aiFilled": false } ],
  "options": [ { "name": "Màu", "values": ["Đen", "Trắng"] } ],
  "variants": [ { "optionValues": ["Đen"], "price": { "amount": 199000, "currency": "VND" }, "stock": 25 } ],
  "imageUrls": [ "https://…" ] }
```
- `key`: a UUID, unique in the file and stable between exports. It is stored as the product's `IdempotencyKey`.
- `shopId` must name a shop in `shops.json`.
- `aiFilled` (optional, default false) marks a value that AI filled (BR-039-11). `imageUrls` (optional) keeps the crawled image links (BR-039-14). The seed ignores both.
- Every other key is unknown and skips the product with `seed.entry_invalid`. This catches export mistakes early.
- Values are FEAT-014's integer ids. The export maps brand text to option ids through `data/category-tree/owner-ids.json`. A brand left as text on an open list still matches a list value ignoring case (FEAT-012 AC-012-1.12). This meets FEAT-014 §8's FEAT-039 obligation.

**"Cannot be read"** (AC-039-1.8) means any of these:
- the directory is missing;
- `shops.json` or `products.jsonl` is missing;
- a file is not UTF-8;
- `shops.json` or any line of `products.jsonl` is not a JSON object;
- `formatVersion` is not 1.

All such problems are listed with the file and line. A field with the wrong type is not a read failure: it skips that entry only.

**Sample files:**
- `data/catalog-seed/SOURCE.md` records the origin (crawled Tiki products), the owner's acceptance (BR-039-9) and the preparation rules BR-039-10..14 (AC-039-5.1).
- The sample holds at least 40 products in at least 3 shops (AC-039-5.2). `tools/scripts/check_seed_sample.py` enforces this and AC-039-5.3 in CI (§5.6).

### 3.3 Rules per entry (FR-CAT-024, BR-039-3, BR-039-4)
Each entry is checked against every rule, and **all** reasons are reported (AC-039-3.3). The reason codes are the services' existing error codes, plus `seed.*` codes for the dataset itself. `seed.*` codes appear only in the report and are documented in the README, not in `error-codes.yaml` (D-12).

**Shops (step 3), in order:**
1. A shop with this `id` exists → already there, whatever its name, description, setup or password is now (AC-039-2.1, AC-039-2.5).
2. Dataset checks: `seed.entry_invalid` (wrong type, unknown key), `seed.shop_id_invalid` (not a UUID v7), `seed.shop_key_invalid`, `seed.duplicate_entry` (an `id`, `key` or name already used earlier in the file; the first wins).
3. Identity's rules: `ShopName` (`identity.shop_name_*`), `SellerType`, `ShopDescription`, and `DisplayName` (the seller's display name is the shop name). The generated password runs through `PasswordPolicy` (`identity.password_*`, field `password`, never the value). The generated address and payout are checked too, so a bad pattern or name cannot slip through.
4. `identity.email_in_use`: an account with the seed email exists but does not own this shop.
5. `identity.shop_name_taken`: another shop has the name (AC-039-3.4). That shop is not touched.
6. Otherwise, in **one transaction**:
   - the user, verified, with the Buyer and Seller roles and the argon2id credential;
   - the shop with the dataset `id`, its pickup address and its payout;
   - the `SellerRoleGranted` audit row;
   - the outbox rows `ShopRegistered` (version 1) and one `ShopChanged` (the current version, both readiness flags true).

   A unique conflict at commit (`ShopNameTakenException`, `EmailInUseException`) skips the shop with that reason.

**Products (step 4), in order:**
1. A product with (`shopId`, `key`) exists → already there, whatever its title, variants, status or stock is now (AC-039-2.1, 2.3, 2.4). Its dataset variants count as already there too.
2. Dataset checks: `seed.entry_invalid`, `seed.duplicate_entry` (the key repeated), `seed.shop_unknown` (`shopId` not in `shops.json`).
3. The shop: `seed.shop_not_loaded` when no snapshot arrived. This means step 3 skipped the shop, or its events had not reached Catalog when the wait ended; a re-run adds it. When the snapshot is not ready, the reason is `catalog.shop_not_ready` with its parts. Either way all of the shop's products are skipped (BR-039-4).
4. Every FEAT-012 rule through `ProductValidator.Validate`, with the codes and fields of FEAT-012 §3.2 and their arguments. For example `catalog.title_too_short` (min 10) and `catalog.attribute_required` on `attributes[603]`. The report adds the attribute's vi name (AC-039-3.2).
5. Otherwise, in **one transaction**:
   - `Product.Create(valid, shopId, key, v7, now)`, so the product is Active;
   - `ProductChanged` (version 1) and one `VariantCreated` per variant, with the dataset stock as `onHand`.

   A `DuplicateIdempotencyKeyException` (a concurrent run added it first) counts as already there.

A skipped entry that the dataset later corrects passes these checks on the next run and is added (AC-039-3.5).

### 3.4 Generated seller details (BR-039-6, BR-039-7, D-6, D-11)
`n` is the shop's 1-based position in `shops.json`, written with 4 digits.

| Field | Value |
| :-- | :-- |
| Email | `<key>@seed.hivespace.test` (RFC 6761 reserved; no mail can be delivered) |
| Display name, account holder, pickup contact | the shop name (cut to 80 characters) |
| Password | `Seed:PasswordPattern` with `{name}` → the shop name as cleaned by `ShopName`, and `{ascii}` → the same name with Vietnamese marks removed (`đ` → `d`) and only ASCII letters and digits kept. Built from the **dataset** name, so it stays the same after a rename. |
| Pickup phone | `+84 28000 nnnn` (`28000` then `n`): a fixed made-up block that passes `PhoneNumber` |
| Pickup address | one of 5 fixed made-up street addresses in real provinces (Hà Nội, TP Hồ Chí Minh, Đà Nẵng, Hải Phòng, Cần Thơ), chosen by `n mod 5`, street `Số n, Đường Mẫu` |
| Payout | bank `Ngân hàng Mẫu HiveSpace`; account number `000000` followed by the 6-digit `n` (12 digits), encrypted by `IBankAccountProtector` with the active key |

None of these values comes from the dataset, so the dataset holds no contact or bank data (AC-039-5.3).

### 3.5 Report (AC-039-1.7, stdout; skipped entries also go to the log)
```
Catalog seed · shops · dataset data/catalog-seed/sample · run 0193…
            added  already there  skipped  total
shops          98              0        2    100
Skipped:
  shop s017 "Nhà sách Mộc" (line 19): [identity.shop_name_taken] name
  shop s042 "Ab" (line 44): [identity.shop_name_too_short] name; [identity.password_too_short] password

Catalog seed · products · dataset data/catalog-seed/sample · run 0193…
            added  already there  skipped  total
products      238              0        3    241
variants      301              0        4    305
Skipped:
  product 9c1e… "Áo thun cotton…" (line 12, shop s017): [seed.shop_not_loaded] shopId
  product 41aa… "Bút bi" (line 88, shop s003): [catalog.title_too_short] title (min 10); [catalog.attribute_required] attributes[603] "Thương hiệu"
```
- Each seller account is counted with its shop: accounts and shops are added and skipped together.
- Products are named by key, title (cut to 40 characters), line and shop key.
- The report never prints the password pattern, a password, a phone number or a bank number (AC-039-4.6, NFR-SEC-008).

## 4. Schema changes
None in any service.
- Shops are recognised by the dataset id, which becomes `shops.id`. Accounts are recognised by `users.normalized_email`. Products are recognised by the existing `products.IdempotencyKey` and its unique index with `ShopId` (D-3).
- Stock uses Inventory's existing `stock` table.
- No architecture entity is added; the seed writes only Identity's users and shops, Catalog's products and variants, and (by event) Inventory's stock.

## 5. Component design

### 5.1 Flow
```mermaid
sequenceDiagram
    participant Op as "Operator (Aspire dashboard)"
    participant AH as "AppHost: Seed catalog"
    participant IDS as "Identity seed-shops"
    participant CAT as "Catalog seed-categories / seed-products"
    participant IDB as "identitydb"
    participant CDB as "catalogdb"
    participant SB as "Service Bus"
    participant INV as "Inventory"
    Op->>AH: "Seed catalog"
    AH->>IDS: "1. --check (dataset shops, password setting)"
    IDS-->>AH: "exit 0 or 1"
    AH->>CAT: "2. seed-categories (read dataset, load tree)"
    CAT->>CDB: "tree in one transaction (FEAT-014)"
    CAT-->>AH: "exit 0, 1 or 2"
    AH->>IDS: "3. seed-shops"
    IDS->>IDB: "per shop: user, credential, shop, address, payout, outbox"
    IDS-->>AH: "report, exit 0"
    IDB-->>SB: "ShopRegistered, ShopChanged (running identity relays)"
    SB-->>CDB: "catalog inbox: shop snapshots"
    AH->>CAT: "4. seed-products"
    CAT->>CDB: "wait for ready snapshots, hold shared tree lock"
    CAT->>CDB: "per product: product, variants, ProductChanged, VariantCreated x N"
    CAT-->>AH: "report, exit 0"
    CDB-->>SB: "ProductChanged, VariantCreated (running catalog relays)"
    SB-->>INV: "inventory inbox: stock row per variant"
```

### 5.2 Identity
- **Domain:**
  - `Shop.Register(Guid id, Guid ownerUserId, ShopName name, SellerType type, DateTimeOffset now)` is a new overload that takes a given id. The existing overload calls it with `Guid.CreateVersion7(now)`.
  - Nothing else changes. The seed uses `User.Register`, `VerifyEmail`, `GrantRole`, `Credential.Create`, `PickupAddress.Create`, `BankName`/`AccountHolder`/`BankAccountNumber.Create`, `SetPickupAddress` and `SetPayout`.
- **Application** (`Features/Seed/`):
  - `SeedPasswordPattern`: `Parse(string?)` returns the pattern or `missing`/`invalid`; `For(ShopName name)` builds the password. Its `ToString()` is hidden, so a log line cannot print it.
  - `SeedSellerDetails.For(position, name)` builds the §3.4 values through the domain factories, and returns violations if any value fails.
  - `CheckSeedShopsHandler` is step 1.
  - `SeedShopsHandler.HandleAsync(string datasetPath, CancellationToken)` returns `SeedShopReport {Counts, Skipped[]}`. It reads the dataset, parses the pattern, and handles each shop by §3.3 in its own unit of work, through `users.SaveChangesAsync` per shop. The outbox rows use `RegisterShopHandler.ShopRegisteredEvent` and `ShopSettings.QueueShopChanged`, so the payloads are the same as for a real seller.
- **New ports** (one per file):
  - `Abstractions/SeedSource/ISeedShopReader`: `ReadAsync(path)` returns `SeedShopFile {Entries (with line numbers), Problems}`.
  - `IShopStore.FindByIdAsync(Guid)` is added to the existing port.
- **Infrastructure:**
  - `SeedSource/JsonSeedShopReader` uses System.Text.Json and records each entry's line and position.
  - `EfShopStore` (in `EfUserRepository.Shops.cs`) implements `FindByIdAsync`.
- **Api:** `SeedShopsCommand` (`seed-shops [--check] --source <dir>`) follows `LoadCategoriesCommand`:
  - It builds the host with `AddServiceDefaults` and `AddIdentityInfrastructure`, without Kestrel or hosted services, so the outbox relay and the sweepers stay off. The rows leave the outbox when the running `identity` relays them.
  - It migrates if enabled, runs the handler, and prints through `SeedReportPrinter`.
  - `Program.cs` dispatches on `args[0] == "seed-shops"` before the web host is built.

### 5.3 Catalog
- **Application** (`Features/Seed/`):
  - `SeedCategoriesHandler` (step 2): `ISeedDatasetReader.CheckAsync(path)`, then `LoadCategoryTreeHandler.HandleAsync(categoriesPath)`. It returns the read problems or FEAT-014's `LoadReport`.
  - `SeedProductsHandler.HandleAsync(path, CancellationToken)` returns `SeedProductReport`:
    1. Read the shop ids from `shops.json`.
    2. Wait for the snapshots: poll `IShopSnapshotStore.FindAsync` for every dataset shop every 2 s. Stop when every shop is ready, or when no further shop became ready for `Seed:ShopWaitIdleSeconds` (default 20), with a cap of `Seed:ShopWaitMaxSeconds` (default 300) (D-9).
    3. Take `ICategoryTreeHold.HoldSharedAsync()` for the run (D-8).
    4. Stream `products.jsonl`. For each entry, apply §3.3 in order. `CategoryFacts` are cached per category id for the run, read through `CategoryFactsReader`. Existing keys are loaded once per shop through `IProductStore.FindIdempotencyKeysAsync(shopId)`.
    5. Insert each valid product in its own `ExecuteInTransactionAsync`: `LockCategoryTreeSharedAsync`, `Product.Create`, `ProductEventStager.ProductChanged` + `VariantsCreated`, then `SaveChangesAsync`.
    6. Return the counts and the skipped entries with their reasons. Each `attributes[id]` field is named with the attribute's vi name.
  - The seed adds no rule of its own beyond the dataset checks. Every product rule is FEAT-012's code, so a seeded product cannot pass a rule a seller's would fail (BR-039-3).
- **New ports** (one per file):
  - `Abstractions/SeedSource/ISeedDatasetReader`: `CheckAsync(path)` returns the problems; `ReadShopIdsAsync(path)`; `ReadProductsAsync(path)` returns `IAsyncEnumerable<SeedProductEntry {Line, Key?, ShopId?, Draft?, InvalidFields}>`.
  - `Abstractions/Persistence/ICategoryTreeHold`: `HoldSharedAsync(ct)` returns `IAsyncDisposable`.
  - `IProductStore.FindIdempotencyKeysAsync(Guid shopId)` returns `IReadOnlySet<Guid>` and is added to the existing port.
- **Infrastructure:**
  - `SeedSource/JsonlSeedDatasetReader` reads line by line with `Utf8JsonReader`, so memory does not grow with the dataset (TAC-039-3). It maps an entry to `ProductDraft` with decimals (FEAT-012 D-14), and ignores `aiFilled` and `imageUrls`.
  - `Persistence/NpgsqlCategoryTreeHold` keeps a dedicated `NpgsqlConnection` with `SELECT pg_advisory_lock_shared(@key)` and runs `pg_advisory_unlock_shared` on dispose (parameterized, dev-standards §8.1).
  - `EfProductStore.FindIdempotencyKeysAsync` reads with `AsNoTracking`.
- **Api:**
  - `SeedCategoriesCommand` (`seed-categories --source <dir> --categories <dir>`; exit 0, 1 or 2) and `SeedProductsCommand` (`seed-products --source <dir>`; exit 0 or 1) follow `LoadCategoriesCommand`.
  - `SeedReportPrinter` prints §3.5. FEAT-014's `LoadReportPrinter` prints the category part.
  - `Program.cs` dispatches both names.

### 5.4 AppHost (`Resources/Seed.cs`, called from `AppHost.cs` after `AddDotnetServices`)
- **Dataset:** `Seed:Dataset` from AppHost configuration. `sample` (the default, in `appsettings.json`) resolves to `<repo>/data/catalog-seed/sample`; any other value is used as a directory path, relative paths against the repo root.
- **Resources:** the four step resources of §3.1, each `AddProject<…>(name, launchProfileName: null)` with `WithArgs`, `WithExplicitStart()` and `WaitFor` on its service (so migrations ran):
  - the Identity steps get `identitydb`, `Identity__BankEncryption__*` and `Seed__PasswordPattern`;
  - the Catalog steps get `catalogdb`.
  - None gets a messaging reference, because the running services relay the outbox (as FEAT-014 D-3).
- **Password pattern:** `DevSecrets.LoadSeedPasswordPattern()` reads `.local/dev-secrets/seed-password-pattern.txt` when it exists, and otherwise returns empty. It is never generated, so a missing file stops step 1 (AC-039-4.5).
- **Command:** `catalog.WithCommand("seed-catalog", "Seed catalog", RunSeedAsync)`. For each step in order, it does three things:
  1. starts the step through `ResourceCommandService.ExecuteCommandAsync(step, "resource-start")`;
  2. waits on `ResourceNotificationService.WaitForResourceAsync` until the step finishes;
  3. reads the exit code from the snapshot.

  A non-zero exit ends the run with `CommandResults.Failure("<step> exited <code>: see its console log")`. Success says "Seed finished: reports in seed-3-shops and seed-4-products". The command is refused while any step resource is running.
- **Deployed profile:** all four steps are excluded, as `catalog-load-categories` is.

### 5.5 Data and documentation
- `data/catalog-seed/README.md` describes §3.2 to §3.5, the email rule, how to choose the full set, the reason codes, and that a re-run never overwrites. It does not contain the pattern.
- `data/catalog-seed/SOURCE.md` covers AC-039-5.1: the origin, BR-039-9 in the owner's words, and BR-039-10..14.
- `data/catalog-seed/sample/` holds the owner's exported sample (§8).
- The repo-structure suggestion of FEAT-014 §8 (`data/` for "operator data files committed with the code") covers this folder too.

### 5.6 Sample check (`tools/scripts/check_seed_sample.py`, run in CI beside `i18n_parity.py`)
The script fails when any of these holds:
- the sample has fewer than 40 products or fewer than 3 shops, or more than 2,000 products (so it is clearly not the full set; AC-039-5.2);
- another dataset directory is committed under `data/catalog-seed/`;
- any shop name or description, or any product title, description, option name, option value or attribute text, matches one of these (AC-039-5.3):
  - a phone number (`(\+84|0)[\s.\-]?\d([\s.\-]?\d){8,9}`);
  - an email address;
  - a link (`https?://`, `www.`, or a bare domain with a common TLD);
  - `tiki`, ignoring case and Vietnamese marks.

`imageUrls` are not scanned (AC-039-5.3). Each match prints the file, line and field.

## 6. Acceptance criteria mapping

| AC (from feature-spec.md) | Technical checks that prove it |
| :-- | :-- |
| AC-039-1.1 | System test: on a fresh stack, **Seed catalog** with the sample → `categories` holds `data/category-tree`'s 5,266 rows; integration (Catalog): `seed-categories` on an empty database reports `APPLIED` with FEAT-014's counts. |
| AC-039-1.2 | System run (T10): a generated dataset of 10 shops and 1,000 products with about 10 planted bad entries → every valid entry exists with all its stock rows, and only the planted ones are in the report. The full set is not seeded for acceptance (feature-spec Q26). |
| AC-039-1.3 | System test: the committed sample alone → ≥ 40 rows in `products`, each with `variants`, each variant with a `stock` row in `inventorydb`, and the shops in `identitydb`; the report shows 0 skipped (T8). |
| AC-039-1.4 | Integration (Catalog): a seeded product has `Status = active`, `ShopId` = the dataset `shopId`, `CategoryId` = a leaf, and the title, description, `product_attribute_values`, `product_options` and `variants` equal to the dataset entry after FEAT-012's cleaning. |
| AC-039-1.5 | System test: each seeded variant has `PriceAmount` and `PriceCurrency = 'VND'` from the dataset; in `inventorydb`, `stock.on_hand` = dataset stock and `reserved = 0`, so available = on-hand (FR-INV-001). |
| AC-039-1.6 | Integration (Catalog): a dataset entry with `imageUrls` → the product loads and no column or table holds the links (Catalog has no image store yet; `ProductChanged` carries none). |
| AC-039-1.7 | Integration (both): stdout of each step contains the count rows of §3.5 with the right numbers for added, already there and skipped (a run with all three cases). |
| AC-039-1.8 | Integration: a missing directory, a missing `products.jsonl` and a broken line → step 1 or step 2 exits 1 and lists each problem; `shops` and `products` stay empty. AppHost command test: the run stops at that step. |
| AC-039-1.9 | Integration (Catalog): `seed-categories` with a category file that FEAT-014 refuses → exit 2 and every problem listed. System or command test: steps 3 and 4 never start, so `shops` and `products` stay empty. |
| AC-039-2.1 | Integration (both): run twice → the second report has 0 added and every shop, product and variant as already there; row counts of `users`, `shops`, `categories`, `products` and `variants` unchanged. |
| AC-039-2.2 | Integration (Catalog): cancel `seed-products` after N products (cancellation token at a counted product), run again → the final rows equal those of an uninterrupted run (compared by key, variants and outbox event counts). Identity: same with a fault injected after shop N's commit. Each entry is one transaction, so there is no half-loaded entry to finish. |
| AC-039-2.3 | Integration (Catalog): change a seeded product's title, prices, variants and status through FEAT-013's handlers, run again → the product equals its changed state and its `Version` is unchanged. |
| AC-039-2.4 | System test: change a seeded variant's stock with `PUT …/stock` (FEAT-013), run again → `stock.on_hand` stays at the new value and no new `stock_movements` row appears. Integration (Catalog): the re-run writes no `VariantCreated` for existing products. |
| AC-039-2.5 | Integration (Identity): rename a seeded shop, change its address, payout and the seller's password, run again → all changed values kept; sign-in with the new password succeeds and the pattern's password fails. |
| AC-039-3.1 | Unit (`SeedProductsHandler` with fakes): an entry with a 5-character title → not added, the others added, report line `[catalog.title_too_short] title (min 10)` with its key and line. |
| AC-039-3.2 | Unit: an entry missing a required attribute of its leaf → skipped with `[catalog.attribute_required] attributes[<id>] "<vi name>"`. |
| AC-039-3.3 | Unit: an entry with a short title, a bad price and a missing required attribute → one report line with all three reasons. |
| AC-039-3.4 | Integration (Identity): a shop registered through `RegisterShopHandler` with the seed shop's name → the seed shop is skipped with `identity.shop_name_taken`, the existing shop's row is unchanged. Integration (Catalog): that shop's products are skipped with `seed.shop_not_loaded`. |
| AC-039-3.5 | Integration (both): run with a bad entry, correct it in the dataset, run again → the entry is added and the report counts it as added. |
| AC-039-4.1 | System test: with a test pattern, sign in through the gateway as `<key>@seed.hivespace.test` with the pattern's password for that shop → the seller centre session opens with role `Seller`; `users.email_verified_at` is set, no verification step. |
| AC-039-4.2 | System test: that session calls FEAT-013's `GET /v1/seller/products` → it lists the shop's seeded products with their variant counts and stock from Inventory. |
| AC-039-4.3 | Integration (Identity): a seeded shop has a pickup address and payout (`SetupComplete`), and the made-up values of §3.4; system test: Catalog's snapshot is ready, and `POST /v1/seller/products` and reactivation succeed for the seeded seller. |
| AC-039-4.4 | Integration (Identity): the outbox rows written by the seed are only `ShopRegistered` and `ShopChanged`. System test: after the seed and the relay, Mailpit holds no message to `*@seed.hivespace.test`. |
| AC-039-4.5 | Integration (Identity): no `Seed:PasswordPattern`, an empty one, or one without a placeholder → step 1 exits 1 with `seed.password_pattern_missing` / `_invalid`; no row in `users` or `shops`. Command test: steps 2–4 do not run, so no category is loaded either. |
| AC-039-4.6 | Integration (Identity): with a known test pattern, stdout, stderr and the captured log contain neither the pattern nor any generated password. Repo: the pattern file lives under the git-ignored `.local/`; `gitleaks` runs in CI. Review: no doc names a pattern. |
| AC-039-5.1 | Review plus script: `data/catalog-seed/SOURCE.md` exists and names Tiki, BR-039-9's acceptance and the preparation rules BR-039-10..14 (the check script asserts the file and its headings). |
| AC-039-5.2 | `check_seed_sample.py`: 40 to 2,000 products in `sample/`, no other dataset under `data/catalog-seed/`. |
| AC-039-5.3 | `check_seed_sample.py`: no phone, email, link or "tiki" in the scanned text fields; a planted-fixture unit test of the script proves each pattern is caught. |

**Technical criteria**

| ID | Criterion | Source |
| :-- | :-- | :-- |
| TAC-039-1 | Given a clean local stack, when migrations, `seed-categories` and `seed-shops` run with T10's generated dataset (10 shops, 1,000 products), then they finish within 10 minutes; the products step's time is recorded but not bounded. | NFR-REL-007 (as amended), BR-039-8 |
| TAC-039-2 | Given a seeded seller, then `credentials.password_hash` is an argon2id PHC string, the payout number is stored only encrypted with the active key id plus its last four digits, and no log line holds the digits or the password. | NFR-SEC-002, NFR-SEC-008 |
| TAC-039-3 | Given T10's 1,000-product generated dataset, when `seed-products` runs, then it finishes and its peak working set stays under 500 MB (products are streamed, not loaded at once). The stopped 30,000-product run of 2026-12-06 peaked at 95 MB (tasks T10). | BR-039-8, §5.3 |
| TAC-039-4 | Given a seeded product, when its `VariantCreated` events are delivered twice or the seed runs again, then each variant has exactly one `stock` row with the dataset `on_hand`. | ADR-0002, NFR-REL-005, FEAT-012 D-9 |
| TAC-039-5 | Given `seed-products` is running, when `load-categories` starts, then it waits until the products step ends (shared tree lock held for the run). | FEAT-014 D-7, D-8 |
| TAC-039-6 | Given the **Seed catalog** command, when a step exits non-zero, then no later step starts, the command reports the step and code, and a second run is refused while a step is running. | §3.1, D-1 |

## 7. Decisions

**D-1 Each service seeds its own data; one AppHost command runs the steps in order.**
- Driver: ADR-0001 and the boundary rules (no service writes another's database), FEAT-014 D-3 (subcommand precedent), BR-039-1 (one command), AC-039-1.9 and AC-039-4.5 (nothing added when the category load or the password setting fails).
- Rejected:
  - A `tools/seed` program calling the public APIs. Registration sends a verification email and needs it clicked, and there is no operator role.
  - One tool writing every database (boundary break).
  - A new gRPC call from Catalog to Identity to create shops (a new synchronous dependency; architecture amendment).
  - Aspire `WaitForCompletion` chains, which start only once and not on a re-run.
- Consequence:
  - Four steps; the cheap check comes first, so nothing is written before the dataset and the password setting are known good.
  - The deployed demo runs the same commands as jobs (FEAT-037).

**D-2 The dataset is `shops.json` plus `products.jsonl` in FEAT-012's request shape.**
- Driver: feature-spec §7 (format); BR-039-3 (same rules as a seller, so the same shape); about 33,000 products to read without loading them at once.
- Rejected:
  - The crawler's bundle format. It holds Tiki seller ids, HTML and attribute names rather than FEAT-014 ids, so the seed would have to prepare data, which Q19 leaves outside.
  - One JSON document per dataset (no streaming; one bad byte fails the whole read without a line number).
- Consequence: the owner's export (`references/hivespace.crawler`) writes this format; unknown keys skip the entry, which catches export bugs.

**D-3 Recognition by dataset ids, with no new column.**
- Driver: AC-039-2.1 to 2.5 and AC-039-3.4 (recognise renamed and edited entries, and tell them apart from real shops); FEAT-012 D-3 already stores an idempotency key per (shop, product).
- Rejected:
  - Matching by name (lost on rename, and confused with a real shop of the same name).
  - A `seed_key` column in Identity and Catalog (new columns for what the existing id and key already do).
  - Ids derived by hashing in both services (a shared derivation would be a hidden contract between two services).
- Consequence:
  - The export must keep `id` and `key` stable across exports, as it keeps `owner-ids.json`.
  - `Shop.Register` gains an overload with a given id. A dataset shop id must be UUID v7 (ADR-0009).

**D-4 Products reuse FEAT-012's parts, one transaction per product.**
- Driver: BR-039-3 (no exception), FR-CAT-024 (skip one, keep the rest), AC-039-2.2 (an interruption leaves no half product).
- Rejected:
  - Calling `CreateProductHandler` itself. It finds the shop from a user's token, and re-reads the category per call.
  - Batches of products per transaction (one bad insert would undo the batch).
- Consequence: about 33,000 short transactions; the rules stay in one place (`ProductValidator`).

**D-5 Stock only through `VariantCreated`; no repair on a re-run.**
- Driver: architecture §5.2 ("Inventory creates the stock row from `VariantCreated`"), FEAT-012 D-1/D-9, AC-039-2.4 (never overwrite stock).
- Rejected:
  - FEAT-013's `ApplyStockChanges` at seed time. It sets totals, so a re-run could overwrite changed stock, and it needs a seller token.
  - Re-sending `VariantCreated` on every re-run (about 36,000 needless events per run).
- Consequence:
  - Stock appears in Inventory after the relay and the broker, minutes behind the products report for the full set.
  - A dead-lettered event (an Inventory bug) is fixed by resubmitting it from the dead-letter queue, not by the seed (§8).

**D-6 The password pattern is a secret with two placeholders, checked first and never printed.**
- Driver: BR-039-7 (private pattern based on the shop name), AC-039-4.5, AC-039-4.6, FR-AUTH-003 (password rules).
- Rejected:
  - A fixed rule in code with only a secret suffix (the rule would be public).
  - One shared password (the owner chose a per-shop pattern, Q17).
- Consequence:
  - Only the placeholder syntax is public; the pattern, and which placeholder it uses, stay in `.local/dev-secrets/` or the vault.
  - The risk the owner accepted in Q18 remains: whoever works out the pattern from one password can sign in to every seeded shop.

**D-7 Seeding writes no email-triggering event, and seed addresses are undeliverable.**
- Driver: AC-039-4.4, feature-spec §7 (also after FEAT-032).
- Rejected: a "suppress email" flag on events (it would put a seed concept into the shared envelope).
- Consequence: Notification has no contact for seeded sellers. FEAT-032 must treat a missing contact as "nothing to send", and must never deliver to `.test` (§8).

**D-8 The products step holds the shared tree lock for its run and caches category rules.**
- Driver: performance (open lists of up to 1,000 values, read per product, would mean tens of millions of rows) and FEAT-014 D-7 (no load may change a leaf's rules under a product being checked).
- Rejected: reading the rules per product (correct but slow); a cache without the lock (a load could change a leaf between reads).
- Consequence: a category load waits while products load (TAC-039-5); a session-level advisory lock on a dedicated connection.

**D-9 Catalog waits for Identity's snapshots; it never writes them itself.**
- Driver: FEAT-012 D-2 (the snapshot is a projection of Identity's events), FR-SHOP-011.
- Rejected: Catalog inserting snapshots from `shops.json` (a second source of truth for shop readiness).
- Consequence: step 4 waits up to 20 s with no progress (5 min at most). A shop skipped in step 3 makes every run wait the 20 s idle time. A shop that is late is skipped as `seed.shop_not_loaded` and added on the next run.

**D-10 The AppHost setting `Seed:Dataset` chooses the sample or the full set.**
- Driver: BR-039-2; full and sample use one layout.
- Rejected: two sets of step resources (eight resources for one choice); switching automatically when `.local/catalog-seed` exists (a surprising silent change).
- Consequence: changing the dataset needs an AppHost restart, and each report names the dataset it read.

**D-11 Seller details that are not in the dataset are generated by the seed.**
- Driver: AC-039-4.3 (made-up address and payout), AC-039-5.3 (no phone or contact in the sample's text), FEAT-010's address rules (a phone is required).
- Rejected: address and bank data in `shops.json` (it would need phone numbers in the dataset, and more preparation work).
- Consequence: §3.4's fixed made-up values; the phone block `+84 28000 nnnn` could belong to a real line, but Identity never shows or calls it (pickup phones are private, shipping is mocked).

**D-12 Report reasons reuse the services' error codes; `seed.*` codes are report-only.**
- Driver: dev-standards §5 (stable error codes); the reasons a seller would see are the same rules.
- Rejected: adding `seed.*` to `error-codes.yaml` and the message files (no API ever returns them).
- Consequence: the README lists the `seed.*` codes, and the report prints codes with the field and limit, in English.

## 8. Escalations & open items
- **Architecture: hosting (escalated).** The owner states the demo uses Azure Database for PostgreSQL with 32 GB (feature-spec Q7). ADR-0005, risk R-3 and the plan's FEAT-037 entry say Neon.
  - The full seed adds roughly 33,000 products, 36,000 variants and their attribute rows: an estimated 150–300 MB in `catalogdb`, before the outbox is cleaned up, plus the same stock rows in `inventorydb`. That may fit Neon's free tier or may not, depending on which cap applies (R-3 says sources disagree on 0.5 or 1 GB).
  - This needs a new ADR (software-architecture) before FEAT-037, including its cost against NFR-COST-001. Neither the 32 GB figure nor the cost was checked here. T10 now runs 1,000 products (feature-spec Q26), so it records sizes at that scale only; the full-seed figures above stay an estimate.
- **Dev-standards and repo-structure (suggested wording).**
  - §2 and repo-structure say "tools/ seed … run locally only (NFR-COST-003)". Suggest: "the seed is a set of service subcommands (FEAT-014 D-3, FEAT-039 D-1), run locally and as one-off jobs on the demo".
  - The 10-minute restore in architecture §8.2 and dev-standards does not exclude seed products yet (NFR-REL-007 as amended).
  - Add `data/` to repo-structure (also FEAT-014 §8).
- **Plan (implementation-planning):** the FEAT-039 row should list FR-CAT-024. Risk P-2 is answered (OQ-1 resolved).
- **Owner's sample (blocks T8 and T11's AC-039-1.3/5.2/5.3 checks).**
  - The sample comes from the owner's export, which is outside this feature (Q19). Until it arrives, tests use generated fixtures, and `data/catalog-seed/sample/` holds only a placeholder README.
  - The export must write §3.2's format and keep `id` and `key` stable.
- **Full-set run (AC-039-1.2):** not part of acceptance (feature-spec Q26). Acceptance covers AC-039-1.2 with T10's generated 1,000-product dataset. A full-size seed through the local Service Bus emulator overflows its topic (tasks T10, 2026-12-06); seeding the full set on the demo is FEAT-037's concern.
- **FEAT-032 obligation:**
  - Seeded sellers have no Notification contact (no `UserRegistered`). An order email to such a seller must be skipped, not retried forever.
  - The email provider adapter must refuse `.test` recipients (AC-039-4.4 "now or after FEAT-032").
- **FEAT-036 obligation:** product image links are only in the dataset (`imageUrls`). If FEAT-036 wants them, it must read the dataset or have the seed send them then. Nothing in Catalog keeps them (AC-039-1.6).
- **FEAT-037 obligations:**
  - Put the full dataset in private storage the jobs can read.
  - Store `Seed:PasswordPattern` and the bank keys as secrets.
  - Run the four commands as jobs in order, stopping at the first non-zero exit.
  - Keep the running Identity and Catalog relays up until the outboxes are empty.
  - Service Bus cost for about 70,000 messages is far below a dollar on Standard; check the tier chosen.
- **FEAT-018 / FEAT-019 (subscriptions before data, FEAT-012 D-10):** the seed writes `ProductChanged` before Search-AI subscribes. Locally the stack is recreated. On the demo, the search subscription must exist before the seed runs, or a backfill must re-publish.
- **Outbox throughput:** 50 events a second makes the full set's stock trail the products report by about 25 minutes. BR-039-8 accepts it. If it bothers, the relay can loop at once after a full batch: a change to the shared library, with no contract impact.
- **Dead letters:** an Inventory handler bug could dead-letter `VariantCreated`; the remedy is resubmitting from the dead-letter queue (D-5). No seed change.
- **UC-020 step 3 (embeddings):** FEAT-019.
- **Architecture: no new entity and no boundary change**, so there is no amendment beyond the hosting ADR above.
