# Idempotent consumer (inbox)

> Related: [outbox-pattern](outbox-pattern.md) · [event-carried-state-transfer](event-carried-state-transfer.md) · [put-vs-patch](put-vs-patch.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-002](../features/FEAT-002-profile-and-language.md)
> New to this? Read [outbox-pattern](outbox-pattern.md) Part 1 first. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

An idempotent consumer is a message handler that gives the **same result whether a message arrives once or five
times**. The usual way is an **inbox** table: record each message's id in the same transaction as its effects, and
skip any id you've already recorded.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Idempotent** | Doing it twice has the same effect as doing it once. "Set the light to ON" is idempotent; "toggle the light" is not. |
| **At-least-once delivery** | The broker or the [outbox](outbox-pattern.md) promises every message arrives, but may deliver it **more than once** (after retries, crashes, timeouts). Almost every real messaging system works this way. |
| **Exactly-once** | Every message processed exactly one time. Delivery can't guarantee it across networks; you get the **effect** of it by combining at-least-once delivery with an idempotent consumer. |
| **Ack (acknowledge)** | The consumer telling the broker "done, delete it". If the ack is lost, the broker redelivers. |
| **Event id** | A unique id inside each message (HiveSpace: `eventId`, a UUID). The same message delivered twice has the same id. |
| **Unique constraint / primary key** | A database rule that forbids two rows with the same key. The database enforces it even under concurrency. |
| **`ON CONFLICT DO NOTHING`** | Postgres syntax: "insert this row, but if the key already exists, silently skip it". |
| **Side effect** | Something a handler does besides writing its own database: sending an email, calling a payment API. |

## The story: life without it

Notification handles `UserRegistered` by sending a welcome email:

```python
async def handle(event):
    await send_email(event.data["email"], "Welcome to HiveSpace!")
    # ...then ack the message
```

On a normal day this works. Then:

1. The email is sent.
2. Before the ack reaches Service Bus, the Notification pod restarts (a deploy).
3. Service Bus never got the ack, so after the lock expires it delivers the message **again**.
4. The new pod sends the welcome email **again**.

Also, as the [outbox](outbox-pattern.md) note shows, the producer itself may publish the same event twice. Now imagine
the handler isn't sending emails but **adding loyalty points** or **reserving stock**: each duplicate adds points or
reserves stock again.

What we want instead:

1. Processing a message a second time changes nothing.
2. This must hold even if two copies arrive **at the same moment** on two pods.
3. If processing fails halfway, nothing is recorded, so the retry does the whole thing.

## The idea in plain words

A **guest list at the door**. Each guest has a unique ticket number. The bouncer writes the number in the book as the
guest enters. If someone shows the same ticket again, it's already in the book: "you're already in". Two people with
the same ticket arriving at once can't both get in, because only one can write the number first (the database's
unique key).

| Guest list | Inbox |
| :-- | :-- |
| Ticket number | `eventId` |
| The book | `inbox` table, primary key `(event_id, consumer)` |
| "Already in" | Insert conflicts → skip the handler |
| Writing the number and letting them in together | Inbox row and the handler's changes in **one transaction** |

## Step by step, with real messages

```mermaid
sequenceDiagram
    participant B as Service Bus
    participant N as Notification
    participant DB as notificationdb

    B->>N: deliver E1 (eventId 0193...)
    N->>DB: BEGIN
    N->>DB: INSERT INTO inbox (event_id, consumer) VALUES (E1, 'notification') ON CONFLICT DO NOTHING RETURNING event_id
    DB-->>N: 1 row returned → new
    N->>DB: upsert contacts / insert email_records ...
    N->>DB: COMMIT
    N-->>B: ack
    B->>N: deliver E1 again (lost ack, or producer duplicate)
    N->>DB: BEGIN; INSERT ... ON CONFLICT DO NOTHING RETURNING event_id
    DB-->>N: 0 rows → duplicate
    N->>DB: ROLLBACK (nothing else runs)
    N-->>B: ack
```

### Step 1: claim the event id

```sql
INSERT INTO inbox (event_id, consumer, processed_at)
VALUES ('01939a2b-7c3d-7e10-9f00-2b1c3d4e5f60', 'notification', now())
ON CONFLICT DO NOTHING
RETURNING event_id;
```

| Part | Why |
| :-- | :-- |
| Primary key `(event_id, consumer)` | The database refuses a second row for the same event and consumer, even if two pods try at the same instant |
| `consumer` in the key | Several consumers can share one database and each processes the event once |
| `ON CONFLICT DO NOTHING` | A duplicate is not an error, just "nothing inserted" |
| `RETURNING event_id` | Returns a row only if it was inserted, the reliable way to know "new or duplicate" |

### Step 2: do the work in the **same** transaction

The handler's database changes (upsert the contact, insert an `email_records` row) run in the same transaction as the
inbox insert. If the handler throws, everything rolls back, **including the inbox row**, so the next delivery tries
again from scratch.

### Step 3: side effects outside the database go **after** commit, with their own record

An email can't be rolled back. HiveSpace writes an `email_records` row (unique per event and template) inside the
transaction, commits, and only then sends the email. A redelivered event stops at the inbox, so the email isn't sent
twice.

## Worked example

Two copies of E1 arrive 5 ms apart on two Notification pods:

| Time | Pod A | Pod B |
| :-- | :-- | :-- |
| 0 ms | `BEGIN`, `INSERT inbox E1` → row returned | |
| 5 ms | upsert contact | `BEGIN`, `INSERT inbox E1` → **waits** (A holds the key, uncommitted) |
| 8 ms | `COMMIT` | |
| 8 ms | | the insert resolves as a conflict → 0 rows → duplicate → `ROLLBACK` |

One effect, no error, no lock-juggling in application code. The database's unique key did the coordination.

Failure case: Pod A's handler throws at 5 ms (an invalid payload). A rolls back; there's **no** inbox row. The broker
redelivers, and the event fails again (it's invalid), eventually going to the dead-letter queue for a human to inspect.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "Our broker has exactly-once delivery, so we don't need this." | Brokers can offer duplicate detection within a window, but crashes between processing and ack still cause redelivery. Idempotency in the consumer is the robust answer. |
| "Check if the id exists, then insert it." | A check-then-insert has a race: two pods both see "not exists". Let the unique key decide in one atomic insert. |
| "Record the id after processing, in a separate step." | A crash between them repeats the work. Same transaction, or the guarantee is gone. |
| "Some handlers are naturally idempotent, so skip the inbox." | An upsert of the full current state is (mostly) idempotent; "add 10 points" isn't. The inbox is cheap insurance, and it also protects against **old** messages replayed later. |
| "The inbox prevents reordering problems." | It stops duplicates, not out-of-order delivery. Use versions for that. |

## Try it yourself

1. Read [inbox.py](../../../libs/python/hivespace_common/src/hivespace_common/inbox.py) and the comment on line 37.
   Explain why `rowcount` was replaced with `RETURNING` (FEAT-001's "what went wrong" #1).
2. Run Notification's tests: `cd services/notification && uv run pytest -k twice`. Find the test that delivers the
   same profile event twice and asserts one update.
3. Read [dispatch.py:26-50](../../../services/notification/src/notification/dispatch.py) and find (a) where the inbox
   row is written, (b) why an invalid event leaves no inbox row, (c) why the email is sent outside `engine.begin()`.

# Part 2 — Reference and interview

## Variants and when to use each

| Approach | How | Use when |
| :-- | :-- | :-- |
| **Inbox table** (HiveSpace) | Insert event id with the effects in one transaction | The consumer has a transactional database; general-purpose |
| **Natural idempotency** | Handler sets absolute state (`SET language = 'en'`), upserts by key | State projections; still pair with an inbox or a version check |
| **Idempotency key on the effect** | Unique constraint on the effect itself (`email_records(event_id, template)`, `payments(order_id)`) | Side effects that must happen once per business key |
| **Broker de-duplication** (Service Bus duplicate detection, Kafka idempotent producer) | Broker drops repeats by message id within a window | Extra layer; doesn't cover consumer crashes |
| **Version / sequence check** | `UPDATE ... WHERE version < :new` | Out-of-order delivery matters |

## Security and pitfalls

| Pitfall | Effect | Defence |
| :-- | :-- | :-- |
| Check-then-insert | Duplicates under concurrency | One atomic insert with a unique key |
| Inbox row in a separate transaction | Lost or repeated effects on crash | Same transaction as the effects |
| External side effect inside the transaction | Rollback can't undo an email or HTTP call; retries repeat it | Record intent in the DB, perform after commit, key the effect |
| Driver quirks in "was it inserted?" | Every event treated as a duplicate, or none (FEAT-001: psycopg `rowcount` = -1) | `RETURNING`, and a test that delivers twice |
| Inbox grows forever | Table bloat | Delete rows older than the broker's maximum redelivery window |
| Poison messages | Endless retries | Max delivery count, dead-letter queue, alert |

## Compared with neighbours

| | Idempotent consumer | Idempotency key on an HTTP API | Outbox |
| :-- | :-- | :-- | :-- |
| Protects | Message handlers from duplicate deliveries | Clients retrying `POST /payments` | Producers from losing events |
| Key comes from | The event's id | The client (`Idempotency-Key` header) | n/a |
| Pair | Needs an at-least-once producer, often an outbox | Stores the first response to replay it | Needs idempotent consumers |

## Applied in HiveSpace

**Python (Notification), FEAT-001 and FEAT-002.**
- `inbox.record` inserts `(event_id, consumer)` with `ON CONFLICT DO NOTHING RETURNING event_id` in the caller's
  transaction ([inbox.py:29-38](../../../libs/python/hivespace_common/src/hivespace_common/inbox.py)).
- The dispatcher opens one transaction per event: inbox row, then payload validation (an invalid `UserProfileChanged`
  rolls the inbox row back), then the contacts upsert and the email record
  ([dispatch.py:26-46](../../../services/notification/src/notification/dispatch.py)).
- Emails: `email_records` has a unique constraint on `(event, template)`; the email is sent **after** commit and the
  record marked `sent` or `failed`
  ([service.py](../../../services/notification/src/notification/features/emails/service.py)). A redelivered event never
  reaches the send step, so an email is sent at most once per event. A failed send is recorded, not retried by
  redelivery.
- FEAT-002 test: `test_the_same_profile_event_delivered_twice_updates_the_contact_once`.

**.NET (shared library for .NET consumers).** `InboxDispatcher` does the same in EF Core: begin a transaction, raw
`INSERT ... ON CONFLICT DO NOTHING` (0 rows = duplicate → rollback), run the handlers, save and commit. Handlers must
not save themselves ([Inbox.cs:35-87](../../../libs/dotnet/HiveSpace.BuildingBlocks.Messaging/Inbox.cs)).

**What went wrong (FEAT-001):** the first Python version used `rowcount` to detect an insert. Through SQLAlchemy and
psycopg, `INSERT ... ON CONFLICT` reported `-1`, so every event looked new and duplicates were never detected. The fix
was `RETURNING`, and the comment on line 37 records why.

## Interview questions

1. **Why do consumers need to be idempotent?**
   <details><summary>Answer</summary>

   Real messaging is at-least-once: the producer's outbox may publish twice, and the broker redelivers when an ack is
   lost (crash, timeout, deploy). Without idempotency, duplicates repeat effects: double emails, double points, double
   stock reservations. Exactly-once **delivery** across a network isn't achievable in general; exactly-once **effect**
   is, with an idempotent consumer.
   </details>

2. **How does an inbox table make a consumer idempotent, and why must it be in the same transaction?**
   <details><summary>Answer</summary>

   Insert the event id under a unique key before doing the work; a conflict means "already processed", so skip. It
   must commit **with** the work: if you record first and crash, the work is lost forever; if you work first and record
   separately, a crash repeats it. One transaction makes "processed" and "effects applied" the same fact.
   </details>

3. **Two copies of the same event hit two pods at the same millisecond. What happens?**
   <details><summary>Answer</summary>

   Both try `INSERT ... ON CONFLICT DO NOTHING`. The primary key lets only one insert win; the other blocks until the
   first transaction commits, then sees the conflict and inserts nothing, so its handler doesn't run. If the first
   rolls back instead, the second's insert succeeds and it does the work. No application-level locking needed.
   </details>

4. **How do you handle side effects like sending an email that can't be rolled back?**
   <details><summary>Answer</summary>

   Record the intent in the database inside the transaction (HiveSpace: an `email_records` row, unique per event and
   template), commit, then perform the side effect and update the record's status. Redelivery stops at the inbox, so it
   never sends twice. For external APIs, pass an idempotency key derived from the event id so the provider de-duplicates
   too.
   </details>

5. **What bug did you have with the inbox, and what did it teach you?**
   <details><summary>Answer</summary>

   Detecting "inserted or duplicate" via `rowcount`: psycopg through SQLAlchemy returned `-1` for
   `INSERT ... ON CONFLICT`, so every event looked new and duplicates were processed again. The fix was
   `RETURNING event_id`: a row back means inserted, no row means duplicate. Lesson: driver-level details can silently break correctness, so test the duplicate path explicitly (deliver
   the same event twice, assert one effect).
   </details>

## References

Start here:
- [microservices.io — Idempotent consumer](https://microservices.io/patterns/communication-style/idempotent-consumer.html).
- [PostgreSQL — INSERT ... ON CONFLICT](https://www.postgresql.org/docs/current/sql-insert.html#SQL-ON-CONFLICT) and `RETURNING`.

More:
- [Azure Service Bus — duplicate detection](https://learn.microsoft.com/azure/service-bus-messaging/duplicate-detection) — the broker-side window.
- [Azure Service Bus — dead-letter queues](https://learn.microsoft.com/azure/service-bus-messaging/service-bus-dead-letter-queues) — where poison messages go.
- HiveSpace [ADR-0002](../../adr/0002-event-bus-abstraction-outbox-inbox.md).
