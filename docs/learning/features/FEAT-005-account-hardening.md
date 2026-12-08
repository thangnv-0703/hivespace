# FEAT-005 — Account hardening (lockout, set a password, rate limits, audit): what I learned

> Built: 2026-11-23 (PR #10, commit `63d7956`) · Status: accepted ·
> Design: [technical-design](../../features/FEAT-005-account-hardening/technical-design.md) ·
> Acceptance: [acceptance-report](../../features/FEAT-005-account-hardening/acceptance-report.md) ·
> Decisions: [ADR-0008](../../adr/0008-oidc-identity-and-bff-gateway.md)

New to the words used here (`auth_time`, `amr`, `max_age`, partition, fixed window)? Read Part 1 of [OIDC](../concepts/oidc.md)
and [BFF](../concepts/bff-pattern.md) first. This feature closes the gaps that [FEAT-001](FEAT-001-register-and-sign-in.md),
[FEAT-003](FEAT-003-change-password.md) and [FEAT-004](FEAT-004-google-sign-in.md) left open on purpose.

## 1. The 60-second pitch

- **Situation:** sign-in worked three ways (password, Google, change password), but nothing stopped someone from
  guessing passwords forever, nothing recorded who signed in, and a Google-only account had no way to get a password.
- **Task:** four security features in one slice: **account lockout** (5 wrong passwords in 15 minutes lock the account
  for 15 minutes), **gateway rate limits** (10 requests per minute on the auth endpoints), an **audit log** kept 90
  days, and **set a first password** after a recent Google sign-in. The hard parts were concurrency (ten parallel wrong
  passwords must all count) and proving "recent sign-in" with standard OIDC instead of inventing a mechanism.
- **Action:**
  1. Lockout is **per account, in Identity**; rate limits are **per IP or per user, in the gateway**. They stop
     different attacks: one account guessed from many IPs, and many accounts tried from one IP.
  2. The lockout row has **optimistic concurrency** (Postgres `xmin`); on a conflict the recorder rereads and
     reapplies, so every parallel failure is counted and exactly one "account locked" audit row is written.
  3. **Re-authentication** with OIDC's own tools: `hs.idp` and the tokens carry `auth_time` and `amr`;
     `/connect/authorize` honours `max_age`; the gateway's `/bff/login?reauth=true` sends `max_age=60`. Setting a first
     password requires `amr` to contain `google` and `auth_time` within 10 minutes.
  4. The client IP comes from `X-Forwarded-For` **only behind the trusted ingress**, and only its last hop, so a client
     cannot choose its own rate-limit bucket.
- **Result:** 19 acceptance criteria; 358 .NET tests, 77 Gherkin scenarios, E2E green. A mutation (threshold 5 → 6)
  turned the tests red, and a test fires ten parallel wrong passwords and finds a count of 5, no 500, and one lock row.

## 2. Concepts used

| Concept | Role in this feature | Note |
| :-- | :-- | :-- |
| Account lockout | 5 consecutive failures in a 15-minute window lock for 15 minutes; a locked account is refused before the hash check | [account-lockout](../concepts/account-lockout.md) |
| Rate limiting | Fixed window, 10 per minute, partitioned by IP (`auth`) or by user (`auth-user`), 429 with `Retry-After` | [rate-limiting](../concepts/rate-limiting.md) |
| Trusted proxies and `X-Forwarded-For` | `UseForwardedHeaders` only when configured, `ForwardLimit = 1` | [rate-limiting](../concepts/rate-limiting.md) |
| Optimistic concurrency | `xmin` concurrency token on `sign_in_lockouts`; reread and reapply on conflict | [concurrency-control](../concepts/concurrency-control.md) |
| Audit logging | `audit_entries` for sign-in succeeded/failed and account locked; 90-day sweeper | [audit-logging](../concepts/audit-logging.md) |
| Data minimisation | Audit rows store no email, IP or user agent; correlation id links to traces | [data-minimisation](../concepts/data-minimisation.md) |
| Step-up / re-authentication | `auth_time`, `amr`, `max_age`; a recent Google sign-in before setting a first password | [step-up-authentication](../concepts/step-up-authentication.md) |
| OIDC claims (`auth_time`, `amr`) | Carried from `hs.idp` into access and ID tokens, and through refresh | [oidc](../concepts/oidc.md) |
| User enumeration | Lockout reveals existence; accepted because registration already does | [user-enumeration](../concepts/user-enumeration.md) |
| Session revocation | Setting a first password revokes the other sessions like a change | [session-revocation](../concepts/session-revocation.md) |
| Background jobs | `AuditRetentionSweeper` (`PeriodicTimer` + `ExecuteDeleteAsync`), the outbox-cleanup pattern | [audit-logging](../concepts/audit-logging.md) |
| PUT sub-resource | `PUT /v1/me/password/initial` instead of an optional field on the change endpoint | [put-vs-patch](../concepts/put-vs-patch.md) |

## 3. How it works in HiveSpace

### 3.1 Flow

A wrong password, with lockout and rate limiting:

```mermaid
sequenceDiagram
    actor U as "Browser"
    participant GW as "Gateway"
    participant ID as "Identity"
    participant DB as "identitydb"

    U->>GW: "POST /v1/users/sign-in"
    GW->>GW: "auth limiter: partition ip:<client>, 10 per minute (429 + Retry-After when over)"
    GW->>ID: "relay"
    ID->>DB: "user by email; lockout row"
    alt "locked_until > now"
        ID->>DB: "audit sign_in_failed (reason account_locked)"
        ID-->>U: "423 identity.account_locked (password never checked)"
    else "wrong password"
        ID->>DB: "one tx: failed_count + 1 (xmin check), audit row; 5th → locked_until = now + 15 min"
        ID-->>U: "401 invalid_credentials, or 423 on the 5th"
    else "correct"
        ID->>DB: "one tx: delete lockout row, audit sign_in_succeeded"
        ID-->>U: "200 + hs.idp (auth_time, amr=pwd)"
    end
```

Setting a first password (UC-026 1a):

```mermaid
sequenceDiagram
    actor U as "Browser"
    participant GW as "Gateway"
    participant ID as "Identity"
    participant G as "Google"

    U->>GW: "PUT /v1/me/password/initial {newPassword}"
    GW->>ID: "bearer token (amr=google? auth_time?)"
    ID-->>U: "403 identity.reauthentication_required"
    U->>GW: "GET /bff/login?reauth=true&returnUrl=/profile/password"
    GW-->>U: "302 /connect/authorize?...&max_age=60"
    U->>ID: "authorize: now - auth_time > 60, clear hs.idp"
    ID-->>U: "302 /signin"
    U->>G: "Sign in with Google (FEAT-004)"
    U->>ID: "authorize again: fresh auth_time, amr=google"
    ID-->>GW: "code → tokens carrying auth_time and amr"
    U->>GW: "PUT /v1/me/password/initial (typed again)"
    GW->>ID: "relay"
    ID-->>U: "204 + hs.idp with pwd_at (credential, other sessions revoked, PasswordChanged)"
```

### 3.2 Walkthrough

1. **Rate limit first, at the edge.** `UseRateLimiter` runs after authentication, so the `auth-user` policy can key on
   the BFF session's `sub`; `auth` keys on the client IP. Both are fixed windows with no queue
   ([GatewayAuth.cs:148](../../../gateway/src/Gateway/Auth/GatewayAuth.cs#L148)). A rejection is the standard error
   envelope `common.rate_limited` with `Retry-After`; for Google's callback, a browser navigation, it is a redirect to
   `/signin?error=common.rate_limited` instead ([GatewayAuth.cs:161](../../../gateway/src/Gateway/Auth/GatewayAuth.cs#L161)).
2. **Which IP?** In Azure Container Apps the TCP peer is the ingress proxy, so every client would share one bucket.
   `UseForwardedHeaders` reads `X-Forwarded-For` only when `Gateway:TrustForwardedFor` is true, and `ForwardLimit = 1`
   takes just the last entry, the one the ingress appended
   ([GatewayAuth.cs:125](../../../gateway/src/Gateway/Auth/GatewayAuth.cs#L125)). Earlier entries are client-supplied
   and could be anything.
3. **Locked accounts are refused before the hash.** `SignInHandler` loads the lockout row and, when
   `locked_until > now`, writes one audit row and returns `423` without verifying the password (FR-AUTH-012)
   ([SignInHandler.cs:34](../../../services/identity/src/Identity.Application/Features/Registration/SignInHandler.cs#L34)).
4. **The dummy hash still runs.** For an unknown email or an account without a password, Argon2id verifies against a
   dummy hash, so timing does not reveal which case it was
   ([SignInHandler.cs:48](../../../services/identity/src/Identity.Application/Features/Registration/SignInHandler.cs#L48)).
5. **Counting a failure.** `SignInLockout.RecordFailure` restarts at 1 when the 15-minute window has passed or an
   earlier lock has ended; otherwise it adds one, and the fifth sets `LockedUntil = now + 15 min` and returns true
   ([SignInLockout.cs:27](../../../services/identity/src/Identity.Domain/SignIn/SignInLockout.cs#L27)). The numbers are in
   [LockoutPolicy.cs](../../../services/identity/src/Identity.Domain/SignIn/LockoutPolicy.cs).
6. **Parallel failures.** `LockoutRecorder` stages the failure and the audit rows and saves. On a
   `ConcurrencyConflictException` (another failure committed first, so `xmin` changed) it rereads and reapplies, up to
   `Threshold + 1` attempts
   ([LockoutRecorder.cs:21](../../../services/identity/src/Identity.Application/Features/Lockout/LockoutRecorder.cs#L21)).
   Each conflict means another failure was counted, and after five the account is locked and changes nothing more, so
   six attempts always end.
7. **Success clears the count.** A correct password removes the row and writes `sign_in_succeeded` in one save: the
   rule is "five **consecutive** failures"
   ([LockoutRecorder.cs:82](../../../services/identity/src/Identity.Application/Features/Lockout/LockoutRecorder.cs#L82)).
8. **Change password joins the same lockout.** A locked account is refused first, a wrong current password counts, and
   a correct one clears the count even if the new password breaks the policy
   ([ChangeMyPasswordHandler.cs:62](../../../services/identity/src/Identity.Application/Features/Password/ChangeMyPasswordHandler.cs#L62)).
9. **Google is not locked.** A password lockout does not block Google sign-in, and Google failures do not count (D-2).
   Otherwise anyone could lock an owner out of every way in by typing five wrong passwords.
10. **`auth_time` and `amr` everywhere.** `hs.idp` gets them at each interactive sign-in (`pwd`, `google`, later `otp`);
    `BuildPrincipal` copies them into access and ID tokens, and the refresh exchange copies them from the refresh
    principal, so a refresh never makes a session look "recent"
    ([ConnectEndpoints.cs:114](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs#L114)).
11. **`max_age` at authorize.** When the request has `max_age` and the cookie's `auth_time` is older (or missing), the
    cookie is treated as no session and the user goes to `/signin`
    ([ConnectEndpoints.cs:60](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs#L60)). The gateway sets
    `max_age=60` when `/bff/login?reauth=true` is used
    ([GatewayAuth.cs:94](../../../gateway/src/Gateway/Auth/GatewayAuth.cs#L94)).
12. **Set a first password.** `SetMyPasswordHandler`: no user → 401; a credential already exists → `409
    password_already_set`; `amr` without `google` or `auth_time` older than 10 minutes → `403
    reauthentication_required`; policy → 400; then one transaction creates the credential, revokes the other sessions and
    enqueues `PasswordChanged` ([SetMyPasswordHandler.cs:32](../../../services/identity/src/Identity.Application/Features/Password/SetMyPasswordHandler.cs#L32)).
    Two concurrent calls: the `credentials` primary key rejects the second insert, mapped to 409.
13. **Keep the browser signed in.** The endpoint reissues `hs.idp` with the new `pwd_at` and the same `auth_time`/`amr`
    ([MeEndpoints.cs:98](../../../services/identity/src/Identity.Api/Endpoints/MeEndpoints.cs#L98)); without it, FEAT-004's
    exact stamp rule would send the user to sign in again.
14. **Audit retention.** `AuditRetentionSweeper` deletes rows older than 90 days on start and every 6 hours with one
    `ExecuteDeleteAsync` ([AuditRetentionSweeper.cs:39](../../../services/identity/src/Identity.Infrastructure/Persistence/AuditRetentionSweeper.cs#L39)).

**Where the code differs from the design.** The design said the recorder retries 3 times; with ten parallel failures
that returned a 500, so the code uses `Threshold + 1` (tasks.md T3 note). The design put the new ports in a shared
`Abstractions/Ports.cs`; the code follows the project rule of one port per file
([ILockoutStore.cs](../../../services/identity/src/Identity.Application/Abstractions/Persistence/ILockoutStore.cs),
[IAuditLog.cs](../../../services/identity/src/Identity.Application/Abstractions/Persistence/IAuditLog.cs)), which a `PortLayoutTests`
check enforces. Later, FEAT-006 split the recorder into `Stage…` methods so a code sign-in can commit the lockout with
its own changes.

## 4. Decisions and trade-offs

| Decision | Alternatives considered | Why this one | Cost accepted | Source |
| :-- | :-- | :-- | :-- | :-- |
| Lockout per account in Identity; rate limits per IP/user in the gateway | One mechanism for both; ASP.NET Core Identity's lockout | They stop different attacks; Identity did not adopt ASP.NET Core Identity's user store | Two places to configure | D-1 |
| Google sign-in ignores a password lockout | Lock every method | A lock must not become a denial of service on the owner | A guesser is not slowed on Google (Google has its own defences) | D-2 (confirmed) |
| Lockout in its own table with `xmin` | Columns on `users`; a row lock held across the Argon2 check | `credentials.updated_at` is the stamp and must not move; no contention with profile saves; no connection held for the hash time | Retry logic on conflict | D-3 |
| Audit rows without email or IP | Store them for investigations | NFR-LEG-001 lists the only personal data collected | Unknown-email failures are counted but not attributable | D-4 |
| Re-auth = Google within 10 min via `auth_time`/`amr`/`max_age` | Valid session only; a custom Google start endpoint | Standard OIDC claims; reuses authorize → `/signin` | The typed password is lost on the round trip | D-5 (confirmed) |
| `X-Forwarded-For` only behind a trusted proxy; callback limited per IP | Always trust the header | A client must not pick its own partition; the callback has no user yet | Config differs between local and Azure | D-6 |
| `423 identity.account_locked` instead of the generic 401 | Same 401 for every failure | The screen has a "locked" state; registration already reveals existence; 423 keeps the change-password page from treating it as signed out | Reveals that the account exists and is locked | D-7 (confirmed) |
| Set-password reuses `PasswordChanged/v1` | A new `PasswordSet` event | The same email is accurate | Consumers cannot tell set from change | D-8 |
| Limits configurable; only test stacks raise them | Hard-coded numbers | E2E and system tests sign in many users from 127.0.0.1 | A misconfigured deployment could raise them | D-9 |
| `PUT /v1/me/password/initial` | Optional `currentPassword` on `PUT /v1/me/password` | Different preconditions and errors; FEAT-003's contract unchanged | One more route | D-10 |

## 5. What went wrong / gotchas

1. **Three retries were not enough.**
   - Symptom: AC-4 (ten parallel wrong passwords) returned a 500.
   - Root cause: each conflict round lets only one writer win, so ten writers need up to ten rounds in the worst case,
     not three.
   - Fix: retry `Threshold + 1` times. After five failures commit the account is locked and further failures write
     nothing to the row, so six rounds always end (tasks.md T3 note).
   - Lesson: size a retry loop by the argument that it terminates, not by a round number.
2. **A test registered the same JSON schema twice.** The full integration run was red on AC-10 because
   `JsonSchema.FromText` of the same `$id` clashed in a shared registry; the T7 commit had been made red and was
   superseded by a fix (commit body of `63d7956`).
3. **The secret scanner and a test password.** A log-leak test used a literal password, which gitleaks flagged; it is
   now generated at runtime, and the old literal still in PR history was allowlisted. `password_already_set` (an error
   code) also needed an allowlist entry. Lesson: test secrets should be generated, not typed.
4. **Rate limits and test suites.** E2E and system tests sign in many users from one loopback IP, so the real limit of
   10 per minute would fail them. The limit is configurable, the default is the NFR, and only test stacks raise it
   (D-9), so the gateway tests still prove the real numbers.
5. **In-memory limiter, one replica.** The fixed-window counters live in the gateway's memory; with two replicas each
   would allow 10 per minute. Risk R-5 pins the gateway to one replica until a shared store exists.
6. **Flaky Docker.** Notification's integration tests failed once with a Docker client error and passed on re-run;
   recorded, not laundered.

## 6. Interview questions

### Fundamentals

1. **What is the difference between account lockout and rate limiting?**
   <details><summary>Answer</summary>

   **Lockout** counts failures **per account** and blocks that account for a while; it stops a guesser who targets one
   account from many IPs. **Rate limiting** counts requests **per client** (IP, user, API key) and rejects excess
   traffic; it stops one client from trying many accounts (credential stuffing, password spraying) and protects
   capacity. You usually want both, at different layers.
   </details>

2. **What is the risk of account lockout, and how do you reduce it?**
   <details><summary>Answer</summary>

   **Denial of service against the owner**: anyone who knows an email can lock it. Mitigations: a short, automatic
   unlock (here 15 minutes, not "contact support"); count only consecutive failures; keep other ways in (Google, a code)
   that the lock does not block; alert the owner. OWASP and NIST SP 800-63B both prefer throttling over permanent
   lockout.
   </details>

3. **Fixed window, sliding window, token bucket: what is the difference?**
   <details><summary>Answer</summary>

   **Fixed window** counts per clock window (10 per minute starting on the minute); simple, but allows a burst of up to
   2× at a window edge. **Sliding window** counts over the last N seconds (or a weighted mix of two windows); smoother,
   more state. **Token bucket** refills tokens at a steady rate up to a capacity; allows controlled bursts and is good
   for APIs. .NET's `System.Threading.RateLimiting` has all three plus a concurrency limiter.
   </details>

4. **Why is `X-Forwarded-For` dangerous to trust?**
   <details><summary>Answer</summary>

   Any client can send the header with any value. Each proxy **appends** the address it saw, so only the entries added
   by your own proxies are trustworthy, which means counting from the **right**. Trusting the leftmost entry, or
   trusting the header with no proxy in front, lets an attacker pick a new IP per request and escape every per-IP limit.
   Configure known proxies or a forward limit equal to the number of trusted hops.
   </details>

5. **What do `auth_time`, `amr` and `max_age` mean in OIDC?**
   <details><summary>Answer</summary>

   `auth_time` (ID-token claim): when the user last **authenticated interactively**, in Unix seconds. `amr`
   (Authentication Methods References, values registered by RFC 8176): **how** they authenticated, such as `pwd` or
   `otp`. `max_age` (authorize parameter): "if the last interactive sign-in is older than this many seconds, make the
   user sign in again". Together they let a client demand a **fresh** sign-in for a sensitive action.
   </details>

6. **What should an audit log record, and what should it not?**
   <details><summary>Answer</summary>

   It should answer who did what, when, and with what result: event type, user id, method, outcome or reason, time, a
   correlation id. It should not hold secrets (passwords, tokens) and should hold only the personal data you are allowed
   to keep, for a defined retention. It must be append-only for the application and protected from the people it
   audits. OWASP's Logging Cheat Sheet lists the events and the fields to avoid.
   </details>

### Applied (about this project)

1. **Ten wrong passwords arrive in parallel for one account. What happens?**
   <details><summary>Answer</summary>

   Each request reads the lockout row, increments in memory and saves. The row's `xmin` is the concurrency token, so
   only one save per round wins; the others get `ConcurrencyConflictException`, and `LockoutRecorder` rereads and
   reapplies, up to six attempts
   ([LockoutRecorder.cs:21](../../../services/identity/src/Identity.Application/Features/Lockout/LockoutRecorder.cs#L21)).
   The fifth committed failure locks the account and writes one `account_locked` row; the remaining requests then see a
   locked account. AC-4 asserts count 5, one lock row and no 500.
   </details>

2. **Why is the lockout in its own table and not a column on `credentials`?**
   <details><summary>Answer</summary>

   `credentials.updated_at` is the password stamp (FEAT-003): touching that row on a failure would move the stamp and
   sign everyone out. Columns on `users` would contend with profile saves. And FEAT-006 locks accounts that have **no**
   credential (code sign-in). A small table with an `xmin` token isolates all of that (D-3).
   </details>

3. **How does setting a first password prove the user is really there?**
   <details><summary>Answer</summary>

   It requires the bearer token's `amr` to contain `google` and its `auth_time` to be at most 10 minutes old
   ([SetMyPasswordHandler.cs:46](../../../services/identity/src/Identity.Application/Features/Password/SetMyPasswordHandler.cs#L46)).
   If not, the SPA sends the browser to `/bff/login?reauth=true`, the gateway adds `max_age=60`, Identity sees an old
   `auth_time` and clears `hs.idp`, and the user signs in with Google again. A stolen BFF cookie alone cannot add a
   password to someone's account.
   </details>

4. **How does the gateway find the client's IP in Azure but not get fooled locally?**
   <details><summary>Answer</summary>

   `UseForwardedHeaders` runs only when `Gateway:TrustForwardedFor` is true (set in the Azure deployment), with
   `ForwardLimit = 1`, so it takes only the last `X-Forwarded-For` entry, the one Container Apps ingress appended.
   Locally the flag is off and the TCP peer address is used
   ([GatewayAuth.cs:125](../../../gateway/src/Gateway/Auth/GatewayAuth.cs#L125)).
   </details>

5. **Why does a locked account get 423 instead of the usual 401?**
   <details><summary>Answer</summary>

   Two reasons (D-7, confirmed). The sign-in screen has a distinct "locked" state with advice (wait, or use Google), and
   the registration endpoint already reveals that an email exists, so the lock adds no new enumeration. And on the
   change-password page a 401 means "signed out", which would send the user to sign in instead of showing the lock.
   </details>

6. **What does the audit log store, and why not the IP?**
   <details><summary>Answer</summary>

   `audit_entries`: type (`sign_in_succeeded`, `sign_in_failed`, `account_locked`), method, user id when known, reason
   code, time and correlation id. No email, IP or user agent, because NFR-LEG-001 limits collected personal data (D-4).
   The correlation id joins a row to traces and gateway logs when an investigation needs more. Rows older than 90 days
   are deleted by `AuditRetentionSweeper`.
   </details>

### Deep-dive and follow-ups

1. **Your limiter is in memory. How would you run two gateway replicas?**
   <details><summary>Answer</summary>

   Move the counters to a shared store, typically Redis with an atomic `INCR` plus `EXPIRE` per window key (or a Lua
   script for a sliding window or token bucket). Alternatives: let the cloud ingress or an API gateway product enforce
   the limit, or use sticky sessions (fragile). Cost: one network round trip per limited request and a new dependency
   to operate. Until then risk R-5 keeps one replica.
   </details>

2. **An attacker sprays one common password across 10,000 accounts from a botnet. What stops them?**
   <details><summary>Answer</summary>

   Not the lockout (one failure per account) and not the per-IP limit (many IPs). What helps: a global or per-endpoint
   failure-rate alarm, breached-password checks at registration and change (NIST SP 800-63B), CAPTCHA or proof of work
   after anomalies, device or risk signals, and MFA. HiveSpace has the first layers only; this is an honest gap to name.
   </details>

3. **Why not hold a database row lock while you verify the password, instead of optimistic concurrency?**
   <details><summary>Answer</summary>

   Argon2id is deliberately slow (tens of milliseconds and a lot of memory). Holding a row lock and a pooled connection
   for that long serialises all attempts on that account and can exhaust the pool under attack. Optimistic concurrency
   keeps the transaction short and only retries on a real conflict (D-3).
   </details>

4. **Could a refresh make an old session look recent and bypass the re-auth check?**
   <details><summary>Answer</summary>

   No: `auth_time` is the time of the **interactive** sign-in. The refresh exchange copies `auth_time` and `amr` from
   the refresh-token principal instead of setting "now", and the password endpoints reissue `hs.idp` with the cookie's
   existing values. A session that is weeks old keeps its old `auth_time`, so it fails the 10-minute check.
   </details>

5. **Does the lockout leak whether an email is registered?**
   <details><summary>Answer</summary>

   Yes, after five attempts: a real account answers 423, an unknown one keeps answering 401. HiveSpace accepted this
   because registration already answers "email in use" (FR-AUTH-002), so the lock reveals nothing new (D-7). A service
   that hides existence everywhere would also have to lock (or pretend to lock) unknown emails.
   </details>

## 7. Try it yourself

1. Sign in with a wrong password five times, then query `sign_in_lockouts` and `audit_entries` for the user. Predict
   `failed_count`, `locked_until` and the number of `account_locked` rows first.
2. Send 11 `POST /v1/users/sign-in` requests within a minute through the gateway and read the 11th response's status,
   body and `Retry-After`. Then add an `X-Forwarded-For` header locally and explain why it changes nothing.
3. Change `LockoutPolicy.Threshold` to 6 and run the Identity unit tests; find the two that fail.
4. Call `/bff/login?reauth=true&returnUrl=/profile/password` while signed in and follow the redirects: find `max_age=60`
   on the authorize URL.

## 8. References

- [OWASP Authentication Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html) —
  account lockout, protecting against automated attacks, re-authentication.
- [NIST SP 800-63B](https://pages.nist.gov/800-63-3/SP800-63B.html) — §5.2.2 rate limiting (throttling) and the
  guidance against permanent lockout.
- [OpenID Connect Core 1.0](https://openid.net/specs/openid-connect-core-1_0.html) — §2 (`auth_time`, `amr` claims),
  §3.1.2.1 (`max_age`).
- [RFC 8176](https://www.rfc-editor.org/rfc/rfc8176) — registered `amr` values (`pwd`, `otp`, …).
- [RFC 6585 §4](https://www.rfc-editor.org/rfc/rfc6585#section-4) — 429 Too Many Requests and `Retry-After`;
  [RFC 4918 §11.3](https://www.rfc-editor.org/rfc/rfc4918#section-11.3) — 423 Locked.
- [ASP.NET Core rate limiting middleware](https://learn.microsoft.com/aspnet/core/performance/rate-limit) and
  [forwarded headers](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer).
- [OWASP Logging Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Logging_Cheat_Sheet.html) — what to log and
  what never to log.
