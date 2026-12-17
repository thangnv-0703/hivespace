# FEAT-039 T10 — reduced-size run (2026-12-17, cloud session)

Dataset: 10 shops, 1,000 products (990 valid, 2,350 variants, 10 planted bad), generated with
`tools/datagen/catalog_seed.py --shops 10 --products 1000 --bad-products 10 --tree data/category-tree --seed 39`.
Test: `CatalogSeedFullSizeTests`, which now refuses to start on seeded databases (code review CR-2).

## Recorded run (passed, empty databases, 06:00 UTC)
Run after the `hivespace-postgres`, `hivespace-mongo` and `hivespace-azurite` volumes were removed, with the products-step fix
from code review CR-3 (c73fd74).

| Measure | Value |
| :-- | :-- |
| Seed catalog command | 40.9 s (check 0.7, categories 7.8, shops 8.3, products 22.1) |
| Products and reports | 990 added; the report lists exactly the 10 planted entries; no shop skipped |
| Last stock row after command end | 260 s (2,350 of 2,350) |
| seed-4-products peak working set | 245 MB (limit 500 MB) |
| catalogdb / inventorydb / identitydb | 18 / 11 / 8 MB |

TAC-039-1: migrations, categories and shops finish in well under 10 minutes (the three steps take about 17 s).
An independent `/proc` sampler on the process `…/Catalog.Api seed-products --source …` agreed with the test's 245 MB.

## Earlier runs (not the record)
- **Implementation run 1 (05:08 UTC, empty databases).** Every product and stock row arrived (240 s after the command), but the
  products step peaked at 512 MB. The step runs the built `Catalog.Api` directly (Aspire.Hosting.Dotnet builds in a separate
  resource), so this was the seed process's own peak, not a `dotnet run` host.
- **Implementation run 2 (about 05:14 UTC).** It passed, but on run 1's data: the persistent `hivespace-postgres` volume was not reset,
  so nothing was added (products step 7.6 s, peak 145 MB, last stock row 0.003 s). It does not count.
- **Review runs before the fix.** On empty databases: 516 MB (server GC, the default) and 607 MB (workstation GC). A heap dump showed
  about 1 million strings: each category's cached rules held its own copy of its attributes' value lists. CR-3 shares them per
  attribute.
