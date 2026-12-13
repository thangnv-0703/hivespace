# Password hashing

> Related: [secure-random-tokens](secure-random-tokens.md) · [one-time-codes](one-time-codes.md) · [user-enumeration](user-enumeration.md) · [account-lockout](account-lockout.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-003](../features/FEAT-003-change-password.md), [FEAT-006](../features/FEAT-006-email-code-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Password hashing stores a **slow, one-way fingerprint** of a password, so you can check a password without keeping it,
and a thief who copies your database has to work hard for every single guess.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Hash function** | Turns any input into a fixed-size value. Same input, same output. You cannot run it backwards. |
| **Encryption** | Can be reversed with a key. A hash cannot. |
| **Offline attack** | The thief has the hashes and guesses on their own machines. No lockout, no rate limit. |
| **Salt** | Random bytes, different for every user, mixed into the hash. Not secret. |
| **Rainbow table** | A huge precomputed list of "hash → password". |
| **Memory-hard** | Needs a lot of RAM per guess, so graphics cards lose their advantage. |
| **Cost parameters** | The numbers that decide how slow the hash is. |
| **PHC string** | A text format that keeps the algorithm, its parameters, the salt and the hash together. |

## The story: life without it

A shop stores passwords in four versions over the years.

1. **Plain text.** The database leaks. Every password is readable, and people reuse them for their email.
2. **Encrypted.** The key is on the same server. It leaks too.
3. **SHA-256.** Not reversible, but made to be fast. An attacker tries billions of guesses per second. Two users with
   `hello1234` also have the same hash, so one hit opens both.
4. **SHA-256 with a salt.** Equal passwords now look different and rainbow tables are useless, but guessing is as fast
   as before.

What we want instead: a different hash per user **and** guesses that cost real time and memory.

## The idea in plain words

A combination lock that takes ten seconds to turn. You open it once a day and hardly notice. A thief who must try a
million combinations is stuck for months.

| Lock | Password hash |
| :-- | :-- |
| Ten seconds per try | Cost parameters |
| Every locker has a different mechanism | The salt |
| Turning needs a big table to work on | Memory-hardness |
| Instructions engraved on the lock | The PHC string |

## Step by step, with real messages

```mermaid
sequenceDiagram
    actor U as An
    participant I as Identity
    participant DB as credentials

    U->>I: register: password "hello1234"
    I->>I: salt = 16 random bytes, Argon2id(password, salt)
    I->>DB: store the PHC string only
    U->>I: sign in: password "hello1234"
    I->>DB: read the PHC string
    I->>I: same salt and parameters, hash again, compare in constant time
    I-->>U: signed in
```

### 1. The password arrives

```http
POST /v1/users HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"email":"an@example.com","displayName":"An","password":"hello1234"}
```

It travels in clear text **inside TLS**. Hashing in the browser would not help: the hash would simply become the
password. It must never be logged.

### 2. Hash and store

```text
$argon2id$v=19$m=19456,t=2,p=1$AAECAwQFBgcICQoLDA0ODw$2IUuUFq/H/3RSFzbVnbmlLy8f047nDY1ZGn5gpwnbcs
```

| Part | What it is | Why it is there |
| :-- | :-- | :-- |
| `argon2id` | The algorithm | You can support several at once |
| `v=19` | Argon2 version 1.3 | Needed to repeat the calculation |
| `m=19456` | Memory in KiB: 19 MiB | Makes parallel guessing on GPUs expensive |
| `t=2` | Passes over that memory | Makes one guess slower |
| `p=1` | Lanes (threads) | How much can run in parallel |
| `AAECAw…` | The salt, base64 | Stored openly: its job is to be **unique**, not secret |
| `2IUuUF…` | The hash, 32 bytes | The only thing compared |

### 3. Check a sign-in

Read the string, take salt and parameters **from it**, hash the typed password the same way, compare. If you raise the
cost next year, old strings still say how to check them.

## Worked example

Real output for the password `hello1234` (computed with argon2-cffi, HiveSpace's parameters, two fixed demo salts):

```text
salt 00 01 … 0f   $argon2id$v=19$m=19456,t=2,p=1$AAECAwQFBgcICQoLDA0ODw$2IUuUFq/H/3RSFzbVnbmlLy8f047nDY1ZGn5gpwnbcs
salt f0 f1 … ff   $argon2id$v=19$m=19456,t=2,p=1$8PHy8/T19vf4+fr7/P3+/w$0arHJip8Pj9SvJtCat62nrJuWUCvRfn4hfTRa7UR8aQ
SHA-256           d53d8d0632cd64e595b2cc9709bd580e4d323cd65ebbfaa778b3252c761ba1b8   (the same for every user)
```

Time on one laptop core, measured from Python:

| Function | Time per guess | 10 million guesses |
| :-- | :-- | :-- |
| SHA-256 | 0.7 µs | 7 seconds |
| Argon2id, 19 MiB, t=2 | 24 ms | 2.8 **days** |

That is about 34,000 times slower on a CPU. The gap on GPUs is larger still, because SHA-256 speeds up enormously there
and Argon2id needs 19 MiB **per guess**.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| The salt must be secret | It is stored next to the hash. Unique is enough. A secret extra is called a **pepper**. |
| Encrypt passwords so you can recover them | Being able to recover them is the flaw. Offer a reset. |
| SHA-512 is stronger, so better for passwords | It is also fast. Speed is the problem. |
| A slow hash makes weak passwords safe | `123456` is found in the first seconds whatever the hash. Block common passwords. |
| Hashing protects against online guessing | That is the job of [lockout](account-lockout.md) and [rate limits](rate-limiting.md). |
| Higher cost is always better | Each sign-in uses 19 MiB. 100 at once need 1.9 GB: attackers can use that too. |

## Try it yourself

1. Register a user, then read `password_hash` in the `credentials` table of `identitydb`. Name every part.
2. Register a second user with the **same** password. What differs, and why?
3. Run `SecurityTests` and find the test that proves a missing hash still does the work.

# Part 2 — Reference and interview

## Variants and when to use each

| Algorithm | Use when | Avoid when |
| :-- | :-- | :-- |
| **Argon2id** | First choice. OWASP minimum: 19 MiB, t=2, p=1 (or 46 MiB, t=1) | No maintained library on your platform |
| **scrypt** | Argon2 is not available (N=2^17, r=8, p=1) | |
| **bcrypt** | Existing systems, cost 10 or more | Passwords over 72 bytes: most versions cut them silently |
| **PBKDF2-HMAC-SHA256** | FIPS 140 is required; 600,000 iterations | Otherwise: it is not memory-hard |
| Plain SHA-256 | **Never** for passwords. Fine for long random tokens | |

## Security and pitfalls

- **No upgrade path.** Parameters age. At a successful sign-in you hold the plain password, so that is the moment to
  re-hash with new settings.
- **Timing leaks.** Skipping the hash for unknown emails tells the attacker which accounts exist. Hash against a dummy.
- **Denial of service.** Limit the password length and the request rate, because each check is expensive by design.
- **Comparing with `==`.** Use a constant-time compare.
- **Logging.** Request bodies, validation errors and exception texts can all contain the password.
- **Pepper.** A secret key kept outside the database helps when only the database leaks. It adds a key to manage and
  rotate.

## Compared with neighbours

| | Password | Email link token | 6-digit code |
| :-- | :-- | :-- | :-- |
| Chosen by | A human | The server, 256 random bits | The server, 10^6 values |
| Guessable offline | Yes | No | Instantly |
| Right storage | Argon2id | SHA-256 | SHA-256 with a salt; safety comes from lifetime and tries |
| See | this note | [secure-random-tokens](secure-random-tokens.md) | [one-time-codes](one-time-codes.md) |

## Applied in HiveSpace

**FEAT-001.** [Argon2idPasswordHasher.cs](../../../services/identity/src/Identity.Infrastructure/Security/Argon2idPasswordHasher.cs):
16-byte salt from a secure generator, the OWASP minimum parameters, a 32-byte hash and PHC output (lines 15-32).
`Verify` reads the parameters from the stored string and compares with `FixedTimeEquals` (lines 34-47). When there is no
stored hash it verifies against a dummy one and returns false, so unknown emails take the same time
([SignInHandler.cs:48-49](../../../services/identity/src/Identity.Application/Features/Registration/SignInHandler.cs#L48)).
The algorithm sits behind the port `IPasswordHasher`, so the Domain and Application layers do not know Argon2.

**FEAT-003.** Changing a password verifies the current one, then stores a new hash. A test captures logs at Trace level
and searches them for the passwords. The hash and the session revocation commit together.

**FEAT-006.** Sign-in codes use salted SHA-256 on purpose (design D-7).

**Honest gaps.**

- The format allows a cost upgrade, but **no code re-hashes** at sign-in yet.
- The policy asks for 8–128 characters with a letter and a digit
  ([PasswordPolicy.cs](../../../services/identity/src/Identity.Domain/Users/PasswordPolicy.cs)). NIST SP 800-63B-4
  (§3.1.1.2) now says the opposite on two points: **no composition rules**, and at least **15** characters when the
  password is the only factor. It also requires a **blocklist** of common and leaked passwords, which HiveSpace lacks.

## Interview questions

1. **How do you store passwords, and why not SHA-256?**
   <details><summary>Answer</summary>

   With a slow, salted, **memory-hard** hash: Argon2id, at least 19 MiB, 2 passes, 1 lane, stored as a PHC string.
   SHA-256 is designed to be fast, so a leaked table can be guessed at billions per second on GPUs. Also block common
   passwords, because no hash saves `123456`.
   </details>

2. **What does the salt do, and where do you keep it?**
   <details><summary>Answer</summary>

   It makes every hash unique, so equal passwords look different, precomputed tables are useless and each account must be
   attacked separately. It is random, per password, and stored in the same string. It does **not** slow down one guess.
   </details>

3. **How do you raise the cost without forcing a reset?**
   <details><summary>Answer</summary>

   The stored string holds its own parameters. After a successful sign-in compare them with the current target, and if
   they are lower, hash the password that was just typed and replace the row. Inactive users keep the old cost; for a
   broken algorithm, wrap the old hash inside the new one. In HiveSpace the stamp `updated_at` would also move, so the
   upgrade must not touch it or it would sign the user out.
   </details>

4. **Why hash even when the user does not exist?**
   <details><summary>Answer</summary>

   Otherwise an unknown email answers about 24 ms faster, which is easy to measure. HiveSpace verifies against a dummy
   hash and ignores the result. It costs CPU for fake emails, so the endpoint is rate limited.
   </details>

5. **100 sign-ins per second arrive. What happens to your server?**
   <details><summary>Answer</summary>

   At 24 ms each, that is about 2.4 CPU cores and, with the calls overlapping, some 50 MB of hashing memory at a time. A
   burst is worse: 500 at once need almost 10 GB. Limit per IP at the edge, cap concurrent hashes, and size the container
   for the cost you chose. Never hold a database lock while hashing.
   </details>

## References

- [OWASP Password Storage Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html) — start here: algorithms and current parameters.
- [RFC 9106](https://www.rfc-editor.org/rfc/rfc9106) — Argon2: how it works and how to choose parameters.
- [NIST SP 800-63B-4](https://pages.nist.gov/800-63-4/sp800-63b.html) — §3.1.1.2: length, blocklist, no composition rules, no forced changes.
- [PHC string format](https://github.com/P-H-C/phc-string-format/blob/master/phc-sf-spec.md) — the `$argon2id$…` layout.
