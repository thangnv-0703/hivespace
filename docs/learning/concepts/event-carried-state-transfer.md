# Event-carried state transfer

> Related: [outbox-pattern](outbox-pattern.md) · [idempotent-consumer](idempotent-consumer.md) · [event-ordering](event-ordering.md) · [data-minimisation](data-minimisation.md)
> Applied in: [FEAT-002](../features/FEAT-002-profile-and-language.md), [FEAT-018](../features/FEAT-018-keyword-search-category-browse-and-home.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

The event carries the **new data itself**, not just "something changed", so other services keep their own copy and do not
have to call back.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Service** | One running program with its own database. |
| **Event** | A message saying that something happened. |
| **Broker** | The post office that passes events on. |
| **Producer / consumer** | The service that sends / receives an event. |
| **Local copy (projection)** | The consumer's own table, filled from events. |
| **Eventual consistency** | The copy is right soon, not at once. |
| **Snapshot** | The full current state, not only the difference. |

## The story: life without it

The email service wants to greet An by name, in her language. That data lives in the Identity service.

**First version: ask each time.** For every email it calls Identity. One night Identity is down for ten minutes, and no
emails go out either. During a sale, 50,000 emails mean 50,000 calls.

**Second version: the event says "user 123 changed".** The email service hears it and calls Identity for the details. Now
every change causes a burst of calls, and if two changes happen quickly, both calls return the second one.

What we want instead: the email service already **knows** the name and language when it needs them.

## The idea in plain words

You move house.

| Moving house | Events |
| :-- | :-- |
| Friends phone you each time they want to write | A synchronous call |
| "I have moved. Call me for the address." | A notification event |
| "I have moved. My new address is …" | Event-carried state transfer |
| Friends write it in their address books | A local copy |
| A friend who missed the card uses the old address | Eventual consistency |

## Step by step, with real messages

```mermaid
sequenceDiagram
    participant I as Identity
    participant B as Broker
    participant N as Notification
    participant DB as contacts table

    I->>I: save the language + outbox row (one transaction)
    I->>B: UserProfileChanged {displayName, language, ...}
    B->>N: deliver (at least once)
    N->>DB: inbox row + upsert contact (one transaction)
    Note over N: later: a name and language without calling Identity
```

### 1. The event

```json
{
  "id": "0193a1b2-0000-7000-8000-000000000001",
  "type": "UserProfileChanged",
  "data": {
    "userId": "0193a1b2-0000-7000-8000-0000000000aa",
    "email": "an@example.com",
    "displayName": "An Nguyen",
    "language": "en",
    "changedFields": ["language"]
  }
}
```

(The envelope is shortened here; the full one is in
[envelope.schema.json](../../../contracts/events/envelope.schema.json).)

| Field | Why it is there |
| :-- | :-- |
| `id` | Lets the consumer drop a repeat |
| `email`, `displayName`, `language` | The **current** values, all of them, so one event is enough to fill a row |
| `changedFields` | For consumers that react only to certain changes |
| No phone, gender or birthday | No consumer needs them. The schema forbids extra fields |

### 2. The consumer writes its copy

```sql
INSERT INTO contacts (user_id, email, display_name, language)
VALUES (...)
ON CONFLICT (user_id) DO UPDATE SET email = ..., display_name = ..., language = ...;
```

The same statement works for a new and a known user, because the event is a snapshot.

## Worked example

An changes her language twice. Here is each design with the events arriving in the **wrong order**.

| | Delta event ("set language") | Snapshot, no version | Snapshot + version |
| :-- | :-- | :-- | :-- |
| Event A | `en` | `An, en` | `An, en`, v5 |
| Event B | `vi` | `An, vi` | `An, vi`, v6 |
| Arrives B, then A | ends `en` ✗ | ends `en` ✗ | A is older, ignored: `vi` ✓ |
| A is lost, B arrives | `vi` ✓, but the name is never learnt | `vi`, name known ✓ | ✓ |

A snapshot repairs **lost** events. Only a version repairs **reordered** ones.

And saving the same language twice: Identity sees no change, so there is no event at all.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| It is duplicated data, so it is bad design | It is a **read-only copy with one owner**. Only Identity may change a name. |
| The event must contain everything | Only what consumers need. Each field becomes a contract and a privacy risk. |
| It is the same as event sourcing | Event sourcing stores events as the source of truth. Here events only share state. |
| The copy is always up to date | It is behind by the delivery time, or more when the consumer is down. |
| A new consumer gets all the data | Only changes from now on. It needs a backfill. |

## Try it yourself

1. With the AppHost running, change your display name and find the row in Notification's `contacts` table.
2. Add `"phone"` to a copy of the sample event and validate it against the
   [schema](../../../contracts/events/UserProfileChanged/v1.schema.json). Which keyword rejects it?
3. Stop Search-AI, change a product's title, start it again. How long until the search shows the new title, and why?

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| Notification event (id only) | Data is large or sensitive; few consumers | The producer must not be called back |
| Snapshot event (HiveSpace) | The usual choice for copies | Objects of several megabytes |
| Delta event | Very high volume, a reliable order | Events can be lost or reordered |
| Synchronous call | The answer must be exact right now: price and stock at checkout | It would chain many services |

## Security and pitfalls

- **Personal data spreads.** Every copy must be protected and deleted too. Send less
  ([data-minimisation](data-minimisation.md)).
- **Old events win.** Compare a version, or at least a timestamp, before overwriting.
- **Schema changes.** Adding an optional field is safe, removing or renaming breaks consumers. Version the schema.
- **No history.** Data that existed before the event did will be missing. Plan a backfill or a re-seed.
- **Drift.** After a bug the copy is wrong for ever. Have a way to rebuild it.

## Compared with neighbours

| | Event-carried state | Event notification | Event sourcing |
| :-- | :-- | :-- | :-- |
| The event holds | Current state | An id | The change itself |
| Source of truth | The producer's database | The producer's database | The list of events |
| Consumer calls back | No | Yes | Not needed |

| | gRPC call | Local copy |
| :-- | :-- | :-- |
| Fresh | Yes | Slightly behind |
| Works when the owner is down | No | Yes |
| Extra storage and code | No | Yes |

## Applied in HiveSpace

**FEAT-002.** A name or language change enqueues `UserProfileChanged` in the same transaction as the update
([UpdateMyProfileHandler.cs](../../../services/identity/src/Identity.Application/Features/Profile/UpdateMyProfileHandler.cs)).
Notification keeps a `contacts` table
([repository.py](../../../services/notification/src/notification/features/contacts/repository.py)).

Two honest points about this copy:

- **Nothing reads it yet.** Today each email takes its language from its own event. The table is ready for order emails.
- **It has no version check.** The last event to arrive wins, so reordering could leave an old name. FEAT-018 does better.

**FEAT-018.** `ProductChanged` is a full snapshot with a version. Search-AI keeps products, shops, stock and categories in
its own database and answers a search with no calls to other services
([products.py](../../../services/search-ai/src/search_ai/features/indexing/products.py)). Stock uses the same shape
([stock.py](../../../services/search-ai/src/search_ai/features/indexing/stock.py)). The one exception is the category tree:
`CategoryTreeChanged` is only a **notification**, and Search-AI then reads the whole tree by gRPC, because about 6,100
categories do not fit well into one event.

## Interview questions

1. **What is event-carried state transfer, and when would you use it?**
   <details><summary>Answer</summary>

   Events contain the data consumers need, so they keep a local copy and never call back. Use it when a service reads
   another's data often, must keep working when the owner is down, and can accept a short delay. Do not use it when the
   value must be exact at that moment.
   </details>

2. **Thin or fat events?**
   <details><summary>Answer</summary>

   Thin events keep the contract small and data private, but cause call-backs and need the producer to be up. Fat events
   remove that dependency but spread data and couple consumers to the schema. A middle way is a **snapshot of only the
   fields consumers use**, with `additionalProperties: false`, as in HiveSpace.
   </details>

3. **Events arrive out of order. How do you keep the copy right?**
   <details><summary>Answer</summary>

   Send a version per entity and write only if it is higher: `ON CONFLICT … DO UPDATE … WHERE stored.version <
   new.version`. Search-AI does this. Notification's contacts do not, which is a known gap that I would close before
   anything depends on that table.
   </details>

4. **Why not let the other service read your database?**
   <details><summary>Answer</summary>

   Then your tables become a public contract: you cannot change a column without breaking others, and they can overload or
   lock your database. An event schema is a small, versioned contract that you choose.
   </details>

5. **A user asks for their data to be deleted. What now?**
   <details><summary>Answer</summary>

   Every copy has to go. Publish a "user deleted" event that consumers handle, make sure it reaches all of them, and
   remember queues, dead letters, logs and backups. The fewer fields you spread, the smaller this job is.
   </details>

## References

- [Martin Fowler: What do you mean by "Event-Driven"?](https://martinfowler.com/articles/201701-event-driven.html) — notification, state transfer and sourcing, compared.
- [Azure Architecture Center: Materialized View](https://learn.microsoft.com/en-us/azure/architecture/patterns/materialized-view) — local copies shaped for reading.
- [microservices.io: Database per service](https://microservices.io/patterns/data/database-per-service.html) — why direct database access is avoided.
- [ADR-0002](../../adr/0002-event-bus-abstraction-outbox-inbox.md) — HiveSpace's event rules.
