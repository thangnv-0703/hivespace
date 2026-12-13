# Step-up authentication and re-authentication

> Related: [oidc](oidc.md) · [sso](sso.md) · [session-revocation](session-revocation.md) · [jwt](jwt.md)
> Applied in: [FEAT-003](../features/FEAT-003-change-password.md), [FEAT-005](../features/FEAT-005-account-hardening.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Before a dangerous action, the app asks a signed-in user to prove **again, now**, that it is really them.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Session** | The browser is signed in, maybe since last week. |
| **Re-authentication** | Signing in again with the same kind of proof. |
| **Step-up** | Asking for **stronger** proof than before, for example a second factor. |
| **Claim** | One fact inside a token, such as the user's id. |
| **`auth_time`** | Claim: when the user last really signed in (Unix seconds). |
| **`amr`** | Claim: how they signed in: `pwd` (password), `otp` (code), or a value the provider defines. |
| **`max_age`** | Request parameter: "the sign-in may be at most this many seconds old". |

## The story: life without it

An signs in with Google in the morning and leaves her laptop open in a café. Mallory sits down for one minute.

1. The shop is open and signed in.
2. An never had a password there. The page offers "Set a password".
3. Mallory sets one. No question is asked: the session is valid.
4. At home she signs in with An's email and **her own** password.

One minute became permanent access. The session proves that this browser signed in once, not that An is sitting there.

What we want instead: everyday actions without questions, and fresh proof for actions that give lasting power.

## The idea in plain words

A bank card opens the bank's door at night. Inside, withdrawing money still asks for the PIN.

| Bank | App |
| :-- | :-- |
| The card that opens the door | The session |
| Looking at leaflets | Browsing, cart |
| Withdrawing money | Changing the password, payout account |
| The PIN, typed now | A fresh sign-in |
| "PIN entered 20 minutes ago" | `auth_time` too old |

## Step by step, with real messages

```mermaid
sequenceDiagram
    actor U as An
    participant S as Storefront
    participant G as Gateway
    participant I as Identity
    participant X as Google

    U->>S: set a password
    S->>I: PUT /v1/me/password/initial
    I-->>S: 403 identity.reauthentication_required
    S->>G: GET /bff/login?reauth=true
    G->>I: authorize with max_age=60
    I-->>U: session too old, go to /signin
    U->>X: sign in with Google again
    X-->>I: ID token
    I-->>G: new tokens: auth_time = now, amr = google
    S->>I: PUT /v1/me/password/initial
    I-->>S: 204
```

### 1. The API says no, with a code the UI can act on

```http
HTTP/1.1 403 Forbidden

{"code":"identity.reauthentication_required","message":"..."}
```

403, not 401: we know who she is. It is this action that is not allowed yet.

### 2. The gateway asks for a fresh sign-in

```http
GET /connect/authorize?client_id=hivespace-storefront&response_type=code&max_age=60&... HTTP/1.1
Cookie: hs.idp=CfDJ8FAKE
```

| Part | Meaning |
| :-- | :-- |
| `max_age=60` | A sign-in older than 60 seconds does not count |
| `hs.idp` | The existing session, which would normally be enough ([sso](sso.md)) |

Identity compares `auth_time` in the cookie with now. Too old, so the cookie is cleared and the sign-in page opens.

### 3. The new token carries the proof

```json
{"sub":"0193a1b2-0000-7000-8000-0000000000aa","auth_time":1795430520,"amr":["google"],"exp":1795431420}
```

### 4. The API checks it itself

```csharp
if (!command.Methods.Contains("google")
    || command.AuthTime is not { } authTime
    || now.ToUnixTimeSeconds() - authTime > ReauthWindow.TotalSeconds)   // 10 minutes
    return Fail(ReauthenticationRequired);
```

A missing `auth_time` means **no**. When a security fact is unknown, refuse.

## Worked example

The window is 10 minutes = 600 seconds. An signed in with Google at 09:00:00.

| Request at | Token refreshed at | `auth_time` | Age | `amr` | Result |
| :-- | :-- | :-- | :-- | :-- | :-- |
| 09:05:00 | never | 09:00:00 | 300 s | google | 204 |
| 09:10:00 | never | 09:00:00 | 600 s | google | 204 (not **more** than 600) |
| 09:10:01 | never | 09:00:00 | 601 s | google | 403 |
| 09:30:00 | 09:29:50 | **09:00:00** | 1800 s | google | 403 |
| 09:31:00 | after a new Google sign-in at 09:30:40 | 09:30:40 | 20 s | google | 204 |
| 09:32:00 | signed in with an emailed code at 09:31:50 | 09:31:50 | 10 s | otp | 403: wrong method |

Row four is the important one. A refreshed token is **new**, but the sign-in behind it is old. That is why you check
`auth_time` and never `iat` (when the token was made).

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| A valid session proves the user is present | It proves they were, at sign-in. |
| A fresh token means a fresh sign-in | Refresh makes new tokens without the user. |
| `prompt=login` is enough | The client must still check `auth_time`: the request passes through the browser. |
| Ask for the password everywhere to be safe | People then type it without thinking, which helps phishing. |
| Checking in the UI is enough | The API must check. The UI only starts the flow. |

## Try it yourself

1. Create an account with Google on the local AppHost (the fake provider), wait more than ten minutes, then set a
   password. Follow the redirects in the Network tab and find `max_age`.
2. Read [SetPasswordApiTests.cs](../../../services/identity/tests/Identity.IntegrationTests/SetPasswordApiTests.cs). How do
   the tests make ten minutes pass?
3. List three more HiveSpace actions that deserve fresh proof.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| Ask for the current password in the form | The account has one; one action | Google-only accounts |
| `max_age` + `auth_time` (HiveSpace) | OIDC, any sign-in method | No IdP |
| `acr_values` + `acr` | You need a certain **strength** (two factors) | Only one method exists |
| RFC 9470 challenge | Many APIs: the API itself tells the client what it needs | A small first-party app |
| Confirm this one transaction with a passkey or app | Payments, payouts | Frequent actions |

## Security and pitfalls

- **Trusting the request.** The user can remove `max_age` from the URL. Only the claim in the signed token counts.
- **Refresh that resets `auth_time`.** Then every old session looks fresh. Copy the original value.
- **Too long a window**, or one shared by all actions.
- **A side door.** If "forgot password" needs only the mailbox, an attacker with the open mailbox walks around step-up.
- **No notice.** Send an email after the sensitive change.

## Compared with neighbours

| | Re-authentication | Step-up | Second factor at sign-in |
| :-- | :-- | :-- | :-- |
| Asks | "Still you?" | "Prove it better" | Every sign-in |
| Looks at | `auth_time` | `acr` / `amr` | — |

| | `iat` | `auth_time` | `exp` |
| :-- | :-- | :-- | :-- |
| Says | When the token was made | When the **user** signed in | When the token ends |

## Applied in HiveSpace

**FEAT-003: current password.** Changing the password requires the current one, although the session is valid. Wrong attempts
count towards the same lockout as sign-in, so a stolen session cannot be used to guess.

**FEAT-005: recent Google sign-in.** An account without a password can only prove itself through Google. `SetMyPasswordHandler`
requires `amr` = `google` and `auth_time` within 10 minutes
([SetMyPasswordHandler.cs:45-51](../../../services/identity/src/Identity.Application/Features/Password/SetMyPasswordHandler.cs#L45)).

- The gateway adds `max_age=60` for `reauth=true`
  ([BffEndpoints.cs:18-29](../../../gateway/src/Gateway/Auth/BffEndpoints.cs#L18)).
- Identity refuses an old session at authorize
  ([ConnectEndpoints.cs:60](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs#L60)).
- On refresh, `auth_time` and `amr` are copied from the old token, not set to now.
- Setting a password reissues the cookie with the **same** `auth_time`: it is not a new sign-in.

**Two numbers on purpose.** `max_age` is 60 seconds, so that the redirect really asks. The API accepts 10 minutes, so that
An has time to choose a password.

**A small naming point.** `pwd` and `otp` are registered `amr` values in RFC 8176. `google` is HiveSpace's own value.

## Interview questions

1. **What is step-up authentication? Give an example.**
   <details><summary>Answer</summary>

   Asking a signed-in user for fresh or stronger proof before a sensitive action. Examples: the current password before
   changing it, a new Google sign-in before setting a first password, a second factor before changing a payout account. It
   limits what a stolen or unattended session can do.
   </details>

2. **Why not use the token's `iat` or `exp`?**
   <details><summary>Answer</summary>

   They describe the **token**. A refresh creates a token with a new `iat` without any user. `auth_time` describes the
   user's sign-in and must be copied unchanged on refresh.
   </details>

3. **How do you force a new sign-in with OIDC?**
   <details><summary>Answer</summary>

   Send `max_age=N` (or `prompt=login`) in the authorize request. The IdP must ask again if the session is older, and the ID
   token must then contain `auth_time`. The client or API **checks** that claim, because the parameter went through the
   browser and could have been removed.
   </details>

4. **Why does HiveSpace answer 403 and not 401?**
   <details><summary>Answer</summary>

   The caller is authenticated; the token is valid. 401 would make the client refresh or sign out, which does not help. A
   403 with the stable code `identity.reauthentication_required` tells the UI exactly what to start. RFC 9470 standardises a
   401 challenge with `insufficient_user_authentication`, which is a good choice for public APIs with many clients.
   </details>

5. **The account has no password and Google is down. Can the user set one?**
   <details><summary>Answer</summary>

   No, and that is right: there is no fresh proof of the accepted kind. An emailed code proves the mailbox, but the design
   accepts only Google here (FR-AUTH-027). They can still sign in with a code and use the shop.
   </details>

## References

- [OpenID Connect Core 1.0](https://openid.net/specs/openid-connect-core-1_0.html) — §3.1.2.1 `max_age`, `prompt`; §2 `auth_time`, `amr`, `acr`.
- [RFC 9470](https://www.rfc-editor.org/rfc/rfc9470) — OAuth 2.0 Step Up Authentication Challenge Protocol.
- [RFC 8176](https://www.rfc-editor.org/rfc/rfc8176) — registered `amr` values.
- [OWASP Authentication Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html) — re-authentication for sensitive features.
