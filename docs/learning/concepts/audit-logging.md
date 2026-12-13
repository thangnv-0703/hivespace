# Audit logging

> Related: [data-minimisation](data-minimisation.md) · [account-lockout](account-lockout.md) · [auth-attack-defences](auth-attack-defences.md)
> Applied in: [FEAT-005](../features/FEAT-005-account-hardening.md), [FEAT-006](../features/FEAT-006-email-code-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

An audit log is a reliable record of **who did what, when, and with what result**, kept so that people can answer
questions later.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Application log** | Messages for developers: errors, timings. May be sampled or lost. |
| **Audit entry** | One fact about a security or business event. Must not be lost. |
| **Actor** | Who did it. |
| **Append-only** | Rows are added, never changed. |
| **Retention** | How long entries are kept. |
| **Correlation id** | An id shared by all logs of one request. |

## The story: life without it

Linh writes to support: "My account was locked three times this week. Is someone attacking me?"

Nam searches the application logs. Some services log failed sign-ins, some do not. The logs are kept for seven days. One
line contains Linh's email and, worse, what was typed as a password. Another says only "login failed".

He cannot say who, how often, or since when. After a real break-in the same gap would mean: nobody knows which accounts are
affected.

What we want instead: one place with complete, simple, safe facts, kept long enough.

## The idea in plain words

| A ship's logbook | Audit log |
| :-- | :-- |
| Written for every event, good or bad | Success **and** failure |
| Time, what, who | `occurred_at`, `type`, `user_id` |
| Nobody tears out pages | Append-only |
| No gossip | No passwords, no personal details |
| Kept for a set time | Retention |
| The engineer's notebook | The application log: useful, but something else |

## Step by step, with real messages

### 1. Something happens

```http
POST /v1/users/sign-in HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"email":"linh@example.com","password":"wrong1234"}
```

```http
HTTP/1.1 401 Unauthorized

{"code":"identity.invalid_credentials","message":"..."}
```

The user gets a general answer. The audit log gets the facts.

### 2. One row is written

```text
id              0193a1b2-0000-7000-8000-000000000101
occurred_at     2026-11-23 10:42:05+00
type            sign_in_failed
method          password
user_id         0193a1b2-0000-7000-8000-0000000000bb
reason          identity.invalid_credentials
correlation_id  4bf92f3577b34da6a3ce929d0e0e4736
```

| Column | Why it is there |
| :-- | :-- |
| `type`, `method` | Countable. Fixed lists, checked by the database |
| `user_id` | Who. **Empty** when the email has no account |
| `reason` | A stable error code, not a sentence |
| `correlation_id` | The way to the technical logs of that request |
| *no email* | The id is enough; what was typed could even be a password in the wrong box |
| *no IP, no user agent* | A privacy decision with a price, see below |

### 3. It is saved together with its cause

The failure counter and the audit row are in **one** transaction. There is no lock without a row, and no row for a lock that
did not happen.

### 4. It is deleted when its time is over

A background job runs every 6 hours and deletes rows older than 90 days.

## Worked example

Five wrong passwords for Linh, then a try with the right one. The rows:

| # | type | method | reason |
| :-- | :-- | :-- | :-- |
| 1–4 | `sign_in_failed` | password | `identity.invalid_credentials` |
| 5 | `sign_in_failed` | password | `identity.invalid_credentials` |
| 6 | `account_locked` | password | — |
| 7 | `sign_in_failed` | password | `identity.account_locked` |

The fifth failure writes **two** rows: the failure and the lock. Row 7 was the right password, refused because of the lock.

Nam's question is now one query:

```sql
SELECT date_trunc('day', occurred_at) AS day, count(*)
FROM audit_entries
WHERE user_id = '…' AND type = 'account_locked'
GROUP BY 1 ORDER BY 1;
```

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| We have logs, so we have an audit trail | Logs can be dropped, sampled, or reworded by any developer. |
| Record everything, to be safe | Then the audit log is itself the best thing to steal. |
| Only failures matter | After a break-in the question is which sign-ins **succeeded**. |
| If writing the audit row fails, ignore it | Decide on purpose. In one transaction, no row means no action. |
| A table in the same database is tamper-proof | Anyone with write access can change it. |

## Try it yourself

1. On the local AppHost, fail a sign-in with an email that does not exist. What is in `user_id`?
2. Write a query that shows possible **password spraying**: many different users failing within the same five minutes.
3. Take a `correlation_id` from a row and search it in the Aspire dashboard. Which services appear?

# Part 2 — Reference and interview

## Variants and when to use each

| Where | Use when | Avoid when |
| :-- | :-- | :-- |
| Table in the service's database, same transaction (HiveSpace) | Completeness matters; modest volume | You must protect it from your own admins |
| Event to a separate audit service (with an outbox) | Many services, one place to search | A small system |
| Write-once storage or hash-chained entries | Legal proof, tamper evidence | Normal apps |
| Security monitoring tool (SIEM) | Live alerts across systems | As the only copy |
| Database triggers | You need every change, whoever makes it | You want the **meaning**: a trigger does not know why |

## Security and pitfalls

- **Secrets and personal data in entries.** Never log what the user typed.
- **Log injection.** Free text with line breaks can fake entries. Use columns and codes.
- **Nobody looks.** Without alerts it only explains yesterday.
- **Growth.** Failed sign-ins can be produced by attackers at will. Index by time, delete on schedule, rate-limit.
- **Foreign keys.** If deleting a user deletes their history, the evidence is gone.
- **Reading it** is sensitive too. Restrict access.

## Compared with neighbours

| | Audit log | Application log | Event stream | Trace |
| :-- | :-- | :-- | :-- | :-- |
| For | Security, support, law | Developers | Other services | Performance |
| May lose entries | No | Yes | No | Yes, sampled |
| Shape | Fixed columns | Free text and fields | Versioned schema | Spans |
| Kept | Months to years | Days to weeks | Until consumed | Days |

## Applied in HiveSpace

**The rule.** NFR-SEC-009: record sign-in success and failure, lockouts and role grants, later order and payment changes, for
at least 90 days.

**FEAT-005.**

- [AuditEntry.cs](../../../services/identity/src/Identity.Domain/Auditing/AuditEntry.cs) is created through four named
  methods and has no public setters. The only later change is the correlation id, set by Infrastructure.
- [LockoutRecorder.cs](../../../services/identity/src/Identity.Application/Features/Lockout/LockoutRecorder.cs) adds the
  rows to the same save as the counter.
- Types and methods are limited by check constraints, with no foreign key to `users`
  ([IdentityDbContext.cs:116-137](../../../services/identity/src/Identity.Infrastructure/Persistence/IdentityDbContext.cs#L116)).
- [AuditRetentionSweeper.cs](../../../services/identity/src/Identity.Infrastructure/Persistence/AuditRetentionSweeper.cs)
  removes rows after 90 days.

**FEAT-006.** The method `code` was added, which needed a migration of the check constraint. An older test had used `'code'`
as its example of an **invalid** method and started to fail. Use a value for "invalid" that can never become valid.

**The price of no IP.** With these rows alone you cannot see that 200 failures came from one machine. The correlation id leads
to the gateway's logs, as long as those still exist. See [data-minimisation](data-minimisation.md).

**Not protected:** the table is ordinary. Someone with database access could change it.

## Interview questions

1. **What should an audit log record, and what not?**
   <details><summary>Answer</summary>

   Time, actor, action, target, result, reason code and a correlation id, for successes and failures. Not passwords, tokens,
   typed input, or personal data you do not need. Use fixed types and codes, so it can be counted and searched.
   </details>

2. **Audit log versus application log?**
   <details><summary>Answer</summary>

   The audit log is **evidence**: complete, structured, protected, with a defined retention, and part of the business
   transaction. The application log is a **debugging aid**: it can be lossy and change its wording. A correlation id links
   them.
   </details>

3. **Should a failed audit write block the user's action?**
   <details><summary>Answer</summary>

   It depends on the requirement. In the same transaction it does block, which guarantees completeness at the cost of
   availability. For less critical events, write through an outbox so that the entry is not lost but the action goes on.
   Ignoring the error silently is the one wrong answer.
   </details>

4. **An attacker got database access. Can you trust the audit table?**
   <details><summary>Answer</summary>

   Not fully. To improve: give the app insert-only rights, ship entries quickly to a system with other credentials, use
   write-once storage, or chain entries with hashes so that changes can be detected.
   </details>

5. **How would you detect password spraying with this table?**
   <details><summary>Answer</summary>

   Count **distinct users** with `sign_in_failed` in a short window and compare with normal. One or two failures per user but
   hundreds of users is the sign. Without the IP you cannot name the source, but you can raise an alert and then look at the
   gateway.
   </details>

## References

- [OWASP Logging Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Logging_Cheat_Sheet.html) — which events and which fields, and what to leave out.
- [OWASP Logging Vocabulary Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Logging_Vocabulary_Cheat_Sheet.html) — standard names for security events.
- [NIST SP 800-92](https://csrc.nist.gov/pubs/sp/800/92/final) — managing security logs.
- [CWE-117](https://cwe.mitre.org/data/definitions/117.html) — log injection.
