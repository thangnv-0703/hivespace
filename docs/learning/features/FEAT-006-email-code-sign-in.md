# FEAT-006 — Sign in with an email code: what I learned

> Built: 2026-11-24 (PR #11, commit `d0498aa`) · Status: accepted ·
> Design: [technical-design](../../features/FEAT-006-email-code-sign-in/technical-design.md) ·
> Acceptance: [acceptance-report](../../features/FEAT-006-email-code-sign-in/acceptance-report.md) ·
> Decisions: [ADR-0002](../../adr/0002-event-bus-abstraction-outbox-inbox.md), [ADR-0008](../../adr/0008-oidc-identity-and-bff-gateway.md)

New to the words used here (one-time code, CSPRNG, constant-time compare, enumeration)? Read Part 1 of
[one-time codes](../concepts/one-time-codes.md), [user enumeration](../concepts/user-enumeration.md),
[account lockout](../concepts/account-lockout.md) and [rate limiting](../concepts/rate-limiting.md) first. This feature reuses the lockout, audit and rate limits of
[FEAT-005](FEAT-005-account-hardening.md) and the exact `pwd_at` rule of [FEAT-004](FEAT-004-google-sign-in.md).

## 1. The 60-second pitch

- **Situation:** some buyers forget their password or never set one. A one-time code sent by email signs them in
  without a password, on the storefront and (through the shared Identity sign-in page) on the seller centre.
- **Task:** request a 6-digit code, receive it by email, type it, be signed in. The constraints made it a security
  exercise: **the response must never reveal whether an email has an account**, a code lives 5 minutes, five wrong
  codes end it, one request per address per 60 seconds, and wrong codes must count toward the account lockout.
- **Action:**
  1. A **challenge exists for every well-formed address**, known or not. For an unknown address the code is generated
     and hashed but never sent, so every later answer is identical *by construction*, not by special cases.
  2. Only **hashes** are stored: the code as SHA-256 salted with the challenge id (compared in constant time), and the
     email as SHA-256 so the 60-second rule works even for addresses that have no account.
  3. The code reaches the user through the **transactional outbox**: Identity writes `SignInCodeRequested`, Notification
     renders and sends the email.
  4. A wrong code changes the **challenge** and the **account lockout** in one save, with optimistic concurrency on
     both, so parallel guesses are all counted.
- **Result:** 19 acceptance criteria; 420 .NET tests, 90 Gherkin scenarios, and a system test that reads the real email
  from Mailpit and signs in with it. Six parallel correct submissions give exactly one 200.

## 2. Concepts used

| Concept | Role in this feature | Note |
| :-- | :-- | :-- |
| One-time codes (email OTP) | 6 digits, 5-minute lifetime, single use, five tries, a new code ends the old ones | [one-time-codes](../concepts/one-time-codes.md) |
| Secure random numbers | `RandomNumberGenerator.GetInt32(0, 1_000_000)`, zero-padded | [secure-random-tokens](../concepts/secure-random-tokens.md) |
| Hashing secrets at rest | SHA-256 over challenge id + code; why not Argon2 here | [one-time-codes](../concepts/one-time-codes.md), [password-hashing](../concepts/password-hashing.md) |
| Constant-time comparison | `CryptographicOperations.FixedTimeEquals` | [one-time-codes](../concepts/one-time-codes.md) |
| User enumeration resistance | Same 201 for any address; challenges for unknown addresses behave like real ones | [user-enumeration](../concepts/user-enumeration.md) |
| Rate limiting, two layers | 60 s per address in Identity; 10 per minute per IP at the gateway; `Retry-After` | [rate-limiting](../concepts/rate-limiting.md) |
| Account lockout | Wrong codes count on the account; a locked account's code is not even compared | [account-lockout](../concepts/account-lockout.md) |
| Optimistic concurrency | `xmin` on challenges and lockouts; a bounded retry loop; one open challenge per address (partial unique index) | [concurrency-control](../concepts/concurrency-control.md) |
| Transactional outbox | The code travels in `SignInCodeRequested`, committed with the challenge | [outbox-pattern](../concepts/outbox-pattern.md) |
| Idempotent consumer | One email per event even on redelivery | [idempotent-consumer](../concepts/idempotent-consumer.md) |
| Data minimisation | No plain email stored for a challenge; rows purged a day after expiry; audit without code or email | [data-minimisation](../concepts/data-minimisation.md) |
| OIDC `amr` | The session says `amr=otp` (RFC 8176), so "recent Google sign-in" keeps its meaning | [oidc](../concepts/oidc.md) |
| Audit logging | `sign_in_succeeded`/`sign_in_failed` with method `code` | [audit-logging](../concepts/audit-logging.md) |

## 3. How it works in HiveSpace

### 3.1 Flow

```mermaid
sequenceDiagram
    actor U as "Browser"
    participant GW as "Gateway"
    participant ID as "Identity"
    participant DB as "identitydb"
    participant NT as "Notification (outbox → bus)"

    U->>GW: "POST /v1/users/sign-in/code-challenges {email}"
    GW->>GW: "auth limiter: 10 per minute per IP"
    GW->>ID: "relay"
    ID->>DB: "newest challenge for sha256(email)"
    alt "less than 60 s ago"
        ID-->>U: "429 identity.sign_in_code_too_soon + Retry-After"
    else "allowed"
        ID->>DB: "one tx: end open challenges, insert challenge (code hash), outbox row only if the account exists"
        ID-->>U: "201 {challengeId, expiresAt, resendAvailableAt} (same for any address)"
        ID-)NT: "SignInCodeRequested: email with the code"
    end
    U->>GW: "POST /v1/users/sign-in/code {challengeId, code, returnUrl}"
    GW->>ID: "relay"
    ID->>DB: "challenge by id; lockout row"
    alt "ended / expired / locked"
        ID-->>U: "401 challenge_ended / 401 code_expired / 423 account_locked (code not compared)"
    else "wrong code"
        ID->>DB: "one tx: challenge failed_count + 1, account lockout + 1, audit"
        ID-->>U: "401 code_invalid (or ended at the 5th, or 423 when the account locks)"
    else "correct"
        ID->>DB: "one tx: challenge used, email verified, lockout cleared, audit"
        ID-->>U: "200 {redirectUrl} + hs.idp (amr=otp, pwd_at if a password exists)"
    end
```

After the 200 the browser follows `redirectUrl` through `/connect/authorize` and the BFF callback, exactly as after a
password sign-in, so the tokens are the same.

### 3.2 Walkthrough

1. **Request: validate, then the per-address rule.** A malformed email is a 400. Otherwise the handler hashes the
   normalised email and looks up the newest challenge for that hash; if it is less than 60 s old, it answers
   `TooSoon` with the seconds left, and nothing is written
   ([RequestSignInCodeHandler.cs:44](../../../services/identity/src/Identity.Application/Features/CodeSignIn/RequestSignInCodeHandler.cs#L44)).
   This works for addresses with no account too, which is the point of hashing instead of looking up the user.
2. **`Retry-After` through an exception.** The endpoint throws `ApiException(identity.sign_in_code_too_soon)` with
   `RetryAfterSeconds` ([UsersEndpoints.cs:74](../../../services/identity/src/Identity.Api/Endpoints/UsersEndpoints.cs#L74)).
   The exception handler clears response headers before the responder runs, so the header can only be added in the
   shared responder; that is why `libs/` gained the property
   ([ApiException.cs:23](../../../libs/dotnet/HiveSpace.BuildingBlocks.Errors/ApiException.cs#L23)).
3. **A second read closes a race.** Between the "newest" read and the write, a parallel request may have committed.
   The handler applies the 60 s rule again to the open challenges it is about to supersede
   ([RequestSignInCodeHandler.cs:61](../../../services/identity/src/Identity.Application/Features/CodeSignIn/RequestSignInCodeHandler.cs#L61)),
   and a **partial unique index** (one open challenge per `email_hash`) makes the database the last referee: the loser
   gets `SignInChallengeConflictException`, mapped to "too soon".
4. **Same work for any address.** Every open challenge is superseded, a code is always generated and hashed, and a
   challenge is stored with `UserId = null` for an unknown address. Only the outbox row depends on the account existing
   ([RequestSignInCodeHandler.cs:74](../../../services/identity/src/Identity.Application/Features/CodeSignIn/RequestSignInCodeHandler.cs#L74)).
   A locked account still gets a code (D-4): refusing it would make this endpoint a lock oracle.
5. **The generator.** A CSPRNG number in `[0, 1 000 000)` formatted with `D6`; the hash is SHA-256 over the 16 bytes of
   the challenge id followed by the code; the compare is `FixedTimeEquals`
   ([SignInCodeGenerator.cs:29](../../../services/identity/src/Identity.Infrastructure/Security/SignInCodeGenerator.cs#L29)).
   The id is the salt, so the same code in two challenges has different hashes.
6. **The email.** Notification maps `SignInCodeRequested` to the `sign_in_code` template; the context shows the code,
   the minutes left and the expiry time in Vietnam time, with no link
   ([service.py:89](../../../services/notification/src/notification/features/emails/service.py#L89)).
7. **The SPA keeps the challenge, not the code.** `challengeId`, email, expiry and resend times live in
   `sessionStorage` so the code page survives a reload
   ([codeChallenge.ts](../../../web/apps/storefront/src/features/auth/codeChallenge.ts)).
8. **Submit: the order of checks.** Six ASCII digits or 400 (not counted) → challenge missing or ended → expired (not
   counted) → account locked, **before** comparing the code (FR-AUTH-035) → compare
   ([SignInWithCodeHandler.cs:54](../../../services/identity/src/Identity.Application/Features/CodeSignIn/SignInWithCodeHandler.cs#L54)).
9. **A challenge without an account never matches.** `matches` also requires `UserId` to be set, so even a lucky guess
   on an unknown address's challenge is "wrong", and the challenge ends after five tries just like a real one
   ([SignInWithCodeHandler.cs:79](../../../services/identity/src/Identity.Application/Features/CodeSignIn/SignInWithCodeHandler.cs#L79)).
10. **A wrong code counts twice, in one save.** The challenge's count goes up (the fifth ends it), and for a real
    account `LockoutRecorder.StageFailureAsync` stages the account failure without saving; one `SaveChangesAsync`
    commits both ([SignInWithCodeHandler.cs:82](../../../services/identity/src/Identity.Application/Features/CodeSignIn/SignInWithCodeHandler.cs#L82)).
    The answer is 423 if the account just locked, else "ended" or "invalid".
11. **Bounded retries.** On a concurrency conflict (a parallel guess or success committed first), the whole attempt is
    redone on fresh reads, up to `Threshold + MaxWrongCodes + 1` = 11 times: each conflict means a bounded counter moved
    ([SignInWithCodeHandler.cs:31](../../../services/identity/src/Identity.Application/Features/CodeSignIn/SignInWithCodeHandler.cs#L31)).
12. **Success.** The challenge is marked used, an unverified email becomes verified (the code proved the mailbox), the
    lockout row is removed and `sign_in_succeeded` is staged, all in one save
    ([SignInWithCodeHandler.cs:100](../../../services/identity/src/Identity.Application/Features/CodeSignIn/SignInWithCodeHandler.cs#L100)).
    Two correct submissions race on the challenge's `xmin`: one commits, the other rereads, finds it ended, and gets 401.
13. **The session.** The endpoint signs in `hs.idp` with `amr=otp`, `auth_time=now` and the credential's `pwd_at` when
    the account has a password, because FEAT-004's exact stamp rule would otherwise refuse the cookie at authorize
    ([UsersEndpoints.cs:87](../../../services/identity/src/Identity.Api/Endpoints/UsersEndpoints.cs#L87)).
14. **Cleanup.** `SignInChallengeSweeper` deletes challenges a day after they expire
    ([SignInChallengeSweeper.cs](../../../services/identity/src/Identity.Infrastructure/Persistence/SignInChallengeSweeper.cs)).

## 4. Decisions and trade-offs

| Decision | Alternatives considered | Why this one | Cost accepted | Source |
| :-- | :-- | :-- | :-- | :-- |
| A real challenge for every well-formed address; the code is sent only to accounts | A fake, unstored `challengeId` for unknown addresses | Every later answer is identical by construction | Rows for addresses that are not customers (hashed, purged after a day) | D-1 |
| `POST code-challenges` and `POST code` under `/v1/users/sign-in/` | The challenge id in the URL path | The gateway's `auth` route and limit cover them unchanged; the id is a bearer secret, kept out of URLs and access logs | — | D-2 |
| Email stored only as SHA-256; purge a day after expiry | HMAC with a secret key; an in-memory cache | Per-address memory without keeping the address; correct with several replicas | A plain hash of an email is guessable (bounded by one-day retention) | D-3 |
| A locked account still gets a code; only the submit is refused | Refuse the request | The request endpoint must not reveal the lock | The owner may type a code and see "locked" | D-4 |
| Challenge and lockout in one save; recorder gains `Stage…` methods | Save the challenge, then call `RecordFailureAsync` | Two saves could count one and lose the other | Callers own the retry | D-5 |
| "Email unavailable" is not detected at request time | A synchronous health probe of Notification | Identity hands off to the outbox (ADR-0002); probing would couple them | The page always offers resend and the other methods | D-6 |
| SHA-256 salted with the challenge id, not Argon2 | Argon2id per code | The code is guarded by lifetime, tries, lockout and the limit; a slow hash adds latency, not safety | The hash alone is brute-forceable offline (10⁶ candidates) | D-7 |
| Session has `amr=otp` and the real `pwd_at` | No `amr`; no stamp | Exact stamp rule; keeps "Google re-auth" meaning Google | — | D-8 |
| Per-address rule in Identity, per-IP limit in the gateway | One layer | As FEAT-005 D-1: different keys, different stores | Two places to reason about | D-9 |

## 5. What went wrong / gotchas

1. **The same-address race needed two guards.** A parallel request committing between the "newest" read and the
   supersede would have been superseded, and **both** requests would have sent a code. Fix: apply the 60 s rule to the
   open challenges read before superseding them, on top of the partial unique index (commit body of `d0498aa`, T5).
2. **A FEAT-005 test used `'code'` as its example of an invalid audit method.** FEAT-006 makes `code` legal, so that
   migration test switched its example to `'sms'` (same intent). Lesson: example values in negative tests can collide
   with the future.
3. **The fifth wrong code differs for real and unknown addresses.** For a real account with no prior failures, the
   fifth wrong code also locks the account, so it answers 423 instead of 401 "ended". The acceptance audit noted this
   (O-1): it is FEAT-005's accepted "the lock reveals existence" trade-off, and AC-2's wording should say "up to the
   account's lock". The contract scenario for the fifth wrong code resets the account count with a password sign-in
   first.
4. **A test stack needed a password.** The system test could not start Postgres after the AppHost began reading
   `postgres-password` from user secrets; CI got a throwaway password in both workflows (commit body of `d0498aa`).
5. **"Email sending unavailable" is not knowable.** UC-029 2b expected the system to say so at request time, which an
   asynchronous outbox cannot know. The design proposed a requirement rewording instead of faking it (D-6).
6. **The "minutes left" in the email is computed at render time** with `max(1, ceil(seconds_left / 60))`, so an email
   delivered late, even after expiry, still says "1 minute" (an observation from the code, not a reported bug).
7. **Logs and the code.** The system test checks for the code only as a space-delimited token to avoid matching ports
   or timestamps; the strict check (code anywhere in captured logs) is in the API tests (O-2).

## 6. Interview questions

### Fundamentals

1. **How do you design "enter your email and we'll send a code" without revealing who has an account?**
   <details><summary>Answer</summary>

   Give the **same response** for every well-formed address (status, body shape, timing as far as possible), and make
   every **later** response the same too. The robust way is to create the same server-side state for unknown addresses
   (a challenge that expires and counts wrong tries) but never send its code. Special-casing ("if unknown, pretend")
   tends to leak through a different error later, a missing row, or timing.
   </details>

2. **Why hash a 6-digit code at all, and why is SHA-256 acceptable here when it is not for passwords?**
   <details><summary>Answer</summary>

   Hashing means a database leak does not hand out live codes. But a 6-digit code has only 10⁶ values, so **any** hash,
   even Argon2, is brute-forced offline quickly; the hash cannot be the main barrier. The real barriers are the 5-minute
   lifetime, single use, five tries per challenge, account lockout and rate limits. Passwords are different: they live
   for years and users reuse them, so a slow, memory-hard hash buys real time.
   </details>

3. **What is a constant-time comparison, and why use it?**
   <details><summary>Answer</summary>

   A normal equality check returns at the first differing byte, so response time leaks how many leading bytes matched.
   With enough measurements an attacker can recover a secret byte by byte. `FixedTimeEquals` always compares every byte.
   Comparing **hashes** already blunts this, but constant time is cheap and removes the question.
   </details>

4. **Why must one-time codes come from a CSPRNG?**
   <details><summary>Answer</summary>

   A general-purpose PRNG (`System.Random`, `Math.random`) is predictable from a few outputs or its seed, so an attacker
   who sees some codes (their own) could predict others. A cryptographically secure generator
   (`RandomNumberGenerator`) is designed so outputs reveal nothing about the next ones. `GetInt32(0, 1_000_000)` also
   avoids the modulo bias of `random % 1_000_000`.
   </details>

5. **What limits do you put on an OTP flow, and why each?**
   <details><summary>Answer</summary>

   Short **lifetime** (minutes): limits the window for guessing and for a leaked email. **Single use**: a seen code
   cannot be replayed. **Tries per code**: caps guesses per challenge. **Resend wait per address**: stops email bombing
   and fresh-challenge farming. **New code ends old ones**: only one valid code at a time. **Account lockout** and **IP
   rate limits**: cap guesses across challenges and across accounts. NIST SP 800-63B §5.2.2 requires rate limiting of
   failed attempts for these authenticators.
   </details>

6. **Why send the code through an outbox instead of calling the email service directly?**
   <details><summary>Answer</summary>

   The challenge row and "send this email" must both happen or neither. A direct call after the commit can be lost if
   the process crashes; a call before the commit can send a code for a challenge that was rolled back. Writing the event
   in the same transaction (outbox) and relaying it later gives at-least-once delivery, and the idempotent consumer
   makes it effectively once.
   </details>

### Applied (about this project)

1. **How does HiveSpace make the answers identical for unknown and real addresses?**
   <details><summary>Answer</summary>

   The request stores a real challenge for any well-formed address, with `UserId = null` when there is no account, and
   always generates and hashes a code; only the outbox row is skipped
   ([RequestSignInCodeHandler.cs:74](../../../services/identity/src/Identity.Application/Features/CodeSignIn/RequestSignInCodeHandler.cs#L74)).
   On submit, a challenge without a user never matches
   ([SignInWithCodeHandler.cs:79](../../../services/identity/src/Identity.Application/Features/CodeSignIn/SignInWithCodeHandler.cs#L79)),
   so it answers "invalid" four times and "ended" at the fifth, like a real one. The one difference is the account lock
   at the fifth wrong code, which FEAT-005 already accepted.
   </details>

2. **How does the 60-second rule work for an email that has no account?**
   <details><summary>Answer</summary>

   Challenges are keyed by `email_hash` (SHA-256 of the normalised email), not by user, so "newest challenge for this
   address" works for any address. No plain email is stored, and rows are deleted a day after expiry (D-3). An index on
   `(email_hash, created_at desc)` serves the lookup, and a partial unique index on open challenges stops two parallel
   requests from both issuing a code.
   </details>

3. **A wrong code must count on the challenge and on the account. How do you keep them consistent?**
   <details><summary>Answer</summary>

   Both changes are staged and committed in one `SaveChangesAsync`: `challenge.RecordWrongCode` plus
   `LockoutRecorder.StageFailureAsync`, which FEAT-006 added so a caller can own the save (D-5). Both rows have `xmin`
   concurrency tokens; on a conflict the handler redoes the whole attempt on fresh reads, at most 11 times
   ([SignInWithCodeHandler.cs:31](../../../services/identity/src/Identity.Application/Features/CodeSignIn/SignInWithCodeHandler.cs#L31)).
   </details>

4. **Why does a locked account still receive a code?**
   <details><summary>Answer</summary>

   If the request were refused for locked accounts, the request endpoint would answer differently for them, and anyone
   could probe which accounts are locked (and so exist). The submit is where the lock applies: the code is not even
   compared (FR-AUTH-035). The email also tells the owner that someone asked (D-4).
   </details>

5. **What does the session look like after a code sign-in, and why `amr=otp`?**
   <details><summary>Answer</summary>

   `hs.idp` gets the usual claims plus `auth_time=now`, `amr=otp` (RFC 8176's value for a one-time password) and
   `pwd_at` when the account has a password. `pwd_at` keeps FEAT-004's exact stamp rule happy; `amr=otp` keeps
   FEAT-005's "set a first password needs a recent **Google** sign-in" from being satisfied by any recent sign-in
   (D-8).
   </details>

6. **How does the 429 carry `Retry-After` when the endpoint throws?**
   <details><summary>Answer</summary>

   `UseExceptionHandler` clears response headers before the error responder runs, so a header set in the endpoint is
   lost. `ApiException` gained an optional `RetryAfterSeconds`, and the shared `ApiErrorResponder` writes the header
   when it is present (design §3.5). It is a cross-cutting error concern, so it lives in `libs/`.
   </details>

### Deep-dive and follow-ups

1. **How likely is an attacker to guess a code for one account? Work it out.**
   <details><summary>Answer</summary>

   One guess hits with probability 1/10⁶. The account lockout is the binding limit: five wrong codes in 15 minutes lock
   the account for 15 minutes, and a locked account's codes are not compared. So at most about **5 guesses per
   15 minutes = 20 per hour = 480 per day**.
   - Per day: 480 / 10⁶ ≈ **0.05 %**.
   - Over 30 days (14,400 guesses): 1 − e^(−0.0144) ≈ **1.4 %**.
   - Over a year (175,200 guesses): 1 − e^(−0.175) ≈ **16 %**.

   That is an upper bound for an attacker who never stops and an owner who ignores a flood of "your sign-in code"
   emails (every challenge sends one). It shows why lockout matters more than the hash, and what more would help: an
   alert on repeated requests, a longer lock after repeated locks, or a longer code.
   </details>

2. **Your request handler does slightly different work for unknown addresses. Is there a timing leak?**
   <details><summary>Answer</summary>

   For an unknown address there is no outbox insert, so the transaction is a little cheaper; that is a small, noisy
   difference compared with network jitter, and the gateway's per-IP limit caps how many samples an attacker gets. A
   stricter design would always write a row (a dummy outbox row that the relay drops) or pad responses to a fixed time.
   Worth naming as a residual, not as a hole.
   </details>

3. **Why not make the code longer, or alphanumeric?**
   <details><summary>Answer</summary>

   Usability: six digits are easy to read on a phone and type, and the limits already make guessing slow. Eight digits
   would cut the guess probability 100×; an alphanumeric code more, at the cost of typos and case confusion. A magic
   link avoids typing entirely but brings its own problems (email scanners clicking links, a different device than the
   one that asked).
   </details>

4. **An attacker controls the victim's mailbox. What does this feature give them?**
   <details><summary>Answer</summary>

   Full sign-in: email possession is the factor, by design, just like a password-reset link. That is why the flow
   verifies the email on success (FR-AUTH-036) and why sensitive actions still need more (FEAT-005's re-auth asks for
   Google, not just any recent sign-in). Email OTP is a convenience method, not a second factor on top of the password.
   </details>

5. **Why keep the challenge id out of the URL?**
   <details><summary>Answer</summary>

   The id plus a guess is what signs someone in, so it is a bearer secret for the five tries it has. URLs end up in
   access logs, browser history, `Referer` headers and analytics. Putting it in the JSON body of a POST keeps it out of
   all of those (D-2).
   </details>

## 7. Try it yourself

1. Run the AppHost, request a code for a registered email and for an unknown one, and compare the two 201 bodies. Then
   find both rows in `sign_in_code_challenges` and spot the only column that differs.
2. Request two codes within 60 seconds and read the 429's `Retry-After`; open Mailpit and count the emails.
3. Type five wrong codes for a real account with no earlier failures. Predict the fifth answer (401 or 423?) before
   you try, then check `sign_in_lockouts`.
4. Read NIST SP 800-63B §5.1.3 (out-of-band) and §5.2.2 (rate limiting) and list which of their rules HiveSpace meets.

## 8. References

- [NIST SP 800-63B](https://pages.nist.gov/800-63-3/SP800-63B.html) — §5.1.3 out-of-band authenticators, §5.2.2
  rate limiting, and the note that email is not an approved out-of-band channel for higher assurance levels.
- [OWASP Forgot Password Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Forgot_Password_Cheat_Sheet.html) —
  same-response and token rules that apply equally to emailed sign-in codes.
- [OWASP Authentication Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html) —
  authentication responses and user enumeration.
- [RFC 8176](https://www.rfc-editor.org/rfc/rfc8176) — the `otp` value of `amr`.
- [.NET `RandomNumberGenerator`](https://learn.microsoft.com/dotnet/api/system.security.cryptography.randomnumbergenerator)
  and [`CryptographicOperations.FixedTimeEquals`](https://learn.microsoft.com/dotnet/api/system.security.cryptography.cryptographicoperations.fixedtimeequals).
- [RFC 6585 §4](https://www.rfc-editor.org/rfc/rfc6585#section-4) — 429 and `Retry-After`.
