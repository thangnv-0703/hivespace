# Refresh tokens and rotation

> Related: [jwt](jwt.md) · [oauth2](oauth2.md) · [bff-pattern](bff-pattern.md) · [oidc](oidc.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md)

## 1. In one sentence

A refresh token is a long-lived credential the client uses only with the authorization server to get new short-lived
access tokens. **Rotation** means each use returns a new refresh token and kills the old one, so a stolen copy is
quickly useless and its reuse can be detected.

## 2. The problem it solves

There is a tension:
- **Security** wants access tokens to be short-lived, because they are bearer tokens and cannot be recalled.
- **UX** wants users to stay signed in for days.

Refresh tokens resolve it: the access token lives 15 minutes, and the refresh token (7 days) silently gets a new one.
Unlike access tokens, refresh tokens are **checked by the issuer on every use**, so they can be revoked (logout,
password change, ban).

But a refresh token that never changes is a long-lived secret. If it leaks, the attacker can mint access tokens for
days and nobody notices. **Rotation** fixes that.

## 3. Mental model

A **ticket book with one ticket at a time**. Each time you hand in your ticket at the counter you get a fresh ticket
and a day pass. If someone copied your old ticket and shows up with it, the counter knows that ticket was already
handed in: someone is cheating, so it can cancel the whole book.

| Term | Meaning |
| :-- | :-- |
| Refresh token | Credential for `grant_type=refresh_token` at `/token`; never sent to APIs |
| `offline_access` | OIDC scope that asks for a refresh token |
| Rotation | Each refresh returns a new refresh token; the old one is marked redeemed |
| Reuse detection | Presenting an already-redeemed token is treated as theft |
| Token family | All refresh tokens descending from one login; may be revoked together |
| Reuse leeway | Grace period in which a just-redeemed token is still accepted (network retries, races) |
| Absolute vs sliding lifetime | Session ends N days after **login** vs N days after **last use** |

## 4. How it works

```mermaid
sequenceDiagram
    participant C as Client
    participant AS as Authorization server
    participant X as Attacker (stole RT1)

    C->>AS: refresh_token=RT1
    AS-->>C: AT2 + RT2 (RT1 now redeemed)
    X->>AS: refresh_token=RT1
    AS->>AS: RT1 already redeemed: reuse detected
    AS-->>X: invalid_grant (and may revoke RT2 and the family)
    C->>AS: refresh_token=RT2
    AS-->>C: invalid_grant if the family was revoked: user signs in again
```

Either the attacker or the user uses the token first. Whoever comes second triggers detection. In the worst case the
attacker wins one short window, and the legitimate user's next refresh ends the whole session.

## 5. Variants and when to use each

| Approach | Use when |
| :-- | :-- |
| **Rotation + reuse detection** | Public clients (SPAs, mobile) that cannot protect a long-lived secret; good for all clients |
| **Sender-constrained refresh tokens** (DPoP RFC 9449, mTLS RFC 8705) | Strongest: the token only works with a key the client holds |
| Non-rotating, confidential client | Acceptable when the token lives only on a trusted server and the client authenticates (RFC 9700 allows it) |
| **Absolute lifetime** | Force a full re-login periodically (HiveSpace: 7 days) |
| **Sliding lifetime** | "Stay signed in while active" apps; pair with a maximum absolute cap |

RFC 9700 says refresh tokens for **public** clients must be sender-constrained or use rotation.

## 6. Security and pitfalls

| Pitfall | Effect | Defence |
| :-- | :-- | :-- |
| **Parallel refresh race** | Two requests at expiry both send RT1; the second looks like reuse and the user is logged out | Single-flight refresh in the client, or a small reuse leeway on the server |
| Network failure after the server rotated | Client never received RT2, retries RT1, gets rejected | Reuse leeway of a few seconds, or idempotent refresh |
| Refresh token stored in the browser | XSS steals a multi-day credential | Keep it server-side (BFF); otherwise rotation + short lifetime |
| No revocation on logout / password change | Old sessions keep refreshing | Revoke at logout (RFC 7009); invalidate on credential change |
| Sliding with no cap | A stolen token kept alive forever | Absolute maximum lifetime |
| Revocation not reaching access tokens | Up to one access-token lifetime of extra access | Short access tokens; deny list for critical routes |

## 7. Compared with neighbours

| | Access token | Refresh token | Session cookie |
| :-- | :-- | :-- | :-- |
| Sent to | APIs | Authorization server only | The app that set it |
| Lifetime (HiveSpace) | 15 min | 7 days | 7 days (`hs.bff.*`) |
| Checked by issuer on each use | No (stateless) | Yes | n/a |
| Revocable | Not before `exp` | Yes | Delete it / server session |

## 8. Applied in HiveSpace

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

## 9. Interview questions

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

## 10. References

- [RFC 6749 §1.5 and §6 — Refresh tokens](https://www.rfc-editor.org/rfc/rfc6749) — the refresh grant.
- [RFC 9700 — OAuth 2.0 Security Best Current Practice](https://www.rfc-editor.org/rfc/rfc9700) — rotation or sender-constraint for public clients.
- [RFC 7009 — Token Revocation](https://www.rfc-editor.org/rfc/rfc7009).
- [RFC 9449 — DPoP](https://www.rfc-editor.org/rfc/rfc9449) — sender-constrained tokens.
- [OpenIddict documentation](https://documentation.openiddict.com/) — token lifetimes, rolling tokens and reuse leeway settings.
