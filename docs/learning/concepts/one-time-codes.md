# One-time codes (email OTP)

> Related: [user-enumeration](user-enumeration.md) · [account-lockout](account-lockout.md) · [rate-limiting](rate-limiting.md) · [outbox-pattern](outbox-pattern.md) · [password-hashing](password-hashing.md)
> Applied in: [FEAT-006](../features/FEAT-006-email-code-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

A one-time code is a short random number the server sends to something only the user should have (an inbox, a phone),
which the user types back once, within a few minutes, to prove they have it.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **OTP (one-time password)** | A secret that works once. Email and SMS codes are OTPs; so are authenticator-app codes (TOTP). |
| **Challenge** | The server's record of one code request: who it is for, the code's hash, when it expires, how many wrong tries so far. |
| **CSPRNG** | Cryptographically secure pseudo-random number generator. Its outputs cannot be predicted from earlier ones (`RandomNumberGenerator` in .NET, `secrets` in Python). |
| **Hash** | A one-way fingerprint: easy to compute from the code, impossible to reverse. SHA-256 gives 32 bytes. |
| **Salt** | Extra data mixed into the hash so the same code gives different hashes in different places. |
| **Constant-time comparison** | Comparing two values in a way that takes the same time whether they differ at the first byte or the last, so timing reveals nothing. |
| **Brute force** | Trying every possible value. A 6-digit code has 1,000,000 values (000000 to 999999). |
| **Outbox** | A table where the service writes "send this message" in the same transaction as its data change ([outbox-pattern](outbox-pattern.md)). |

## The story: life without it

Dũng forgot his HiveSpace password. A developer adds "email me a code":

1. The code is `Random.Next(100000, 999999)`: a general-purpose generator, seeded from the clock.
2. It is stored as plain text in a `codes` table, valid for 24 hours, unlimited tries.
3. The endpoint answers "No account with this email" for unknown addresses.

What goes wrong:

- Mallory requests a code for her own account a few times, sees the codes, and predicts the generator's next outputs.
- A read-only database leak (a backup on a public bucket) hands out every live code.
- With unlimited tries, a script tries all 900,000 values in an afternoon.
- The "no account" message tells Mallory which emails are customers ([user-enumeration](user-enumeration.md)).
- A code requested twice gives two valid codes; an old one from yesterday still works.

What we want instead:

1. Unpredictable codes (CSPRNG), stored only as hashes.
2. A short lifetime (minutes), single use, a few tries per code.
3. Only one valid code at a time; asking again ends the old one.
4. A cap on how often a code can be requested for one address.
5. The same answer whether or not the email has an account.
6. Wrong codes slow the attacker across codes too (account lockout).

## The idea in plain words

A **cloakroom ticket at a theatre**. You hand in your coat and get a ticket with a random number. The attendant does not
keep a copy of the number in readable form, only a stamp that matches it. The ticket is valid tonight only, the
attendant lets you try three times if you mumble, and once you collect your coat the ticket is torn up.

| Cloakroom | One-time code |
| :-- | :-- |
| The random ticket number | The 6-digit code from a CSPRNG |
| The stamp that matches the ticket | The stored hash (salted with the challenge id) |
| Valid tonight only | 5-minute lifetime |
| Three tries if you mumble | Five wrong codes end the challenge |
| Tearing up the ticket | Marking the challenge `used` |
| "One ticket per coat" | A new code ends every open one for the address |

## Step by step, with real messages

```mermaid
sequenceDiagram
    actor D as "Dũng's browser"
    participant ID as "Identity"
    participant DB as "sign_in_code_challenges"
    participant N as "Notification"
    actor I as "Dũng's inbox"

    D->>ID: "POST /v1/users/sign-in/code-challenges {email}"
    ID->>DB: "end open challenges; insert {id, sha256(email), sha256(id‖code), expires +5 min}"
    ID->>N: "outbox → SignInCodeRequested {code, expiresAt}"
    ID-->>D: "201 {challengeId, expiresAt, resendAvailableAt}"
    N->>I: "Your HiveSpace sign-in code: 482915"
    D->>ID: "POST /v1/users/sign-in/code {challengeId, code: 482915}"
    ID->>DB: "hash and compare in constant time → mark used"
    ID-->>D: "200 {redirectUrl} + session cookie"
```

### Step 1: request a code

```http
POST /v1/users/sign-in/code-challenges HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"email":"an.nguyen@example.com"}
```

```http
HTTP/1.1 201 Created
Content-Type: application/json

{"challengeId":"01936f2a-7c4e-7b10-9d2a-3f5e8c1a0b42","expiresAt":"2026-11-24T03:05:00Z","resendAvailableAt":"2026-11-24T03:01:00Z"}
```

| Field | Why it is there |
| :-- | :-- |
| `challengeId` | Which challenge the code belongs to; also the salt of the code hash. A bearer secret for its five tries, so it travels in bodies, not URLs |
| `expiresAt` | The page shows a countdown; the server refuses after it |
| `resendAvailableAt` | The page disables "send again" until then (60 s) |

The same 201 shape comes back for **any** well-formed email, with or without an account.

### Step 2: what the server stores

```text
id           01936f2a-7c4e-7b10-9d2a-3f5e8c1a0b42
email_hash   a24f780c23944c839eca59bb98ac5b6de324be2ca42bb4ea83f9e0c9b9f4476c   (sha256 of the normalised email)
user_id      an-123 (null for an unknown address)
code_hash    d92c18e105ca0bd34e9d8742faafada85d288453f69d7d2abda891cab0ab817f   (sha256 of id bytes ‖ "482915")
failed_count 0
created_at   2026-11-24T03:00:00Z
expires_at   2026-11-24T03:05:00Z
ended_at     null
```

No plain code and no plain email. The code itself travels only inside the outbox event to Notification.

### Step 3: the email

```text
Subject: Your HiveSpace sign-in code

Hello An,

Your HiveSpace sign-in code is:

    482915

It is valid for 5 minutes (until 10:05 24/11/2026, Vietnam time).

If you did not ask for this code, ignore this email. Nobody can sign in without the code.
```

### Step 4: submit the code

```http
POST /v1/users/sign-in/code HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"challengeId":"01936f2a-7c4e-7b10-9d2a-3f5e8c1a0b42","code":"482915","returnUrl":"/connect/authorize?client_id=hivespace-storefront&..."}
```

| Check, in order | Answer if it fails | Counted as a wrong try? |
| :-- | :-- | :-- |
| Exactly six ASCII digits | 400 `common.validation_failed` | No |
| Challenge exists and is open | 401 `identity.sign_in_challenge_ended` | No |
| Not expired | 401 `identity.sign_in_code_expired` | No |
| Account not locked | 423 `identity.account_locked`, code **not compared** | No |
| Hash matches (constant time) | 401 `identity.sign_in_code_invalid` (ended at the 5th) | Yes, on the challenge and on the account |

```http
HTTP/1.1 200 OK
Set-Cookie: hs.idp=CfDJ8-FAKE; path=/; httponly; samesite=lax
Content-Type: application/json

{"redirectUrl":"/connect/authorize?client_id=hivespace-storefront&..."}
```

The challenge is marked `used`; a second submission of the same code gets "ended".

## Worked example

**The salt makes the same code hash differently.** The code `482915` in two challenges (values computed with Python's
`hashlib.sha256(uuid.bytes + code)`, the same bytes .NET hashes with `TryWriteBytes(bigEndian: true)`):

| Challenge id | `sha256(id ‖ "482915")` |
| :-- | :-- |
| `01936f2a-7c4e-7b10-9d2a-3f5e8c1a0b42` | `d92c18e105ca0bd34e9d8742faafada85d288453f69d7d2abda891cab0ab817f` |
| `01936f2a-9e01-7c33-8a10-6b2d4e9f7c15` | `2e51bf5581ee917e03fe5083a34d43c3ae9ae34bace3e24c7731b396062e192f` |

**Brute force with HiveSpace's limits.** One guess succeeds with probability 1 / 1,000,000. Per challenge: five tries →
5 / 1,000,000 = 0.0005 %. The account lockout (five wrong codes in 15 minutes → 15-minute lock, codes not compared while
locked) caps one account at about 20 guesses per hour:

| Period | Guesses (max) | Chance of at least one hit, 1 − (1 − 10⁻⁶)ⁿ |
| :-- | :-- | :-- |
| One challenge | 5 | 0.0005 % |
| One day | 480 | 0.048 % |
| 30 days | 14,400 | 1.43 % |
| One year | 175,200 | 16.1 % |

That is for an attacker who never stops, against an owner who ignores hundreds of "your sign-in code" emails. It shows
that the **limits**, not the hash, carry the security, and what a long campaign could still do (an alert on repeated
requests would help).

**Why the hash is not the barrier.** Someone who steals a `code_hash` and its `id` can try all 1,000,000 codes offline;
SHA-256 does millions per second, so it takes well under a second. Argon2 would make it seconds or minutes, still trivial,
while slowing every honest submit. The code is also dead after 5 minutes. So HiveSpace uses SHA-256 (D-7): the hash only
stops a leak from handing out live codes **at a glance**.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "Any random function will do." | General PRNGs are predictable. Use a CSPRNG, and `GetInt32(0, 1_000_000)` rather than `% 1_000_000` to avoid bias. |
| "Hash the code with Argon2 like a password." | A 6-digit space falls to any hash offline. Rely on lifetime, tries and lockout; a fast hash is fine. |
| "Store the code in plain text, it only lives 5 minutes." | A leaked table would still hand out every live code. Hash it. |
| "Tell the user if the email has no account, it is friendlier." | It reveals who your customers are. Answer the same way for everyone. |
| "Email OTP is a second factor." | Email is the only factor here (possession of the mailbox). NIST does not accept email for out-of-band authentication at higher assurance levels. |

## Try it yourself

1. In the running AppHost, request a code, open Mailpit (its URL is in the Aspire dashboard) and find the email. Then
   look at the row in `sign_in_code_challenges`: which columns could reveal the code or the email?
2. Request a second code at once and read the 429 and its `Retry-After`.
3. Compute a hash yourself and compare it with the table:

   ```bash
   python -c "import hashlib,uuid;print(hashlib.sha256(uuid.UUID('<challengeId>').bytes+b'<code>').hexdigest())"
   ```

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | How it works | Use when | Avoid when |
| :-- | :-- | :-- | :-- |
| Email code (HiveSpace) | Random code sent by email | Passwordless sign-in for consumers; verification | You need phishing resistance or a true second factor |
| Magic link | A random token in a link | One tap on the same device | Email scanners pre-open links; different-device sign-in |
| SMS code | Code by text message | Phone-first markets | Higher assurance: SIM swap; NIST marks PSTN as restricted |
| TOTP (authenticator app, RFC 6238) | Time-based code from a shared secret | Second factor | Users without an app; recovery is harder |
| HOTP (RFC 4226) | Counter-based code | Hardware tokens | Clocks are fine and you want TOTP |
| Passkeys / WebAuthn | Public-key credential bound to the site | Phishing-resistant sign-in | Old devices; you need an email fallback anyway |

## Security and pitfalls

- **Predictable codes** — use a CSPRNG and an unbiased range.
- **Plain-text storage** — store a hash; salt it (the challenge id) so equal codes do not collide.
- **Timing leaks** — compare with a constant-time function.
- **Unlimited tries or long lifetimes** — a few tries per code, minutes of validity, single use.
- **Several valid codes** — a new code ends the old ones for that address.
- **Email bombing** — a per-address resend wait (60 s) plus a per-IP limit.
- **Enumeration** — the same response for every well-formed address; the same later behaviour too
  ([user-enumeration](user-enumeration.md)).
- **Lost emails** — the request cannot know whether the email arrives (it goes through an outbox); offer resend and other
  sign-in methods instead of a false "sent" or "failed".
- **Codes in logs** — never log the code or the event body; test it with log capture.
- **Lockout bypass** — a wrong code must count on the account, not only on the challenge.

## Compared with neighbours

| | One-time code | Password | Magic link |
| :-- | :-- | :-- | :-- |
| User must remember | Nothing | The password | Nothing |
| Lifetime | Minutes, once | Until changed | Minutes, once |
| Guessable space | 10⁶ (6 digits) | Large, if chosen well | 2¹²⁸ or more |
| Main defence | Tries, lifetime, lockout | Slow hashing, lockout, breach checks | Unguessable token |
| Device | Any (type it) | Any | Usually the one that opens the email |

## Applied in HiveSpace

**FEAT-006.** `RequestSignInCodeHandler` validates the email, applies the 60 s per-address rule using a SHA-256 of the
address, ends open challenges, always generates and hashes a code, stores the challenge (with `user_id` null for an
unknown address), and writes `SignInCodeRequested` to the outbox only when the account exists
([RequestSignInCodeHandler.cs](../../../services/identity/src/Identity.Application/Features/CodeSignIn/RequestSignInCodeHandler.cs)).
`SignInCodeGenerator` uses `RandomNumberGenerator.GetInt32(0, 1_000_000)`, SHA-256 over the id bytes and the code, and
`CryptographicOperations.FixedTimeEquals`
([SignInCodeGenerator.cs](../../../services/identity/src/Identity.Infrastructure/Security/SignInCodeGenerator.cs)). The
numbers live in [SignInCodePolicy.cs](../../../services/identity/src/Identity.Domain/SignIn/SignInCodePolicy.cs) (6 digits,
5 minutes, 60 s, 5 tries). `SignInWithCodeHandler` checks format, ended, expired, locked, then compares; a wrong code
updates the challenge and the account lockout in one save, with a bounded retry on `xmin` conflicts
([SignInWithCodeHandler.cs](../../../services/identity/src/Identity.Application/Features/CodeSignIn/SignInWithCodeHandler.cs)).
A challenge with no account never matches, so unknown addresses behave like real ones. Success marks the challenge used,
verifies the email, clears the lockout and signs in `hs.idp` with `amr=otp`. Challenges are purged a day after expiry.

## Interview questions

1. **Design an "email me a sign-in code" feature.**
   <details><summary>Answer</summary>

   CSPRNG 6-digit code; store a salted hash with an expiry of a few minutes; send it through an outbox so the challenge
   and the email commit together; the same 201 for every address; one code per address per minute; a new code ends the
   old; five tries per code; wrong codes count on the account lockout; constant-time compare; single use; per-IP limits
   at the edge; never log the code; audit the outcome.
   </details>

2. **Why is SHA-256 acceptable for codes when it is not for passwords?**
   <details><summary>Answer</summary>

   Passwords live for years and are reused elsewhere, so a slow hash buys real protection after a leak. A 6-digit code
   has only 10⁶ values and lives 5 minutes: any hash is brute-forced offline in moments, so the hash cannot be the
   barrier. Lifetime, tries and lockout are. A fast hash keeps submits cheap.
   </details>

3. **How likely is a guesser to succeed?**
   <details><summary>Answer</summary>

   Each guess is 10⁻⁶. With HiveSpace's lockout, at most about 20 guesses per hour per account: about 0.05 % per day,
   1.4 % per month, 16 % per year for a tireless attacker whose victim ignores the flood of code emails. That is why
   long campaigns need more: alerting, longer locks after repeated locks, or longer codes.
   </details>

4. **What is constant-time comparison and do you need it when comparing hashes?**
   <details><summary>Answer</summary>

   A comparison whose duration does not depend on where the inputs differ. Comparing hashes already hides most of the
   signal (an attacker cannot choose hash bytes), but `FixedTimeEquals` costs nothing and removes the doubt, so use it
   for any secret comparison.
   </details>

5. **Email OTP vs TOTP vs passkeys?**
   <details><summary>Answer</summary>

   Email OTP proves mailbox access; easy, but phishable and only as strong as the inbox. TOTP proves possession of a
   shared secret in an app; a good second factor, still phishable. Passkeys (WebAuthn) are public-key credentials bound
   to the site's origin, so they resist phishing; the strongest, but need device support and a recovery path.
   </details>

## References

- [NIST SP 800-63B](https://pages.nist.gov/800-63-3/SP800-63B.html) — §5.1.3 out-of-band authenticators (email is not
  accepted for them), §5.2.2 rate limiting.
- [OWASP Forgot Password Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Forgot_Password_Cheat_Sheet.html) —
  token rules (random, single use, expiring, same response) that apply to codes too.
- [OWASP Multifactor Authentication Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Multifactor_Authentication_Cheat_Sheet.html)
  — the factor types and their weaknesses.
- [RFC 4226 (HOTP)](https://www.rfc-editor.org/rfc/rfc4226) and [RFC 6238 (TOTP)](https://www.rfc-editor.org/rfc/rfc6238)
  — the standard one-time password algorithms.
- [.NET `RandomNumberGenerator.GetInt32`](https://learn.microsoft.com/dotnet/api/system.security.cryptography.randomnumbergenerator.getint32)
  and [`CryptographicOperations.FixedTimeEquals`](https://learn.microsoft.com/dotnet/api/system.security.cryptography.cryptographicoperations.fixedtimeequals).
