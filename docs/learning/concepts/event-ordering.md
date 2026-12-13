# Out-of-order events

> Related: [idempotent-consumer](idempotent-consumer.md) · [outbox-pattern](outbox-pattern.md)
> Applied in: [FEAT-018](../features/FEAT-018-keyword-search-category-browse-and-home.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Messages between services can arrive in a different order from the one in which
things happened, so the receiver must be able to tell **old news from new
news**.

## Words you need first

| Word | What it means |
| :-- | :-- |
| Event | A message saying something happened, for example "stock of variant X is now 3". |
| Producer / consumer | The service that sends events / the service that receives them. |
| Broker | The post office in between. HiveSpace uses Azure Service Bus. |
| At-least-once | The broker promises you get each message, possibly more than once. |
| Redelivery | The broker giving you a message again, usually after you failed to process it. |
| Snapshot event | An event carrying the whole current state, not just the change. |
| Delta event | An event carrying only the change ("minus 2"). |
| Version | A number the **owner** of the data increases on every change. |
| Upsert | "Insert, or update if the row exists", in one statement. |
| Tombstone | A record that remains after something is deleted, so that it is not forgotten. |

## The story: life without it

Linh has 5 jackets. Two services are involved: **Inventory** owns the stock;
**Search** keeps a copy to show "Sold out".

1. Linh sets stock to **0**. Inventory sends event 1: `available = 0`.
2. A minute later Linh restocks to **8**. Inventory sends event 2:
   `available = 8`.
3. Search fails while handling event 1 (a short database outage). The broker
   will deliver it again later.
4. Search handles event 2: stock is 8. Correct.
5. Event 1 comes back. Search writes 0.

The shop now shows **Sold out** for a product with 8 in stock, and nothing will
fix it until the next stock change.

Note that nothing was delivered twice. An [inbox](idempotent-consumer.md), which
blocks duplicates, would **not** help: event 1 was never processed before.

What we want instead:

- the final state matches the owner's latest state;
- whatever order events arrive in;
- without asking the broker to be perfect.

## The idea in plain words

Think of letters from a friend who dates each one. A letter from March arrives
after a letter from April. You read the date and do not "update" your picture of
their life with older news.

| In the analogy | In the system |
| :-- | :-- |
| The friend | The service that owns the data |
| The date on the letter | The version number in the event |
| What you currently believe | The consumer's stored row and its version |
| Ignoring an older letter | `... WHERE stored.version < new.version` |
| Remembering that they moved out | A tombstone |

A counter is used instead of a clock time, because two machines' clocks do not
agree exactly.

## Step by step, with real messages

```mermaid
sequenceDiagram
    participant I as Inventory
    participant B as Service Bus
    participant S as Search-AI
    I->>B: StockChanged v2 (available 0)
    I->>B: StockChanged v3 (available 8)
    B->>S: v2
    S--xS: handler fails
    S->>B: abandon
    B->>S: v3
    S->>S: store v3, available 8
    B->>S: v2 again
    S->>S: 2 is not higher than 3, ignore
    S->>B: complete
```

### 1. The owner numbers every change

Inventory adds one to `stock.version` in the same statement that changes the
row:

```sql
UPDATE stock SET on_hand = $2, version = version + 1, updated_at = now() WHERE variant_id = $1
```

### 2. The event carries the number

```json
{
  "eventId": "0192f0a1-0000-7000-8000-00000000e003",
  "eventType": "StockChanged",
  "eventVersion": 1,
  "occurredAt": "2026-12-08T09:15:02Z",
  "producer": "inventory",
  "correlationId": "0192f0a1-0000-7000-8000-0000000000v1",
  "data": {
    "variantId": "0192f0a1-0000-7000-8000-0000000000v1",
    "available": 8,
    "version": 3,
    "changedAt": "2026-12-08T09:15:02Z"
  }
}
```

| Field | What it is | Why it is there |
| :-- | :-- | :-- |
| `eventId` | Unique per message | The inbox uses it to drop **duplicates** |
| `eventVersion` | Version of the message's **shape** | So the format can change. Not about ordering |
| `data.version` | Version of the **stock row** | The consumer uses it to drop **old news** |
| `data.available` | The full current value | A snapshot: skipping an older one loses nothing |

Interviewers like this trap: `eventVersion` and `data.version` are unrelated.

### 3. The consumer writes only if newer

```sql
INSERT INTO variant_stock VALUES ('v1', 8, 3)
ON CONFLICT (variant_id) DO UPDATE
   SET available = excluded.available, version = excluded.version
 WHERE variant_stock.version < excluded.version;
```

`excluded` means "the row I tried to insert". Because the check and the write
are one statement, two consumers cannot both pass the check and then overwrite
each other.

### 4. Deletions need a tombstone

If deactivating a product deletes its row, the stored version is deleted with
it. An old "active" event then looks like a brand new product.

HiveSpace keeps versions in a separate table that is never deleted:

```sql
INSERT INTO product_versions VALUES ('p1', 4)
ON CONFLICT (product_id) DO UPDATE SET version = excluded.version
 WHERE product_versions.version < excluded.version
RETURNING version;   -- one row: go on. No row: stale, stop.
```

## Worked example

Real run on PostgreSQL 17. Version 3 is stored first, then the older version 2
arrives:

| Statement | Result | Table afterwards |
| :-- | :-- | :-- |
| insert `('v1', 5, 3)` | `INSERT 0 1` | `v1, 5, 3` |
| insert `('v1', 9, 2)` | `INSERT 0 0` (nothing changed) | `v1, 5, 3` |

A deactivation, minute by minute:

| Time | Event received | `product_versions` | `products` |
| :-- | :-- | :-- | :-- |
| 10:00 | `active`, v3 | 3 | row present |
| 10:05 | `inactive`, v4 | 4 | row deleted |
| 10:06 | `active`, v3, redelivered late | 4 (rejected) | still absent |

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| A queue is first-in, first-out, so order is safe | Retries, several consumers or several publishers all reorder messages. |
| The inbox already solves this | It solves duplicates only. |
| Timestamps are good enough | Clocks differ between machines, and two changes can share a timestamp. |
| Version checks work for any event | Only safe for **snapshots**. Dropping an older delta ("minus 2") loses it. |
| Deleting the row is the end of the story | Without a tombstone, a late event resurrects it. |
| Higher version means "the next one" | Gaps are normal for snapshots. You need "greater than", not "plus one". |

## Try it yourself

1. Run the two `variant_stock` inserts above in a scratch table and check the
   second one changes nothing.
2. With the AppHost running, change one variant's stock twice as a seller, then
   run `SELECT * FROM variant_stock WHERE version > 1;` in `searchdb`.
3. Read the test names starting `test_tac_018_3` in
   [test_indexing.py](../../../services/search-ai/tests/integration/test_indexing.py)
   and predict what each asserts.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| Version guard on snapshots (HiveSpace) | The consumer only needs the latest state | Every intermediate change matters |
| Ordered delivery by key (Service Bus **sessions**, Kafka **partitions**) | Changes must be applied one by one | You need high parallelism per key; one stuck message blocks the key |
| Sequence numbers with gap detection | Delta events; you can wait for the missing one | You cannot buffer or re-request |
| Fetch current state on notification | Events are small; the owner can take the calls | You want no runtime dependency on the owner |
| Commutative updates (sets, counters designed to merge) | Order truly does not matter | Business rules depend on order |

HiveSpace uses the "fetch current state" variant too: `CategoryTreeChanged`
carries no data, and the consumer reads the whole tree.

## Security and pitfalls

- **Version from the wrong place.** The owner must increase it, in the same
  transaction as the change.
- **Forgetting a write path.** Any update that changes data but not the
  version, or sends no event, silently desynchronises. FEAT-018 notes that
  future reservation features must publish `StockChanged` too.
- **Check then write in two steps.** A race; use one conditional statement.
- **Reset versions.** If the owner's database is rebuilt, versions restart low
  and consumers reject everything. Reset consumers too.
- **Trusting events.** Only your own services should be able to publish to the
  topic.

## Compared with neighbours

| Problem | Meaning | Tool |
| :-- | :-- | :-- |
| Duplicate | The same event twice | [Inbox](idempotent-consumer.md) |
| Reorder | Different events, wrong order | Version guard or ordered delivery |
| Loss | An event never arrives | [Outbox](outbox-pattern.md) on the producer; reconciliation or replay |
| Concurrent writers to one record | Two users edit at once | Optimistic concurrency (the same version idea, on the owner's side) |

## Applied in HiveSpace

**FEAT-018.** Search-AI applies one guard per projection:

| Data | Version from | Code |
| :-- | :-- | :-- |
| Products | `ProductChanged.version`, kept in `product_versions` | [products.py:18](../../../services/search-ai/src/search_ai/features/indexing/products.py#L18) |
| Shops | `ShopRegistered` counts as 1, `ShopChanged` is 2 or more | [shops.py:19](../../../services/search-ai/src/search_ai/features/indexing/shops.py#L19) |
| Stock | `stock.version` in Inventory | [stock.py:13](../../../services/search-ai/src/search_ai/features/indexing/stock.py#L13) |
| Categories | No version: reload the whole tree | [category_tree.py](../../../services/search-ai/src/search_ai/features/indexing/category_tree.py) |

The inbox row and the effect commit together
([consumer.py:49](../../../services/search-ai/src/search_ai/features/indexing/consumer.py#L49)).
Reordering can really happen here: a failed message is abandoned and comes back
after later ones, and two Inventory relays using `SKIP LOCKED` could publish out
of order.

The category reload has a narrow gap: the tree is fetched before the lock is
taken, so two reloads running together could let the older tree win. Having no
version is what makes that possible.

## Interview questions

1. **How do you handle events that arrive out of order?**
   <details><summary>Answer</summary>

   First ask whether the consumer needs every change or only the latest. For
   latest state: send **snapshots** with a **version** and do a conditional
   upsert. For every change: **ordered delivery per key** or sequence numbers
   with gap detection.
   </details>

2. **Why is the inbox not enough?**
   <details><summary>Answer</summary>

   It remembers event ids, so it only stops the **same** message. An older,
   never-seen message passes it and overwrites newer data.
   </details>

3. **A product is deleted and then an older update arrives. How do you stop it reappearing?**
   <details><summary>Answer</summary>

   Keep a **tombstone**: the last version outlives the row (HiveSpace's
   `product_versions`). In log-based systems, a delete marker plays the same
   role and must be retained long enough.
   </details>

4. **Why not use `updated_at` instead of a version?**
   <details><summary>Answer</summary>

   Clock skew between instances, limited precision, and clocks can move
   backwards. A counter incremented inside the owner's transaction is exact.
   </details>

5. **Would Service Bus sessions have removed the need for versions?**
   <details><summary>Answer</summary>

   Sessions give FIFO per session id for one receiver at a time, but order also
   depends on the producer publishing in order, and redelivery still produces
   duplicates. Versions also protect replays and rebuilds. Sessions would add
   limits on parallelism.
   </details>

## References

- [Azure Service Bus: message sessions](https://learn.microsoft.com/en-us/azure/service-bus-messaging/message-sessions) — ordered delivery per key.
- [PostgreSQL: INSERT, ON CONFLICT](https://www.postgresql.org/docs/17/sql-insert.html) — the conditional upsert and `excluded`.
- [Azure Architecture Center: Materialized View pattern](https://learn.microsoft.com/en-us/azure/architecture/patterns/materialized-view)
