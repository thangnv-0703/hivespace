# Pagination

> Related: [database-indexing](database-indexing.md) · [full-text-search](full-text-search.md)
> Applied in: [FEAT-018](../features/FEAT-018-keyword-search-category-browse-and-home.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Pagination gives a long list to the client in small pieces.

## Words you need first

| Word | What it means |
| :-- | :-- |
| Page size | How many items per piece (20 in HiveSpace). |
| Offset | How many items to skip before starting. |
| Keyset / cursor | "Give me what comes after **this** item", using its sort values. |
| Tiebreak | A last sort column that is unique, so the order is never ambiguous. |
| Total | The count of all matching items, not only this page. |
| Stable order | The same query returns items in the same order each time. |

## The story: life without it

A shop has 10,000 products. Without pages, the home screen downloads all of
them: slow, expensive, and nobody reads past the first screen.

So Minh gets 20 at a time. But while Minh reads page 1, Linh lists a new
jacket. "Newest first" now starts with it, and everything moves down by one.
When Minh presses "Load more", the last item of page 1 appears **again** at the
top of page 2.

What we want instead:

- small responses;
- no repeats on screen;
- a total, so the user knows how much there is;
- fast even far down the list.

## The idea in plain words

Two ways to continue reading a book:

| In the analogy | Technique |
| :-- | :-- |
| "Skip 40 lines, then read 20" | **Offset** pagination |
| "Continue after the sentence ending '...pond'" | **Keyset** (cursor) pagination |

Counting lines breaks when someone inserts a line above you. A bookmark on a
sentence does not.

## Step by step, with real messages

```mermaid
sequenceDiagram
    participant U as Storefront
    participant S as Search-AI
    U->>S: GET /v1/search?page=1
    S-->>U: 20 items, total 57
    Note over U: a new product is listed
    U->>S: GET /v1/search?page=2
    S-->>U: 20 items (one already shown), total 58
    U->>U: drop the repeat, append the rest
```

### 1. First page

```http
GET /v1/search?sort=newest&page=1 HTTP/1.1
Host: localhost:5080
```

```json
{
  "items": [ "... 20 product cards ..." ],
  "page": { "page": 1, "pageSize": 20, "total": 57 }
}
```

| Part | What it is | Why it is there |
| :-- | :-- | :-- |
| `page` (request) | 1-based page number | Where to start. The size is fixed on the server |
| `pageSize` | 20 | So the client need not assume it |
| `total` | All matches | "57 results"; "Load more" shows while `page × pageSize < total` |

### 2. The SQL behind it

```sql
SELECT ... FROM products
ORDER BY created_at DESC, product_id
LIMIT 20 OFFSET (:page - 1) * 20;
```

`product_id` is the **tiebreak**. Two products created at the same instant would
otherwise be returned in any order, and could appear on both pages or neither.

### 3. The next page, and the repeat

The client adds new items and skips ids it already has:

```ts
const shown = new Set(items.value.map((item) => item.productId))
items.value = [...items.value, ...outcome.results.items.filter((item) => !shown.has(item.productId))]
```

This hides repeats. It cannot recover a **skipped** item: if a product on page 1
is removed, everything moves up and one item is never shown.

### 4. The keyset alternative

The client sends the last item's sort values instead of a page number:

```sql
SELECT product_id FROM products
WHERE created_at <= :last_created_at
  AND (created_at < :last_created_at OR product_id > :last_id)
ORDER BY created_at DESC, product_id
LIMIT 20;
```

It means "older than the last one, or equally old with a larger id".

## Worked example

Real plans, PostgreSQL 17, 200,000 rows, both asking for the 20 items after the
first 100,000:

| Method | Index entries read | Time |
| :-- | :-- | :-- |
| `LIMIT 20 OFFSET 100000` | **100,020** | 14.7 ms |
| Keyset after the 100,000th item | **21** | 0.03 ms |

Offset must walk past everything it skips. Keyset jumps straight there.

The shift, with a page size of 3:

| Step | Newest first | Page requested | Returned |
| :-- | :-- | :-- | :-- |
| 1 | E D C B A | 1 | E D C |
| 2 | **F** E D C B A (F added) | 2 | **C** B A — C repeats |
| 1 | E D C B A | 1 | E D C |
| 2 | D C B A (E removed) | 2 | A — **B is skipped** |

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| `ORDER BY created_at` is enough | Ties make pages overlap. Add a unique column. |
| Offset skips rows for free | The database still produces and discards them. |
| Keyset is always better | It cannot jump to page 50 and needs a cursor-friendly sort. |
| "Load more" and infinite scroll are different pagination | Same API; only the trigger differs. |
| The total is free | `count(*)` reads every match. |
| Count and page always agree | Separate statements can see different data. |

## Try it yourself

1. Open DevTools → Network on the storefront home page and press "Load more".
   Note `page=2` in the request and that the page URL does not change.
2. Reload: you are back to the first 20. Find out why in
   [searchQuery.ts](../../../web/apps/storefront/src/features/search/searchQuery.ts).
3. In `searchdb`, compare `EXPLAIN ANALYZE` for `OFFSET 0` and `OFFSET 30`.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| Offset with total | Admin tables, search results, modest depth, "page X of Y" | Very deep pages, fast-changing feeds |
| Keyset / cursor | Feeds, exports, large tables, public APIs | Users must jump to a page; sort by a computed score |
| Opaque cursor token | You want to change the method without breaking clients | |
| Snapshot of result ids | The list must not move at all | Large results; costs storage |

## Security and pitfalls

- **Client-chosen page size** without a cap lets one request dump the table.
- **Huge page numbers** cost a huge offset. HiveSpace bounds the value to
  avoid overflow; a lower practical cap would also limit the work.
- **Cursor tampering.** Treat a cursor as input: validate it, and re-apply
  authorization on every page.
- **Changing filters** must reset to page 1.
- **Slow old answers** can overwrite new ones in the UI; tag each request.

## Compared with neighbours

| | Offset | Keyset |
| :-- | :-- | :-- |
| Request | `?page=3` | `?after=<cursor>` |
| Deep pages | Slower the deeper | Constant |
| Inserts and deletes | Repeats and skips | Stable |
| Jump to a page | Yes | No |
| Any sort order | Yes | Needs unique, indexable sort values |

## Applied in HiveSpace

**FEAT-018** chose offset paging with a total (design D-5): the total is needed
anyway, and relevance scores make poor cursors.

- Every order ends in `product_id`
  ([queries.py:46](../../../services/search-ai/src/search_ai/features/keyword_search/queries.py#L46)).
- The client removes repeats and ignores the answer to an older search with a
  `generation` counter
  ([useProductPages.ts](../../../web/apps/storefront/src/features/search/useProductPages.ts)).
- The page number is deliberately **not** in the URL (BR-018-12), so a reload or
  a shared link starts at the first 20.
- Accepted cost: a removal between pages can skip one item.

## Interview questions

1. **Offset or cursor for an infinite-scroll feed?**
   <details><summary>Answer</summary>

   **Cursor**: stable under inserts and constant cost. Offset is fine when you
   need a total or page jumps and the depth is small.
   </details>

2. **Why must the sort be unique?**
   <details><summary>Answer</summary>

   With ties the database may order equal rows differently between queries, so
   items repeat or vanish at page borders.
   </details>

3. **How would you do keyset paging by price?**
   <details><summary>Answer</summary>

   Sort by `(min_price, product_id)`, send both as the cursor, filter
   `(min_price, product_id) > (:p, :id)`, and index the same columns. When the
   directions are mixed (one `DESC`, one `ASC`) a row comparison does not work;
   write the two conditions out.
   </details>

4. **The total is slow on millions of matches. Options?**
   <details><summary>Answer</summary>

   Cap it ("10,000+"), estimate it, cache it, compute it only on page 1, or
   drop it and fetch `pageSize + 1` to know whether more exists.
   </details>

5. **What can a user see go wrong with offset paging on a live list?**
   <details><summary>Answer</summary>

   An **insert** above causes a repeat; a **delete** above causes a skip.
   Client-side de-duplication fixes only the first.
   </details>

## References

- [Use The Index, Luke: paging through results](https://use-the-index-luke.com/sql/partial-results/fetch-next-page) — offset versus keyset.
- [PostgreSQL: LIMIT and OFFSET](https://www.postgresql.org/docs/17/queries-limit.html) — the warnings on order and large offsets.
