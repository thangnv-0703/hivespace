# Auth attack defences (a map)

> Related: [user-enumeration](user-enumeration.md) · [open-redirect](open-redirect.md) · [account-lockout](account-lockout.md) · [rate-limiting](rate-limiting.md) · [csrf](csrf.md) · [password-hashing](password-hashing.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

This note is an **overview**. Each attack has its own note with the messages and the code; here you see how they fit
together.

# Part 1 — Learn it from scratch

## In one sentence

A sign-in page is attacked in many small ways at once, so it is protected by **layers**, where each layer stops one kind
of attack and assumes the others may fail.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Brute force** | Many passwords against one account. |
| **Password spraying** | One common password against many accounts. |
| **Credential stuffing** | Trying email and password pairs leaked from **other** sites. |
| **Enumeration** | Finding out which emails have an account. |
| **Session hijacking** | Stealing the cookie or token instead of the password. |
| **Phishing** | Making the user type the password on a fake page. |
| **Defence in depth** | Several independent layers. |

## The story: life without it

Mallory wants accounts at a shop. Her week:

1. **Monday.** She types emails into "forgot password". The answers differ, so she now has a list of customers.
2. **Tuesday.** She runs leaked passwords against that list. Nothing slows her down.
3. **Wednesday.** For the rest she sends a link on the shop's own domain that redirects to her copy of the page.
4. **Thursday.** Someone signs out everywhere and changes the password. Her stolen session still works.

Every step used a different weakness. Fixing one would not have stopped her. What we want instead: each step blocked or
slowed on its own, and a record of what happened.

## The idea in plain words

A museum at night has a fence, locked doors, cameras, glass cases and an alarm. Nobody says "we have cameras, so leave the
door open".

| Museum | Sign-in |
| :-- | :-- |
| No sign saying which room holds the gold | Same answers for unknown emails |
| A slow turnstile | Rate limiting |
| A door that locks after five wrong codes | Account lockout |
| Thick glass | Slow password hash |
| Guards who check the exit signs | Redirect checks |
| Changing all locks after a lost key | Session revocation |
| Cameras | Audit log |

## Step by step, with real messages

One sign-in request, and the layers it meets in HiveSpace:

```mermaid
flowchart TD
    A["POST /v1/users/sign-in"] --> B{"CSRF header present?"}
    B -- no --> X1["403"]
    B -- yes --> C{"Under the per-IP limit?"}
    C -- no --> X2["429 + Retry-After"]
    C -- yes --> D{"Account locked?"}
    D -- yes --> X3["423, audited"]
    D -- no --> E["Argon2id check (dummy hash if unknown)"]
    E -- wrong --> X4["401 same body for every cause; count + audit"]
    E -- right --> F["New session cookie: HttpOnly, Secure, Lax"]
    F --> G["Redirect only to /connect/authorize"]
```

The answer when the email does not exist **and** when the password is wrong:

```http
HTTP/1.1 401 Unauthorized
Content-Type: application/json

{"code":"identity.invalid_credentials","message":"Email or password is incorrect."}
```

| Layer | Stops | Read more |
| :-- | :-- | :-- |
| CSRF header | Another site signing the victim in | [csrf](csrf.md) |
| Per-IP rate limit | Fast guessing from one place | [rate-limiting](rate-limiting.md) |
| Lockout after 5 failures | Slow guessing on one account | [account-lockout](account-lockout.md) |
| Dummy hash, same body | Learning who has an account | [user-enumeration](user-enumeration.md) |
| Argon2id | Cracking a stolen database | [password-hashing](password-hashing.md) |
| Cookie attributes | Stealing the session | [cookie-security](cookie-security.md) |
| Redirect allow-list | Using our domain for phishing | [open-redirect](open-redirect.md) |

## Worked example

Which layer answers which attack? "yes" = main defence, "slows" = helps only a little.

| Attack | Rate limit | Lockout | Same answers | Slow hash | Cookie flags | Redirect check |
| :-- | :-- | :-- | :-- | :-- | :-- | :-- |
| Brute force on one account | slows | **yes** | | | | |
| Spraying from one IP | **yes** | | | | | |
| Spraying from a botnet | | | slows | | | |
| Credential stuffing | slows | | slows | | | |
| Leaked database | | | | **yes** | | |
| XSS reads the cookie | | | | | **yes** | |
| Phishing with our link | | | | | | **yes** |
| Phishing with another link | | | | | | |

Look at the empty and nearly empty rows. Botnet spraying, stuffing and plain phishing are **not** solved here. They need a
check against leaked passwords, alerts on unusual volume, and a second factor, best a passkey.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| Lockout stops all guessing | Spraying tries each account only once or twice. |
| A strong password policy stops stuffing | A strong password reused elsewhere still leaks. |
| A CAPTCHA is enough | Solving services are cheap. It is a speed bump. |
| Hiding errors from users is security | Same answers hide accounts; the **audit log** must still hold the real reason. |
| One good layer is enough | Each has a known way around it. |

## Try it yourself

1. With the AppHost running, sign in with an unknown email and then with a wrong password. Compare status, body and time.
2. Enter a wrong password six times. Which status changes, and when?
3. Cover the table in the worked example and fill in one row from memory.

# Part 2 — Reference and interview

## Variants and when to use each

| Extra defence | Use when | Avoid when |
| :-- | :-- | :-- |
| Leaked-password check | Always: at registration and change | |
| Second factor by app or passkey | Valuable accounts, staff, sellers | |
| Passkeys | You can move users off passwords: they resist phishing | Users without suitable devices need a fallback |
| CAPTCHA | Only after suspicious volume | On every sign-in |
| Device or location checks | You have the traffic to learn "normal" | Small sites: many false alarms |

## Security and pitfalls

- **Side doors.** Every way in needs the same layers: password, Google, email code, change password, reset.
- **The lock as a weapon.** Anyone can lock a known account. Keep the lock short and leave another way in.
- **Order matters.** Check the cheap things first (header, rate limit), the expensive hash last.
- **Trusting `X-Forwarded-For`.** A forged header defeats per-IP limits.
- **Silence.** Without audit rows and alerts you learn about an attack from the customers.

## Compared with neighbours

| | Prevent | Detect | Recover |
| :-- | :-- | :-- | :-- |
| Examples | Rate limit, hash, header checks | [Audit log](audit-logging.md), alerts | [Session revocation](session-revocation.md), email notice, forced reset |

| | Authentication attacks | Authorization attacks |
| :-- | :-- | :-- |
| Question | "Are you really An?" | "May An do this?" |
| Example | Stuffing | Reading someone else's order ([object-level-authorization](object-level-authorization.md)) |

## Applied in HiveSpace

| Feature | What it added |
| :-- | :-- |
| FEAT-001 | Argon2id, same answer and dummy hash, CSRF header, cookie flags, `returnUrl` rules |
| FEAT-003 | Change password ends other sessions and sends an email |
| FEAT-004 | Safe account linking, strict ID-token checks |
| FEAT-005 | Per-IP limit, lockout, audit log, recent sign-in for sensitive actions |
| FEAT-006 | Codes with short life, five tries and the same limits as passwords |

The code for the request above: the middleware order in
[GatewayAuth.cs:121-141](../../../gateway/src/Gateway/Auth/GatewayAuth.cs#L121) and the checks in
[SignInHandler.cs](../../../services/identity/src/Identity.Application/Features/Registration/SignInHandler.cs).

**Not there yet:** a leaked-password check, a second factor, and alerts on spraying.

## Interview questions

1. **Design the defences for a login endpoint.**
   <details><summary>Answer</summary>

   Go through the attacks. **Guessing**: per-IP and per-account limits plus a short lockout. **Enumeration**: same body,
   status and work. **Database leak**: Argon2id. **Stuffing**: leaked-password check and a second factor. **Session theft**:
   HttpOnly, Secure, SameSite, short tokens. **CSRF and redirects**: header check, local targets. Then audit and alert,
   and a way to revoke sessions.
   </details>

2. **Brute force, spraying, stuffing: how do the defences differ?**
   <details><summary>Answer</summary>

   Brute force hits one account, so **lockout** works. Spraying touches each account once or twice, so you need per-IP
   and **global** signals. Stuffing uses correct passwords from other leaks, so limits only slow it; leaked-password
   checks and a second factor stop it.
   </details>

3. **Which attack does your system not stop?**
   <details><summary>Answer</summary>

   Spraying or stuffing from a botnet: many IPs, few tries each. Nothing in HiveSpace links those requests together. The
   audit table holds the failures, so the next step is an alert on the failure rate, then a leaked-password check and
   passkeys. Saying this openly is better than claiming full coverage.
   </details>

4. **Why check the lock before the password?**
   <details><summary>Answer</summary>

   A locked account must refuse even the right password, or an attacker can keep testing and learn from the answer. It
   also saves the expensive hash.
   </details>

## References

- [OWASP Authentication Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html) — the whole list in one page.
- [OWASP Credential Stuffing Prevention Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Credential_Stuffing_Prevention_Cheat_Sheet.html) — layers against stuffing and spraying.
- [NIST SP 800-63B-4](https://pages.nist.gov/800-63-4/sp800-63b.html) — what a verifier must do, including the blocklist.
- [MITRE ATT&CK T1110](https://attack.mitre.org/techniques/T1110/) — brute force and its sub-types.
