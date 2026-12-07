# Refresh tokens and rotation

> Related: [jwt](jwt.md) · [oauth2](oauth2.md) · [bff-pattern](bff-pattern.md) · [oidc](oidc.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-002](../features/FEAT-002-profile-and-language.md)
> New to this? Read [OAuth 2.0](oauth2.md) and [JWT](jwt.md) Part 1 first. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

A refresh token is a long-lived "renewal voucher" that an app uses, only with the login server, to get fresh
short-lived access tokens without asking the user to log in again. **Rotation** means each voucher works **once**: using
it gives you a new one, so a stolen copy quickly becomes useless and its reuse gives the theft away.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Access token** | The short-lived pass sent to APIs on every call. Usually a [JWT](jwt.md) the APIs check by themselves, so it **can't be cancelled** before it expires. HiveSpace: 15 minutes. |
| **Refresh token** | A long-lived credential sent **only to the authorization server's `/token` endpoint**, never to APIs. The server looks it up on every use, so it **can** be cancelled. HiveSpace: 7 days. |
| **Expiry (`exp`)** | The moment a token stops working. |
| **Revoke** | Cancel a token at the server before it expires (RFC 7009 defines a `/revoke` endpoint). |
| **Grant** | A way to get tokens. `grant_type=refresh_token` means "here's my refresh token, give me new tokens". |
| **`offline_access`** | The OIDC scope that asks for a refresh token ("keep access even when I'm not actively logging in"). |
| **Race condition** | A bug where the result depends on which of two simultaneous actions finishes first. |
| **Concurrent requests** | Several HTTP requests in flight at the same time, for example a page loading the cart, the header and recommendations at once. |

## The story: life without it

### Attempt 1: one long-lived access token

HiveSpace gives An an access token valid for **7 days**. Simple: she stays logged in all week.

Then a laptop with a debugging proxy, a log line, or a malware infection exposes that token on Monday. The attacker
can call every API **as An until Sunday**. And because APIs check JWTs by themselves, without asking Identity, even
"log out" or "change password" can't stop it. There is no "off switch".

### Attempt 2: short access token only

Make it 15 minutes. A leak now hurts for at most 15 minutes. But An is thrown back to the login screen every 15
minutes. Nobody would use the shop.

### Attempt 3: short access token + refresh token

- Access token: 15 minutes, sent to APIs.
- Refresh token: 7 days, sent **only** to Identity, which **checks it in its database every time**.

At minute 15, the app quietly sends the refresh token and gets a new access token. An notices nothing. Logout or a
password change revokes the refresh token, and access ends within 15 minutes.

Better, but one hole is left: if the **refresh token** itself is stolen, the attacker can mint access tokens for 7 days,
silently, in parallel with An.

### Attempt 4: rotation

Every time a refresh token is used, Identity issues a **new** refresh token and marks the old one **used**. If anyone
ever presents a used one again, either the app retried or someone copied it. A strict server treats it as theft.

What we want, and now have:

1. Short exposure if an access token leaks (15 minutes).
2. Users stay signed in for days.
3. Sessions can be cancelled (logout, password change).
4. A stolen refresh token works at most once, and the theft becomes visible.

## The idea in plain words

A **ticket book that only ever holds one ticket**:

- Each time you hand in your ticket at the counter, you get a **day pass** (access token) and a **fresh ticket**
  (new refresh token). Your old ticket is stamped "used".
- If someone copied your old ticket and shows up with it, the counter sees the "used" stamp: someone is cheating. It can
  cancel the whole book, so the thief and you must both re-register. You lose a little convenience; the thief loses
  everything.

| Ticket book | Refresh tokens |
| :-- | :-- |
| Day pass | Access token (15 min) |
| The single ticket | Current refresh token |
| "Used" stamp | Redeemed refresh token |
| Whole book | **Token family**: every refresh token descended from one login |
| Cancelling the book | Revoking the family (or the authorization) |
| Book expires after 7 days whatever you do | **Absolute** lifetime (HiveSpace). If each use extended it, that would be **sliding** |

## Step by step, with real messages

```mermaid
sequenceDiagram
    participant C as Client (HiveSpace gateway)
    participant AS as Identity (/connect/token)
    participant API as Services

    C->>API: request with AT1 (valid until 13:00)
    Note over C: 12:59:10, AT1 has < 60 s left
    C->>AS: grant_type=refresh_token & refresh_token=RT1
    AS->>AS: RT1 valid and unused? mark RT1 redeemed
    AS-->>C: AT2 (until 13:14) + RT2
    C->>API: request with AT2
```

### The refresh request

```http
POST /connect/token HTTP/1.1
Host: identity (internal address)
Content-Type: application/x-www-form-urlencoded

grant_type=refresh_token
&refresh_token=CfDJ8N_RT1...
&client_id=hivespace-storefront
&client_secret=****
```

| Parameter | Why it is there |
| :-- | :-- |
| `grant_type=refresh_token` | "I'm renewing, not logging in" |
| `refresh_token` | The current refresh token |
| `client_id`, `client_secret` | Client authentication (HiveSpace sends them in the form body; a `Authorization: Basic` header is the other standard way). Proves the request comes from the gateway, not from whoever found the refresh token |

### The response

```json
{
  "access_token": "eyJhbGciOiJFUzI1NiIs...AT2",
  "refresh_token": "CfDJ8N_RT2...",
  "id_token": "eyJhbGciOiJFUzI1NiIs...",
  "token_type": "Bearer",
  "expires_in": 900
}
```

A **different** `refresh_token` comes back. The client must store it and throw RT1 away. RT1 is now redeemed.

### Reuse detection

```http
POST /connect/token
grant_type=refresh_token&refresh_token=CfDJ8N_RT1...      (RT1 again)
```

```json
{ "error": "invalid_grant", "error_description": "The specified refresh token has already been redeemed." }
```

(The exact description text depends on the server.)

## Worked example

**A normal day**, An's storefront session (times UTC, access token 15 min, refresh 7 days, absolute):

| Time | Event |
| :-- | :-- |
| Mon 09:00:00 | An signs in. Gateway gets AT1 (until 09:15), RT1. Session cookie expires Mon next week 09:00 |
| 09:14:10 | A request arrives; AT1 has < 60 s left. Gateway refreshes with RT1 → AT2 (until 09:29), RT2. RT1 redeemed |
| 09:20 | An closes the laptop |
| 14:00 | An comes back. AT2 long expired; first request refreshes with RT2 → AT3, RT3 |
| Next Mon 09:00 | The 7 days are up. Refresh is refused and the cookie expires. An signs in again (absolute lifetime) |

**Theft with rotation:** an attacker copies RT5 at 10:00.

| Who acts first | What happens |
| :-- | :-- |
| Attacker uses RT5 at 10:01 | Attacker gets AT + RT6. At 10:05 An's gateway uses RT5: already redeemed → reuse detected. The server can revoke the family; RT6 dies too. Attacker had at most one 15-min access token |
| An's gateway uses RT5 first | RT5 is redeemed. When the attacker tries it: `invalid_grant`. Theft detected, attacker gets nothing |

**The race condition**, two requests at once with zero reuse leeway:

| Time | Request A (cart) | Request B (header) |
| :-- | :-- | :-- |
| 09:14:10.000 | AT1 almost expired, refresh with RT1 | AT1 almost expired, refresh with RT1 |
| 09:14:10.050 | Identity: RT1 OK → AT2, RT2 | |
| 09:14:10.060 | | Identity: RT1 already redeemed → `invalid_grant` |
| Result | | Request B looks like theft. The user is **logged out** for no reason |

HiveSpace's fix is **single-flight**: the gateway makes request B wait for request A's refresh and share its result, so
RT1 is sent only once.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "Refresh tokens are just longer access tokens." | They go to a different place (only the authorization server), are checked in its database on every use, and can be revoked. Access tokens go to APIs and usually can't be. |
| "Revoking the refresh token logs the user out immediately." | The current access token works until its `exp` (≤ 15 min in HiveSpace). Revocation stops the **next** refresh. |
| "Rotation makes theft impossible." | It limits a stolen token to one use and makes the theft visible. The attacker may still win one short window. |
| "Sliding sessions are always nicer." | With no cap, a stolen token can be kept alive forever. Sliding needs an absolute maximum anyway. |
| "Refresh means calling refresh when the API returns 401." | That works, but HiveSpace refreshes **before** expiry (60 s early) on the server, so requests don't fail first. |

## Try it yourself

1. Read the server settings in [OpenIddictSetup.cs:94-99](../../../services/identity/src/Identity.Api/Oidc/OpenIddictSetup.cs):
   find the 15-minute access lifetime, the 7-day refresh lifetime, `SetRefreshTokenReuseLeeway(TimeSpan.Zero)` and
   `DisableSlidingRefreshTokenExpiration()`.
2. Read the single-flight code in [SessionTokens.cs](../../../gateway/src/Gateway/Auth/SessionTokens.cs): find the
   `ConcurrentDictionary` of `Lazy<Task<...>>`. Ask yourself why `Lazy` is needed (answer in Part 2).
3. Set a breakpoint in `SessionTokens.cs` where the refresh request is sent. Sign in, wait ~14 minutes (or lower the
   lifetime locally, without committing it), reload a page that makes several API calls, and watch only one refresh
   happen.

# Part 2 — Reference and interview

## Variants and when to use each

| Approach | Use when |
| :-- | :-- |
| **Rotation + reuse detection** | Public clients (SPAs, mobile) that cannot protect a long-lived secret; good for all clients |
| **Sender-constrained refresh tokens** (DPoP RFC 9449, mTLS RFC 8705) | Strongest: the token only works with a key the client holds |
| Non-rotating, confidential client | Acceptable when the token lives only on a trusted server and the client authenticates (RFC 9700 allows it) |
| **Absolute lifetime** | Force a full re-login periodically (HiveSpace: 7 days) |
| **Sliding lifetime** | "Stay signed in while active" apps; pair with a maximum absolute cap |

RFC 9700 says refresh tokens for **public** clients must be sender-constrained or use rotation.

## Security and pitfalls

| Pitfall | Effect | Defence |
| :-- | :-- | :-- |
| **Parallel refresh race** | Two requests at expiry both send RT1; the second looks like reuse and the user is logged out | Single-flight refresh in the client, or a small reuse leeway on the server |
| Network failure after the server rotated | Client never received RT2, retries RT1, gets rejected | Reuse leeway of a few seconds, or idempotent refresh |
| Refresh token stored in the browser | XSS steals a multi-day credential | Keep it server-side (BFF); otherwise rotation + short lifetime |
| No revocation on logout / password change | Old sessions keep refreshing | Revoke at logout (RFC 7009); invalidate on credential change |
| Sliding with no cap | A stolen token kept alive forever | Absolute maximum lifetime |
| Revocation not reaching access tokens | Up to one access-token lifetime of extra access | Short access tokens; deny list for critical routes |

## Compared with neighbours

| | Access token | Refresh token | Session cookie |
| :-- | :-- | :-- | :-- |
| Sent to | APIs | Authorization server only | The app that set it |
| Lifetime (HiveSpace) | 15 min | 7 days | 7 days (`hs.bff.*`) |
| Checked by issuer on each use | No (stateless) | Yes | n/a |
| Revocable | Not before `exp` | Yes | Delete it / server session |

## Applied in HiveSpace

**FEAT-001 — register and sign in.**

- **Server settings:** 15 min access, 7 days refresh, **reuse leeway zero**, sliding expiration disabled; the code
  comment summarises the intent as "7 day refresh tokens that rotate and never slide"
  ([OpenIddictSetup.cs:94-99](../../../services/identity/src/Identity.Api/Oidc/OpenIddictSetup.cs)). The gateway asks
  for `offline_access` to get one ([GatewayAuth.cs:83](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)).
- **Who holds it:** only the gateway, inside the encrypted `hs.bff.*` cookie; the browser never sees it
  ([bff-pattern](bff-pattern.md)). The cookie's absolute 7 days matches the refresh lifetime, and a refresh rewrites the
  cookie but keeps `IssuedUtc` / `ExpiresUtc`, so the session stays absolute
  ([SessionTokens.cs:59-61](../../../gateway/src/Gateway/Auth/SessionTokens.cs)).
- **When it refreshes:** on any request where the access token has under 60 s left
  ([SessionTokens.cs:18, 47-50](../../../gateway/src/Gateway/Auth/SessionTokens.cs)), and on demand after a profile
  change via `POST /bff/session/refresh` (FEAT-002) so new claims show at once.
- **Race protection:** because the leeway is zero, parallel requests must not both spend the same token. A
  `ConcurrentDictionary<refreshToken, Lazy<Task<TokenSet?>>>` makes them share one exchange, and entries expire after
  30 s ([SessionTokens.cs:19-22, 109-119](../../../gateway/src/Gateway/Auth/SessionTokens.cs)). `Lazy` is there because
  `GetOrAdd` may run its value factory more than once under contention; without it, two exchanges could still start.
- **Failure:** if the refresh fails (revoked, expired, Identity down) the gateway signs the cookie out and the request
  gets `401 common.unauthenticated` (lines 52-57).
- **Revocation:** at sign-out the gateway calls `/connect/revoke` with `token_type_hint=refresh_token`
  ([SessionTokens.cs:65-78](../../../gateway/src/Gateway/Auth/SessionTokens.cs)). An unreachable Identity does not
  block logout; the cookie is cleared anyway.
- **Claims stay fresh:** every refresh rebuilds the principal from the database
  ([ConnectEndpoints.cs:84-92](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs)), so a verified
  email, a new role (seller after FEAT-009) or a new name appears within one access-token lifetime.
- **What went wrong:** the first AC-15 test passed without proving anything, because the test's fake Identity accepted
  a refresh token after revocation. The acceptance audit fixed the fake and added a replay test, checked by mutation
  (FEAT-001 §5 item 2).
- **Limits:** single-flight is per gateway process, so two replicas could still race; and an issued access token
  survives logout for up to 15 minutes.

**FEAT-002 — profile and language: a refresh on demand.**

- **Why:** the header name and the UI language come from claims in the access token. After a save they would be stale
  for up to 15 minutes (decision D-4).
- **How:** after a successful save the SPA calls `POST /bff/session/refresh`. The endpoint checks the CSRF header itself
  (the `/v1/*` middleware doesn't cover `/bff/*`) and calls `ForceRefreshAsync`, which skips the 60-second window and
  reuses the single-flight exchange ([BffEndpoints.cs:36-48](../../../gateway/src/Gateway/Auth/BffEndpoints.cs),
  [SessionTokens.cs:27-31](../../../gateway/src/Gateway/Auth/SessionTokens.cs)). Identity rebuilds the claims from the
  database on the exchange, so the new token has the new name and language.
- **The race it exposed:** the single-flight used `GetOrAdd` with a plain task, whose factory can run twice under
  contention and spend the rotating token twice. FEAT-002 wrapped it in `Lazy` ([single-flight](single-flight.md)).
- **If the forced refresh fails** (Identity down, token revoked), the gateway clears the cookie and answers
  `200 {isAuthenticated:false}`: the profile was saved, but the user is signed out. Safe, if harsh.

## Interview questions

1. **Why have both access tokens and refresh tokens? Why not one long-lived access token?**
   <details><summary>Answer</summary>

   Access tokens are sent to every API and usually validated statelessly, so they cannot be recalled and leak more
   easily (more places see them). Keeping them short limits the damage. The refresh token goes only to the authorization
   server, which checks it on every use and can revoke it, so it can safely live longer and keep the user signed in.
   One long-lived access token would mean a leak works for days and logout does nothing.
   </details>

2. **What is refresh token rotation and how does reuse detection work?**
   <details><summary>Answer</summary>

   On every refresh the server issues a **new** refresh token and marks the old one redeemed. If a redeemed token is
   presented again, either the client retried or someone has a copy. A strict server treats it as theft, rejects it, and
   can revoke the whole family, so both attacker and user must sign in again. Net effect: a stolen refresh token is
   usable at most until the legitimate client's next refresh, and the theft becomes visible.
   </details>

3. **Rotation with zero leeway: what goes wrong in a real browser app, and how did you solve it?**
   <details><summary>Answer</summary>

   A page fires several API calls at once. When the access token is about to expire, each request would try to refresh
   with the same refresh token. The first succeeds; the others present a redeemed token and fail, which logs the user
   out at random. HiveSpace's gateway uses **single-flight**: a concurrent dictionary keyed by the refresh token holding
   a `Lazy<Task>`, so concurrent requests await the same exchange and all get the new tokens. It works within one
   process; across replicas you'd add a small leeway, sticky sessions or a distributed lock.
   </details>

4. **Absolute or sliding session lifetime? Which did HiveSpace choose and why?**
   <details><summary>Answer</summary>

   **Absolute** 7 days: sliding expiration is disabled at Identity, and the gateway cookie has `SlidingExpiration =
   false` and keeps its original expiry when refreshed tokens are written back. After 7 days the user signs in again,
   active or not. That caps how long a stolen session can live. Sliding feels nicer for daily users, but needs an
   absolute cap anyway. For a marketplace with payments, a weekly re-login is an acceptable trade.
   </details>

5. **The user changes their password. What should happen to existing refresh tokens?**
   <details><summary>Answer</summary>

   They should stop working, otherwise an attacker who had the old password and a session keeps access. HiveSpace
   (FEAT-003, NFR-SEC-015) does three things. (1) In the same transaction as the new hash, it revokes every OpenIddict
   **authorization** of the user except the current one, and with it all its tokens. Each sign-in creates its own
   authorization, and tokens carry its id (`oi_au_id`). (2) The SPA then calls `POST /bff/session/refresh`, which
   rotates the current session's refresh token, so even the pre-change token of this session is spent. (3) A password
   **stamp** in the `hs.idp` cookie must match the credential's current stamp, so an old IdP session cannot get new
   codes ([ConnectEndpoints.cs:68-70](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs)). Details
   in [FEAT-003's design](../../features/FEAT-003-change-password/technical-design.md).
   </details>

6. **When would you refresh tokens before they expire, on purpose?**
   <details><summary>Answer</summary>

   When the claims inside them must change now: after the user edits data that tokens carry (HiveSpace FEAT-002: name
   and language), after a role is granted (seller onboarding), or after a password change to spend the pre-change
   refresh token (FEAT-003). HiveSpace exposes `POST /bff/session/refresh`, which forces a refresh-token exchange through
   the same single-flight path and returns the new user info. It costs one extra token exchange per change, instead of
   a profile lookup on every page load.
   </details>

## References

- [RFC 6749 §1.5 and §6 — Refresh tokens](https://www.rfc-editor.org/rfc/rfc6749) — the refresh grant.
- [RFC 9700 — OAuth 2.0 Security Best Current Practice](https://www.rfc-editor.org/rfc/rfc9700) — rotation or sender-constraint for public clients.
- [RFC 7009 — Token Revocation](https://www.rfc-editor.org/rfc/rfc7009).
- [RFC 9449 — DPoP](https://www.rfc-editor.org/rfc/rfc9449) — sender-constrained tokens.
- [OpenIddict documentation](https://documentation.openiddict.com/) — token lifetimes, rolling tokens and reuse leeway settings.
