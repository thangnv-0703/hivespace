# Full-text search (in PostgreSQL)

> Related: [database-indexing](database-indexing.md) · [pagination](pagination.md)
> Applied in: [FEAT-018](../features/FEAT-018-keyword-search-category-browse-and-home.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Full-text search lets a database find rows by the **words** inside their text,
quickly, and put the best matches first.

## Words you need first

| Word | What it means |
| :-- | :-- |
| Token | One piece of text after splitting it: usually a word or a number. |
| Lexeme | The normalised form of a token that gets stored and compared. "Shoes" may be stored as `shoe`. |
| `tsvector` | Postgres's type for "the lexemes of a document, with their positions". |
| `tsquery` | Postgres's type for "what to look for": lexemes joined by AND, OR, NOT. |
| `@@` | The operator "does this `tsvector` match this `tsquery`?" |
| Configuration | The rules that turn tokens into lexemes (`english`, `simple`, ...). |
| Stop word | A word so common it is thrown away ("the", "a"). |
| Stemming | Cutting a word to its root ("running" → `run`). |
| Diacritics | Accent and tone marks: `á`, `ồ`, `đ`. |
| Ranking | Giving each match a score so results can be ordered by relevance. |
| GIN index | An index from each lexeme to the rows containing it. See [database-indexing](database-indexing.md). |

## The story: life without it

Linh sells a product titled **"Áo khoác gió nam"** (men's windbreaker). Minh
wants it and types **`ao khoac`**, without tone marks, as many people do on a
phone.

The first attempt is `WHERE title ILIKE '%ao khoac%'`:

1. Nothing is found: `a` is not `á` to the database.
2. If Minh types "khoác áo", nothing is found either: the order must match.
3. The description is not searched unless you add another `ILIKE`.
4. All matches are equal. A product that only mentions a jacket in its
   description can appear above the jacket itself.
5. The leading `%` means a normal index cannot help: every row is read.

What we want instead:

- match words, in any order;
- ignore tone marks on both sides;
- search title and description, with the title counting more;
- order by how good the match is;
- stay fast as products grow.

## The idea in plain words

Think of the index at the back of a book. Someone read the book once, wrote
down each important word and the pages where it appears. To find "pointer" you
do not reread the book; you look up the word.

| In the analogy | In Postgres |
| :-- | :-- |
| Preparing each word (singular, lower case) | The configuration turning tokens into lexemes |
| The words noted for one page | The row's `tsvector` |
| The back-of-book index | The GIN index |
| The words you look up | The `tsquery` |
| "Mentioned in the chapter title" matters more | Weights (A, B, C, D) |

The one rule that makes it work: **prepare the document and the query the same
way**.

## Step by step, with real messages

```mermaid
flowchart LR
    T[title, description] -->|search_fold| F[lower case, no diacritics]
    F -->|to_tsvector + setweight| V[(document tsvector)]
    V --> I[(GIN index)]
    Q[q = áo khoác] -->|search_fold| FQ[ao khoac]
    FQ -->|websearch_to_tsquery| TQ[ao AND khoac]
    TQ -->|@@| I
    I --> R[ts_rank_cd, newest, id] --> P[page of 20]
```

All outputs below are real, from PostgreSQL 17.

### 1. Fold the text

```sql
SELECT search_fold('Áo Khoác Đồng Hồ');   -- ao khoac dong ho
```

`search_fold` is HiveSpace's own function: `unaccent(lower(text))`. `unaccent`
is a Postgres extension that replaces accented letters with plain ones.

### 2. Build the document

```sql
SELECT setweight(to_tsvector('simple', search_fold('Áo khoác gió nam')), 'A')
    || setweight(to_tsvector('simple', search_fold('Áo mỏng nhẹ, chống gió, đi mưa')), 'B');
```

```
'ao':1A,5B 'chong':8B 'di':10B 'gio':3A,9B 'khoac':2A 'mong':6B 'mua':11B 'nam':4A 'nhe':7B
```

| Piece | What it is | Why it is there |
| :-- | :-- | :-- |
| `'ao'` | A lexeme | What a query can match |
| `1`, `5` | Positions in the text | Needed for phrases and for ranking by closeness |
| `A`, `B` | Weight: title or description | A title match scores higher |
| `'simple'` | The configuration | Lower-cases only; no stemming, no stop words |

Why `simple`? The `english` configuration would damage Vietnamese. Compare:

```
to_tsvector('english', 'the running shoes') → 'run':2 'shoe':3
to_tsvector('simple',  'the running shoes') → 'running':2 'shoes':3 'the':1
```

### 3. Build the query

```sql
SELECT websearch_to_tsquery('simple', search_fold('áo khoác'));   -- 'ao' & 'khoac'
```

`websearch_to_tsquery` accepts what people type into a search box and never
raises a syntax error:

| User types | Becomes | Meaning |
| :-- | :-- | :-- |
| `áo khoác` | `'ao' & 'khoac'` | Both words |
| `"áo khoác" -nữ or dong ho` | `'ao' <-> 'khoac' & !'nu' \| 'dong' & 'ho'` | `<->` next to each other, `!` not, `\|` or |
| `!!! & (` | empty (with a notice) | Matches nothing; no error |

### 4. Match and rank over HTTP

```http
GET /v1/search?q=ao+khoac HTTP/1.1
Host: localhost:5080
Accept-Language: vi
```

```json
{
  "items": [
    {
      "productId": "0192f0a1-0000-7000-8000-000000000001",
      "title": "Áo khoác gió nam",
      "shop": { "id": "0192f0a1-0000-7000-8000-0000000000aa", "name": "Shop Linh" },
      "price": { "min": { "amount": 150000, "currency": "VND" }, "max": { "amount": 350000, "currency": "VND" } },
      "soldOut": false
    }
  ],
  "page": { "page": 1, "pageSize": 20, "total": 1 }
}
```

| Part | What it is | Why it is there |
| :-- | :-- | :-- |
| `q` | The words typed | Folded and parsed on the server |
| no `sort` | Defaults to `relevance` when `q` is present | The best match first |
| `page.total` | Count of all matches | "57 results", and whether to offer "Load more" |

## Worked example

Four products, then a search for `ao khoac`:

| id | Title | Description |
| :-- | :-- | :-- |
| 1 | Áo khoác gió nam | Chống nước, nhẹ |
| 2 | Quần short thể thao | Mặc cùng áo khoác rất hợp |
| 3 | Áo thun, khoác ngoài tiện lợi | Cotton |
| 4 | Cá cảnh nuôi ao | Phụ kiện hồ cá |

Result of `ts_rank_cd`:

| id | rank | Why |
| :-- | :-- | :-- |
| 1 | 1.0 | Both words in the title, next to each other |
| 3 | 0.5 | Both in the title, but apart |
| 2 | 0.4 | Both only in the description (weight B) |

Product 4 is absent: it has `ao` but not `khoac`.

Now search just `áo`. **All four match**, including "Cá cảnh nuôi ao" (a fish
pond). Removing tone marks makes *áo* (shirt) and *ao* (pond) one word. That is
the price of letting people search without marks.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| Full-text search finds parts of words | `kho` does **not** find `khoac`. It matches whole lexemes (prefix search needs `kho:*`). |
| It handles typos | It does not. That needs trigrams (`pg_trgm`) or a search engine. |
| Any configuration works for any language | Stemming rules are per language; `english` on Vietnamese gives wrong results. |
| A GIN index also returns results in rank order | It only finds matches. Every match is then scored and sorted. |
| An index on the column is always used | If most rows match, Postgres reads the table instead. See [database-indexing](database-indexing.md). |
| `IMMUTABLE` makes Postgres verify the function | It is your promise; nothing checks it. |

## Try it yourself

With the AppHost running, open `searchdb` in any SQL client and run:

```sql
SELECT search_fold('Đồng hồ thông minh');
SELECT websearch_to_tsquery('simple', search_fold('đồng hồ -nữ'));
SELECT title, document FROM products LIMIT 3;
SELECT title, ts_rank_cd(document, q) FROM products,
       websearch_to_tsquery('simple', 'ao') q
WHERE document @@ q ORDER BY 2 DESC LIMIT 10;
```

Predict each output before you run it. Then open DevTools → Network on the
storefront and search for the same words.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| `LIKE` / `ILIKE` | Tiny tables, admin screens | Users type free text; large tables |
| Trigram (`pg_trgm`) | Typos, partial words, names | Long documents; ranking by meaning |
| Postgres full text | You already run Postgres; moderate size; word matching is enough | You need typo tolerance, facets and rich ranking at scale |
| Search engine (Elasticsearch, OpenSearch, Meilisearch) | Large catalogues, analyzers, BM25, facets | A small project where another store to run is the main cost |
| Vector / semantic search (`pgvector`) | "Something warm for rainy days": meaning, not words | Exact codes and names |

Query functions: `to_tsquery` (strict operator syntax, can raise errors),
`plainto_tsquery` (all words ANDed), `phraseto_tsquery` (in order),
`websearch_to_tsquery` (search-box syntax, safe for user input).

## Security and pitfalls

- **SQL injection.** Bind the user's text as a parameter. HiveSpace joins only
  fixed fragments into SQL.
- **Operator errors.** `to_tsquery` on raw input throws; use
  `websearch_to_tsquery`.
- **Unbounded input.** Cap the query length (200 characters here) and set a
  statement timeout.
- **NUL characters.** Postgres text cannot hold `\x00`; HiveSpace replaces it.
- **Folding drift.** Change the `unaccent` rules and stored vectors are stale
  until rebuilt.
- **Leaking hidden rows.** Search must apply the same visibility rules as the
  rest of the app. HiveSpace's index holds Active products only.

## Compared with neighbours

| | `ts_rank` | `ts_rank_cd` | BM25 (search engines) |
| :-- | :-- | :-- | :-- |
| Looks at | How often lexemes match | Also how **close** they are (cover density) | Term frequency, how rare the term is, document length |
| Rare words worth more | No | No | Yes |
| Length normalisation | Optional flag | Optional flag | Built in |

| | Full-text search | Semantic search |
| :-- | :-- | :-- |
| Matches | The same words | A similar meaning |
| Explains itself | Easily | Hardly |
| Needs a model | No | Yes (embeddings) |

## Applied in HiveSpace

**FEAT-018.** Search-AI stores a generated, indexed `tsvector` per product
([0001_read_model.py](../../../services/search-ai/migrations/versions/0001_read_model.py)):
title weight A, description B, both through `search_fold`. Queries use
`websearch_to_tsquery('simple', search_fold(:q))` and `ts_rank_cd`, then newest,
then `product_id`
([queries.py:43](../../../services/search-ai/src/search_ai/features/keyword_search/queries.py#L43)).

Two details worth telling:

- `unaccent()` is only `STABLE`, and a generated column needs an `IMMUTABLE`
  function, so there is a wrapper that names the dictionary explicitly.
- [ADR-0003](../../adr/0003-search-store-postgres-fts-pgvector.md) planned
  `pg_trgm` and `ts_rank`. The code uses `ts_rank_cd` and no trigram yet;
  FEAT-019 revisits relevance with an evaluation set.

## Interview questions

1. **Design product search for a shop that already uses Postgres.**
   <details><summary>Answer</summary>

   A generated `tsvector` with weights per field, a **GIN** index,
   `websearch_to_tsquery` for user input, rank then a unique tiebreak, filters
   in the same query. Say when you would move to a search engine: typos,
   facets, ranking quality, scale.
   </details>

2. **Why must the query and the document use the same normalisation?**
   <details><summary>Answer</summary>

   Matching compares **lexemes**. If the document is folded to `ao` and the
   query keeps `áo`, they are different strings and nothing matches.
   </details>

3. **A one-word search for a very common word is slow even with a GIN index. Why?**
   <details><summary>Answer</summary>

   Most rows match, so the index saves nothing and the planner may scan the
   table. With relevance sorting every match must also be **ranked** before
   the top 20 are known.
   </details>

4. **How would you handle Vietnamese properly?**
   <details><summary>Answer</summary>

   Folding gives diacritic-free matching but merges different words. Add a
   second, unfolded vector used only to **boost exact matches**. Vietnamese
   words are often two syllables ("áo khoác"), so phrase or proximity scoring,
   or a word segmenter in a search engine, improves results.
   </details>

5. **What is the difference between `ts_rank` and `ts_rank_cd`?**
   <details><summary>Answer</summary>

   `ts_rank` is based on how often terms match. `ts_rank_cd` uses **cover
   density**: how close together they are, which needs positions in the vector.
   </details>

## References

- [PostgreSQL: Full Text Search](https://www.postgresql.org/docs/17/textsearch.html) — start with the introduction.
- [PostgreSQL: Controlling Text Search](https://www.postgresql.org/docs/17/textsearch-controls.html) — parsing, weights, ranking.
- [PostgreSQL: unaccent](https://www.postgresql.org/docs/17/unaccent.html)
- [PostgreSQL: pg_trgm](https://www.postgresql.org/docs/17/pgtrgm.html) — typo tolerance.
- [PostgreSQL: Function volatility](https://www.postgresql.org/docs/17/xfunc-volatility.html)
