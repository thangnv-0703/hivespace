# OpenID Connect (OIDC)

> Related: [oauth2](oauth2.md) · [pkce](pkce.md) · [bff-pattern](bff-pattern.md) · [jwt](jwt.md) · [sso](sso.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md)

## 1. In one sentence

OpenID Connect is an identity layer on top of OAuth 2.0: adding the `openid` scope makes the authorization server also
return a signed **ID token** that tells the client *who* signed in, *when* and *how*.

## 2. The problem it solves

OAuth 2.0 gives a client an access token for an API, but no standard way to learn the user's identity. Before OIDC,
every provider invented its own "who am I" endpoint, and many apps did "login with OAuth" unsafely: they took any
access token as proof of identity. An access token issued to **another** app could then be replayed to log in as the
victim (the confused deputy problem).

OIDC standardises:
- the **ID token**: a JWT for the client, with `aud` = that client's id, so it cannot be reused elsewhere;
- standard **claims** (`sub`, `email`, `name`, ...) and **scopes** (`profile`, `email`, ...);
- a **UserInfo** endpoint;
- **discovery** (`/.well-known/openid-configuration`) and **keys** (JWKS), so clients configure themselves;
- **logout** and session specs.

## 3. Mental model

OAuth gives you a **hotel key card** (access token) that opens doors. OIDC also gives you a **stamped visitor badge**
(ID token) addressed to you: "This is Thang, verified by Reception at 10:02 using a password, valid for this client
only". Doors use the card; the client reads the badge.

| Term | Meaning |
| :-- | :-- |
| OpenID Provider (OP) | The OAuth authorization server that also does OIDC (Identity) |
| Relying Party (RP) | The OIDC client (the gateway BFF) |
| ID token | JWT for the RP: `iss`, `sub`, `aud`, `exp`, `iat`, `nonce`, `auth_time`, `amr`, ... |
| `sub` | Stable, unique user id **within the issuer**. Identify users by `iss` + `sub`, never by email |
| `nonce` | Random value from the RP, echoed in the ID token, binds the token to this login (replay protection) |
| `auth_time` / `max_age` | When the user last actively authenticated / how old that may be |
| `amr` / `acr` | Authentication methods used (`pwd`, `otp`, `mfa`) / assurance level |
| UserInfo | Endpoint returning claims for an access token |
| Discovery | JSON metadata: endpoints, supported algorithms, `jwks_uri` |

## 4. How it works

The OIDC authorization code flow is the OAuth code flow with three additions: `scope=openid`, a `nonce`, and an
`id_token` in the token response.

```mermaid
sequenceDiagram
    participant RP as Relying party (client)
    actor U as Browser
    participant OP as OpenID provider

    RP->>OP: GET /.well-known/openid-configuration (once, cached)
    OP-->>RP: issuer, authorization_endpoint, token_endpoint, jwks_uri, ...
    RP-->>U: 302 /authorize?scope=openid email profile&nonce=N&state=S&code_challenge=...
    U->>OP: authenticate
    OP-->>U: 302 callback?code=C&state=S
    U->>RP: callback
    RP->>OP: POST /token (code, verifier, client auth)
    OP-->>RP: id_token, access_token, refresh_token
    RP->>RP: validate id_token: signature (JWKS), iss, aud = my client_id, exp, nonce = N
    RP->>RP: create local session for iss + sub
```

ID token validation, in order: signature with a key from the JWKS (algorithm pinned); `iss` equals the discovered
issuer exactly; `aud` contains this client id (and `azp` if several audiences); `exp` in the future; `nonce` equals the
one sent; `auth_time` within `max_age` if it was requested.

**Logout** has several specs:
- **RP-Initiated Logout:** the RP redirects to the OP's `end_session_endpoint` with `id_token_hint` and
  `post_logout_redirect_uri`; the OP ends its session.
- **Back-Channel Logout:** the OP POSTs a signed *logout token* to each RP's server, so all apps sign out (reliable,
  no browser needed).
- **Front-Channel Logout:** the OP loads each RP's logout URL in hidden iframes (fragile with third-party cookie
  blocking).

## 5. Variants and when to use each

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

## 6. Security and pitfalls

| Pitfall | Why it is bad | Defence |
| :-- | :-- | :-- |
| Identifying the user by `email` | Emails change and can be reused or unverified at some providers (account takeover) | Key accounts on `iss` + `sub`; link by email only if `email_verified` and you trust the issuer |
| Not checking `aud` | An ID token minted for another app logs into yours | `aud` must contain your `client_id` |
| Not checking `nonce` | A stolen ID token can be replayed into a new login | Send a fresh `nonce`, compare it |
| Sending the ID token to APIs | It is meant for the client; APIs should get access tokens with their own `aud` | ID token for the RP, access token for APIs |
| Accepting `alg: none` or the wrong algorithm | Forged tokens pass | Pin allowed algorithms |
| Trusting `iss` from the token to find keys | Attacker points to their own keys | Configure the issuer; fetch keys only from its discovery document |
| Logout only at the app | The OP session silently signs the user back in | End the OP session too (RP-initiated logout) |

## 7. Compared with neighbours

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

## 8. Applied in HiveSpace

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

## 9. Interview questions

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

## 10. References

- [OpenID Connect Core 1.0](https://openid.net/specs/openid-connect-core-1_0.html) — flows, ID token, claims, `nonce`, `max_age`.
- [OpenID Connect Discovery 1.0](https://openid.net/specs/openid-connect-discovery-1_0.html) — the `.well-known` metadata.
- [OpenID Connect RP-Initiated Logout 1.0](https://openid.net/specs/openid-connect-rpinitiated-1_0.html) and [Back-Channel Logout 1.0](https://openid.net/specs/openid-connect-backchannel-1_0.html).
- [RFC 9068 — JWT Profile for OAuth 2.0 Access Tokens](https://www.rfc-editor.org/rfc/rfc9068) — how JWT access tokens differ from ID tokens.
- [OpenIddict documentation](https://documentation.openiddict.com/) — the OP library used here.
