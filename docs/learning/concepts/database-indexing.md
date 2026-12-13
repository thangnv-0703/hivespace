# Database indexing

> Related: [full-text-search](full-text-search.md) · [pagination](pagination.md)
> Applied in: [FEAT-018](../features/FEAT-018-keyword-search-category-browse-and-home.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

An index is an extra, sorted or grouped copy of some column values that lets the
database jump to the rows it needs instead of reading all of them.

## Words you need first

| Word | What it means |
| :-- | :-- |
| Table (heap) | Where the rows themselves are stored, in no particular order. |
| Sequential scan | Reading every row of the table. |
| B-tree | The default index: values kept sorted in a tree. Good for `=`, `<`, `>`, `ORDER BY`. |
| GIN | "Generalized Inverted Index": from each element (word, array item) to the rows containing it. |
| Composite index | An index on several columns, sorted by the first, then the second. |
| Planner | The part of Postgres that chooses how to run a query. |
| Selectivity | How small a share of rows a condition keeps. |
| `EXPLAIN ANALYZE` | Runs the query and shows the plan that was really used. |

## The story: life without it

HiveSpace's search database holds products. Minh opens the "Jackets" category.
With no index, Postgres reads every product and checks each one. With 40
products nobody notices. With 200,000 it takes tens of milliseconds **per
request**, and twenty people at once make it worse.

What we want instead:

- read only the rows that could match;
- get "the 20 newest" without sorting everything;
- without making every write expensive.

## The idea in plain words

A library keeps books on shelves in the order they arrived. To help readers it
has card catalogues.

| In the library | In the database |
| :-- | :-- |
| Walking past every shelf | Sequential scan |
| Catalogue sorted by author, then title | Composite B-tree |
| Subject index: "gardening → books 4, 19, 77" | GIN |
| A librarian deciding which is quicker | The planner |
| Adding cards for every new book | The write cost of indexes |

## Step by step, with real messages

```mermaid
flowchart TD
    Q[Query] --> P{Planner estimates rows}
    P -->|few rows match| I[Index scan: look up, then fetch rows]
    P -->|most rows match| S[Sequential scan: just read the table]
    P -->|ORDER BY matches an index + LIMIT| O[Read the index in order, stop early]
```

Every plan below is real, from PostgreSQL 17 with 200,000 generated rows.
Timings will differ on your machine; the **shape** is what matters.

### 1. Word search: GIN turns 20 ms into 0.2 ms

```sql
SELECT count(*) FROM products WHERE document @@ to_tsquery('simple', 'dong');
```

```
Before:  Seq Scan on products (actual rows=200)
         Rows Removed by Filter: 199800            Execution Time: 19.768 ms

After:   CREATE INDEX ix_doc ON products USING gin(document);
         Bitmap Index Scan on ix_doc (actual rows=200)
                                                   Execution Time: 0.208 ms
```

| Line | Meaning |
| :-- | :-- |
| `Rows Removed by Filter` | Work thrown away: rows read that did not match |
| `Bitmap Index Scan` | Collect matching row locations from the index |
| `Bitmap Heap Scan` | Then read just those pages of the table |

### 2. Same index, common word: not used

```
WHERE document @@ to_tsquery('simple', 'ao')       -- 199,800 of 200,000 match
         Seq Scan on products (actual rows=199800) Execution Time: 27.892 ms
```

The planner is right. Visiting an index and then almost every row is more work
than reading the table once.

### 3. Arrays: `@>` uses GIN, element access does not

```
WHERE category_path @> ARRAY[1005]
         Bitmap Index Scan on ix_path (actual rows=50)     0.078 ms

WHERE category_path[3] = 1005                      -- same 50 rows
         Seq Scan on products, Rows Removed: 199950        18.676 ms
```

An index serves particular **operators**. The array GIN index understands
"contains" (`@>`), not "the third element equals".

### 4. Sorting with LIMIT: a B-tree can stop early

```sql
SELECT product_id FROM products ORDER BY created_at DESC, product_id LIMIT 20;
```

```
Before:  Sort (top-N heapsort) over Seq Scan (actual rows=200000)   28.548 ms
After:   CREATE INDEX ix_created ON products(created_at DESC, product_id);
         Index Only Scan using ix_created (actual rows=20)          0.033 ms
```

The index is already in the requested order, so Postgres reads 20 entries and
stops.

## Worked example

What the indexes cost on those 200,000 rows:

| Object | Size |
| :-- | :-- |
| `products` table | 30 MB |
| GIN on `document` | 11 MB |
| GIN on `category_path` | 2.4 MB |
| B-tree on `(created_at, product_id)` | 6 MB |

That is about two thirds of the table size again, and every insert or update
must keep all of it current.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| More indexes are always better | Each costs space and slows writes; unused ones are pure cost. |
| An index is used whenever the column is in `WHERE` | Only for supported operators, and only when it is cheaper. |
| A composite index on `(a, b)` helps a filter on `b` alone | Usually not much: it is sorted by `a` first. |
| A fast query on test data will be fast in production | Plans change with row counts and value distribution. |
| Wrapping a column in a function keeps its index | `lower(title)` needs an index on `lower(title)`. |
| The primary key is the only index you get | Also `UNIQUE` constraints create one; foreign keys do **not** in Postgres. |

## Try it yourself

In `searchdb`:

```sql
EXPLAIN (ANALYZE, BUFFERS) SELECT * FROM products
 WHERE category_path @> ARRAY[915];
SET enable_seqscan = off;   -- this session only
EXPLAIN (ANALYZE, BUFFERS) SELECT * FROM products
 WHERE category_path @> ARRAY[915];
```

With only a few dozen local products the first plan is likely a sequential scan.
Explain why, then compare.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| B-tree | Equality, ranges, sorting, uniqueness | Searching inside arrays, text words, JSON |
| Composite B-tree | A common filter plus sort; put equality columns first | The columns are never used together |
| GIN | `tsvector`, arrays, `jsonb` containment | Heavy-update columns where write cost matters |
| GiST | Ranges, geometry, nearest neighbour | Plain equality |
| BRIN | Huge append-only tables ordered by time | Values scattered randomly |
| Partial (`WHERE sent_at IS NULL`) | Queries touch a small, known subset | The condition varies |
| Expression (`lower(email)`) | You always query the expression | |
| Covering (`INCLUDE`) | Answer from the index alone | Wide columns |

## Security and pitfalls

- **Locking on creation.** `CREATE INDEX` blocks writes; use `CONCURRENTLY` on
  a live table.
- **Stale statistics.** After a bulk load, run `ANALYZE` or the planner guesses
  badly.
- **Expensive queries as an attack.** An unindexed public search is easy to
  overload; set a statement timeout and rate limits.
- **Unused indexes.** Check `pg_stat_user_indexes.idx_scan`.

## Compared with neighbours

| | B-tree | GIN |
| :-- | :-- | :-- |
| Maps | A value → its rows, sorted | An element inside a value → rows |
| Supports `ORDER BY` | Yes | No |
| Write cost | Lower | Higher |
| Typical column | id, price, date | tsvector, array, jsonb |

| | Index | Cache |
| :-- | :-- | :-- |
| Always current | Yes, inside the transaction | No, needs invalidation |
| Saves | Finding rows | The whole query |

## Applied in HiveSpace

**FEAT-018** creates five indexes on `products`
([0001_read_model.py](../../../services/search-ai/migrations/versions/0001_read_model.py)):

| Index | Serves |
| :-- | :-- |
| GIN `document` | Keyword match |
| GIN `category_path` | `@>` for a category and everything below it |
| B-tree `(created_at DESC, product_id)` | "Newest" and the home feed |
| B-tree `(min_price, product_id)` | Price ascending |
| B-tree `(max_price DESC, product_id)` | Price descending |

Gaps worth naming in an interview, none a problem at 10,000 rows (measured p95
156 ms):

- the price **filter** (`EXISTS` over `unnest(prices)`) cannot use any of them;
- the top-categories query joins on `category_path[1]`, which the GIN index does
  not serve;
- relevance sorting ranks every match;
- Inventory's relay filters `sent_at IS NULL` and sorts by `occurred_at`, while
  the index is on `sent_at` only
  ([0001_init.up.sql](../../../services/inventory/migrations/0001_init.up.sql)).
  A partial index on `(occurred_at, id) WHERE sent_at IS NULL` would fit it
  better.

## Interview questions

1. **Why would the database ignore your index?**
   <details><summary>Answer</summary>

   The condition is not **selective**, the table is tiny, the operator or
   expression does not match the index, types are cast, or statistics are
   stale. Check with `EXPLAIN ANALYZE`.
   </details>

2. **How do you order the columns of a composite index?**
   <details><summary>Answer</summary>

   Columns compared with **equality** first, then the range or sort column. The
   index is useful for its **leftmost** prefix.
   </details>

3. **What is the cost of an index?**
   <details><summary>Answer</summary>

   Disk and memory, extra work on every insert, update and delete, more WAL,
   and fewer HOT updates when an indexed column changes.
   </details>

4. **A slow query in production: what do you do?**
   <details><summary>Answer</summary>

   Find it (`pg_stat_statements`, traces), run `EXPLAIN (ANALYZE, BUFFERS)`,
   compare estimated and actual rows, look for large "rows removed", then fix:
   query, index, or statistics. Measure again.
   </details>

5. **Why is GIN right for full-text search?**
   <details><summary>Answer</summary>

   One row holds many words. GIN stores each word once with the list of rows,
   so matching several words is intersecting lists.
   </details>

## References

- [Use The Index, Luke](https://use-the-index-luke.com/) — the friendliest introduction.
- [PostgreSQL: Indexes](https://www.postgresql.org/docs/17/indexes.html) — types, composite, partial, expression.
- [PostgreSQL: GIN](https://www.postgresql.org/docs/17/gin.html)
- [PostgreSQL: Using EXPLAIN](https://www.postgresql.org/docs/17/using-explain.html)
