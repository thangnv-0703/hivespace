# Transactional outbox

> Related: [idempotent-consumer](idempotent-consumer.md) · [event-carried-state-transfer](event-carried-state-transfer.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-002](../features/FEAT-002-profile-and-language.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

The transactional outbox makes "save the data **and** announce it to other services" reliable: instead of sending the
message directly, you write it as a row in an `outbox` table **in the same database transaction** as the data, and a
background worker sends the rows to the message broker afterwards.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Microservice** | One of several small services, each with its **own database**. Services can't read each other's tables, so they tell each other about changes with messages. |
| **Event** | A message saying "something happened", in the past tense: `UserRegistered`, `UserProfileChanged`. The sender doesn't know or care who listens. |
| **Message broker** | The post office between services: the sender publishes a message, the broker stores it and delivers it to subscribers. HiveSpace uses Azure Service Bus (an emulator locally). |
| **Transaction** | A group of database changes that succeed or fail **together** (all or nothing). `BEGIN; ...; COMMIT;` |
| **Atomic** | "All or nothing": no observer can ever see half of it. |
| **Dual write** | Writing to **two** systems (database and broker) for one action. They can't share a transaction, so one may succeed while the other fails. |
| **Relay / publisher** | A background loop that reads unsent outbox rows, publishes them, and marks them sent. |
| **At-least-once delivery** | Every message arrives **one or more** times. Never lost, but sometimes duplicated. |
| **Consumer** | A service that receives and handles events (HiveSpace's Notification service). |

## The story: life without it

When An registers, Identity must (1) save the user and (2) tell Notification to send a verification email. The naive
code:

```csharp
db.Users.Add(user);
await db.SaveChangesAsync();                 // 1. commit to Postgres
await bus.PublishAsync(new UserRegistered(...)); // 2. send to the broker
```

Things that go wrong in real life:

| What happens | Result |
| :-- | :-- |
| The broker is down for 30 seconds at step 2 | User saved, **no email ever sent**. An waits for a verification email that never comes |
| The process crashes (deploy, out of memory) between 1 and 2 | Same: user saved, event lost, nobody notices |
| Swap the order: publish first, then commit, and the commit fails (constraint violation) | Notification emails a user **who doesn't exist** |
| Wrap both in a distributed transaction (2PC) | Most brokers and cloud services don't support it, it's slow, and it couples availability of both |

The core problem: **two systems, no shared transaction**. Any order of operations has a window where one is done and the
other isn't.

What we want instead:

1. If the data is saved, the event **will** be sent, eventually, even after crashes and broker outages.
2. If the data is not saved, the event is **never** sent.
3. No distributed transaction.

## The idea in plain words

An **office out-tray**. You don't run to the post office every time you finish a letter. You put the signed contract in
the filing cabinet **and** the letter announcing it in the out-tray, in one motion at your desk. A courier comes by
every second, takes everything in the tray to the post office, and ticks each letter off. If the post office is closed,
the letters wait in the tray. If the courier trips after posting but before ticking, the letter may be posted twice,
so the receiver must recognise duplicates.

| Office | Outbox |
| :-- | :-- |
| Filing cabinet + out-tray, one motion | Business tables + `outbox` table, one transaction |
| The letter | Outbox row holding the event envelope (JSON) |
| The courier | Relay background service |
| Ticking off | Setting `SentAt` |
| Posted twice after a trip | Duplicate delivery → consumers must be [idempotent](idempotent-consumer.md) |

## Step by step, with real messages

```mermaid
sequenceDiagram
    participant H as Handler (Identity)
    participant DB as identitydb
    participant R as Outbox relay (every 1 s)
    participant B as Service Bus
    participant N as Notification

    H->>DB: BEGIN
    H->>DB: UPDATE users SET language='en' ...
    H->>DB: INSERT INTO outbox (Id, EventType, Envelope, OccurredAt)
    H->>DB: COMMIT (both or neither)
    R->>DB: SELECT ... WHERE SentAt IS NULL ORDER BY OccurredAt LIMIT 500
    R->>B: publish batch
    R->>DB: UPDATE outbox SET SentAt = now()
    B->>N: deliver (at least once)
```

### Step 1: the event is a row, written with the data

In one transaction (EF Core's single `SaveChangesAsync`), Postgres receives:

```sql
UPDATE users SET language = 'en', updated_at = '2026-12-08T09:00:00Z' WHERE id = '0b6f1c2e-...';

INSERT INTO outbox ("Id", "EventType", "Envelope", "OccurredAt", "SentAt")
VALUES ('01939a2b-...', 'UserProfileChanged', '{"eventId":"01939a2b-...", ...}', '2026-12-08T09:00:00Z', NULL);
```

The `envelope` column holds the full message:

```json
{
  "eventId": "01939a2b-7c3d-7e10-9f00-2b1c3d4e5f60",
  "eventType": "UserProfileChanged",
  "eventVersion": 1,
  "occurredAt": "2026-12-08T09:00:00Z",
  "producer": "identity",
  "correlationId": "0b6f1c2e-...",
  "traceparent": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
  "data": { "userId": "0b6f1c2e-...", "email": "an@example.com", "displayName": "An",
            "language": "en", "changedFields": ["language"] }
}
```

| Field | Why it is there |
| :-- | :-- |
| `eventId` | Unique id. Consumers use it to spot duplicates |
| `eventType`, `eventVersion` | What it is and which schema version, so consumers can route and evolve |
| `occurredAt` | When it happened; the relay sends in this order |
| `producer` | Which service sent it |
| `correlationId`, `traceparent` | Tie logs and traces across services together |
| `data` | The payload, validated against `contracts/events/.../v1.schema.json` |

If the `UPDATE` fails, the `INSERT` is rolled back too: no event for a change that didn't happen.

### Step 2: the relay sends pending rows

Every second the relay reads up to 500 unsent rows, oldest first, publishes them as a batch, then sets `SentAt` and
saves. If a batch comes back full, it goes again immediately until the backlog is drained.

### Step 3: what happens when things fail

| Failure | Effect |
| :-- | :-- |
| Broker down | Publish throws; `SentAt` stays NULL; next tick retries. Events wait, none lost |
| Crash after publish, before `SentAt` saved | Next tick publishes the same rows **again** → duplicates |
| Crash before commit | Neither the data nor the event exists. Consistent |

So delivery is **at-least-once**. The other half of the pattern is the [idempotent consumer](idempotent-consumer.md).

## Worked example

A timeline of An's language change on a bad day:

| Time | Event |
| :-- | :-- |
| 09:00:00.100 | Transaction commits: `users.language = en` and outbox row E1 (`SentAt` NULL) |
| 09:00:00.120 | Identity answers `200`. An sees English |
| 09:00:01 | Relay tick: Service Bus is unreachable. Exception logged, E1 untouched |
| 09:00:02 – 09:00:29 | Every tick fails, E1 waits |
| 09:00:30 | Broker is back. Relay publishes E1 |
| 09:00:30.010 | The Identity pod is killed before saving `SentAt` |
| 09:00:45 | New pod starts. Relay sees E1 unsent and publishes it again |
| 09:00:45 | Notification receives E1 a second time; its inbox already has E1 → ignored |

Result: the change reached Notification 45 seconds late, delivered twice, handled once. Nothing lost, nothing wrong.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "The outbox gives exactly-once delivery." | It gives at-least-once. Exactly-once **processing** needs the consumer's inbox too. |
| "Just publish after commit and retry on failure." | A crash between commit and publish loses the retry. The outbox survives crashes because the intent is in the database. |
| "Events are sent instantly." | There's a delay (here up to ~1 s plus broker time). Consumers are **eventually** consistent. |
| "Order is guaranteed end to end." | The relay sends in `OccurredAt` order, but retries, several relays or broker partitions can reorder. Design consumers for it. |
| "The outbox is a queue I can read from other services." | It's private to the service that owns the database. Others only see the broker. |

## Try it yourself

1. With the AppHost running, change your language, then open the Identity database (Aspire dashboard → Postgres →
   pgAdmin or `psql`) and run `SELECT "EventType", "OccurredAt", "SentAt" FROM outbox ORDER BY "OccurredAt" DESC LIMIT 5;`.
   `SentAt` is filled about a second later.
2. Stop the Service Bus emulator container, change your name, and query again: `SentAt` stays NULL. Start the emulator
   and watch it fill.
3. Read [Outbox.cs:135-216](../../../libs/dotnet/HiveSpace.BuildingBlocks.Messaging/Outbox.cs) and find the line where
   a crash would cause a duplicate.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | How | Use when |
| :-- | :-- | :-- |
| **Polling publisher** (HiveSpace) | A loop queries `WHERE "SentAt" IS NULL` | Simple, any database; fine at moderate volume |
| **Transaction log tailing / CDC** (Debezium, Postgres logical replication) | A connector reads the database's write-ahead log and publishes outbox inserts | High volume, low latency, no polling load; more infrastructure |
| **Listen to yourself** | Publish only, and update your own database when you consume your own event | When the event is the source of truth (event sourcing) |
| **Delete vs mark sent** | Delete rows after publishing, or keep them with `SentAt` | Keep for auditing/debugging; delete or archive for table size |

Scaling the relay: with several instances, add row locking (`SELECT ... FOR UPDATE SKIP LOCKED`) or a leader, otherwise
two relays publish the same rows (still correct with idempotent consumers, but wasteful).

## Security and pitfalls

| Pitfall | Effect | Defence |
| :-- | :-- | :-- |
| Event written in a separate transaction | The dual-write problem is back | Same `DbContext`, one `SaveChangesAsync` |
| Non-idempotent consumers | Duplicates cause double emails, double charges | Inbox table keyed by event id |
| Outbox grows forever | Slow queries, disk usage | Index on `SentAt`; clean up old sent rows |
| Sensitive data in events | Every consumer and the broker store it | Data minimisation in the schema |
| Huge batches or poison rows | A row that always fails to publish blocks the ones after it | Per-message error handling, dead-letter after N attempts |
| Relying on order | Reordered events corrupt projections | Versions in events; consumers apply only newer data |

## Compared with neighbours

| | Outbox | Publish after commit | Two-phase commit (XA) | Event sourcing |
| :-- | :-- | :-- | :-- | :-- |
| Lost events after crash | No | Yes | No | No |
| Needs broker in the transaction | No | No | Yes | No |
| Extra moving parts | Relay | None | Transaction coordinator | Event store, projections |
| Delivery | At least once | At most once | Exactly once (in theory) | Depends |

## Applied in HiveSpace

**FEAT-001 — register.** `RegisterUserHandler` enqueues `UserRegistered` with the new user, in the same transaction
([RegisterUserHandler.cs:61](../../../services/identity/src/Identity.Application/Features/Registration/RegisterUserHandler.cs));
Notification sends the verification email from it.

**FEAT-002 — profile.** `UpdateMyProfileHandler` and `UpdateMyLanguageHandler` enqueue `UserProfileChanged` only when
the name or language changed, then call one `SaveChangesAsync`
([UpdateMyProfileHandler.cs:72-82](../../../services/identity/src/Identity.Application/Features/Profile/UpdateMyProfileHandler.cs)).

**Shared library (ADR-0002).**
- `EfEventOutbox.Enqueue` just adds an `OutboxMessage` to the service's own `DbContext`, so it commits with whatever
  else the handler changed ([EfEventOutbox.cs:10-15](../../../libs/dotnet/HiveSpace.BuildingBlocks.Messaging/EfEventOutbox.cs)).
- The envelope (id UUID v7, type, version, producer, correlation id, W3C `traceparent`, data) is defined once
  ([EventEnvelope.cs](../../../libs/dotnet/HiveSpace.BuildingBlocks.Messaging/EventEnvelope.cs),
  `contracts/events/envelope.schema.json`).
- `OutboxRelay` polls every second, takes up to 500 rows ordered by `OccurredAt`, publishes them as a batch, then sets
  `SentAt`; a full batch triggers another pass immediately; failures are logged and retried on the next tick
  ([Outbox.cs:135-216](../../../libs/dotnet/HiveSpace.BuildingBlocks.Messaging/Outbox.cs)). Each publish starts a
  producer tracing span linked to the original request's `traceparent`.

**Where it differs or could improve:**
- No row locking in the relay. With one Identity replica that's fine; with several, rows can be published twice. That
  is still correct because every consumer has an inbox.
- The acceptance audit for FEAT-002 noted the "same transaction" guarantee is proven by structure (one
  `SaveChangesAsync`), not by a test that forces the second write to fail (finding M-1).

## Interview questions

1. **What is the dual-write problem?**
   <details><summary>Answer</summary>

   One business action needs writes to two systems (database and broker) that can't share a transaction. Whatever
   order you choose, a crash or outage between the two leaves them inconsistent: data saved but no event (lost update
   downstream), or event sent but data not saved (phantom event). 2PC across them is usually unavailable or too costly.
   </details>

2. **How does the transactional outbox solve it, and what does it cost?**
   <details><summary>Answer</summary>

   The event is written as a row in the same local transaction as the data, so both commit or neither does. A relay
   publishes unsent rows later and marks them sent. Costs: delivery is **at-least-once** (a crash between publish and
   mark resends), so consumers must be idempotent; events arrive with a delay (eventual consistency); you run a relay
   and manage the table's growth.
   </details>

3. **Polling vs CDC (log tailing) for the outbox?**
   <details><summary>Answer</summary>

   Polling is simple and database-agnostic but adds query load and latency (HiveSpace: 1 s). CDC (Debezium reading the
   Postgres WAL) publishes inserts as they commit, with lower latency and no polling, but needs Kafka Connect or
   similar infrastructure and operational care. For a solo project on a budget, polling is the right trade.
   </details>

4. **Where exactly can HiveSpace's relay create a duplicate?**
   <details><summary>Answer</summary>

   After `PublishBatchAsync` succeeds and before `SaveChangesAsync` stores `SentAt`
   ([Outbox.cs:198-214](../../../libs/dotnet/HiveSpace.BuildingBlocks.Messaging/Outbox.cs)): a crash, a database
   timeout or a cancelled shutdown leaves the rows unsent, and the next pass publishes them again. Also with two relay
   instances (no `SKIP LOCKED`). Notification's inbox absorbs both.
   </details>

5. **How do you test that the event really commits atomically with the data?**
   <details><summary>Answer</summary>

   Make the transaction fail after the outbox row is added (for example a constraint violation on the business row, or
   a failing interceptor on `SaveChanges`) and assert that **neither** the business change **nor** the outbox row
   exists. Also assert a rejected command (validation failure) writes no row. HiveSpace has the second kind; the first
   is the hardening test suggested by finding M-1.
   </details>

## References

Start here:
- [microservices.io — Transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html) — the pattern and its variants.
- [microservices.io — Polling publisher](https://microservices.io/patterns/data/polling-publisher.html) and [Transaction log tailing](https://microservices.io/patterns/data/transaction-log-tailing.html).

More:
- [Debezium — Outbox event router](https://debezium.io/documentation/reference/stable/transformations/outbox-event-router.html) — the CDC variant.
- [W3C Trace Context](https://www.w3.org/TR/trace-context/) — the `traceparent` field in the envelope.
- HiveSpace [ADR-0002](../../adr/0002-event-bus-abstraction-outbox-inbox.md) — why outbox and inbox.
