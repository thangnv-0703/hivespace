# Acceptance Report: FEAT-011 — Public shop page

> Verdict: Accepted · Date: 2026-12-15
> Standard: feature-spec.md (Agreed 2026-12-14) and technical-design.md §6 @ 9b9503b · Sources: srs.md (0.27), use-cases.md (UC-030, UC-004), rtm.md
> Repo state audited: 9b9503b (branch `feat/011-public-shop-page`, no uncommitted changes; the audit's two mutation checks were reverted)

## Verdict summary
Accepted. Every business criterion (AC-011-*) and technical criterion (TAC-011-*) has a test that asserts what the criterion says, and every suite was green in this run. The one red I saw was my own invocation error (below), not a product failure. I made no test corrections and found no rework or design-defect finding. The remaining items are minor, plus checks that need CI or a person (listed under pending). The RTM Test ref is written for FR-SHOP-009 (partial), 012, 013, 014 and 015.

## Audit table
Key: **GW** = `gateway/tests/Gateway.Tests/AuthTests.cs`; **Id-U / Id-I** = Identity unit / integration tests; **Py** = `services/search-ai/tests/integration`; **Contract** = `contracts/features/**` over `tests/contract`; **Web-S** = `web/apps/storefront/src/__tests__/shop-page.spec.ts` (and `product-page.spec.ts`, `search-screens.spec.ts`); **Web-C** = seller-centre `settings.spec.ts` / `dashboard.spec.ts`; **E2E** = `tests/e2e/features/view-product.feature`, `shop-settings.feature` (desktop and 360 px).

| AC | Encodes | Test(s) | Audit | Observed |
| :- | :------ | :------ | :---- | :------- |
| AC-011-1.1 | FR-SHOP-009, UC-030 main 1-2 | Contract (`getShop` without a token), Web-S (count from `page.total`), E2E (anonymous visitor on the page) | faithful | green |
| AC-011-1.2 | FR-SHOP-009, BR-011-3 | Web-S (vi and en, Vietnam-time December), `core.spec.ts` `monthAndYear` | faithful; mutation: UTC zone turns it red | green |
| AC-011-1.3 | BR-011-7 | Web-S (first letter, `bg-brand-500` band, no `img`) | faithful | green |
| AC-011-1.4 | FR-SHOP-009 | Contract (`description` null), Web-S (no area) | faithful | green |
| AC-011-1.5 | FR-SHOP-009 | Contract (`\n` and `<b>` returned unchanged), Id-I, Web-S (text, no `<b>` element, `whitespace-pre-line`) | faithful; mutation: removing the class turns it red | green |
| AC-011-1.6 | BR-011-2, NFR-LEG-001 | Contract (exact keys, none of the saved contact/address/payout values, owner token gives the same body), Id-I (TAC-011-1) | faithful | green |
| AC-011-1.7 | FR-LOC-006 | Contract (`vi` and `en` names), Web-S (English labels, seller type, province, date; name and description unchanged) | faithful | green |
| AC-011-1.8 | UC-030 exc 1b | Contract (unknown and malformed id give identical 404 bodies), Id-I, Web-S (message, link home, no list) | faithful | green |
| AC-011-1.9 | FR-SHOP-009, FR-SHOP-014 | Contract (`01` gives Hà Nội / Hanoi), Web-S (province in the active language) | faithful | green |
| AC-011-1.10 | BR-011-11 | Contract (`province` null), Id-I, Web-S (no location) | faithful | green |
| AC-011-2.1 | FR-SHOP-012, BR-011-5 | Py (two shops plus an inactive product; only this shop's active ones, newest first), Contract | faithful; mutation: dropping the `shop_id` condition turns it red | green |
| AC-011-2.2 | FR-SHOP-012 | Py (25 gives 20 then 5, total 25, no overlap), Contract, Web-S ("Load more" appends, `page=2`, `shopId` sent) | faithful | green |
| AC-011-2.3 | FR-SHOP-012 | Py (lowest-variant ascending, highest-variant descending), Contract, Web-S (each value sent, `newest` leaves no parameter) | faithful | green |
| AC-011-2.4 | FR-SRCH-010 (partial) | Web-S (title, price, "Chưa có đánh giá", link to `/products/p1`) | faithful | green |
| AC-011-2.5 | FR-SRCH-010 | Py (`soldOut` keeps its place), Web-S (badge) | faithful | green |
| AC-011-2.6 | BR-011-4 | Contract (total 0), Web-S (0, message, no sort control) | faithful | green |
| AC-011-2.7 | BR-011-6 | Web-S (`?sort=` round trip, unknown dropped, no page or shop id in the URL, load starts at page 1) | faithful | green |
| AC-011-3.1 | FR-SHOP-009, UC-030 main 1 | Contract (`getProduct` has `shop.id`), `product-page.spec.ts`, E2E (product page to shop page) | faithful | green |
| AC-011-3.2 | UC-030 main 1 | `search-screens.spec.ts` (link to `/shops/s1`, plain text when the name is null) | faithful | green |
| AC-011-3.3 | design D-6 | `search-screens.spec.ts` (title link covers the card, no `a a`), E2E browse journeys (press the card, open the product) | faithful | green |
| AC-011-4.1 | UC-004 main 4, UC-030 alt 1a | Web-C (link, new tab, `noopener`), E2E ("View my shop" opens that shop's page) | faithful | green |
| AC-011-4.2 | BR-011-4 | Web-C (offered with setup unfinished, absent while loading or on error), Contract (just-registered shop returns 200), E2E (shown with no products) | faithful | green |
| AC-011-5.1 | FR-SHOP-013 | Contract (save, then `getShop` returns the new text at once) | faithful (read is direct from Identity, so the 60 s bound holds) | green |
| AC-011-5.2 | FR-CAT-018 | Py (created, changed, inactive, active again: list and total follow), E2E (0 products within 60 s after deactivation) | faithful | green |
| AC-011-5.3 | BR-011-9 | Contract (rename, same `shopId` returns the new name) | faithful | green |
| AC-011-5.4 | FR-SHOP-013 | Contract (`48`, then `92`; each read returns the new province) | faithful | green |
| AC-011-6.1 | FR-SHOP-014, BR-011-12 | Contract (34 unique two-digit codes, both names), Id-U (34 codes, `Find`), Web-C (34 options sorted in the active language, accent-insensitive search, no free text) | faithful | green |
| AC-011-6.2 | FR-SHOP-014 | Contract (`Hà Nội`, `99`, `1`, `001`, missing, old key `province`; address still unset after), Id-U, Web-C (message on the field, nothing sent) | faithful | green |
| AC-011-6.3 | FR-SHOP-015 | Web-C (hint in vi and en, and the old "only you can see it" text is gone) | faithful | green |
| AC-011-6.4 | FR-SHOP-014 | Web-C (`provinceCode: "01"` preselected), E2E (after a reload the field shows Hanoi) | faithful | green |
| TAC-011-1 | BR-011-2, NFR-LEG-001 | Id-I (captures the SQL; no contact, phone, district, ward, street, `payout_`, owner or normalized-name column; exact body keys), ShopChanged schema validation in `ShopSettingsFlowTests` | faithful | green |
| TAC-011-2 | FR-ROLE-003 | GW (anonymous forward for `/v1/shops/{uuid}`, malformed id and `/v1/provinces`; 401 for `/v1/shops/me` and every write under `/v1/shops`) | faithful | green; also observed live (below) |
| TAC-011-3 | dev-standards §5 | Py (eleven filter combinations each give one `{shopId, search.shop_with_filter}` detail; four malformed ids give 404), Contract | faithful | green |
| TAC-011-4 | dev-standards §7 | Id-I (`AddShopProvinceCode` up, down, up; the code check; fails on a typed province), Py `test_schema.py` (index created, dropped, created) | faithful | green |
| TAC-011-5 | EIR-UI-003 | E2E at 360 px (`expectNoHorizontalScroll` on the empty page and on the listed page) | faithful | green |

**Standard vs sources.** FR-SHOP-009, 012, 013, 014 and 015 each have criteria. UC-030's main flow (1-4), alternates 1a, 2a and 3a, and exception 1b are represented, and so are UC-004 main 2 and 4. The criteria say what the SRS 0.27 statements say, with these scopings:
- FR-SHOP-009 is delivered partly. The real logo and cover image come with FEAT-036 (BR-011-7, feature-spec §4), so the RTM append carries `(partial)`.
- The "Uses" FRs (FR-CAT-018, FR-CUR-002, FR-LOC-006, FR-SRCH-010, FR-SRCH-011) are not implemented here, so they get no RTM write.
- No tombstoned FR or screen is in the trace.

## Corrected tests
None. Nothing failed audit questions 1 to 3.

**Mutation checks** (each reverted with `git restore`; the tree was clean afterwards):
- `ShopHeader.vue` without `whitespace-pre-line`: `AC-011-1.5` failed ("expected classes to include whitespace-pre-line").
- `DISPLAY_TIME_ZONE` set to `UTC`: `AC-011-1.2` failed ("Joined November 2026" against the expected December).
- `queries.py` without the `shop_id` condition: `AC-011-2.1` failed (one test, 19 others still passed). The other shop tests use a single shop, so only the two-shop test guards the filter, and it is the criterion's own test.

**Test-diff review** (`origin/main...HEAD`, test files, contract features and steps, e2e). No new skip, `.only`, todo or xfail. No widened tolerance and no newly mocked behaviour under test. Every removed or changed assertion is explained by the design:
- `province` becomes `provinceCode` in Identity unit, integration and system tests, the contract steps and the E2E step. The old free-text length case is gone, so the length-boundary test now covers four fields (`expectedViolations` 5 becomes 4), and the new tests cover missing, unknown and malformed codes.
- Catalog's TAC-015-1 test and `product-page.feature` now expect `id`, `name` and `sellerType` (design §3.4).
- `search-screens.spec.ts` reads the card's link through `find('a')` and its title through `.line-clamp-2`, because the card root is no longer a link (D-6). Its assertions on href and title are unchanged.
- `core.spec.ts` only adds an import and the `monthAndYear` cases.
No coverage threshold is configured or changed.

## Independent execution
Everything below ran in this session at 9b9503b. The AppHost for the E2E was started cold from the built executable, with its own databases removed first (persistent Postgres, MongoDB and Azurite containers and volumes), and stopped with SIGINT afterwards.

| Suite | Command | Result |
| :-- | :-- | :-- |
| .NET build | `dotnet build HiveSpace.slnx` | 0 warnings, 0 errors |
| .NET solution | `dotnet test --solution HiveSpace.slnx` | 989 passed in every assembly except `tests/system` (Identity.IntegrationTests 2m 22s and Catalog.IntegrationTests 1m 49s included). The system assembly failed 13: **my invocation error**. I set `Parameters__postgres-password` with `export`, which bash rejects for a name with a hyphen, so the AppHost waited on the missing parameter. The same assembly was then run alone with the variable set (next row). |
| System, alone | `env "Parameters__postgres-password=…" dotnet test --project tests/system/HiveSpace.SystemTests` | 12 passed, 1 skipped (`CatalogSeedFullSizeTests`, needs `HIVESPACE_FULL_SEED_DATASET`, as before) |
| .NET format (CI `dotnet-checks.yml`) | `dotnet format HiveSpace.slnx --verify-no-changes --no-restore` | no changes |
| Go | `go test -count=1 -short ./libs/go/... ./services/inventory/... ./services/cart/...` | all ok, 0 failures |
| Search-AI | `uv run pytest -p no:cacheprovider` | 67 passed (the migration test runs up, down, up on a Testcontainers Postgres) |
| Search-AI lint | `ruff check src tests`, `ruff format --check`, `mypy`, `lint-imports` | clean; 30 files formatted; no issues in 22 source files; 2 contracts kept |
| Web | `pnpm install --frozen-lockfile && pnpm turbo run lint typecheck test build --force` | 13/13 tasks, 0 cached; storefront 190 tests, seller centre 122 |
| Contract | `tests/contract` `pnpm test` | 306 scenarios, 2268 steps, all passed (identity `public-shop.feature`, `shop-settings.feature`, search-ai `search.feature`, catalog `product-page.feature` included) |
| E2E | `tests/e2e` `pnpm test` against the AppHost started cold | 31 passed, 1 skipped (the existing mobile skip of the seller-centre link check). `view-product` and `shop-settings` journeys passed on desktop and at 360 px. |

No flaky test was seen: nothing passed on a retry (retries are off outside CI). A first E2E attempt through `pnpm test` (Playwright starting `dotnet run`) hit the background time limit and left no usable log. It is the stall `docs/scaffold-notes.md` §7 already describes for `dotnet run`, so I started the built AppHost executable myself as §7 says and ran the whole E2E suite again, which is the run above.

**Migrations.** Identity `AddShopProvinceCode` applied up, down and up in `MigrationTests`, and failed on a row holding a typed province (TAC-011-4). Search-AI `0002_products_by_shop` applied up, down to `0001`, up and down to base in `test_schema.py`, with the index checked at each step. The AppHost's own fresh databases applied both migrations at startup.

## Direct verification
Against the running AppHost (indicative only: local stack, one laptop-class sandbox, not a measurement of NFR-PERF-002):
- `GET /v1/shops/{id}` through the gateway, no cookie: 200, body is exactly `shopId, name, description, sellerType, province, joinedAt`, province `{code 01, vi Hà Nội, en Hanoi}`, no contact, address-detail or payout field. 20 requests: p50 2.7 ms, max 6.7 ms.
- `GET /v1/provinces`: 200 with the 34 provinces, anonymous. `GET /v1/shops/not-a-uuid`: 404 `common.not_found`. `GET /v1/search?shopId=…` for a shop whose only product was deactivated: 200, no items, total 0.
- TAC-011-2 live: `GET /v1/shops/me` without a session gives 401 `common.unauthenticated`. `PUT /v1/shops/me/profile` without the `X-HS-CSRF` header gives 403 (the gateway's CSRF guard answers first), and 401 with the header, which is what the gateway test sends.
- **Contracts as implemented against technical-design §3:** `PublicShop` in `identity.yaml` has `additionalProperties: false` and the six keys; `shopId` is documented in `search-ai.yaml` with its 400 and 404 rules; the 34 codes and names in `Province.cs` equal the table in design §5.1 one for one; the gateway has the three routes of §3.6.
- **Screens against the manifest and ui-design:** loading, not found, profile failed, products failed, empty, sold out, sort and load-more states are each asserted in `shop-page.spec.ts`; the seller-centre province picker states (loaded, failed with Retry, loading) in `settings.spec.ts`. Locators used by the E2E (`shop-header`, `shop-count`, `shop-empty`, `shop-card`, `product-card`) resolved in the real stack. I did not do a separate visual check against the mockups.
- **Written rules:** new storefront files follow `docs/repo-structure.md` §8 (`features/shop/pages`, `components`, `api.ts`, `index.ts`); existing flat features were left alone as design §2 records. Identity keeps one port per file (`IPublicShopReadStore`) and the architecture tests passed. Sheriff (web lint) and import-linter passed. `docs/design.md` §4.7 carries the ProductCard amendment (D-6).

**Pending, not run here:**
- `golangci-lint` (depguard), `buf lint` and `buf breaking`, and Spectral on `identity.yaml`, `search-ai.yaml` and `catalog.yaml`: CI-only tools, not installed in this session. I did not observe them.
- **The 34 province codes against the annex of Decision 19/2025/QĐ-TTg.** Technical-design §8 asks for a person to compare them once, because the codes were checked against provinces.open-api.vn and not against the decree's own table. They match the codes I know, and this session has no access to the decree, so the check stays open. It does not block acceptance: a wrong code would be a data fix in `Province.cs` (plus a migration for stored shops), not a behaviour change.

## Findings
**Rework:** none.

**Design defect:** none.

**Minor**
- Contract tags: the scenario "The province has both names (AC-011-1.7, 1.9)" is tagged `@FR-SHOP-013`; the FR it encodes is FR-SHOP-009 (and FR-SHOP-014). Same kind of tag drift as FEAT-018's minor findings.
- AC-011-6.2 says "the saved address stays as it was". The contract scenarios check it from an empty address only (the shop still has no pickup address afterwards); none saves a valid address first and checks it is unchanged after a rejected one. The handler rejects before saving and `Id-U` covers the rejection, but no test covers the sequence, so a regression that wrote the address before validating would not be caught. Not blocking: nothing in the code does this today.
- `tasks.md` and `code-review.md` were not used as evidence. The review's Rejects CR-8 (a blank `categoryId` or price next to `shopId`) and CR-9 (the reversed-range test) do not bind this audit; I read them against TAC-011-3, which lists `q`, `categoryId`, `minPrice` and `maxPrice` without saying what a blank value is, and found no criterion they break.
- The AppHost leaves its persistent Postgres and MongoDB containers running by design (scaffold-notes); they are still up after this run.

## RTM
Test ref appended (append only, that column only):
- **Full:** FR-SHOP-012, FR-SHOP-013, FR-SHOP-014, FR-SHOP-015 → `features/FEAT-011-public-shop-page/acceptance-report.md`.
- **Partial:** FR-SHOP-009 → `features/FEAT-011-public-shop-page/acceptance-report.md (partial)` (real logo and cover image come with FEAT-036).

**Loop position.** FEAT-011 verified: 14 of 39 features have an accepted report. FEAT-011 is the last feature of plan phase 1.
