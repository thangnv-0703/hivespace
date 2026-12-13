# Secure random tokens

> Related: [one-time-codes](one-time-codes.md) · [password-hashing](password-hashing.md) · [refresh-token-rotation](refresh-token-rotation.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-006](../features/FEAT-006-email-code-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

A secure random token is a value so unpredictable that **having it is proof enough**, for example the long code inside a
"verify your email" link.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Token** | A value that grants something to whoever presents it. |
| **Bearer secret** | "Bearer" means holder: no other proof is asked for. |
| **Random number generator (RNG)** | Code that produces numbers that look random. |
| **Seed** | The start value of a simple RNG. Same seed, same numbers. |
| **CSPRNG** | Cryptographically secure RNG: seeing past values tells you nothing about the next. |
| **Entropy** | How many equally likely values there are, in bits. 1 bit = 2 values, 20 bits ≈ 1 million. |
| **base64url** | Writes bytes with letters, digits, `-` and `_`, so they fit in a URL. |

## The story: life without it

A shop sends "verify your email" links like `/verify?token=1763600000`. The programmer used the current time.

Mallory registers with `victim@example.com`. She never sees the email, but she knows roughly when she registered. She
tries the few hundred numbers around that second, and one works. The shop now believes she owns the victim's address.

The programmer switches to `Random()`. That generator is **seeded**. With the seed 1763600000, Python's `random` gives:

```text
664109  470433  774315
```

Run it again with the same seed and you get the same three numbers. Anyone who guesses the seed has all the tokens.

What we want instead: values nobody can guess, calculate or look up, that expire and work once.

## The idea in plain words

| Cloakroom | Token |
| :-- | :-- |
| A numbered ticket: 101, 102, 103 | A sequential id. Guess the neighbour's |
| A ticket with a 43-character random code | A secure token |
| The attendant keeps a photo of the ticket, not the ticket | The database stores only the hash |
| The ticket is torn when you collect the coat | Single use |
| Unclaimed coats are cleared each night | Expiry |

## Step by step, with real messages

```mermaid
sequenceDiagram
    actor U as An
    participant I as Identity
    participant DB as verification_tokens
    participant M as Mailbox

    U->>I: register
    I->>I: token = 32 bytes from the CSPRNG
    I->>DB: store SHA-256(token), expires in 24 h
    I-->>M: link with the plain token (through the outbox)
    U->>M: opens the link
    U->>I: POST /v1/users/verify-email {token}
    I->>DB: find by SHA-256(token), check expiry and use
    I-->>U: 204
```

### 1. Generate

```csharp
var token = Base64Url(RandomNumberGenerator.GetBytes(32));
```

32 bytes = 256 bits. base64url turns that into **43 characters**.

### 2. Store the hash, send the token

| Place | What it holds | Why |
| :-- | :-- | :-- |
| Database | `SHA-256(token)` | A leaked table gives no working links |
| Email | The token | The user needs it |
| Logs | Nothing | Logs are read by many people |

### 3. Present it

```http
POST /v1/users/verify-email HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"token":"AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8"}
```

```http
HTTP/1.1 204 No Content
```

| Choice | Why |
| :-- | :-- |
| The page posts the token in a body | The change happens on POST. Mail scanners that open links with GET do not use it up |
| Look up by hash | One indexed search, and the plain value never reaches the database |
| Check "used", then "expired" | The user gets a helpful answer |

## Worked example

Demo bytes `00 01 02 … 1f` (obviously not random), computed for real:

```text
token    AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8          43 characters
SHA-256  ea866a757e4c38babfa8127cbe9a409d3e1f93a00ff1488ff735fcf917afffd0
```

Is a fast hash really enough here? On average an attacker needs 2^255 guesses. At a trillion per second that is about
10^57 **years**. A password needs Argon2id because humans pick guessable ones. Nobody can guess this.

Making a number in a range without bias. Suppose you want 0–9999 from a 16-bit value (0–65535) with `% 10000`:

```text
65536 = 6 × 10000 + 5536
```

Results 0–5535 can come from **7** source values, 5536–9999 only from **6**. The first group is 17 % more likely.
`RandomNumberGenerator.GetInt32(0, 1_000_000)` avoids this by drawing again when a value falls in the uneven tail.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| Any random function will do | `Math.random`, `System.Random` and Python's `random` are predictable. Use the crypto one. |
| A GUID is a secret | It is an **identifier**. Version 7 contains the time, and no GUID standard promises secrecy. |
| Tokens need Argon2 | Long random ones do not. A fast hash is right. |
| Longer is always better | 128 bits is already unguessable. Past that you only get longer links. |
| HTTPS protects a token in a URL | Not in browser history, access logs or `Referer` headers. |

## Try it yourself

1. Register a user, open Mailpit from the Aspire dashboard and copy the token from the link. Compute its SHA-256 and
   find the row in `verification_tokens`.
2. Click the link twice. Which answer does the second click get?
3. Read [SignInCodeGeneratorTests.cs](../../../services/identity/tests/Identity.UnitTests/SignInCodeGeneratorTests.cs)
   and find how a test proves that the generator is the secure one.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| Long random token, hash stored (HiveSpace links) | Email links, API keys, session ids | The user must type it |
| Short code with limits | The user types it ([one-time-codes](one-time-codes.md)) | There is no try limit |
| Signed token (HMAC or JWT with `exp`) | You do not want to store anything | You need single use or revocation: that needs storage again |
| GUID v4 | Ids that should be hard to enumerate | As the only protection |

| Platform | Secure | Not secure |
| :-- | :-- | :-- |
| .NET | `RandomNumberGenerator` | `System.Random` |
| Python | `secrets` | `random` |
| Go | `crypto/rand` | `math/rand` |
| Browser, Node | `crypto.getRandomValues` | `Math.random` |

## Security and pitfalls

- **No expiry or no single use.** An old mailbox backup then becomes a key.
- **Old tokens still valid after a resend.** Invalidate the earlier ones.
- **Leaks on the way.** Logs, error messages, analytics, `Referer`. Keep tokens out of all of them.
- **GET that changes state.** Link scanners will use the token before the user does.
- **Comparing plain tokens in code** byte by byte leaks timing. Looking up by hash avoids it.

## Compared with neighbours

| | Email link token | Sign-in code | Refresh token |
| :-- | :-- | :-- | :-- |
| Size | 256 bits | about 20 bits | long random value |
| Lifetime | 24 hours | 5 minutes | 7 days |
| Single use | Yes | Yes | Yes, with rotation |
| Safe because | Unguessable | Limits and lockout | Unguessable, rotated, revocable |

## Applied in HiveSpace

**FEAT-001.** [Sha256TokenGenerator.cs](../../../services/identity/src/Identity.Infrastructure/Security/Sha256TokenGenerator.cs)
makes 32 random bytes as base64url and returns the token together with its SHA-256.
[VerificationToken.cs](../../../services/identity/src/Identity.Domain/Verification/VerificationToken.cs) keeps the rules:
24 hours, single use, and a resend invalidates the old one, which then reads as "expired". The token hash has a unique
index ([IdentityDbContext.cs:79-80](../../../services/identity/src/Identity.Infrastructure/Persistence/IdentityDbContext.cs#L79)).

**The trade-off.** The plain token does travel once, inside the `UserRegistered` event, so that Notification can build the
link. It is never logged, and sent outbox rows are deleted after 24 hours (risk R-6).

**FEAT-006.** Codes come from `RandomNumberGenerator.GetInt32` and are padded to six digits
([SignInCodeGenerator.cs:29](../../../services/identity/src/Identity.Infrastructure/Security/SignInCodeGenerator.cs#L29)).
The random source can be replaced in tests, and one test checks that production uses the secure one.

**Public ids** are UUID v7 (ADR-0009). They are not secrets, and ownership is always checked
([object-level-authorization](object-level-authorization.md)).

## Interview questions

1. **How would you build an email verification link?**
   <details><summary>Answer</summary>

   32 bytes from a CSPRNG, base64url in the link, only SHA-256 in the database with an expiry and a "used" time. The page
   posts the token, the server looks it up by hash, checks used and expired, and marks it used in the same transaction as
   the verification. A resend invalidates older tokens. The response to "resend" is the same for unknown emails.
   </details>

2. **Why is SHA-256 fine for tokens but not for passwords?**
   <details><summary>Answer</summary>

   It depends on the **entropy of the input**. A 256-bit random token cannot be guessed at any speed. A human password
   comes from a small set, so guessing must be made slow.
   </details>

3. **What is wrong with `new Random().Next(1000000)` for a sign-in code?**
   <details><summary>Answer</summary>

   `System.Random` is predictable: its state can be worked out from outputs or a guessed seed. An attacker who requests
   codes for their own account could predict others. Use `RandomNumberGenerator.GetInt32`, which is also free of modulo
   bias.
   </details>

4. **Can you use a GUID as a password-reset token?**
   <details><summary>Answer</summary>

   Not by default. A GUID promises **uniqueness**, not unpredictability. Version 7 carries a timestamp. A v4 made by a
   CSPRNG has 122 random bits, which is technically enough, but relying on that is a trap for the next developer. Use an
   explicit random token.
   </details>

5. **Stored token or signed JWT for a reset link?**
   <details><summary>Answer</summary>

   A signed JWT needs no table, but it cannot be used only once or be revoked without state. Reset and verification links
   need both, so store a hash. One stateless trick is to include the current password hash in the signing key, so the link
   dies when the password changes.
   </details>

## References

- [OWASP Forgot Password Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Forgot_Password_Cheat_Sheet.html) — rules for tokens in links.
- [OWASP Cryptographic Storage Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Cryptographic_Storage_Cheat_Sheet.html) — its table of secure random functions per language.
- [RFC 4086](https://www.rfc-editor.org/rfc/rfc4086) — why randomness for security is hard.
- [CWE-338](https://cwe.mitre.org/data/definitions/338.html) — use of a weak random generator.
- [RFC 4648 §5](https://www.rfc-editor.org/rfc/rfc4648#section-5) — base64url.
