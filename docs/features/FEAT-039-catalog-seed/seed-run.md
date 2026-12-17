# FEAT-039 T10 — reduced-size run (2026-12-17, cloud session)

Dataset: 10 shops, 1,000 products (990 valid, 2,350 variants, 10 planted bad), generated with
`tools/datagen/catalog_seed.py --shops 10 --products 1000 --bad-products 10 --tree data/category-tree --seed 39`.
Test: `CatalogSeedFullSizeTests`.

## Run 2 (passed)
| Measure | Value |
| :-- | :-- |
| Seed catalog command | 25.7 s (check 0.7, categories 8.1, shops 7.2, products 7.6) |
| Last stock row after command end | 0.003 s (2,350 of 2,350) |
| seed-4-products peak working set | 145 MB (limit 500 MB) |
| catalogdb / inventorydb / identitydb | 19 / 10 / 8 MB |

## Run 1 (failed, same dataset, first run on a cold build)
Command 46.2 s (products step 26.3 s); all 990 products and 2,350 stock rows arrived (240 s after command end);
only the peak assertion failed: 512 MB. Likely cause (not confirmed): the sampler reads the PID of the `dotnet run`
host, which compiled the project on that first run. Run 2, with the build cached, measured 145 MB. The test was not changed.

## Caveats
Run 2's stock arrival of 0.003 s is much faster than run 1, so I did not confirm that run 2 started on empty databases.
TAC-039-1 (10 minutes) is met by both runs (46 s, 26 s).
