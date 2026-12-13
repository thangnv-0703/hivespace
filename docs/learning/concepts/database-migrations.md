# Database migrations

> Related: [contract-first-api](contract-first-api.md) · [database-indexing](database-indexing.md) · [concurrency-control](concurrency-control.md)
> Applied in: [FEAT-002](../features/FEAT-002-profile-and-language.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

A migration is a small, numbered script that changes the database structure, kept in Git with the code, so that every
database can be brought to the same state step by step.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Schema** | The structure: tables, columns, rules. Not the data. |
| **Migration** | One step from one schema to the next. |
| **Up / Down** | Apply the step / undo it. |
| **History table** | A table in which the database remembers the steps already applied. |
| **Table rewrite** | Postgres copies the whole table to a new file. Slow, and it blocks. |
| **Lock** | Others must wait until you finish. |
| **Constraint** | A rule the database enforces: `NOT NULL`, `CHECK`, unique. |

## The story: life without it

Nam needs a `phone` column. He adds it by hand on his laptop, and everything works.

1. Linh pulls the code. Her database has no `phone`. Her app crashes.
2. Nam adds it on the test server, but as `varchar(15)` instead of `16`.
3. At the release, someone forgets production. The shop is down until they remember.
4. Nobody can say which database has which structure.

What we want instead: the change is a file, runs the same everywhere, and runs once.

## The idea in plain words

| A recipe book with corrections | Migrations |
| :-- | :-- |
| "Change 1: less sugar", "Change 2: add lemon" | Numbered files |
| Ticking off the changes you have copied | The history table |
| A new copy gets all changes in order | An empty database |
| You do not edit correction 1 after everyone copied it | Never change an applied migration |

## Step by step, with real messages

### 1. Change the model and generate a step

```bash
dotnet ef migrations add AddUserProfile
```

EF Core compares the model with its last snapshot and writes `20261120171033_AddUserProfile.cs`. The timestamp gives the
order.

### 2. Read what it will do

```csharp
migrationBuilder.AddColumn<string>(
    name: "phone", table: "users", type: "character varying(16)", maxLength: 16, nullable: true);

migrationBuilder.AddCheckConstraint(
    name: "ck_users_gender", table: "users",
    sql: "gender in ('male', 'female', 'other', 'prefer_not_to_say')");
```

| Part | Why |
| :-- | :-- |
| `nullable: true` | Existing rows have no phone. Also: no table rewrite |
| Named constraint | Errors can be recognised by name, and it can be dropped later |

Never trust the generated file blindly. A **rename** can be written as "drop the column, add a new one", which deletes the
data.

### 3. Apply it

```sql
BEGIN;
ALTER TABLE users ADD phone character varying(16);
-- …
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261120171033_AddUserProfile', '…');
COMMIT;
```

Structure and tick mark are in one transaction. In Postgres most structure changes can be rolled back, so a failed migration
leaves nothing half done.

### 4. Think about the way back

The same migration made the display name longer, 60 → 80 characters. Going back means 80 → 60. If someone already has a name
with 75 characters, Postgres refuses. The author left it that way on purpose: **fail loudly** instead of cutting names.

## Worked example

You want to rename `display_name` to `full_name` without downtime. During a release the old and the new version of the app run
**at the same time** for a while.

| Step | Database | Old app | New app |
| :-- | :-- | :-- | :-- |
| Rename directly | `full_name` | **crashes**: no `display_name` | works |
| 1. Expand: add `full_name`, nullable | both columns | works | – |
| 2. App writes both, reads old | both | works | works |
| 3. Backfill old rows in small batches | both, filled | works | works |
| 4. App reads and writes only the new one | both | no longer running | works |
| 5. Contract: drop `display_name` | `full_name` | – | works |

This is **expand and contract**. One change became several releases, and at each moment both running versions fit the
database.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| `Down` is your safety net in production | Data written since then may be lost. Usually you fix forward, with backups as the net. |
| Adding a column always locks the table for long | A nullable column, or one with a constant default, does not rewrite the table in modern Postgres. |
| You may fix an old migration file | Databases that already ran it will never see the fix. Add a new one. |
| The app can just migrate at start | With several instances they compete, and the app needs rights to change the structure. |
| The ORM knows best | It does not know your table size or your traffic. |

## Try it yourself

1. Look at `"__EFMigrationsHistory"` in your local `identitydb` and compare it with the files in the `Migrations` folder.
2. Read `AddUserProfile_applies_down_and_up_after_the_initial_migration` in
   [MigrationTests.cs](../../../services/identity/tests/Identity.IntegrationTests/MigrationTests.cs#L66). What would a missing
   `Down` do to it?
3. Plan in steps: make `phone` required for all users.

# Part 2 — Reference and interview

## Variants and when to use each

| How to apply | Use when | Avoid when |
| :-- | :-- | :-- |
| At app start | Development, tests, one instance | Several instances, strict rights |
| Separate step or job in the deployment (HiveSpace's plan) | Production | |
| SQL script, reviewed by hand | Regulated or very large databases | Fast small teams |
| Migration bundle (one executable) | You do not want the SDK on the server | |

| Change on a big, busy table | The safe way in Postgres |
| :-- | :-- |
| New index | `CREATE INDEX CONCURRENTLY`, outside a transaction |
| New `CHECK` or foreign key | Add it `NOT VALID`, then `VALIDATE CONSTRAINT` |
| New `NOT NULL` | Add a validated check first, then set it |
| Change a type | A new column, copy, switch |

## Security and pitfalls

- **Waiting for a lock blocks everyone behind you.** Even a fast `ALTER` waits for a long query, and new queries then wait for
  the `ALTER`. Set a `lock_timeout` and try again.
- **Backfill in one huge transaction.** Use batches.
- **Rights.** The running app should not be allowed to change the structure. Give the migration job its own user.
- **Real data in migrations.** They are in Git for ever. No personal data, no secrets.
- **Two branches, two migrations.** After a merge the model snapshot may be wrong. Generate again.

## Compared with neighbours

| | Migrations | State-based tools | Schemaless stores |
| :-- | :-- | :-- | :-- |
| You write | Steps | The target | Nothing, in the database |
| Good at | Data moves, exact order | Comparing databases | Freedom |
| Where old shapes are handled | The migration | The tool's plan | In your application code, for ever |

| | Migration | Seed |
| :-- | :-- | :-- |
| Changes | Structure | Content |
| Runs | Once per database | Again and again, idempotent |

## Applied in HiveSpace

**The rule** (dev-standards §7): each service owns its database and its migrations. EF Core for .NET, golang-migrate for Go,
Alembic for Python.

**FEAT-002.** `AddUserProfile` adds three nullable columns and a check, and widens the name
([file](../../../services/identity/src/Identity.Infrastructure/Persistence/Migrations/20261120171033_AddUserProfile.cs)). It is
additive, so an older app version would still work. The `Down` refuses to cut long names.

**Where it runs.** `Database:MigrateOnStartup` is on for local use and tests. The comment in
[Program.cs:58-63](../../../services/identity/src/Identity.Api/Program.cs#L58) says that the cloud uses a deployment step, which
belongs to the initial deployment and is not built yet.

**Tests.** [MigrationTests.cs](../../../services/identity/tests/Identity.IntegrationTests/MigrationTests.cs) runs each step down
and up on a real Postgres, checks the constraints with bad data, and checks that the model has no change without a migration.

**A later lesson, FEAT-006.** To allow the audit method `code`, the migration drops and re-adds a check constraint. Its `Down`
restores the narrow version, and that fails as soon as one `code` row exists. A check constraint with a list of values is a
small migration for every new value.

## Interview questions

1. **How do you change a schema without downtime?**
   <details><summary>Answer</summary>

   **Expand and contract.** First add what is new in a way the old code can ignore, let the code write both, backfill in
   batches, switch reads, and remove the old part in a later release. Every step must work with the version before and after it,
   because both run during a rolling release.
   </details>

2. **Is adding a column to a table with 100 million rows safe?**
   <details><summary>Answer</summary>

   In Postgres a nullable column or one with a constant default changes only the catalogue, so it is quick. A default that is
   calculated per row rewrites the table. It still needs a short exclusive lock, so set a `lock_timeout`, or a long-running
   query can make everything queue behind your `ALTER`.
   </details>

3. **Should the app run migrations at start?**
   <details><summary>Answer</summary>

   Fine for local and tests. In production a separate step is better: one runner instead of several competing instances, the app
   does not need rights to change structure, and a failed migration stops the release before new code runs.
   </details>

4. **Do you write `Down` migrations?**
   <details><summary>Answer</summary>

   HiveSpace does, and tests them: useful in development and right after a release. In production they are not a full undo,
   because new data may not fit. If going back would lose data, it should fail loudly, as with the 60-character name. The real
   plan is fixing forward, plus backups.
   </details>

5. **How do you test migrations?**
   <details><summary>Answer</summary>

   On a real database of the same version, not an in-memory one: from empty to the newest, down and up again, then insert data
   that should be refused. Also check that the model has no pending change. For big tables measure the time on a copy of
   production size.
   </details>

## References

- [EF Core: applying migrations](https://learn.microsoft.com/ef/core/managing-schemas/migrations/applying) — scripts, bundles, and the warning about start-up.
- [PostgreSQL: ALTER TABLE](https://www.postgresql.org/docs/17/sql-altertable.html) — which changes rewrite or lock, and `NOT VALID`.
- [PostgreSQL: CREATE INDEX](https://www.postgresql.org/docs/17/sql-createindex.html) — `CONCURRENTLY` and its limits.
- [Martin Fowler: Parallel Change](https://martinfowler.com/bliki/ParallelChange.html) — expand and contract.
