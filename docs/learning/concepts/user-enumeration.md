# User enumeration

> Related: [one-time-codes](one-time-codes.md) · [account-lockout](account-lockout.md) · [rate-limiting](rate-limiting.md) · [password-hashing](password-hashing.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-005](../features/FEAT-005-account-hardening.md), [FEAT-006](../features/FEAT-006-email-code-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

User enumeration is when an attacker can find out **whether an account exists** for a given email or username, by
watching how your app answers, and preventing it means answering the same way whether or not it does.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Enumerate** | Go through a list one by one. Here: try many emails and sort them into "has an account" and "does not". |
| **Oracle** | Anything that answers a yes/no question for the attacker, even indirectly: a message, a status code, a timing difference. |
| **Side channel** | Information leaked by *how* the app answers (time taken, response size, a header) rather than *what* it says. |
| **Dummy hash** | A fake password hash checked when the user does not exist, so the slow hashing step takes the same time either way. |
| **Credential stuffing** | Trying leaked email/password pairs from other sites; it works better when the attacker knows which emails exist. |
| **Phishing** | Fake emails pretending to be your service, more convincing when sent to people who really are customers. |

## The story: life without it

Mallory has 2 million email addresses from an old marketing list. She wants to know which of them shop on HiveSpace.

1. She posts each to the "forgot password" form. HiveSpace answers "We sent you an email" for customers and "No account
   with this email" for the rest.
2. In a day she has a clean list of 80,000 HiveSpace customers.
3. She runs credential stuffing only against those 80,000 (far fewer requests, under the radar), and sends them a fake
   "HiveSpace order problem" email that looks real because they really are customers.

Even after the messages are fixed, she tries again:

4. The sign-in endpoint says "Email or password is incorrect" in both cases, but answers unknown emails in 5 ms and real
   ones in 120 ms, because only real ones run the slow password hash. Timing tells her the answer anyway.

What we want instead:

1. Every endpoint that takes an email answers the same way for known and unknown emails: same status, same body, same
   later behaviour.
2. The same amount of slow work happens in both cases, so timing does not leak.
3. Where the product truly needs to reveal existence (registration), the trade-off is known and limited.

## The idea in plain words

A **receptionist at a private clinic**. A stranger calls: "Is Mrs Lan a patient here?" A careful receptionist always
says "If she is, we'll pass on your message", in the same tone and after the same pause, whether Mrs Lan is a patient or
not. A careless one says "Yes, room 12" or "Never heard of her", or sounds unsure only when she is not there.

| Clinic | User enumeration |
| :-- | :-- |
| "Is Mrs Lan a patient?" | Probing an email |
| "If she is, we'll pass on your message" | One response for every address |
| The same pause | The same work and timing (dummy hash, always generating a code) |
| "Room 12" / "Never heard of her" | Different messages or status codes |
| Sounding unsure only sometimes | A side channel (timing, response size) |

## Step by step, with real messages

### Sign-in: one answer for "no account", "wrong password" and "no password"

```http
POST /v1/users/sign-in HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"email":"nobody@example.com","password":"anything1"}
```

```http
HTTP/1.1 401 Unauthorized
Content-Type: application/json

{"code":"identity.invalid_credentials","message":"Email or password is incorrect."}
```

The body is identical for an existing email with a wrong password, and for a Google-only account that has no password.
For timing, the server verifies against a **dummy hash** when there is no credential, so Argon2id runs in every case.

### Requesting a sign-in code: same 201 for every address

```http
POST /v1/users/sign-in/code-challenges HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"email":"nobody@example.com"}
```

```http
HTTP/1.1 201 Created
Content-Type: application/json

{"challengeId":"01936f2a-9e01-7c33-8a10-6b2d4e9f7c15","expiresAt":"2026-11-24T03:05:00Z","resendAvailableAt":"2026-11-24T03:01:00Z"}
```

| Behaviour | Real account | Unknown address |
| :-- | :-- | :-- |
| Status and body shape | 201, a challenge | 201, a challenge |
| Challenge stored | yes | yes, with no user |
| Code generated and hashed | yes | yes |
| Email sent | yes | **no** |
| Second request within 60 s | 429 `sign_in_code_too_soon` | 429 `sign_in_code_too_soon` |
| Wrong code, tries 1–4 | 401 `sign_in_code_invalid` | 401 `sign_in_code_invalid` |

Because the unknown address gets a **real** challenge, every later answer matches by construction, not by
special-casing.

### Where existence is revealed on purpose

```http
POST /v1/users HTTP/1.1
Content-Type: application/json

{"email":"an.nguyen@example.com","password":"hello1234","displayName":"An"}
```

```http
HTTP/1.1 409 Conflict
Content-Type: application/json

{"code":"identity.email_in_use","message":"This email is already registered. Try signing in instead."}
```

Registration tells the user the email is taken (FR-AUTH-002): hiding it would mean "we sent you an email" followed by
confusion, and the product chose clarity. Once one endpoint reveals existence, others revealing it too adds little; that
is why HiveSpace's account lockout answers `423` (FEAT-005 D-7). Rate limits keep this oracle slow.

## Worked example

The timing side channel, with illustrative numbers (Argon2id is tuned to tens of milliseconds; database lookups take a
few):

| Case | Without a dummy hash | With a dummy hash (HiveSpace) |
| :-- | :-- | :-- |
| Unknown email | lookup 3 ms → 401 at **≈3 ms** | lookup 3 ms + Argon2id ≈100 ms → 401 at ≈103 ms |
| Known email, wrong password | lookup 3 ms + Argon2id ≈100 ms → 401 at **≈103 ms** | same, ≈103 ms |
| Difference an attacker can see | ≈100 ms, obvious even over the internet | noise-level |

With the gap, one request per email is enough to classify it. Without it, the attacker needs many samples per email to
beat network jitter, and the rate limiter caps the samples.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "Same message text is enough." | Status codes, response sizes, headers, redirects and timing can all leak. |
| "Enumeration only matters for login." | Forgot-password, resend-verification, code requests, registration, profile URLs and invite flows are all oracles. |
| "We must hide existence everywhere." | Sometimes the product needs to reveal it (registration). Decide on purpose, and slow the oracle with rate limits. |
| "UUIDs in URLs prevent enumeration." | They stop **guessing ids**, which is a different problem ([object-level-authorization](object-level-authorization.md)). |
| "Timing differences are too small to matter." | A full password hash is tens of milliseconds, easy to see. Smaller gaps need many samples, which limits make expensive. |

## Try it yourself

1. With the AppHost running, time a sign-in for a registered email and for an unknown one:

   ```bash
   curl -s -o /dev/null -w "%{time_total}\n" -X POST http://localhost:5080/v1/users/sign-in \
     -H "Content-Type: application/json" -H "X-HS-CSRF: 1" -d '{"email":"nobody@example.com","password":"x"}'
   ```

   Compare a few runs of each. Then read [SignInHandler.cs](../../../services/identity/src/Identity.Application/Features/Registration/SignInHandler.cs)
   and find the line that keeps them close.
2. Request a sign-in code for a registered and an unknown email; compare the bodies and the rows in
   `sign_in_code_challenges`.
3. List every HiveSpace endpoint that takes an email and write down whether it reveals existence and why.

# Part 2 — Reference and interview

## Variants and when to use each

| Approach | How | Use when | Cost |
| :-- | :-- | :-- | :-- |
| Generic messages | "Email or password is incorrect"; "If an account exists, we sent an email" | Always on sign-in and recovery | Slightly less helpful UX |
| Equal work | Dummy hash; always generate and store the secret | Any endpoint with slow work for known users | CPU for unknown emails |
| Same state for unknown inputs | Real challenge rows for unknown addresses (HiveSpace FEAT-006) | Multi-step flows where later answers could differ | Rows for non-customers (hash them, purge quickly) |
| Rate limiting | Per IP / per address limits | Always, to slow whatever oracle remains | Shared-IP false positives |
| Accept and limit | Registration says "email in use" | When clarity for real users outweighs the leak | The oracle exists; keep it slow |
| Move the decision to email | "Check your inbox to continue registration" for every address | High-sensitivity services | A slower sign-up |

## Security and pitfalls

- **Different status codes** (404 vs 401) or redirects for unknown users.
- **Timing**: password hashing, sending an email synchronously, extra database writes only for real users. Do the same
  work, send emails asynchronously (an outbox makes request time independent of the email).
- **Response size or fields**: an extra field (`"mfaRequired": true`) only for real users.
- **Later steps**: the first answer matches but the next one differs (an "ended" challenge for unknown users at once).
- **Lockout messages**: "account locked" only exists for real accounts; decide whether that is acceptable.
- **Error logging to the client**: stack traces or validation messages that mention the user.

## Compared with neighbours

| | User enumeration | IDOR / BOLA | Credential stuffing |
| :-- | :-- | :-- | :-- |
| What leaks | Whether an account exists | Another user's **data** | Nothing; uses leaked passwords |
| Typical oracle | Message, status, timing | A guessable id in a URL | Successful logins |
| Defence | Same answers, equal work, rate limits | Authorise every object access | Rate limits, breach checks, MFA |

## Applied in HiveSpace

**FEAT-001.** Sign-in answers `401 identity.invalid_credentials` for unknown emails and wrong passwords alike, and runs a
dummy Argon2id verification when there is no credential
([SignInHandler.cs](../../../services/identity/src/Identity.Application/Features/Registration/SignInHandler.cs)).
Resending the verification email succeeds for any well-formed address. Registration reveals "email in use" on purpose
(FR-AUTH-002), and the gateway's per-IP limit slows it.

**FEAT-004.** A Google-created account has no password; signing in with a password for it gives the same 401 as an
unknown email (FR-AUTH-026).

**FEAT-005.** A locked account answers `423 identity.account_locked`, which reveals existence after five tries. Accepted
because registration already reveals it (D-7); the per-IP limit and the 15-minute automatic unlock bound the abuse.

**FEAT-006.** Requesting a code returns the same 201 for every well-formed address; an unknown address gets a real,
stored, expiring challenge whose code is generated and hashed but never sent (D-1), so the 60 s rule, "invalid" answers
and "ended" after five tries all match. A challenge with no user never matches, even for a lucky guess. The known
difference: for a real account, the fifth wrong code also locks the account (423), the FEAT-005 trade-off again. A small
residual: the unknown path skips one outbox insert, a timing difference far below network noise.

## Interview questions

1. **How do you stop attackers from finding out which emails are registered?**
   <details><summary>Answer</summary>

   Give the same status and body for known and unknown emails on sign-in, recovery and code requests; do the same slow
   work (dummy hash, always generate the secret); keep later steps identical (store a real challenge for unknown
   addresses); send emails asynchronously so request time does not depend on them; rate-limit to slow any remaining
   oracle; and decide explicitly where the product reveals existence (registration).
   </details>

2. **Your sign-in returns the same message for both cases. Is that enough?**
   <details><summary>Answer</summary>

   No: timing is the classic leak. If only real users run the password hash, unknown emails answer tens of milliseconds
   faster. Verify against a dummy hash when the user or credential is missing. Check status codes, headers and response
   sizes too.
   </details>

3. **Registration must say "email already in use". Doesn't that defeat everything else?**
   <details><summary>Answer</summary>

   It creates one oracle, so others revealing existence add little, which is why some trade-offs (a "locked" status)
   become acceptable. Limit it: per-IP rate limits, CAPTCHA on anomalies, monitoring. Or move registration to "we sent you
   an email to continue", which hides existence at the cost of a slower sign-up.
   </details>

4. **How does HiveSpace keep an emailed-code flow from leaking existence across several steps?**
   <details><summary>Answer</summary>

   It does not special-case unknown addresses: it creates a real challenge for them (hashed address, hashed code, expiry,
   wrong-try counter) and simply never emails the code. The 60 s rule, "invalid" and "ended" answers then come from the
   same code path. A challenge without a user never matches. The only intended difference is the account lock at the
   fifth wrong code for real accounts.
   </details>

5. **Is enumeration really a vulnerability, or just information?**
   <details><summary>Answer</summary>

   On its own it is information disclosure, often rated low. Its value is as an enabler: it makes credential stuffing
   cheaper and quieter, and phishing more convincing; for some services (health, dating) membership itself is sensitive.
   Rate it by what membership reveals and what attacks it enables.
   </details>

## References

- [OWASP Authentication Cheat Sheet: authentication and error messages](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html#authentication-and-error-messages)
  — generic responses and the timing note.
- [OWASP Forgot Password Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Forgot_Password_Cheat_Sheet.html) —
  "return a consistent message for both existent and non-existent accounts".
- [OWASP Web Security Testing Guide: Testing for Account Enumeration](https://owasp.org/www-project-web-security-testing-guide/latest/4-Web_Application_Security_Testing/03-Identity_Management_Testing/04-Testing_for_Account_Enumeration_and_Guessable_User_Account)
  — how testers probe for it.
- [CWE-204: Observable Response Discrepancy](https://cwe.mitre.org/data/definitions/204.html) and
  [CWE-208: Observable Timing Discrepancy](https://cwe.mitre.org/data/definitions/208.html).
