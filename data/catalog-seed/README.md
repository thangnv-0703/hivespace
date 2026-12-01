# data/catalog-seed

Input for the **Seed catalog** command (FEAT-039; design: `docs/features/FEAT-039-catalog-seed/technical-design.md` §3). Where the data comes from and what was accepted is in [`SOURCE.md`](SOURCE.md).

The committed [`sample/`](sample/) is a small set (200 to 2,000 products in at least 3 shops). The full set uses the same layout and is kept **outside the repository**; locally it goes in the git-ignored `.local/catalog-seed/`. `tools/scripts/check_seed_sample.py` fails CI if another dataset is committed here.

## Choosing the dataset
The AppHost setting `Seed:Dataset` picks it: `sample` (the default) or a directory path, relative paths against the repo root. Changing it needs an AppHost restart. Each report names the dataset it read.

## Format
A dataset is a directory with two files.

**`shops.json`**
```json
{ "formatVersion": 1,
  "shops": [ { "id": "0193…(UUID v7)", "key": "s001", "name": "Nhà Sách Mộc", "description": "…", "sellerType": "business" } ] }
```
- `id`: UUID v7. It becomes the shop's id and must not change between exports.
- `key`: `^[a-z0-9][a-z0-9-]{0,39}$`, unique in the file. The seller's email is `<key>@seed.hivespace.test` (a reserved `.test` domain: no mail can be delivered).
- `name`, `description` (optional), `sellerType` (`individual` or `business`) follow the shop rules of FEAT-009 and FEAT-010.
- File order is the shop's position, which the generated seller details use. The dataset holds no phone, address or bank data: the seed makes those up.

**`products.jsonl`**: one product per line, in the shape of FEAT-012's create request plus seed fields.
```json
{ "key": "UUID", "shopId": "UUID from shops.json", "categoryId": 8322,
  "title": "…", "description": "…",
  "attributes": [ { "attributeId": 603, "valueIds": [100000008], "texts": [], "aiFilled": false } ],
  "options": [ { "name": "Màu", "values": ["Đen", "Trắng"] } ],
  "variants": [ { "optionValues": ["Đen"], "price": { "amount": 199000, "currency": "VND" }, "stock": 25 } ],
  "imageUrls": [ "https://…" ] }
```
- `key`: a UUID, unique in the file and stable between exports. It is stored as the product's idempotency key.
- `shopId` must name a shop in `shops.json`.
- `aiFilled` (optional) marks a value AI filled; `imageUrls` (optional) keeps the crawled image links. The seed reads neither and stores neither.
- Any other key skips the product with `seed.entry_invalid`.
- Ids are the category tree's integer ids (`data/category-tree`); brand text maps to option ids through `owner-ids.json`.

**"Cannot be read"** stops the run before anything is loaded: the directory or either file is missing, a file is not UTF-8, `shops.json` or any line of `products.jsonl` is not a JSON object, or `formatVersion` is not 1. Each problem is listed with its file and line. A field of the wrong type skips only that entry.

## The password setting
Seller passwords are built from the secret setting `Seed:PasswordPattern`, which has the placeholders `{name}` (the shop name) and `{ascii}` (the name without Vietnamese marks, letters and digits only). Locally it is the content of `.local/dev-secrets/seed-password-pattern.txt`, which is git-ignored and never generated; on the demo it is a vault secret. **The pattern is written in no repository file.** The seed stops (step 1) when it is missing, empty or has no placeholder.

## Running
**Seed catalog** is a dashboard command on the `catalog` resource. It runs four steps in order and stops at the first that fails: `seed-1-check`, `seed-2-categories`, `seed-3-shops`, `seed-4-products`. Each step's report is in its resource's console log. Without the dashboard, run `Identity.Api seed-shops [--check] --source <dir>`, `Catalog.Api seed-categories --source <dir> --categories data/category-tree`, then `Catalog.Api seed-products --source <dir>`, each with its service's connection string.

A re-run adds only what is missing. It never overwrites or restores anything changed since: shops and products are recognised by their dataset `id` and `key`, and stock is never touched. To return to a clean state, start from an empty environment.

## Report
```
            added  already there  skipped  total
shops          98              0        2    100
Skipped:
  shop s017 "Nhà sách Mộc" (line 19): [identity.shop_name_taken] name
```
The report never prints the pattern, a password, a phone number or a bank number. Reasons are the services' error codes (for example `catalog.title_too_short`, `identity.shop_name_taken`) plus these report-only codes:

| Code | Meaning |
| :-- | :-- |
| `seed.entry_invalid` | An entry has a field of the wrong type or an unknown key. |
| `seed.shop_id_invalid` | A shop `id` is not a UUID v7. |
| `seed.shop_key_invalid` | A shop `key` does not match the key rule. |
| `seed.duplicate_entry` | A shop `id`, `key` or name, or a product `key`, was used earlier in the file. The first wins. |
| `seed.shop_unknown` | A product's `shopId` is not in `shops.json`. |
| `seed.shop_not_loaded` | The shop was skipped in step 3, or its events had not reached Catalog when the wait ended; a re-run adds it. |
| `seed.password_pattern_missing` | `Seed:PasswordPattern` is missing or empty. |
| `seed.password_pattern_invalid` | The pattern has no placeholder. |

## Checks
```powershell
uv run --no-project python -I tools/scripts/check_seed_sample.py . --allow-missing-sample
```
`tools/datagen/catalog_seed.py` writes a valid dataset of N shops and M products for tests, with optional planted bad entries.
