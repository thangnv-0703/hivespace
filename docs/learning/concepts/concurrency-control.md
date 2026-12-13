# Concurrency control

> Related: [single-flight](single-flight.md) · [idempotent-consumer](idempotent-consumer.md) · [event-ordering](event-ordering.md) · [account-lockout](account-lockout.md)
> Applied in: [FEAT-004](../features/FEAT-004-google-sign-in.md), [FEAT-005](../features/FEAT-005-account-hardening.md), [FEAT-006](../features/FEAT-006-email-code-sign-in.md), [FEAT-018](../features/FEAT-018-keyword-search-category-browse-and-home.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Concurrency control makes sure that when two requests change the same data at the same moment, the result is as correct as
if they had come one after the other.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Race condition** | The result depends on who happens to be faster. |
| **Transaction** | A group of changes that all happen or none do. |
| **Commit** | The moment they become final and visible to others. |
| **Lost update** | Two requests read the same value, both write, and one change disappears. |
| **Pessimistic lock** | Lock first, then work. Others wait. |
| **Optimistic concurrency** | No lock. When saving, check that nobody changed the row. |
| **Version** | A value that changes on every update, used for that check. |
| **Unique constraint** | The database refuses a second row with the same value. |

## The story: life without it

An account must lock after five wrong passwords. The code is simple: read the counter, add one, save.

Mallory sends ten guesses **at the same time**.

1. All ten requests read `failed_count = 0`.
2. All ten calculate 0 + 1.
3. All ten save `1`.

Ten guesses, and the counter says one. With enough parallel requests the lock never comes. The code is right line by line
and wrong as a whole.

What we want instead: every failure counted, without making everybody wait in a queue.

## The idea in plain words

| Two people edit one paper form | Databases |
| :-- | :-- |
| The form is locked in a drawer while you edit | Pessimistic lock |
| Both take a copy. At the desk: "Is the original still version 3?" | Optimistic concurrency |
| "No, it is version 4. Take a new copy and redo your change." | Conflict, then retry |
| Only one person may have seat 12 | Unique constraint |
| "Reduce the stock by one if there is any" as one instruction | Atomic conditional update |

## Step by step, with real messages

### 1. Read the row with its version

```sql
SELECT failed_count, xmin FROM sign_in_lockouts WHERE user_id = 'an';
--  failed_count | xmin
--             2 | 7301
```

`xmin` is a hidden column in every Postgres row: the id of the transaction that last wrote it. It changes by itself on
every update, so it is a free version number.

### 2. Save only if the version is still the same

```sql
UPDATE sign_in_lockouts SET failed_count = 3
WHERE user_id = 'an' AND xmin = 7301;
```

| Result | Meaning |
| :-- | :-- |
| 1 row | Nobody else wrote. Done |
| 0 rows | Someone was faster. Our "3" is based on old data |

### 3. On zero rows: read again and decide again

```csharp
for (var attempt = 1; ; attempt++)
{
    var locked = await StageFailureAsync(...);      // reads the row, adds one
    try { await users.SaveChangesAsync(...); return locked; }
    catch (ConcurrencyConflictException) when (attempt < Attempts) { }   // read it again
}
```

Not "save again": **decide** again. The new row may already be locked.

### 4. The first failure has no row to check

Two requests may both want to **insert** the first row. The primary key decides: one wins, the other gets error `23505`
(unique violation), which is treated as the same kind of conflict.

## Worked example

Ten wrong passwords at once, threshold 5. In each round everyone still in the race reads the same row, and exactly one
write wins.

| Round | Winner saves | Others | Still trying |
| :-- | :-- | :-- | :-- |
| 1 | insert, count 1 | insert conflict | 9 |
| 2 | count 2 | version conflict | 8 |
| 3 | count 3 | version conflict | 7 |
| 4 | count 4 | version conflict | 6 |
| 5 | count 5, **locked** | version conflict | 5 |
| 6 | all five read "locked", change nothing, save an audit row | none | 0 |

The unluckiest request needs **six** attempts: threshold + 1. The design said "retry 3 times", which would have failed
here. A retry limit should come from such a table, not from a feeling.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "It is in a transaction, so it is safe" | At the default level, read committed, two transactions can both read 0 and both write 1. |
| "I check first, then insert" | Another request can insert in between. Only a constraint is safe. |
| A C# `lock` solves it | It works in one process. You run several instances. |
| Optimistic means no protection | The check happens at save time. |
| Retrying is always right | Only if you read and decide again, and only a limited number of times. |

## Try it yourself

1. Open two `psql` windows on `identitydb`. In both run `BEGIN; SELECT xmin, * FROM users LIMIT 1;`. Update that row in
   the first and commit. In the second, update it with `AND xmin = <old value>`. How many rows?
2. Read the parallel test in [LockoutApiTests.cs](../../../services/identity/tests/Identity.IntegrationTests/LockoutApiTests.cs).
   What fails if you set `Attempts` to 3?
3. Write the race table for **two** first Google sign-ins of the same person.

# Part 2 — Reference and interview

## Variants and when to use each

| Tool | Use when | Avoid when |
| :-- | :-- | :-- |
| Atomic update (`SET n = n - 1 WHERE n > 0`) | The rule fits in one statement. **Try this first** | The decision needs application code |
| Unique constraint, also **partial** (`WHERE ended_at IS NULL`) | "At most one …" | |
| Optimistic version + retry | Conflicts are rare; there is slow work between read and write | Many writers on one row: constant retries |
| `SELECT … FOR UPDATE` | Conflicts are common and the work is short | Slow work such as hashing or a network call inside |
| `FOR UPDATE SKIP LOCKED` | Several workers take jobs from a table | Strict order is needed |
| Advisory lock | Protecting something that is not one row | Easy to forget in a new code path |
| Serializable isolation | Rules over many rows | You cannot retry the whole transaction |

## Security and pitfalls

- **Counters that protect something** (failed logins, coupon uses, stock) are attack targets. Attackers send requests in
  parallel on purpose.
- **Stale objects after a conflict.** The ORM still holds old data. Clear it before reading again.
- **Deadlocks.** Two transactions lock A then B, and B then A. Always use the same order.
- **Doing half the work twice.** Email sending inside a retry loop sends two emails. Put it in the same transaction as an
  [outbox](outbox-pattern.md) row.
- **The human version.** Two people edit the same form for minutes. Send the version to the client (ETag) and return 412
  or 409.

## Compared with neighbours

| | Optimistic | Pessimistic |
| :-- | :-- | :-- |
| Waits | No | Yes |
| Cost of a conflict | Redo the work | Waiting time |
| Best for | Rare conflicts | Frequent conflicts, short work |
| Typical problem | Too many retries | Deadlocks, long waits |

| | Concurrency control | Idempotency | Ordering |
| :-- | :-- | :-- | :-- |
| Problem | **Different** requests at once | The **same** request twice | Messages in the wrong order |
| Note | this one | [idempotent-consumer](idempotent-consumer.md) | [event-ordering](event-ordering.md) |

## Applied in HiveSpace

**FEAT-004: unique constraints.** Two first Google sign-ins of one person both try to create the account. Unique indexes on
the email and on `(provider, subject)` let one win. The other catches the conflict, **decides again**, and now finds the
account ([ExternalSignInHandler.cs:51-66](../../../services/identity/src/Identity.Application/Features/ExternalLogin/ExternalSignInHandler.cs#L51)).
It retries once.

**FEAT-005: optimistic version.** The lockout row uses `xmin`
([IdentityDbContext.cs:112](../../../services/identity/src/Identity.Infrastructure/Persistence/IdentityDbContext.cs#L112))
and [LockoutRecorder.cs](../../../services/identity/src/Identity.Application/Features/Lockout/LockoutRecorder.cs) retries
up to `Threshold + 1` times. A row lock was rejected because it would be held during the slow password hash.

**FEAT-006: both.** A partial unique index allows one **open** code per address
([line 221](../../../services/identity/src/Identity.Infrastructure/Persistence/IdentityDbContext.cs#L221)). A wrong code
changes two versioned rows in one save, so the bound grows to 5 + 5 + 1 = 11 attempts
([SignInWithCodeHandler.cs:30-31](../../../services/identity/src/Identity.Application/Features/CodeSignIn/SignInWithCodeHandler.cs#L30)).

**The translation layer.** Infrastructure turns database errors into meaning: a version conflict or `23505` becomes an
exception chosen by the **constraint name**, and the change tracker is cleared
([EfUserRepository.SaveChanges.cs](../../../services/identity/src/Identity.Infrastructure/Persistence/EfUserRepository.SaveChanges.cs)).

**FEAT-018: three more tools.** A conditional upsert (`WHERE version < new`), `SKIP LOCKED` in the stock relay, and a
shared/exclusive advisory lock between product writes and tree replacement
([products.py](../../../services/search-ai/src/search_ai/features/indexing/products.py#L15)).

## Interview questions

1. **Optimistic or pessimistic locking: how do you choose?**
   <details><summary>Answer</summary>

   Look at how **often** conflicts happen and how **long** the work takes. Rare conflicts or slow work: optimistic, check
   a version at save time and retry. Frequent conflicts with short work: lock the row. Before either, ask whether one
   atomic `UPDATE … WHERE` is enough.
   </details>

2. **Ten wrong passwords arrive together. How are all counted?**
   <details><summary>Answer</summary>

   Each request reads the lockout row with its `xmin`, adds one and saves only if `xmin` is unchanged. Losers read again and
   decide again. After five successes the account is locked and later requests change nothing, so six attempts are always
   enough. The design's fixed "3 retries" was too few, and a parallel test showed it.
   </details>

3. **You check that an email is free and then insert. What is wrong?**
   <details><summary>Answer</summary>

   Another request can insert between the two steps: **check-then-act**. The check is only for a friendly message. The
   guarantee is the unique index, and the code must turn error 23505 into "email already in use".
   </details>

4. **What is `xmin`, and what are its limits?**
   <details><summary>Answer</summary>

   A system column with the id of the last transaction that wrote the row. It needs no extra column and cannot be
   forgotten. Limits: it is Postgres-only, it changes on **any** update of the row even of unrelated columns, and it does
   not survive dump and restore, so do not give it to clients for long-term use.
   </details>

5. **Reserve the last item in stock for two buyers.**
   <details><summary>Answer</summary>

   `UPDATE stock SET available = available - 1 WHERE id = @id AND available >= 1`. The database serialises writers of one
   row, and the second sees zero rows affected: sold out. A check constraint is the safety net. It must also be idempotent,
   because the checkout may retry.
   </details>

6. **Why does read committed not prevent lost updates?**
   <details><summary>Answer</summary>

   It only promises that you do not read uncommitted data. Two transactions may read the same committed value, calculate in
   the application, and write in turn; the second overwrites the first. You need a version check, a row lock, an atomic
   update, or a higher isolation level with retries.
   </details>

## References

- [PostgreSQL: Transaction isolation](https://www.postgresql.org/docs/17/transaction-iso.html) — what each level allows.
- [PostgreSQL: Explicit locking](https://www.postgresql.org/docs/17/explicit-locking.html) — row and advisory locks.
- [Npgsql EF Core: concurrency tokens](https://www.npgsql.org/efcore/modeling/concurrency.html) — `xmin` as a row version.
- [EF Core: handling concurrency conflicts](https://learn.microsoft.com/ef/core/saving/concurrency) — the exception and how to react.
- [CWE-362](https://cwe.mitre.org/data/definitions/362.html) — race conditions as a weakness.
