# FEAT-018 — Keyword search, category browse and home: what I learned

> Built: 2026-12-08 · Status: developer-done (no acceptance report yet) ·
> Design: [technical-design](../../features/FEAT-018-keyword-search-category-browse-and-home/technical-design.md)

## 1. The 60-second pitch

- **Situation:** HiveSpace is an e-commerce platform split into services. Buyers
  could open a product page but had no way to find a product: no search, no
  category pages, no real home page.
- **Task:** build public keyword search (Vietnamese, with or without
  diacritics), category browse, price filter and sorting, with changes visible
  within 60 s and p95 under 500 ms. The hard part: the data needed for one
  result card is owned by three other services (Catalog, Identity, Inventory),
  and none of them may be read through its database.
- **Action:** I built a **read model** in a Python service from integration
  events, made it safe against duplicate and out-of-order delivery with an
  **inbox** and **per-record versions**, used **PostgreSQL full-text search**
  with `unaccent` instead of a separate search engine, added a **transactional
  outbox relay** in the Go inventory service, and added a **server-streaming
  gRPC** call to load about 6,100 categories.
- **Result:** home, search and browse work on desktop and 360 px. With 10,000
  products and 20 concurrent users through the gateway: 12,931 requests, no
  failures, **p50 93 ms, p95 156 ms, p99 187 ms**. Covered by pytest on a real
  Postgres, Go tests, Gherkin contract tests and Playwright journeys.

## 2. Concepts used

| Concept | Role in this feature | Note |
| :-- | :-- | :-- |
| Full-text search | `tsvector`, `tsquery`, weights, ranking, diacritic folding | [full-text-search](../concepts/full-text-search.md) |
| Read model (CQRS projection) | Search-AI keeps its own copy of products, shops, stock and categories | [read-model-projection](../concepts/read-model-projection.md) |
| Event-carried state transfer | `ProductChanged` is a full snapshot, so no call back to Catalog | [event-carried-state-transfer](../concepts/event-carried-state-transfer.md) |
| Transactional outbox | `StockChanged` is saved with the stock write, then relayed | [outbox-pattern](../concepts/outbox-pattern.md) |
| Idempotent consumer (inbox) | A redelivered event does nothing | [idempotent-consumer](../concepts/idempotent-consumer.md) |
| Out-of-order events | A version per product, shop and variant; older ones are dropped | [event-ordering](../concepts/event-ordering.md) |
| Database indexing | GIN on `tsvector` and on the category-path array; B-tree for sorts | [database-indexing](../concepts/database-indexing.md) |
| Pagination | Offset paging with a total and a unique tiebreak | [pagination](../concepts/pagination.md) |
| Concurrency control | Advisory locks, `FOR UPDATE SKIP LOCKED`, conditional upsert | [concurrency-control](../concepts/concurrency-control.md) |
| gRPC | Catalog's first gRPC server, streaming the category tree | [grpc](../concepts/grpc.md) |
| Graceful degradation | Search works while Catalog is down; 503 when its own store fails | [graceful-degradation](../concepts/graceful-degradation.md) |
| Performance testing | p50/p95/p99 under concurrent load | [load-testing](../concepts/load-testing.md) |
| URL as UI state | Query string holds keyword, filters and sort | [url-state](../concepts/url-state.md) |

## 3. How it works in HiveSpace

### 3.1 Flow

```mermaid
sequenceDiagram
    participant Cat as Catalog (.NET)
    participant Id as Identity (.NET)
    participant Inv as Inventory (Go)
    participant Bus as Service Bus topic
    participant S as Search-AI (Python)
    participant DB as searchdb (Postgres)
    participant G as Gateway
    participant B as Storefront

    Note over S,Cat: Every start, in the background
    S->>Cat: gRPC ListCategoryTree
    Cat-->>S: stream of categories, parents first
    S->>DB: replace categories, fix product paths

    Note over Cat,DB: Writes
    Cat->>Bus: ProductChanged (outbox)
    Id->>Bus: ShopRegistered / ShopChanged (outbox)
    Inv->>Inv: stock write + outbox row (one transaction)
    Inv->>Bus: StockChanged (relay, every 500 ms)
    Bus->>S: deliver, at least once
    S->>DB: inbox row + versioned upsert (one transaction)

    Note over B,DB: Reads
    B->>G: GET /v1/search?q=ao+khoac (anonymous)
    G->>S: forward
    S->>DB: count, then page of 20
    DB-->>S: rows, shop names, sold-out flags
    S-->>B: items, page, category
```

### 3.2 Walkthrough

**Building the read model**

1. **Startup.** Search-AI runs its migration, then starts two background tasks:
   the category-tree load and the event subscription. It does not wait for
   Catalog. [main.py:30](../../../services/search-ai/src/search_ai/main.py#L30)
2. **Category tree over gRPC.** Catalog reads the tree with a recursive CTE
   ordered by depth, so parents always come before children
   ([EfCategoryTreeReader.cs:12](../../../services/catalog/src/Catalog.Infrastructure/Persistence/EfCategoryTreeReader.cs#L12))
   and streams one message per node
   ([CatalogGrpcService.cs:13](../../../services/catalog/src/Catalog.Api/Grpc/CatalogGrpcService.cs#L13),
   [catalog.proto](../../../contracts/proto/hivespace/catalog/v1/catalog.proto)).
3. **Materialised path.** Because parents come first, one pass builds each
   node's `path` (ids from the top down). The tree is replaced and product
   paths are rewritten in one transaction.
   [category_tree.py:13](../../../services/search-ai/src/search_ai/features/indexing/category_tree.py#L13)
4. **Retry with backoff.** 1 s doubling to 60 s until Catalog answers.
   [sync.py:24](../../../services/search-ai/src/search_ai/features/indexing/sync.py#L24)
5. **Stock events, producer side.** Inventory writes stock and an outbox row in
   one transaction
   ([stock.go:41](../../../services/inventory/internal/store/postgres/stock.go#L41),
   [outbox.go:75](../../../services/inventory/internal/store/postgres/outbox.go#L75)).
   A relay claims unsent rows with `FOR UPDATE SKIP LOCKED`, publishes them,
   then marks them sent
   ([relay.go:61](../../../services/inventory/internal/app/relay.go#L61),
   [outbox.go:27](../../../services/inventory/internal/store/postgres/outbox.go#L27)).
   The Go publisher copies the .NET outbox wire format
   ([publisher.go:70](../../../libs/go/eventbus/publisher.go#L70)).
6. **Consuming.** One transaction per event: the inbox row, then the effect. A
   failure rolls both back and the message is abandoned for redelivery.
   [consumer.py:49](../../../services/search-ai/src/search_ai/features/indexing/consumer.py#L49),
   [eventbus.py:75](../../../libs/python/hivespace_common/src/hivespace_common/eventbus.py#L75)
7. **Version guard.** `product_versions` is checked and updated in one
   conditional upsert. It is kept after a product is deactivated, as a
   **tombstone**, so a late `active` snapshot cannot bring the product back.
   [products.py:18](../../../services/search-ai/src/search_ai/features/indexing/products.py#L18).
   Shops and stock use the same `ON CONFLICT ... WHERE version <` shape
   ([shops.py:19](../../../services/search-ai/src/search_ai/features/indexing/shops.py#L19),
   [stock.py:13](../../../services/search-ai/src/search_ai/features/indexing/stock.py#L13)).

**Answering a search**

8. **Gateway.** Two anonymous, GET-only routes. Catalog's gRPC port has no
   route at all. [appsettings.json](../../../gateway/src/Gateway/appsettings.json)
9. **Validation.** Parameters are taken as text and parsed by hand, so each bad
   field gets a stable `search.*` code instead of FastAPI's default 422.
   [router.py:39](../../../services/search-ai/src/search_ai/features/keyword_search/router.py#L39)
10. **Timeout.** `statement_timeout` is set for this transaction only, because
    indexing shares the connection pool. Database errors become 503.
    [router.py:105](../../../services/search-ai/src/search_ai/features/keyword_search/router.py#L105)
11. **Matching.** The column `document` is a generated `tsvector`: title weight
    A, description weight B, both folded by `search_fold`
    ([0001_read_model.py](../../../services/search-ai/migrations/versions/0001_read_model.py)).
    The query is `websearch_to_tsquery('simple', search_fold(:q))`, so both
    sides are folded the same way.
    [queries.py:43](../../../services/search-ai/src/search_ai/features/keyword_search/queries.py#L43)
12. **Filters.** Category: `category_path @> ARRAY[id]` finds the category and
    everything below it. Price: `EXISTS` over `unnest(prices)`, so one real
    variant must be inside the range.
    [queries.py:71](../../../services/search-ai/src/search_ai/features/keyword_search/queries.py#L71)
13. **Page.** A count, then the page. The inner query picks 20 rows; shop names
    and the sold-out flag are computed for those 20 only. Every sort ends with
    `product_id`.
    [queries.py:55](../../../services/search-ai/src/search_ai/features/keyword_search/queries.py#L55)

**Storefront**

14. **The URL is the state.** Pure functions turn the URL into search state and
    back; a hand-edited link is rewritten to its canonical form.
    [searchQuery.ts:49](../../../web/apps/storefront/src/features/search/searchQuery.ts#L49),
    [SearchResultsPage.vue:39](../../../web/apps/storefront/src/features/search/SearchResultsPage.vue#L39)
15. **Load more and stale answers.** A `generation` counter ignores the reply
    to an older search; appended pages skip products already shown.
    [useProductPages.ts:16](../../../web/apps/storefront/src/features/search/useProductPages.ts#L16)
16. **One-line category strip.** A `ResizeObserver` hides the links that would
    overflow. [CategoryBar.vue:14](../../../web/packages/ui/src/CategoryBar.vue#L14)

**Where the code differs from the design**

- [ADR-0003](../../adr/0003-search-store-postgres-fts-pgvector.md) names `pg_trgm` and
  `ts_rank`; the code uses `ts_rank_cd` and has no trigram yet (design D-2
  defers it to FEAT-019).
- The stream message is `ListCategoryTreeResponse`; the design calls it
  `CategoryNode`.
- Decision D-11 is titled "loaded on start when empty", but the code (and the
  decision's own last line) reloads on **every** start.
- The advisory lock between product writes and tree replacement
  ([products.py:15](../../../services/search-ai/src/search_ai/features/indexing/products.py#L15))
  is not in the design.
- `CategoryTree.vue` and the overflow logic live in `web/packages/ui`, not in
  the search feature folder.

## 4. Decisions and trade-offs

| Decision | Alternatives considered | Why this one | Cost accepted | Source |
| :-- | :-- | :-- | :-- | :-- |
| Postgres full-text search for the read model | OpenSearch or Meilisearch; Azure AI Search (excluded by CON-5) | One database to run, fits the budget, enough for 10,000 products | No typo tolerance, basic ranking | [ADR-0003](../../adr/0003-search-store-postgres-fts-pgvector.md), design D-2 |
| `simple` config + `unaccent` | A language-specific stemmer; adding `pg_trgm` now | Vietnamese without diacritics must match; nothing required typos | "áo" (jacket) and "ao" (pond) are the same word | D-2, design §8 |
| One `GET /v1/search` for home, keyword and browse | Three endpoints | Same filters, sort, paging and card | Mode rules must be validated | D-1 |
| Availability by event (`StockChanged`) | Ask Inventory at query time; storefront asks per card | No synchronous dependency on the read path | A lost event leaves a wrong "Sold out" mark | D-3 |
| "Newest" = first listed | Last activation time | A reactivated product does not jump to the top | `ProductChanged` needed a new required field | D-4 |
| Offset paging with total | Keyset cursors | The total is needed anyway; relevance scores make poor cursors | Rows can shift between pages | D-5 |
| Category path and children in the search response | Three client calls | Search-AI already has the tree | Response mixes two things | D-6 |
| gRPC server streaming | One big message; internal REST | About 6,100 nodes, near the message size limit as it grows | Catalog needs an HTTP/2 endpoint | D-10 |
| No start-up replay of products and shops | A `ListProducts` replay (built, then removed) | Re-seeding is cheap in development; the replay did not cover stock | Lost events need a reset and re-seed | D-13 |

## 5. What went wrong / gotchas

1. **A recovery feature was built, then deleted.**
   Symptom: no bug; the `ListProducts` replay worked. Root cause of removal: it
   repaired products and shops but not stock, and every searchable field had to
   be kept in both the event and the gRPC message. Fix:
   `7084239` removed about 1,200 lines. Lesson: a second data path into a read
   model doubles the contract. Ask what failure it covers before building it.
2. **Flaky contract tests** (`abbe43f`). Symptom: a request after seeding
   failed. Root cause: `seed()` runs synchronously and blocks the test process,
   so it did not notice the server closing the idle keep-alive connection, then
   reused it. Fix: `--timeout-keep-alive 120` on the test server
   ([search-ai.ts](../../../tests/contract/support/search-ai.ts)). Lesson: the
   classic keep-alive race; the client's idle timeout should be shorter than
   the server's.
3. **Startup hang on Windows.** Symptom: connecting to `localhost` never
   returned. Root cause: it resolved to `::1` first, Docker Desktop accepted
   and never answered, and psycopg async tried only that address. Fix: rewrite
   to `127.0.0.1`
   ([settings.py:36](../../../services/search-ai/src/search_ai/settings.py#L36)).
4. **gRPC slow to reconnect.** The default reconnect backoff grows to 2
   minutes, so the tree would load long after Catalog was back. Fix: cap it at
   10 s ([grpc_source.py:18](../../../services/search-ai/src/search_ai/providers/catalog/grpc_source.py#L18)).
5. **A test dependency flagged by the security scan** (`17975bb`). The JSON
   Schema library had no newer release, so the test now validates the two flat
   contracts itself, and refuses any schema keyword it does not handle. Lesson:
   a hand-written checker must fail loudly on what it does not understand.
6. **A new event has no history.** Stock rows created before `StockChanged`
   existed never produced one. Fix: reset and re-seed once (D-8). In
   production this would need a backfill.

**Open edges found while writing this note** (read from the code, not
reproduced by a test):

- In [category_tree.py](../../../services/search-ai/src/search_ai/features/indexing/category_tree.py#L15)
  the tree is **fetched before** the lock is taken. If the start-up load and a
  `CategoryTreeChanged` run together, the one holding the older tree could
  write last. The window is narrow, and the next change or restart repairs it.
- In [outbox.go:27](../../../services/inventory/internal/store/postgres/outbox.go#L27)
  a row that cannot be decoded fails the whole pass. Since the oldest rows are
  claimed first, it would block the relay until someone removes it.

## 6. Interview questions

### Fundamentals

1. **What is full-text search, and why not `LIKE '%word%'`?**
   <details><summary>Answer</summary>

   Full-text search breaks text into **lexemes** (`tsvector`) and matches them
   against a query (`tsquery`). It can use an **inverted index** (GIN), match
   words in any order and **rank** results. A leading-wildcard `LIKE` cannot
   use a normal B-tree index, matches substrings inside words and has no notion
   of relevance.
   </details>

2. **What is an inverted index?**
   <details><summary>Answer</summary>

   A map from each **term** to the list of rows containing it, like a book's
   index. A search for two words reads two lists and intersects them. It is
   fast to read and slower to update than a B-tree. In Postgres this is
   **GIN**, used for `tsvector` and arrays.
   </details>

3. **What is a read model?**
   <details><summary>Answer</summary>

   A copy of data shaped for one kind of query, built from changes published by
   the services that own the data. It is the read side of **CQRS**. You gain
   fast queries with no runtime calls; you pay with **eventual consistency** and
   the work of rebuilding it when it drifts.
   </details>

4. **What does "at-least-once delivery" force on a consumer?**
   <details><summary>Answer</summary>

   It must be **idempotent**: the same message may arrive twice. Common ways
   are an **inbox** table keyed by event id, saved in the same transaction as
   the effect, or an effect that is naturally idempotent.
   </details>

5. **Why is idempotency not enough against out-of-order events?**
   <details><summary>Answer</summary>

   Idempotency handles the **same** event twice. Reordering is two **different**
   events arriving the wrong way round, so an older state overwrites a newer
   one. You need a **version** (or sequence number) per entity and must ignore
   anything not higher than what you hold.
   </details>

6. **Offset paging versus keyset (cursor) paging?**
   <details><summary>Answer</summary>

   **Offset** is simple and can jump to a page, but the database reads and
   discards the skipped rows, and inserts shift items between pages. **Keyset**
   says "rows after this sort key", stays fast and stable, but cannot jump and
   needs a unique, indexable order.
   </details>

7. **What are the gRPC call types, and when is server streaming useful?**
   <details><summary>Answer</summary>

   Unary, **server streaming**, client streaming and bidirectional. Server
   streaming fits a large or open-ended result: no single huge message, and the
   receiver can process as it goes.
   </details>

8. **What do p50, p95 and p99 mean, and why not the average?**
   <details><summary>Answer</summary>

   p95 = 95% of requests finished within this time. Percentiles show the **slow
   tail** that users feel; an average hides it behind many fast requests.
   </details>

### Applied (about this project)

1. **How does a search for "ao khoac" find "Áo khoác"?**
   <details><summary>Answer</summary>

   `search_fold` = `unaccent(lower(text))`. It is applied when the generated
   `document` column is built **and** to the query before
   `websearch_to_tsquery`, so both sides become `ao` and `khoac`. The wrapper
   is declared `IMMUTABLE` because a generated column may not call `unaccent`
   directly ([0001_read_model.py](../../../services/search-ai/migrations/versions/0001_read_model.py),
   [queries.py:43](../../../services/search-ai/src/search_ai/features/keyword_search/queries.py#L43)).
   </details>

2. **How is relevance computed?**
   <details><summary>Answer</summary>

   `ts_rank_cd` (cover density: how close the matched words are) over a
   `tsvector` where the title is weight **A** and the description weight **B**,
   so title matches count more. Ties go to the newer product, then
   `product_id`. The rank is only computed when sorting by relevance.
   </details>

3. **A product is deactivated, then an older "active" snapshot arrives. What happens?**
   <details><summary>Answer</summary>

   Nothing. `product_versions` still holds the higher version even though the
   `products` row is gone, so the conditional upsert returns no row and the
   handler stops
   ([products.py:18](../../../services/search-ai/src/search_ai/features/indexing/products.py#L18)).
   The inbox row is still saved, so the message is completed.
   </details>

4. **How do you search a category including all its sub-categories without recursion at query time?**
   <details><summary>Answer</summary>

   Each product stores `category_path`, the ids from the top level to its own
   category. `category_path @> ARRAY[id]` matches any depth and uses a GIN
   index. The cost is rewriting paths when the tree changes
   ([category_tree.py](../../../services/search-ai/src/search_ai/features/indexing/category_tree.py)).
   </details>

5. **Why does the price filter check variants instead of `min_price`/`max_price`?**
   <details><summary>Answer</summary>

   A product with variants at 100,000 and 500,000 overlaps the range
   200,000–300,000 but nothing can be bought in it. `EXISTS` over
   `unnest(prices)` requires one real price inside both bounds (BR-018-8).
   `min_price`/`max_price` are kept for sorting and for the card.
   </details>

6. **What happens if Catalog is down when Search-AI starts?**
   <details><summary>Answer</summary>

   It starts anyway and serves what it has. The tree load retries with backoff
   in the background. Keyword search works; browse needs the last stored tree;
   `/v1/search/categories/top` answers 503 only if no tree was ever loaded
   (TAC-018-5).
   </details>

7. **A product is being indexed while the category tree is replaced. How do you avoid a stale path?**
   <details><summary>Answer</summary>

   A Postgres **advisory lock**: product writes take it **shared** (they run
   together), a tree replacement takes it **exclusive**. So a product is
   written either before the replacement, which then rewrites it, or after,
   reading the new tree
   ([products.py:15](../../../services/search-ai/src/search_ai/features/indexing/products.py#L15)).
   </details>

8. **How does the Inventory relay guarantee a `StockChanged` is not lost?**
   <details><summary>Answer</summary>

   The event row commits **with** the stock write. The relay marks it sent only
   after the broker accepts it, so a crash in between sends it again:
   **at-least-once**. Consumers drop repeats by inbox and version
   ([relay.go:61](../../../services/inventory/internal/app/relay.go#L61)).
   </details>

### Deep-dive and follow-ups

1. **Your search gets slow at 10 million products. Where first?**
   <details><summary>Answer</summary>

   Measure with `EXPLAIN (ANALYZE)`, then expect: `count(*)` over all matches;
   `ts_rank_cd` computed for **every** match before the top 20 (GIN does not
   return rows in rank order); the price `EXISTS`, which no index serves; large
   `OFFSET`; and the top-categories query, which groups all products on every
   call because `category_path[1]` is not covered by the GIN index. Options:
   cap or estimate the total, cache top categories, keyset paging, then a
   dedicated search engine.
   </details>

2. **Why not Elasticsearch or Azure AI Search from the start?**
   <details><summary>Answer</summary>

   The project constraint CON-5 rules out Azure AI Search and requires
   pgvector. Beyond that: cost and operations, and 10,000 rows do not need it
   (p95 156 ms). A search engine would still need the same event-fed
   projection, so moving later changes the store and the query, not the
   producers. What it would buy: typo tolerance, better ranking (BM25),
   facets, analyzers.
   </details>

3. **The count and the page are two statements. Can they disagree?**
   <details><summary>Answer</summary>

   Yes. Under Postgres's default **read committed**, each statement sees its own
   snapshot, so an event committed between them can make `total` differ from
   the rows. It is harmless here. If it mattered: repeatable read, or
   `count(*) OVER()` in one statement.
   </details>

4. **What is the risk of declaring your own `IMMUTABLE` wrapper around `unaccent`?**
   <details><summary>Answer</summary>

   `IMMUTABLE` is a **promise** the database trusts. If the unaccent dictionary
   rules change (an edit or an upgrade), stored `tsvector`s and their index
   keep the old folding while queries use the new one. They must be rebuilt.
   </details>

5. **Two relay instances run. What breaks?**
   <details><summary>Answer</summary>

   Nothing is claimed twice at the same time, thanks to `SKIP LOCKED`, but
   **order is no longer guaranteed**: instance B can publish newer rows before
   A finishes older ones. It is safe only because consumers compare versions.
   Also worth raising: the transaction stays open during the network send, and
   sent rows are never purged.
   </details>

6. **`CategoryTreeChanged` arrives while Catalog is down. What happens to it?**
   <details><summary>Answer</summary>

   The gRPC read fails, the transaction (with the inbox row) rolls back and the
   message is abandoned, so it is redelivered at once. There is no delay, so it
   can use up its delivery attempts quickly and be **dead-lettered**. The tree
   is repaired at the next start or the next change. A better design schedules
   a delayed retry.
   </details>

7. **How would you rebuild this read model in production, where you cannot reset?**
   <details><summary>Answer</summary>

   Options: producers republish current state as events (a replay command); a
   paged snapshot API with versions, applied through the same version guard; or
   a retained log (Kafka-style) read from the start. Build into a new table or
   database and switch over. D-13 deliberately skipped this for development.
   </details>

## 7. Try it yourself

1. **Look at the lexemes.** In `searchdb`, run
   `SELECT search_fold('Áo khoác Đồng hồ'), to_tsvector('simple', search_fold('Áo khoác gió'));`
   then `SELECT websearch_to_tsquery('simple', 'ao -khoac or "dong ho"');`.
   Predict the output first.
2. **Read a plan.** Run `EXPLAIN (ANALYZE, BUFFERS)` on a keyword search and a
   category browse. Which index is used? Why might Postgres ignore it on 40
   products?
3. **Break the version guard.** Remove the `where=` in
   [stock.py](../../../services/search-ai/src/search_ai/features/indexing/stock.py),
   predict which test fails, run `uv run pytest`, then restore it.
4. **Watch the freshness path.** With the AppHost running, change a stock level
   as a seller and follow the single trace from Inventory to Search-AI.

## 8. References

- [PostgreSQL: Full Text Search](https://www.postgresql.org/docs/17/textsearch.html) — `tsvector`, `tsquery`, configurations.
- [PostgreSQL: Controlling Text Search](https://www.postgresql.org/docs/17/textsearch-controls.html) — weights, `ts_rank_cd`, `websearch_to_tsquery`.
- [PostgreSQL: unaccent](https://www.postgresql.org/docs/17/unaccent.html) — how diacritics are removed.
- [PostgreSQL: GIN indexes](https://www.postgresql.org/docs/17/gin.html) — the inverted index.
- [PostgreSQL: Function volatility](https://www.postgresql.org/docs/17/xfunc-volatility.html) — what `IMMUTABLE` promises.
- [PostgreSQL: Explicit locking](https://www.postgresql.org/docs/17/explicit-locking.html) — advisory locks.
- [PostgreSQL: SELECT, the locking clause](https://www.postgresql.org/docs/17/sql-select.html) — `FOR UPDATE SKIP LOCKED`.
- [gRPC: Core concepts](https://grpc.io/docs/what-is-grpc/core-concepts/) — call types and deadlines.
- [Azure Architecture Center: Materialized View pattern](https://learn.microsoft.com/en-us/azure/architecture/patterns/materialized-view) — read models and their rebuild.
