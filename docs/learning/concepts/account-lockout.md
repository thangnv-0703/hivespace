# Account lockout

> Related: [rate-limiting](rate-limiting.md) · [user-enumeration](user-enumeration.md) · [one-time-codes](one-time-codes.md) · [password-hashing](password-hashing.md)
> Applied in: [FEAT-005](../features/FEAT-005-account-hardening.md), [FEAT-006](../features/FEAT-006-email-code-sign-in.md), [FEAT-003](../features/FEAT-003-change-password.md) (since FEAT-005)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Account lockout means that after **several wrong passwords in a row for one account**, that account refuses sign-in
attempts for a while, so a guesser cannot keep trying.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Brute force / guessing** | Trying many passwords for one account until one works. |
| **Threshold** | How many failures trigger the lock (HiveSpace: 5). |
| **Observation window** | How far back failures are counted (HiveSpace: 15 minutes). Older failures are forgotten. |
| **Lockout duration** | How long the account stays locked (HiveSpace: 15 minutes), then it unlocks by itself. |
| **Consecutive** | In a row, with no success in between. A correct password resets the count. |
| **Denial of service (DoS)** | Making something unusable for its legitimate user. A lockout can be abused this way. |
| **Optimistic concurrency** | Saving a row only if nobody else changed it since you read it; otherwise you get a conflict and retry. Postgres's hidden `xmin` column (the id of the transaction that last wrote the row) can serve as the version. |
| **423 Locked** | The HTTP status HiveSpace uses for "this account is locked" (originally WebDAV, RFC 4918). |

## The story: life without it

Mallory knows An's email (it is on a review An wrote). She does not know the password, but she has a list of the
10,000 most common ones. She uses a botnet, so each guess comes from a different IP and the
[rate limiter](rate-limiting.md) never sees two requests from the same address.

1. Every guess is a real sign-in attempt against An's account.
2. Nothing remembers that An's account has failed 3,000 times today.
3. An's password is `hiveSpace2024`, which is on the list. Mallory gets in.

What we want instead:

1. The **account** remembers recent failures, no matter which IP they came from.
2. After a few failures in a short time, the account stops even **checking** passwords for a while.
3. The lock ends by itself, so An is not stuck waiting for support.
4. Mallory cannot use the lock to keep An out for good, and An has another way in.
5. Ten guesses arriving at the same moment are all counted.

## The idea in plain words

A **phone's lock screen**: after five wrong PINs it says "try again in 15 minutes". It does not matter who is typing;
the phone counts. After the wait you get fresh tries. Typing the right PIN resets the counter.

| Phone | Account lockout |
| :-- | :-- |
| Wrong PIN counter | `failed_count` on the account's lockout row |
| "Try again in 15 minutes" | `locked_until = now + 15 min`, answered with `423 identity.account_locked` |
| During the wait the phone ignores the keypad | During the lock the server does not verify the password at all |
| The right PIN resets the counter | A successful sign-in deletes the lockout row |
| Face unlock still works | Google sign-in is not blocked by a password lockout |

## Step by step, with real messages

```mermaid
sequenceDiagram
    actor M as "Mallory (any IP)"
    participant ID as "Identity"
    participant DB as "sign_in_lockouts"

    loop "failures 1 to 4"
        M->>ID: "POST /v1/users/sign-in (wrong password)"
        ID->>DB: "failed_count + 1"
        ID-->>M: "401 identity.invalid_credentials"
    end
    M->>ID: "5th wrong password"
    ID->>DB: "failed_count = 5, locked_until = now + 15 min"
    ID-->>M: "423 identity.account_locked"
    M->>ID: "6th attempt (even the right password)"
    ID-->>M: "423, password not checked"
```

### Step 1: a wrong password

```http
POST /v1/users/sign-in HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"email":"an.nguyen@example.com","password":"123456"}
```

```http
HTTP/1.1 401 Unauthorized
Content-Type: application/json

{"code":"identity.invalid_credentials","message":"Email or password is incorrect."}
```

The server records the failure on An's lockout row (creating it on the first failure) and writes an audit row:

```text
sign_in_lockouts:  user_id=an-123  failed_count=1  window_started_at=10:00:00  locked_until=null
audit_entries:     sign_in_failed  method=password  user_id=an-123  reason=identity.invalid_credentials
```

### Step 2: the fifth failure locks

```http
HTTP/1.1 423 Locked
Content-Type: application/json

{"code":"identity.account_locked","message":"Too many failed attempts. This account is locked for 15 minutes. Try again later, or sign in with Google."}
```

```text
sign_in_lockouts:  failed_count=5  window_started_at=10:00:00  locked_until=10:19:00
audit_entries:     sign_in_failed … ; account_locked  method=password  user_id=an-123
```

| Field | Why |
| :-- | :-- |
| `failed_count` | The consecutive failures in this window |
| `window_started_at` | Failures older than 15 minutes from here no longer count |
| `locked_until` | While it is in the future, attempts are refused without a hash check |
| `account_locked` audit row | Answers "when was this account locked?" later |

### Step 3: during the lock, the password is not checked

Every attempt gets 423 immediately, even with the right password. That matters: if the server still checked and
answered differently for the right password, the lock would not stop guessing at all.

### Step 4: after the lock, and after a success

When `locked_until` has passed, the next failure starts a fresh count at 1. A correct password deletes the row, because
the rule is about **consecutive** failures.

## Worked example

HiveSpace's rules are threshold 5, window 15 minutes, lock 15 minutes
([LockoutPolicy.cs](../../../services/identity/src/Identity.Domain/SignIn/LockoutPolicy.cs)). One account, times in UTC:

| Time | Event | `failed_count` | `window_started_at` | `locked_until` | Answer |
| :-- | :-- | :-- | :-- | :-- | :-- |
| 10:00 | wrong | 1 | 10:00 | — | 401 |
| 10:02 | wrong | 2 | 10:00 | — | 401 |
| 10:16 | wrong (window 10:00–10:15 has passed) | 1 | 10:16 | — | 401 |
| 10:17, 10:18, 10:18:30 | wrong ×3 | 4 | 10:16 | — | 401 |
| 10:19 | wrong | 5 | 10:16 | 10:34 | **423** |
| 10:25 | right password | 5 | 10:16 | 10:34 | 423, not checked |
| 10:35 | wrong (lock ended) | 1 | 10:35 | — | 401 |
| 10:36 | right password | row deleted | | | 200 |

Ten wrong passwords arriving **at the same moment** (the parallel case):

| Round | What happens |
| :-- | :-- |
| 1 | All ten read `failed_count = 0` (no row) and try to save. One wins (count 1); nine get a conflict. |
| 2 | Nine reread `failed_count = 1` and try again. One wins (count 2). |
| … | Each round, one more failure is counted. |
| 5 | The fifth commit sets `locked_until`. |
| 6 | The remaining five reread, see a locked account, and change nothing. They return 423. |

So the loop needs at most **threshold + 1 = 6** rounds. The first design said 3 and the parallel test returned a 500;
the fix sized the retry by this argument.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "Lockout stops all password attacks." | It stops many guesses on **one** account. Password spraying (one guess on many accounts) never trips it; that needs rate limits and other signals. |
| "Lock until an admin unlocks it." | That hands every attacker a way to lock any user out. Prefer short automatic locks. |
| "Keep checking the password during the lock, just refuse the sign-in." | Then a different answer or timing for the right password tells the guesser they found it. |
| "Store the counter on the user row." | Then failures contend with profile saves, and a counter on the credential would move its timestamps (in HiveSpace the password stamp). |
| "Count failures in memory." | Wrong with several instances or after a restart; the count must live with the account. |

## Try it yourself

1. Register a test user in the running AppHost, then sign in with a wrong password five times. Query
   `select * from sign_in_lockouts` and `select type, method, reason from audit_entries order by occurred_at` in
   identitydb.
2. Try the right password and read the response code. Then sign in with Google for the same email (FEAT-004) and see
   that it works.
3. Read [SignInLockout.cs](../../../services/identity/src/Identity.Domain/SignIn/SignInLockout.cs) and predict what
   `RecordFailure` returns on the fifth call.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | How it works | Use when | Avoid when |
| :-- | :-- | :-- | :-- |
| Hard lockout (temporary) | N failures → locked for T minutes | Consumer apps with another way in (social login, code) | The account has no alternative and lockout DoS is likely |
| Hard lockout (until unlock) | Locked until support or an email link | High-value accounts with strong recovery | Anyone can trigger it at scale |
| Progressive delay (throttling) | Each failure doubles the wait before the next attempt | You want to slow, not stop (NIST SP 800-63B's preference) | You need a simple, explainable rule |
| CAPTCHA after N failures | Ask for proof of humanity instead of locking | Bots are the main threat | Accessibility and friction matter |
| Risk-based | Lock or challenge only for unusual devices or locations | You have device fingerprints and risk scoring | Small projects without that data |

## Security and pitfalls

- **Lockout as denial of service.** Keep the duration short, unlock automatically, keep other sign-in methods open
  (HiveSpace D-2: Google is not blocked), and alert the owner.
- **Account enumeration.** "Locked" reveals that the account exists. Accept it only if other endpoints already reveal
  existence (HiveSpace D-7), or lock unknown emails the same way ([user-enumeration](user-enumeration.md)).
- **Checking the password while locked.** The lock must short-circuit before verification.
- **Lost updates under concurrency.** Use optimistic concurrency with a bounded retry, or an atomic `UPDATE … SET
  count = count + 1 RETURNING`, so parallel failures all count.
- **Counting the wrong things.** Every path that verifies a secret should count: sign-in, change password (wrong current
  password), code sign-in (wrong code).
- **Forgetting to reset.** Only a success should clear the count; a lock that has ended starts a new window.

## Compared with neighbours

| | Account lockout | Rate limiting |
| :-- | :-- | :-- |
| Key | The account | The client (IP, user, key) |
| Stops | Many guesses on one account from anywhere | One client trying many accounts; overload |
| Lives in | The identity service (needs the account) | The gateway / edge |
| Abuse risk | Locking the owner out | Throttling users who share an IP |

## Applied in HiveSpace

**FEAT-005.** Lockout lives in its own table `sign_in_lockouts` (`user_id`, `failed_count`, `window_started_at`,
`locked_until`, with `xmin` as the concurrency token), not on `users` or `credentials` (D-3): the credential's
`updated_at` is the password stamp and must not move on a failure. The rules are in
[SignInLockout.cs](../../../services/identity/src/Identity.Domain/SignIn/SignInLockout.cs). `SignInHandler` refuses a locked
account before verifying, still runs the dummy hash for unknown emails, and counts failures through `LockoutRecorder`,
which retries up to `Threshold + 1` times on a conflict
([LockoutRecorder.cs](../../../services/identity/src/Identity.Application/Features/Lockout/LockoutRecorder.cs)). Every
outcome writes an audit row. A locked account answers `423 identity.account_locked` (D-7); Google sign-in is not blocked
(D-2). Change password joins the same lockout: a wrong current password counts, a correct one clears it.

**FEAT-006.** A wrong emailed code counts on the same lockout, in the **same** save as the challenge's own counter,
through the new `StageFailureAsync`/`StageSuccessAsync` methods (D-5). A locked account still receives a code (so the
request does not reveal the lock), but the code is not compared on submit (FR-AUTH-035).

## Interview questions

1. **What is the difference between account lockout and rate limiting?**
   <details><summary>Answer</summary>

   Lockout counts failures **per account** and stops guessing one account from many IPs. Rate limiting counts requests
   **per client** and stops one client trying many accounts, and protects capacity. They live in different places (the
   identity service vs the gateway) and you want both.
   </details>

2. **How do you prevent lockout from becoming a denial-of-service tool?**
   <details><summary>Answer</summary>

   Short, automatic locks (15 minutes, not "call support"); count only consecutive failures; keep other ways in open
   (social login, emailed code); progressive delays instead of hard locks; notify the owner; and rate-limit the attacker
   so they cannot lock thousands of accounts cheaply.
   </details>

3. **Ten wrong passwords arrive in parallel. How do you count them all?**
   <details><summary>Answer</summary>

   Either an atomic update (`UPDATE … SET failed_count = failed_count + 1 … RETURNING`) or optimistic concurrency with a
   version column and a retry loop. HiveSpace uses Postgres `xmin`: each round one save wins, the rest reread and
   reapply. After the threshold the account is locked and later failures change nothing, so `threshold + 1` rounds
   always finish.
   </details>

4. **Why not hold a row lock across the password check?**
   <details><summary>Answer</summary>

   Argon2id takes tens of milliseconds and lots of memory. A row lock held for that time serialises every attempt on
   the account and holds a pooled database connection; under attack that can exhaust the pool. Keep the transaction
   short and retry on conflict instead.
   </details>

5. **Does NIST recommend account lockout?**
   <details><summary>Answer</summary>

   NIST SP 800-63B (§5.2.2) requires the verifier to **limit consecutive failed attempts** (no more than 100) and
   suggests techniques such as CAPTCHAs, increasing delays and risk-based checks, preferring them to permanent locks
   that enable denial of service. HiveSpace's 5-in-15-minutes with a 15-minute automatic unlock is stricter than the
   ceiling and avoids permanent locks.
   </details>

## References

- [OWASP Authentication Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html) —
  account lockout, its DoS risk and alternatives.
- [NIST SP 800-63B §5.2.2](https://pages.nist.gov/800-63-3/SP800-63B.html#throttle) — rate limiting (throttling) of
  failed authentication attempts.
- [OWASP Credential Stuffing Prevention Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Credential_Stuffing_Prevention_Cheat_Sheet.html)
  — why lockout does not stop spraying.
- [Npgsql EF Core: concurrency tokens](https://www.npgsql.org/efcore/modeling/concurrency.html) — using `xmin` as a row
  version.
- [RFC 4918 §11.3](https://www.rfc-editor.org/rfc/rfc4918#section-11.3) — the 423 Locked status.
