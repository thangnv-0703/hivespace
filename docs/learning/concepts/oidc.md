# OpenID Connect (OIDC)

> Related: [oauth2](oauth2.md) · [pkce](pkce.md) · [bff-pattern](bff-pattern.md) · [jwt](jwt.md) · [sso](sso.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md)
> New to this? Read [OAuth 2.0](oauth2.md) Part 1 first, then this Part 1. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

OpenID Connect is a small addition to OAuth 2.0 that turns it into a **login** system: besides the access token, the
login server also gives the app an **ID token**, a signed note saying "this is user X, they signed in at this time,
and this note is for you".

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Authentication** | Proving **who you are**: "I am Lan" (password, passkey, fingerprint). This is what "log in" means. |
| **Authorization** | Deciding **what you may do**: "Lan may read photos". OAuth 2.0 handles this, not login. |
| **Identity provider (IdP)** | A service whose job is to log users in and tell other apps who they are: Google, Microsoft, or HiveSpace's Identity service. In OIDC it is called the **OpenID Provider (OP)**. |
| **Relying party (RP)** | An app that relies on the IdP to know who the user is. In OIDC words, the OAuth "client". |
| **Claim** | One fact about the user inside a token, written as a name and a value: `"email": "an@example.com"`. |
| **JWT** | "JSON Web Token": a compact string of three parts, `header.payload.signature`, holding JSON claims and a signature. Explained fully in [jwt](jwt.md). |
| **Digital signature** | A value computed from the data with the issuer's **private key**. Anyone with the matching **public key** can check the data was not changed and really came from the issuer. Nobody can create a valid signature without the private key. |
| **Issuer (`iss`)** | The exact URL of the identity provider that made a token, for example `http://localhost:5080/`. |
| **Audience (`aud`)** | Who a token is **for**. A token for app A must be refused by app B. |
| **Session** | The server remembering "this browser is logged in as Lan", usually through a cookie. |
| **Cookie** | A small piece of data a website asks the browser to store and send back on every request to that site. Used to keep you logged in. |

## The story: life without it

OAuth 2.0 alone gives an app an access token to call an API. Many apps used it for login like this:

1. **QuizApp** wants "Log in with PhotoCloud".
2. It runs the OAuth flow, gets an access token, and calls PhotoCloud's `GET /me` API, which returns
   `{"id": 42, "name": "Lan"}`.
3. QuizApp concludes "the user is Lan (id 42)" and logs her in.

The problem is called the **confused deputy**:

1. Lan also uses **EvilGame**, which uses "Log in with PhotoCloud" too. EvilGame receives an access token for Lan's
   account. That is normal.
2. EvilGame's owner now sends **that same access token** to QuizApp's login endpoint (for apps that accept a token
   from the client, which mobile apps often did).
3. QuizApp calls `GET /me` with it, gets "Lan, id 42", and logs the attacker **in as Lan**.

QuizApp never checked **who the token was issued to**. An access token says "the bearer may call the API". It does not
say "this login happened for QuizApp just now".

There was a second problem: every provider had its own `/me` API, with different field names. Each app needed custom
code per provider.

What we want instead:

1. A token whose **only purpose is login**, addressed to **one app** (its `aud` is that app's id).
2. Signed by the identity provider, so the app can check it without trusting the browser.
3. Saying **when** and **how** the user signed in.
4. Standard claim names (`sub`, `email`, `name`) and a standard way to find the provider's endpoints and keys.

That is OpenID Connect.

## The idea in plain words

OAuth gives you a **hotel key card** (the access token): it opens doors, and doors don't care who you are.

OIDC also gives the app a **signed visitor badge** (the ID token): "This is Lan. Checked by reception at 10:02 with a
password. This badge is for QuizApp only; other places must refuse it. Valid until 10:17."

| Picture | OIDC | In HiveSpace |
| :-- | :-- | :-- |
| Reception that checks passports | **OpenID Provider (OP)** | Identity service (OpenIddict) |
| The app that reads the badge | **Relying party (RP)** | The gateway (BFF) |
| The badge | **ID token** | JWT with `sub`, `email`, `name`, `role`... |
| "For QuizApp only" | `aud` = the RP's `client_id` | `hivespace-storefront` or `hivespace-seller` |
| Reception's stamp | Signature, checked with the OP's public keys | ES256 key published at `/.well-known/jwks` |
| The key card | Access token (for APIs) | `aud` = `hivespace-api` |

## Step by step, with real messages

OIDC uses the same authorization code flow as OAuth (see [oauth2](oauth2.md)). It adds a discovery step, the
`openid` scope, a `nonce`, and an `id_token` in the token response.

```mermaid
sequenceDiagram
    participant RP as Relying party (gateway)
    actor B as Browser
    participant OP as OpenID provider (Identity)

    RP->>OP: 0. GET /.well-known/openid-configuration (once, cached)
    OP-->>RP: endpoints, issuer, jwks_uri
    B->>RP: 1. GET /bff/login
    RP-->>B: 2. 302 /connect/authorize?scope=openid ...&nonce=N&state=S
    B->>OP: 3. log in
    OP-->>B: 4. 302 /bff/callback?code=C&state=S
    B->>RP: 5. callback
    RP->>OP: 6. POST /connect/token (code, verifier, secret)
    OP-->>RP: 7. id_token + access_token + refresh_token
    RP->>RP: 8. validate id_token, create the session for sub
```

### Step 0: discovery (the app learns where everything is)

Instead of hard-coding URLs, the RP downloads one JSON file from a fixed path, `/.well-known/openid-configuration`.
Shortened sample:

```json
{
  "issuer": "http://localhost:5080/",
  "authorization_endpoint": "http://localhost:5080/connect/authorize",
  "token_endpoint": "http://localhost:5080/connect/token",
  "end_session_endpoint": "http://localhost:5080/connect/logout",
  "jwks_uri": "http://localhost:5080/.well-known/jwks",
  "scopes_supported": ["openid", "email", "profile", "roles", "offline_access"],
  "id_token_signing_alg_values_supported": ["ES256"]
}
```

| Field | Why the RP needs it |
| :-- | :-- |
| `issuer` | The exact value every token's `iss` must equal |
| `authorization_endpoint`, `token_endpoint` | Where to send the browser, and where to swap the code |
| `jwks_uri` | Where to download the **public keys** to check signatures |
| `end_session_endpoint` | Where to send the browser to log out of the OP |

### Step 2: the authorize request asks for an identity

```http
HTTP/1.1 302 Found
Location: http://localhost:5080/connect/authorize
  ?client_id=hivespace-storefront
  &redirect_uri=http%3A%2F%2Flocalhost%3A5080%2Fbff%2Fcallback
  &response_type=code
  &scope=openid%20email%20profile%20roles%20offline_access
  &state=CfDJ8...
  &nonce=638...
  &code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM
  &code_challenge_method=S256
```

| Parameter | What it adds |
| :-- | :-- |
| `scope=openid` | **This is what makes it OIDC.** Without it you only get OAuth tokens and no ID token |
| `email`, `profile`, `roles` | Ask for those claims in the tokens (`email`, `name`, `role`) |
| `offline_access` | Ask for a refresh token |
| `nonce` | A random value the RP remembers (HiveSpace: in a short-lived nonce cookie). The OP copies it into the ID token. The RP checks it matches, so an old or stolen ID token cannot be replayed into this login |
| `state`, `code_challenge` | Same as OAuth: protects the redirect, and ties the code to this attempt ([pkce](pkce.md)) |

### Steps 3–5: the user logs in at the OP, the code comes back

Same as OAuth. The OP also remembers "Lan has a session" with its own cookie (HiveSpace: `hs.idp`). That is what makes
single sign-on work: the next app that asks gets a code **without a password prompt**.

### Steps 6–7: the token response now includes an ID token

```json
{
  "access_token": "eyJhbGciOiJFUzI1NiIs...",
  "id_token": "eyJhbGciOiJFUzI1NiIs...",
  "refresh_token": "CfDJ8N...",
  "token_type": "Bearer",
  "expires_in": 900
}
```

### Step 8: the RP validates the ID token

Decoded (header and payload are just base64url-encoded JSON; see [jwt](jwt.md)), a HiveSpace-style ID token payload
looks like this (fake values):

```json
{
  "iss": "http://localhost:5080/",
  "sub": "0b6f1c2e-5d4a-4f7e-9a51-3c2d8e7f1a90",
  "aud": "hivespace-storefront",
  "iat": 1796647500,
  "exp": 1796648400,
  "nonce": "638...",
  "auth_time": 1796647490,
  "email": "an@example.com",
  "name": "An Nguyen"
}
```

| Claim | Meaning | What the RP checks |
| :-- | :-- | :-- |
| `iss` | Who issued it | Equals the `issuer` from discovery, exactly |
| `sub` | "Subject": the user's permanent id **at this issuer** | Used as the user's key. Never use email as the key |
| `aud` | Who it is for | Contains **my** `client_id`. This single check stops the confused-deputy attack |
| `iat`, `exp` | Issued at / expires at, in seconds since 1970-01-01 UTC (here 12:45 and 13:00 UTC on 2026-12-07) | `exp` is in the future |
| `nonce` | Copy of the value from step 2 | Equals what I stored for this browser |
| `auth_time` | When the user actually typed credentials | If I asked for `max_age`, not older than that |
| `email`, `name` | Profile claims from the `email` and `profile` scopes | Display only |

Validation order: **signature first** (with a key from `jwks_uri`, algorithm pinned to what you expect), then `iss`,
`aud`, `exp`, `nonce`, `auth_time`. Only then create the session for `sub`.

### Logging out

Deleting the app's cookie is not enough: the OP still has its own session, and the next "Sign in" would log the user
back in without a password. So the RP sends the browser to the OP's `end_session_endpoint`:

```http
HTTP/1.1 302 Found
Location: http://localhost:5080/connect/logout
  ?client_id=hivespace-storefront
  &id_token_hint=eyJhbGciOiJFUzI1NiIs...
  &post_logout_redirect_uri=http%3A%2F%2Flocalhost%3A5080%2F
```

| Parameter | Why |
| :-- | :-- |
| `id_token_hint` | The ID token from login: tells the OP **which** session to end, and proves the request comes from an app it logged in |
| `post_logout_redirect_uri` | Where to go afterwards. Must be pre-registered, so logout can't be used as an open redirect |

Other logout specs exist: **back-channel logout** (the OP calls every app's server to say "user X logged out") and
**front-channel logout** (the OP loads each app's logout page in hidden iframes).

## Worked example

Lan uses the storefront, then opens the seller centre:

| Time (UTC) | What happens |
| :-- | :-- |
| 12:44:50 | Lan signs in on the storefront. Identity sets `hs.idp` (OP session) and records `auth_time` = 12:44:50 |
| 12:45:00 | The gateway gets an ID token with `aud` = `hivespace-storefront`, `exp` = 13:00:00 |
| 12:50 | Lan opens seller.localhost:5080. The seller gateway client starts its own OIDC flow |
| 12:50 | Identity sees `hs.idp` is valid: it issues a code at once. **No password prompt** (SSO) |
| 12:50 | The seller client gets its own ID token, `aud` = `hivespace-seller`, same `sub` |
| 12:55 | Someone copies the storefront ID token and offers it to the seller client: rejected, wrong `aud` |

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "OIDC replaces OAuth." | OIDC **is** OAuth 2.0 plus an ID token and a few extras. Same endpoints, same flow. |
| "The ID token is for calling APIs." | It is for the **app** that requested it. APIs get the access token, whose `aud` is the API. |
| "Email identifies the user." | Emails change and can be reused. `iss` + `sub` is the stable identity. |
| "The ID token is encrypted, so it's secret." | It is signed, not encrypted. Anyone holding it can read it. Signing stops changes, not reading. |
| "Logging out of the app logs out everywhere." | Only if you also end the OP session, and other apps only if you add back-channel logout. |
| "I can skip checking `aud` because the signature is valid." | The signature only proves the OP made it. `aud` proves it was made **for you**. |

## Try it yourself

1. With the AppHost running, open http://localhost:5080/.well-known/openid-configuration. Find `issuer`,
   `jwks_uri` and `end_session_endpoint`.
2. Open http://localhost:5080/.well-known/jwks: the public key(s) that check token signatures. Note `kty: EC` and
   `crv: P-256` (ES256).
3. In DevTools → Network (Preserve log), sign in and find `/connect/authorize`. Confirm `scope` contains `openid` and
   there is a `nonce`.
4. Sign in on the storefront, then open http://seller.localhost:5080 and sign in there: no password is asked. That is
   the shared `hs.idp` session.
5. Click **Sign out** and find the request to `/connect/logout` with `id_token_hint`.

# Part 2 — Reference and interview

## Variants and when to use each

| Flow | `response_type` | Use when |
| :-- | :-- | :-- |
| **Authorization code** (+ PKCE) | `code` | Always the default, for every client type |
| Implicit | `id_token` or `id_token token` | Legacy SPAs only; avoid (tokens in the URL) |
| Hybrid | `code id_token` | Rare: the RP wants the ID token from the front channel before the exchange |

| Scope | Gives |
| :-- | :-- |
| `openid` | Required: makes it OIDC, returns an ID token with `sub` |
| `profile` | `name`, `given_name`, `picture`, `locale`, ... |
| `email` | `email`, `email_verified` |
| `offline_access` | A refresh token that works when the user is not present |

## Security and pitfalls

| Pitfall | Why it is bad | Defence |
| :-- | :-- | :-- |
| Identifying the user by `email` | Emails change and can be reused or unverified at some providers (account takeover) | Key accounts on `iss` + `sub`; link by email only if `email_verified` and you trust the issuer |
| Not checking `aud` | An ID token minted for another app logs into yours | `aud` must contain your `client_id` |
| Not checking `nonce` | A stolen ID token can be replayed into a new login | Send a fresh `nonce`, compare it |
| Sending the ID token to APIs | It is meant for the client; APIs should get access tokens with their own `aud` | ID token for the RP, access token for APIs |
| Accepting `alg: none` or the wrong algorithm | Forged tokens pass | Pin allowed algorithms |
| Trusting `iss` from the token to find keys | Attacker points to their own keys | Configure the issuer; fetch keys only from its discovery document |
| Logout only at the app | The OP session silently signs the user back in | End the OP session too (RP-initiated logout) |

## Compared with neighbours

| | ID token | Access token |
| :-- | :-- | :-- |
| For | The client (RP) | The API (resource server) |
| Audience | `client_id` | The API, e.g. `hivespace-api` |
| Format | Always a JWT | Opaque or JWT (RFC 9068 profile) |
| Proves | Who authenticated, when, how | What the bearer may access |
| Send to APIs? | No | Yes |

| | OIDC | SAML 2.0 |
| :-- | :-- | :-- |
| Format | JSON / JWT | XML, signed assertions |
| Transport | REST, redirects | Browser POST and redirect bindings |
| Good for | Web, SPAs, mobile, APIs | Enterprise SSO into SaaS, legacy |
| API access | Built in (OAuth access tokens) | Not designed for it |

## Applied in HiveSpace

**FEAT-001 — register and sign in.**

- **OP:** Identity with OpenIddict. Discovery at `/.well-known/openid-configuration`, keys at `/.well-known/jwks`,
  end-session at `/connect/logout`
  ([OpenIddictSetup.cs:77-83](../../../services/identity/src/Identity.Api/Oidc/OpenIddictSetup.cs)). The **issuer is
  the public storefront origin** because browsers reach `/connect/*` through the gateway (decision D-7).
- **RP:** the gateway, with ASP.NET's `AddOpenIdConnect`, requesting `openid email profile roles offline_access`
  ([GatewayAuth.cs:65-104](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)). The handler validates the ID token,
  including `nonce`, and `SaveTokens = true` keeps it in the encrypted cookie.
- **Claims:** `sub` (UUID v7 user id), `email`, `email_verified`, `name`, `role`, `lang`, plus `auth_time` and `amr`
  from FEAT-005 ([ConnectEndpoints.cs:114-147](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs)).
  They are reloaded from the database at every token exchange (line 84), so `email_verified` turns true on the next
  refresh after verification (AC-9).
- **Logout:** RP-initiated logout with `id_token_hint` and `post_logout_redirect_uri`
  ([BffEndpoints.cs:68-74](../../../gateway/src/Gateway/Auth/BffEndpoints.cs)). Identity clears its `hs.idp` session
  ([ConnectEndpoints.cs:95-102](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs)). No back-channel
  logout yet.
- **`max_age`** (FEAT-005): for sensitive actions the gateway asks for `max_age=60`, and Identity refuses an IdP session
  whose `auth_time` is older ([ConnectEndpoints.cs:60-61](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs)).

Where HiveSpace departs from the textbook:
- **Claims go into both tokens** (`SetDestinations(AccessToken, IdentityToken)`), and `/bff/user` reads the user's
  details from the **access token**, not the ID token or UserInfo
  ([BffEndpoints.cs:82-102](../../../gateway/src/Gateway/Auth/BffEndpoints.cs)). Purists say a client should not parse
  access tokens. Here the gateway is both the RP and the API edge that must validate access tokens anyway, so one
  validated token is the single source. `GetClaimsFromUserInfoEndpoint = false`; no UserInfo endpoint is configured.
- **Discovery from an internal address:** `MetadataAddress` points at Identity inside the network while the issuer
  stays public, and the authorize URL is rewritten to the public origin (D-7, [GatewayAuth.cs:88-100](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)).
- **SSO across hosts** (ADR-0027): storefront and seller centre are two RPs, and both use the same `hs.idp` OP session,
  so the second sign-in needs no password.

## Interview questions

1. **What does an ID token contain, and how must a client validate it?**
   <details><summary>Answer</summary>

   A signed JWT with at least `iss`, `sub`, `aud`, `exp`, `iat`, plus `nonce` when one was sent, often `auth_time`,
   `amr`, `azp` and profile claims. Validate: signature with a key from the issuer's JWKS and a pinned algorithm; `iss`
   equals the configured issuer; `aud` contains my `client_id`; not expired; `nonce` matches the one I sent; `auth_time`
   satisfies `max_age` if I asked for it.
   </details>

2. **ID token vs access token: which goes where?**
   <details><summary>Answer</summary>

   The **ID token** is for the **client**: it proves who logged in, and its `aud` is the client id. The **access token**
   is for the **API**: its `aud` is the API, and the client should treat it as opaque. Never send an ID token to an API
   as authorization. In HiveSpace the gateway is both the client and the API edge, so it also reads claims from the
   validated access token, a deliberate, explained shortcut.
   </details>

3. **Why identify users by `sub` and not by email?**
   <details><summary>Answer</summary>

   `sub` is stable and unique within an issuer. Email can change, be recycled, or be unverified at some providers. If
   you key accounts on email, an attacker who controls an unverified address at a lax provider could take over the
   matching account. Use `iss` + `sub` as the external identity key. Link by email only when `email_verified` is true and
   you trust the issuer. HiveSpace stores Google logins by provider + subject (FEAT-004).
   </details>

4. **What is the `nonce` for, and how is it different from `state`?**
   <details><summary>Answer</summary>

   `state` protects the **redirect** (the callback belongs to a flow this browser started; login CSRF). `nonce` protects
   the **ID token**: the RP sends a random value, the OP puts it in the ID token, and the RP checks it, so an ID token
   captured elsewhere cannot be replayed into a new login. ASP.NET's OIDC handler manages both, with a nonce cookie and a
   correlation cookie.
   </details>

5. **How does logout work in OIDC, and what did HiveSpace implement?**
   <details><summary>Answer</summary>

   There are several layers: end the **app** session; end the **OP** session (RP-initiated logout: redirect to
   `end_session_endpoint` with `id_token_hint` and `post_logout_redirect_uri`); optionally notify **other apps**
   (back-channel logout tokens sent server to server, or front-channel iframes). Also revoke refresh tokens (RFC 7009).
   HiveSpace revokes the refresh token, deletes the BFF cookie, and does RP-initiated logout so `hs.idp` is cleared. It
   does not implement back-channel logout. Signing out of the storefront does not end the seller centre's own session:
   its cookie and refresh token stay valid (refresh needs no IdP browser session) until the user signs out there or
   the 7-day session ends. Good follow-up to mention, with back-channel logout as the fix.
   </details>

6. **What is `max_age` and when would you use it?**
   <details><summary>Answer</summary>

   An authorize parameter: "the user must have actively authenticated within the last N seconds". If the OP session is
   older, it must ask for credentials again, and the ID token carries `auth_time`. Use it before sensitive actions (change
   password, payouts) so a long-lived session on a shared computer is not enough. HiveSpace uses `max_age=60` for
   re-authentication (FEAT-005).
   </details>

## References

- [OpenID Connect Core 1.0](https://openid.net/specs/openid-connect-core-1_0.html) — flows, ID token, claims, `nonce`, `max_age`.
- [OpenID Connect Discovery 1.0](https://openid.net/specs/openid-connect-discovery-1_0.html) — the `.well-known` metadata.
- [OpenID Connect RP-Initiated Logout 1.0](https://openid.net/specs/openid-connect-rpinitiated-1_0.html) and [Back-Channel Logout 1.0](https://openid.net/specs/openid-connect-backchannel-1_0.html).
- [RFC 9068 — JWT Profile for OAuth 2.0 Access Tokens](https://www.rfc-editor.org/rfc/rfc9068) — how JWT access tokens differ from ID tokens.
- [OpenIddict documentation](https://documentation.openiddict.com/) — the OP library used here.
