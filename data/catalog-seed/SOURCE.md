# Catalog seed source

## Origin (NFR-LEG-002, AC-039-5.1)
The seeded products are **crawled Tiki products**: titles, descriptions, options, prices and stock, from `references/hivespace.crawler/crawler-state/tiki-v2` (666 bundles, 33,133 products). Product image links are kept in the data as `imageUrls` and are not loaded. The shops are made up; real seller names are not used.

## Owner's acceptance (BR-039-9)
The owner accepts reusing the crawled Tiki product titles and descriptions for this project, with phone numbers, email addresses, links, real shop names and "Tiki" mentions removed (feature-spec BR-039-9, Q1, Q12).

## Preparation rules
Preparing the dataset is the owner's work, outside the seed (Q19). The seed checks only what is also a shop or product rule (BR-039-3). `tools/scripts/check_seed_sample.py` checks the committed sample's text for contacts, links and "Tiki".

- **BR-039-10:** the full dataset uses all the crawled products that can be made to follow the product rules (about 32,070 crawled), grouped into 100 made-up shops. Real seller names are not used.
- **BR-039-11:** where a product lacks a required attribute, AI fills it, from the product's own text where possible, otherwise with its most likely value. Values filled by AI are marked `aiFilled: true`. Some will be wrong; this is accepted for demo data.
- **BR-039-12:** HTML is removed and over-long titles and descriptions are shortened. A product that would need invented or dropped data to follow the rules (short text, bad options, missing combinations, price out of range) is left out. Contacts, links, real shop names and "Tiki" mentions are removed.
- **BR-039-13:** prices are the crawled ones. Stock is the crawled quantity, except that most variants with zero stock are given a quantity; a small share stays sold out.
- **BR-039-14:** the data keeps the crawled image links (`imageUrls`).

## Where the data is
`sample/` is the committed sample (200 to 2,000 products, at least 3 shops). The full dataset is kept outside the repository (BR-039-2).
