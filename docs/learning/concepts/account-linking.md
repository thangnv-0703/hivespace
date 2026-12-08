# Account linking and pre-account hijacking

> Related: [federated-login](federated-login.md) · [session-revocation](session-revocation.md) · [oidc](oidc.md) · [user-enumeration](user-enumeration.md)
> Applied in: [FEAT-004](../features/FEAT-004-google-sign-in.md), [FEAT-005](../features/FEAT-005-account-hardening.md) (setting a first password)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Account linking decides **which of your own accounts** an outside login (such as a Google identity) belongs to, and
doing it safely means never letting someone who never proved an email keep a way into the account that owns it.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Local account** | The user row in your own database (HiveSpace's `users`), with its own id, roles and data. |
| **External identity** | Who the IdP says the user is: the pair `(provider, sub)`, for example `(google, 110248495921238986420)`. |
| **Link** | A row saying "this external identity belongs to this local account" (HiveSpace's `external_logins`). |
| **Auto-link** | Linking automatically when the IdP's email matches a local account's email, without asking the user. |
| **Verified email** | An address whose owner proved control of it, by clicking a link, typing a code, or because a trusted IdP says `email_verified: true`. |
| **Credential** | A way to sign in that the account holds, such as a password hash. |
| **Pre-account hijacking** | The attacker creates (or prepares) an account with the victim's email **before** the victim uses the service, and keeps a way in after the victim takes it over. |
| **Passwordless account** | An account with no password at all: it signs in only through the IdP (or a code). |

## The story: life without it

Mallory knows Chi's Gmail address. Chi has never used HiveSpace.

1. Mallory registers `chi@gmail.com` on HiveSpace with **her own** password. The verification email goes to Chi's
   inbox; Mallory never clicks it. The account exists, unverified (HiveSpace lets unverified accounts sign in).
2. A month later Chi discovers HiveSpace and clicks "Sign in with Google". Google says `email: chi@gmail.com,
   email_verified: true`.
3. Naive auto-link: "an account with this email exists, link Google to it, sign in". Chi lands in an account, adds her
   address and a card, and orders.
4. Mallory still knows the password she set in step 1. She signs in and sees Chi's address, orders and saved card. Her
   old refresh token from step 1 also still works.

What we want instead:

1. The same Google identity always lands in the same local account, even if its email changes.
2. A first Google sign-in with a verified email can find the right local account.
3. If that account's email was **never verified**, nothing that came with it (password, sessions, pending tokens) can be
   trusted: drop it.
4. The owner is told what happened.
5. Two first sign-ins at the same moment create one account, not two.

## The idea in plain words

A **bank safe-deposit box** registered under a name. Someone rented it months ago under Chi's name without ever showing
ID, and kept a spare key. When Chi arrives with her passport (Google's verified email), the bank gives her the box, but
a careful bank also **changes the lock**, because nobody ever checked who holds the spare key.

| Bank | Account linking |
| :-- | :-- |
| The box registered under Chi's name | The local account with `chi@gmail.com` |
| Rented without showing ID | Registered but email never verified |
| The spare key | The password Mallory set, and her sessions |
| Chi's passport | Google's ID token with `email_verified: true` |
| Changing the lock | Removing the credential, revoking sessions, invalidating pending tokens |
| The box number on Chi's passport record | The link `(google, sub) → user id` |

## Step by step, with real messages

The account decision runs after the ID token has been validated ([federated-login](federated-login.md)):

```mermaid
flowchart TD
    A["Validated: provider, sub, email, email_verified"] --> B{"Link (provider, sub) exists?"}
    B -- yes --> S1["Sign in as the linked user (write nothing)"]
    B -- no --> C{"email_verified?"}
    C -- no --> F1["Fail: external_email_unverified"]
    C -- yes --> D{"Local account with this email?"}
    D -- no --> N["Create verified account, no password, add link"]
    D -- yes --> E{"Account already linked to another sub of this provider?"}
    E -- yes --> F2["Fail: external_login_failed"]
    E -- no --> G{"Account email verified?"}
    G -- yes --> L1["Add link, keep password"]
    G -- no --> L2["Verify email, remove password, revoke all sessions, invalidate tokens, add link"]
```

### Step 1: look up by `(provider, sub)` first

```sql
select user_id from external_logins where provider = 'google' and subject = '110248495921238986420';
```

| Why first | Because |
| :-- | :-- |
| `sub` never changes | Chi can change her Gmail address; the link must not move |
| Email is only for the **first** link | After that, the link is the truth |

### Step 2: the unverified account is "cleaned" while linking

Before (fake ids):

```text
users:            id=chi-77  email=chi@gmail.com  email_verified_at=null
credentials:      user_id=chi-77  password_hash=$argon2id$v=19$m=…FAKE (Mallory's password)
verification_tokens: user_id=chi-77  status=pending
OpenIddictAuthorizations: subject=chi-77  status=valid   (Mallory's session)
external_logins:  (none)
```

After Chi's Google sign-in, in **one** transaction:

```text
users:            id=chi-77  email=chi@gmail.com  email_verified_at=2026-11-23T10:42:05Z
credentials:      (row deleted)
verification_tokens: status=invalidated
OpenIddictAuthorizations: subject=chi-77  status=revoked
external_logins:  user_id=chi-77  provider=google  subject=110248495921238986420
outbox:           ExternalLoginLinked/v1
```

The event, which Notification turns into an email to Chi:

```json
{
  "userId": "chi-77-FAKE-UUID",
  "email": "chi@gmail.com",
  "displayName": "Chi",
  "language": "vi",
  "provider": "google",
  "accountCreated": false,
  "passwordRemoved": true,
  "linkedAt": "2026-11-23T10:42:05Z"
}
```

| Field | Why |
| :-- | :-- |
| `accountCreated: false` | An existing account was linked, so the owner gets a notice email |
| `passwordRemoved: true` | The email explains that the old password was removed for safety and links to "set a password" |
| No `sub`, no token | The email does not need them |

### Step 3: the attacker's ways in are gone

| Mallory tries | Result |
| :-- | :-- |
| Her password | `401 identity.invalid_credentials`, the same answer as an unknown email (there is no credential) |
| Her refresh token | `invalid_grant` (authorization revoked) |
| Her `hs.idp` cookie at `/connect/authorize` | Refused: it carries a `pwd_at` stamp, and the account no longer has a password ([session-revocation](session-revocation.md)) |

Chi can set her own password later after a recent Google sign-in (FEAT-005).

## Worked example

The decision for every case, as HiveSpace implements it:

| Case | Link for `(google, sub)`? | `email_verified` | Local account with the email | Outcome | Event |
| :-- | :-- | :-- | :-- | :-- | :-- |
| Returning Google user | yes | any | any | sign in as the linked user | none |
| Returning, Google email changed | yes | true | another account owns the new email | sign in as the **linked** user; the other account is untouched | none |
| New, unverified Google email | no | false | — | `identity.external_email_unverified` | none |
| New, nobody has the email | no | true | none | create a verified Buyer, **no password** | `accountCreated: true` (no email sent) |
| New, verified local account | no | true | yes, verified | link; password kept | `accountCreated: false, passwordRemoved: false` |
| New, **unverified** local account | no | true | yes, unverified | verify, remove password, revoke sessions, link | `passwordRemoved: true` |
| Account already linked to a different Google `sub` | no | true | yes, linked elsewhere | `identity.external_login_failed` | none |
| Two first sign-ins at once | no (both) | true | none | unique indexes let one insert win; the other retries and finds the link | one |

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "Same email means same person." | Only if both sides **verified** it. An unverified local email proves nothing. |
| "Link by email on every sign-in." | Link by email once; afterwards use `(provider, sub)`, or an email change can move the login to another account. |
| "Auto-linking is always dangerous, ask for the password instead." | Asking for the local password helps only if that password was set by the owner. For unverified accounts it is the attacker's password. |
| "Removing the password is enough." | Existing sessions and IdP cookies also came from the attacker. Revoke them too. |
| "Every IdP's `email_verified` is trustworthy." | It is a per-provider trust decision. Some providers let users set unverified emails. |

## Try it yourself

1. In the running AppHost, register `test+link@example.com` with a password and do **not** verify it. Then sign in with
   the fake IdP using the same email (set it as the fake IdP's next identity).
2. Try the old password; check `credentials`, `external_logins` and `"OpenIddictAuthorizations"` for the user.
3. Open Mailpit and read the notice email; find the "set a password" link.

# Part 2 — Reference and interview

## Variants and when to use each

| Strategy | How it works | Use when | Avoid when |
| :-- | :-- | :-- | :-- |
| No linking (separate accounts per method) | Google and password are different accounts | Simplest systems | Users would end up with duplicate accounts and data |
| Auto-link on verified email (with cleanup) | HiveSpace's approach | Trusted IdPs that verify email (Google) | IdPs whose `email_verified` you cannot trust |
| Link after proving the local account | Ask for the local password or an emailed code before linking | Local accounts may have unverified emails and you want consent | The local credential could be the attacker's |
| Link only from a signed-in account | "Connect Google" in settings | You never auto-link | First-time users expect one click |
| Merge accounts | Combine two existing accounts' data | Rarely; support-driven | Without strong proof of both sides |

## Security and pitfalls

- **Pre-account hijacking** (Sudhodanan and Paverd, 2022) has several shapes: the classic federation merge (above), an
  unexpired session from before the takeover, and a trojan identifier added to the account. Defences: require email
  verification before an account is usable for sensitive things, and on any proven claim of the email, drop what was
  never proven.
- **Unverified IdP emails.** Fail closed: no link without `email_verified: true`.
- **One local account, two IdP identities of the same provider.** Refuse (unique `(user_id, provider)`), or define how
  it should work.
- **Races.** Two first sign-ins must not create two accounts: unique indexes on the email and on `(provider, sub)`, and
  retry the decision after a conflict.
- **Locking users out.** A passwordless account needs a way to add a password or another method, with re-authentication
  (HiveSpace FEAT-005: a Google sign-in within 10 minutes).
- **Unlinking the last method.** Never let a user remove the only way to sign in.

## Compared with neighbours

| | Account linking | Federated login |
| :-- | :-- | :-- |
| Question it answers | "Which of **our** accounts is this?" | "Who does the IdP say this is?" |
| Owner | Your business rules | The protocol (OIDC) and its library |
| Typical bugs | Takeover, duplicates, lockouts | Missing `aud`/`nonce` checks, open redirects |

## Applied in HiveSpace

**FEAT-004.** `ExternalSignInHandler` makes the decision in the Application layer, free of OIDC types
([ExternalSignInHandler.cs](../../../services/identity/src/Identity.Application/Features/ExternalLogin/ExternalSignInHandler.cs)):
known `(provider, sub)` first (D-4), then `email_verified`, then link or create. Linking to an unverified account
verifies the email, removes the credential, invalidates pending verification tokens and revokes every authorization
(D-5, confirmed by the user), and the event carries `passwordRemoved: true`. A Google-created account has no
`credentials` row, so password sign-in fails exactly like an unknown email (FR-AUTH-026). The `external_logins` table has
unique `(provider, subject)` and `(user_id, provider)`; a lost race is retried once. Unlinking and merging are not built
(D-9).

**FEAT-005.** The notice email links to the set-a-password page. `PUT /v1/me/password/initial` lets a passwordless
account add one after a Google sign-in within the last 10 minutes, proved with the token's `amr` and `auth_time`.

## Interview questions

1. **What is pre-account hijacking, and how does your Google sign-in defend against it?**
   <details><summary>Answer</summary>

   The attacker registers the victim's email first (with their own password, never verifying), and keeps a way in after
   the victim later signs in with Google and auto-links. HiveSpace treats everything on an unverified account as
   unproven: on linking it verifies the email, deletes the password, revokes every session and invalidates pending
   verification tokens, all in one transaction, and emails the owner. The exact `pwd_at` rule also refuses the
   attacker's old IdP cookie.
   </details>

2. **Why link by `(provider, sub)` and only use the email for the first link?**
   <details><summary>Answer</summary>

   `sub` is the IdP's stable id; an email can change or (at some providers) be reassigned. If every sign-in matched by
   email, a user who changed their Google email could land in someone else's account, or lose theirs. The link row
   captures the decision once.
   </details>

3. **When would you not auto-link?**
   <details><summary>Answer</summary>

   When the IdP's email claim is not reliably verified, when the local account holds high-value data and you want
   explicit consent, or in B2B where the IdP is a customer's own and could assert any email. Then link only from a
   signed-in account, or after proving the local account with a fresh code.
   </details>

4. **Two first Google sign-ins for the same new user arrive together. What happens?**
   <details><summary>Answer</summary>

   Both find no link and no account, both try to insert. Unique indexes on the normalised email and on
   `(provider, subject)` make one commit fail; the repository maps it to a conflict exception and the handler runs the
   decision again, now finding the link. A second conflict fails safely.
   </details>

5. **A user created by Google wants a password. What do you require?**
   <details><summary>Answer</summary>

   Proof that the owner is present now, not just a session: HiveSpace requires an access token whose `amr` contains
   `google` and whose `auth_time` is under 10 minutes old, otherwise it answers 403 and the SPA sends the user through
   a forced Google sign-in (`max_age=60`). Then it creates the credential, revokes other sessions and sends the
   "password changed" email.
   </details>

## References

- [Sudhodanan and Paverd, "Pre-hijacked accounts: An Empirical Study of Security Failures in User Account Creation on the Web" (USENIX Security 2022)](https://www.usenix.org/conference/usenixsecurity22/presentation/sudhodanan)
  — the attack classes and defences.
- [OpenID Connect Core 1.0 §5.7](https://openid.net/specs/openid-connect-core-1_0.html#ClaimStability) — use `iss` and
  `sub` as the stable key, not the email.
- [Google Identity: OpenID Connect](https://developers.google.com/identity/openid-connect/openid-connect) — `sub`,
  `email` and `email_verified` semantics.
- [OWASP Authentication Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html) —
  re-authentication before sensitive changes.
