# Session revocation ("sign out everywhere")

> Related: [refresh-token-rotation](refresh-token-rotation.md) · [jwt](jwt.md) · [bff-pattern](bff-pattern.md) · [oidc](oidc.md)
> Applied in: [FEAT-003](../features/FEAT-003-change-password.md), [FEAT-004](../features/FEAT-004-google-sign-in.md), [FEAT-005](../features/FEAT-005-account-hardening.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Session revocation means making a sign-in that already happened **stop working before it would expire by itself**, for
example signing out every other device when the user changes their password.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Session** | "This browser is signed in as An." The server remembers it through something the browser sends on each request: a cookie or a token. |
| **Access token** | A short-lived pass (here 15 minutes) that APIs accept. Often a **JWT**: signed, so an API checks it without asking anyone ([jwt](jwt.md)). |
| **Refresh token** | A long-lived secret used to get a new access token when the old one expires ([refresh-token-rotation](refresh-token-rotation.md)). The server **looks it up** every time it is used. |
| **Self-contained vs reference token** | A self-contained token (JWT) carries its own data and is checked by signature alone. A reference (opaque) token is a random id that must be looked up in a store. |
| **Authorization (OpenIddict)** | OpenIddict's database row for "user X allowed client Y". Every sign-in creates one, and every token of that sign-in points to it (claim `oi_au_id`). |
| **IdP session cookie** | The identity provider's own cookie (`hs.idp` in HiveSpace). While it is valid, the IdP signs the user in again silently, without asking for a password. |
| **Revoked** | Marked as no longer valid. A revoked refresh token is refused the next time it is presented. |
| **Security stamp** | A value that changes whenever the user's credentials change. A cookie that carries an old stamp is treated as signed out. |

## The story: life without it

An uses the same password on HiveSpace and on an old forum. The forum is breached. Mallory signs in to HiveSpace as An
on her laptop.

A day later An gets a strange order email and changes her password. Without revocation:

1. The password table now has the new hash. Mallory can no longer **sign in**.
2. But Mallory is **already** signed in. Her browser holds a BFF cookie with a refresh token that is valid for days.
3. Every 15 minutes her gateway quietly exchanges the refresh token for a new access token. Nothing checks the password.
4. Even if the refresh token were revoked, her browser also holds the IdP cookie `hs.idp` (7 days). When the gateway
   sends her to `/connect/authorize`, the IdP sees a valid session and issues fresh tokens. She is back in within a
   second.

An did the right thing and Mallory still has the account.

What we want instead:

1. Changing the password ends **every other** session, on every device and every app (storefront and seller centre).
2. An's **current** session keeps working, so she is not thrown out for doing the right thing.
3. Mallory cannot get back in through the IdP cookie.
4. All of it happens atomically with the password change: no window where the new password exists and old sessions live.
5. An is told by email.

## The idea in plain words

A hotel changes the locks. The front desk keeps a list of key cards; each card has a number.

| Hotel | Session revocation |
| :-- | :-- |
| Key card | Refresh token (and the session cookie that holds it) |
| The front-desk list of valid card numbers | The token store (OpenIddict's `OpenIddictTokens` and `OpenIddictAuthorizations` tables) |
| Crossing card numbers off the list | Setting their status to `revoked` |
| The card in your hand still opens the door until the door checks the list | A JWT access token works until it expires, because APIs do not check the list |
| The lobby door that lets in "anyone who looks like a guest" | The IdP session cookie, which must also be checked against the new lock (the stamp) |
| Re-coding your own card at the desk | Rotating the current session's refresh token right after the change |

## Step by step, with real messages

```mermaid
sequenceDiagram
    actor A as "An (browser A)"
    participant ID as "Identity"
    participant DB as "Token store"
    actor M as "Mallory (browser B)"

    A->>ID: "PUT /v1/me/password (Bearer token with oi_au_id = auth-A)"
    ID->>DB: "one tx: new hash; authorizations != auth-A → revoked; their tokens → revoked"
    ID-->>A: "204 + new hs.idp (pwd_at = new stamp)"
    A->>ID: "POST /connect/token (A's old refresh token)"
    ID-->>A: "new tokens (old refresh token now redeemed)"
    M->>ID: "POST /connect/token (B's refresh token)"
    ID-->>M: "400 invalid_grant"
    M->>ID: "GET /connect/authorize (old hs.idp, pwd_at = old stamp)"
    ID-->>M: "302 /signin (cookie cleared)"
```

### Step 1: the change request names the current session

The gateway relays An's request with her access token. Inside that token OpenIddict put `oi_au_id`, the id of the
authorization her sign-in created.

```http
PUT /v1/me/password HTTP/1.1
Host: identity.internal
Authorization: Bearer eyJhbGciOiJFUzI1NiIs...FAKE
Content-Type: application/json

{"currentPassword":"hello1234","newPassword":"world5678"}
```

| Part | What it is | Why it is there |
| :-- | :-- | :-- |
| `Authorization: Bearer …` | An's access token | Says who she is (`sub`) and **which session** this is (`oi_au_id`) |
| `currentPassword` | Her old password | A session alone is not proof the owner is present ([step-up](step-up-authentication.md)) |
| `newPassword` | The new one | Checked against the policy before anything changes |

### Step 2: revoke everything except the current session, in one transaction

Before, An's user has two authorizations: one from her browser (`auth-A`) and one from Mallory's laptop (`auth-B`).

```text
OpenIddictAuthorizations                         OpenIddictTokens
Id      Subject  Status                          Id     AuthorizationId  Type           Status
auth-A  an-123   valid                           tok-1  auth-A           refresh_token  valid
auth-B  an-123   valid                           tok-2  auth-B           refresh_token  valid
```

The change sets `auth-B` and `tok-2` to `revoked`, in the **same** database transaction as the new password hash and
the "password changed" event:

```text
auth-A  an-123   valid                           tok-1  auth-A           refresh_token  valid
auth-B  an-123   revoked                         tok-2  auth-B           refresh_token  revoked
```

| Choice | Why |
| :-- | :-- |
| Revoke by **authorization**, not only by token | One sign-in has many tokens over time (rotation); the authorization groups them |
| Keep `auth-A` | An's own session must survive |
| Same transaction as the hash | A crash can never leave "new password, old sessions alive" |

### Step 3: the other device is refused at its next refresh

Mallory's access token still works until it expires (at most 15 minutes): it is a JWT and nobody looks it up. When her
gateway tries to refresh:

```http
POST /connect/token HTTP/1.1
Content-Type: application/x-www-form-urlencoded

grant_type=refresh_token&refresh_token=FAKE-RT-B&client_id=hivespace-seller&client_secret=FAKE
```

```http
HTTP/1.1 400 Bad Request
Content-Type: application/json

{"error":"invalid_grant","error_description":"(OpenIddict's text: the token is no longer valid)"}
```

| Field | Meaning |
| :-- | :-- |
| `invalid_grant` | The standard OAuth error for a refresh token that is expired, revoked or already used (RFC 6749 §5.2) |

The gateway clears Mallory's session cookie and sends her to sign in.

### Step 4: the IdP cookie must not sign her back in

Mallory's browser still has `hs.idp`, issued when she signed in with the old password. It carries a **password stamp**:

```text
hs.idp claims (old):  sub=an-123  name=An  pwd_at=1793520000123
credential now:       updated_at = 2026-11-23T10:42:05.987Z  →  stamp 1795430525987
```

`/connect/authorize` compares the two. They differ, so the cookie counts as **no session**: it is cleared and the
browser goes to `/signin`. An's own browser got a reissued `hs.idp` with the new stamp in the 204 response, so it keeps
working.

### Step 5: An's own pre-change token is spent

A strict rule says "every refresh token issued before the change is rejected", which includes An's `tok-1`. Instead of
revoking it (which would sign her out), the SPA immediately asks for a refresh. That **uses up** `tok-1` (rotation:
each refresh token works once) and gives her `tok-3`. From now on `tok-1` is refused like any other old token.

## Worked example

A timeline for the story, minute by minute (times in UTC):

| Time | Event | An (A) | Mallory (B) |
| :-- | :-- | :-- | :-- |
| 09:00 | Mallory signs in with the leaked password (An last set it on 2026-11-01 08:00:00.123) | — | `auth-B`, `tok-2`, `hs.idp` with `pwd_at=1793520000123` |
| 10:40 | An signs in | `auth-A`, `tok-1` | still working |
| 10:42:05.987 | An changes her password | 204; new `hs.idp` with `pwd_at=1795430525987` | `auth-B`, `tok-2` revoked |
| 10:42:06 | An's SPA forces a refresh | `tok-1` → `tok-3`; `tok-1` now spent | — |
| 10:50 | Mallory clicks around | — | **still works**: her access token is valid until about 10:52 |
| 10:52 | Her access token expires; gateway refreshes with `tok-2` | — | `invalid_grant`; session cleared |
| 10:52 | Gateway redirects her to `/connect/authorize` | — | old `pwd_at` ≠ new stamp → `/signin`, cookie cleared |
| 10:53 | She tries the old password | — | `401 identity.invalid_credentials` |

The stamp is `updated_at` in Unix **milliseconds**: `2026-11-23T10:42:05.987Z` → `1795430525987`. Milliseconds, because
Postgres stores microseconds and .NET stores 100-nanosecond ticks: a full-precision value would not survive the round
trip, and every cookie would look stale.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "Changing the password signs everyone out." | Only if the system revokes sessions. Sessions do not re-check the password by themselves. |
| "Revoking the refresh token cuts the user off immediately." | Only at the next refresh. A JWT access token stays valid until `exp` unless APIs check a store. |
| "Logging out deletes the token everywhere." | Logout clears **this** browser's cookies and maybe revokes **this** session. Other devices need revocation. |
| "Revoking the refresh token is enough." | An IdP session cookie can mint new tokens silently. It needs its own check (a stamp or a server-side session list). |
| "Revoke everything, including my session, to be safe." | Safe but hostile: the user is thrown out for securing their account. Rotate the current session instead. |

## Try it yourself

1. Run the AppHost and sign in to the storefront (`http://localhost:5080`) and the seller centre
   (`http://seller.localhost:5080`) in the same browser. Query `"OpenIddictAuthorizations"` in identitydb: you should see
   two `valid` rows for your user.
2. Change the password on the storefront and query again. Predict which row stays `valid`.
3. In DevTools, copy the `hs.idp` cookie value before the change, then after the change paste it back into a private
   window's cookie jar and open `/connect/authorize?...`. Predict where you land.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | How it works | Use when | Avoid when |
| :-- | :-- | :-- | :-- |
| Revoke refresh tokens / authorizations in the store | Mark rows `revoked`; checked at each refresh | You use short JWT access tokens and can accept a window of minutes | You need instant cut-off |
| Security stamp in the session cookie | Cookie carries a stamp; compare on use | Cookie sessions (ASP.NET Identity's `SecurityStamp`, HiveSpace `pwd_at`) | You cannot afford a lookup on each check |
| Token introspection (RFC 7662) | Resource server asks the AS "is this token active?" each call | Reference tokens, high-risk APIs | High traffic with no cache |
| Deny-list of token ids (`jti`) | APIs reject listed ids until they expire | You need instant revocation of a few JWTs | The list grows large or must be shared across many services |
| Per-user "revoked before" timestamp | APIs reject tokens with `iat` before it | "Sign out everywhere" with JWTs and a cache | Clock skew is not controlled |
| OAuth token revocation endpoint (RFC 7009) | Client tells the AS "revoke this token" | Logout of one client | Revoking sessions the client does not hold |
| OIDC Back-Channel / Front-Channel Logout | The OP notifies each client that a session ended | Many independent apps share one IdP | Few first-party apps (HiveSpace) |

## Security and pitfalls

- **Forgetting the IdP session.** Revoking tokens but not the IdP cookie lets silent re-authentication undo it.
  Defence: a stamp check at authorize, or a server-side session table.
- **Non-atomic revocation.** Calling a revoke API that commits separately from the password change leaves a crash
  window. Defence: one transaction (HiveSpace writes OpenIddict's tables through the shared `DbContext`).
- **Unbounded access-token lifetime.** Long JWTs make revocation meaningless. Keep them short (minutes).
- **Revoking by token instead of by grant.** With rotation, a session has a chain of tokens; revoke the authorization
  (or family) so a token issued a second later is covered too.
- **Comparing timestamps with lost precision.** A stamp compared for equality must round-trip through the database.
- **No notification.** The owner should learn that their password changed and other devices were signed out.

## Compared with neighbours

| | Logout | Session revocation | Token expiry |
| :-- | :-- | :-- | :-- |
| Who triggers it | The user, on this device | The user or the system, for other devices | Time |
| Scope | This session | Any or all sessions of a user | One token |
| Needs server state | Optional | Yes (a store or a stamp) | No |

| | Stateful session (cookie id → server table) | Stateless JWT |
| :-- | :-- | :-- |
| Revoke now | Delete the row: instant | Hard: wait for `exp`, or add state back (introspection, deny-list) |
| Cost per request | A lookup | A signature check |

## Applied in HiveSpace

**FEAT-003 (change password).** `ChangeMyPasswordHandler` changes the hash, calls
`ISessionRevoker.RevokeOtherSessionsAsync(userId, keep: oi_au_id)` and enqueues `PasswordChanged`, then saves once.
`OpenIddictSessionRevoker` loads the user's `valid` authorizations except `keep`, and their `valid`/`inactive` tokens, and
sets them to `revoked` as tracked changes on the shared `IdentityDbContext`
([OpenIddictSessionRevoker.cs](../../../services/identity/src/Identity.Infrastructure/Persistence/OpenIddictSessionRevoker.cs)).
The `pwd_at` stamp in `hs.idp` ([Credential.cs](../../../services/identity/src/Identity.Domain/Users/Credential.cs),
checked in [ConnectEndpoints.cs](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs)) stops silent
re-sign-in. The current session survives by **rotation**: the SPA forces a refresh after the 204. The manager API was
rejected because it saves per call (D-2).

**FEAT-004 (Google sign-in).** Linking Google to an account whose email was never verified removes its password and
revokes **every** authorization (`keep = null`), because nobody proved that password. The stamp rule became an exact
match: a cookie with a `pwd_at` for an account that no longer has a password is also refused.

**FEAT-005 (set a first password).** Setting a password revokes the other sessions the same way as a change, and the
current browser's `hs.idp` is reissued with the new stamp and the same `auth_time`/`amr`.

The residual window: an access token in another browser stays usable for up to 15 minutes. HiveSpace accepts it; the
next step would be a per-user "revoked before" check at the gateway.

## Interview questions

1. **A user changes their password. List everything that must happen to end an attacker's existing session.**
   <details><summary>Answer</summary>

   Revoke the attacker's refresh tokens (by grant or family, not one token); make sure the IdP session cookie cannot
   silently mint new tokens (stamp or server-side session list); accept or close the access-token window (short
   lifetime, or a per-user revoked-before check, or introspection); do it atomically with the hash change; notify the
   owner. Keep the current session, ideally by rotating its tokens rather than exempting them.
   </details>

2. **Why are JWT access tokens hard to revoke, and what are the options?**
   <details><summary>Answer</summary>

   They are validated by signature and `exp` alone, with no lookup, which is their benefit. To revoke early you add
   state back: introspection on each call (RFC 7662), a deny-list of `jti` values, a per-user "not before" timestamp, or
   very short lifetimes plus refresh-token revocation. Each costs a lookup or a cache; pick by how fast the cut-off must
   be.
   </details>

3. **What is a security stamp and how does ASP.NET Core Identity use it?**
   <details><summary>Answer</summary>

   A random value on the user that changes when credentials change. The auth cookie stores it, and
   `SecurityStampValidator` re-checks it against the database periodically (every 30 minutes by default); on a mismatch
   the cookie is rejected. HiveSpace does the same idea with `pwd_at` (the credential's `updated_at` in ms), checked
   every time `/connect/authorize` uses the cookie.
   </details>

4. **Why revoke by OpenIddict authorization rather than by token?**
   <details><summary>Answer</summary>

   With rotation, one sign-in produces a chain of refresh tokens. Revoking only the current token row could miss a token
   being issued at the same moment. The authorization is the grant that all those tokens belong to, and OpenIddict
   rejects any token whose authorization is not `valid`. HiveSpace revokes both, so the tokens are cut off directly and
   through their authorization.
   </details>

5. **How would you add "sign out of all other devices" as a button?**
   <details><summary>Answer</summary>

   Reuse the same port: `RevokeOtherSessionsAsync(userId, keep: current oi_au_id)`, plus bumping a stamp so other IdP
   cookies stop signing in silently (HiveSpace's stamp is tied to the password, so a separate session stamp would be
   needed). Require a recent sign-in, write an audit row, and tell the user how long other devices may still work (the
   access-token lifetime).
   </details>

## References

- [OWASP Session Management Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Session_Management_Cheat_Sheet.html)
  — session expiry, renewal, and invalidating sessions after a password change.
- [RFC 9700 §4.14](https://www.rfc-editor.org/rfc/rfc9700#section-4.14) — refresh-token protection, rotation and reuse.
- [RFC 7009](https://www.rfc-editor.org/rfc/rfc7009) — the OAuth token revocation endpoint.
- [RFC 7662](https://www.rfc-editor.org/rfc/rfc7662) — token introspection.
- [OpenID Connect Back-Channel Logout 1.0](https://openid.net/specs/openid-connect-backchannel-1_0.html) — how an OP tells
  clients that a session ended.
- [ASP.NET Core `SecurityStampValidatorOptions`](https://learn.microsoft.com/dotnet/api/microsoft.aspnetcore.identity.securitystampvalidatoroptions)
  — the stamp check and its validation interval.
- [OpenIddict documentation](https://documentation.openiddict.com/) — authorizations, token entries and their statuses.
