# Backend-for-Frontend (BFF) for authentication

> Related: [oauth2](oauth2.md) · [oidc](oidc.md) · [pkce](pkce.md) · [csrf](csrf.md) · [cookie-security](cookie-security.md) · [refresh-token-rotation](refresh-token-rotation.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md)

## 1. In one sentence

In the BFF pattern, a small server-side component on the same origin as the SPA is the OAuth/OIDC client: it does the
login, keeps all tokens on the server side, and gives the browser only an HttpOnly session cookie, so JavaScript never
touches a token.

## 2. The problem it solves

A single-page app is a **public client**: everything in its JavaScript, memory and storage is reachable by any script
that runs on the page. If the SPA holds tokens:
- **XSS** (one injected script, one compromised npm dependency) can read them and send them to an attacker, who then
  uses them from anywhere. A stolen refresh token can work for days.
- Storage options are all compromises: `localStorage` is readable by any script; in-memory tokens are lost on reload
  and still readable by a script running in the page.
- Silent renew via hidden iframes breaks as browsers block third-party cookies.

The BFF moves the client role to the server, where tokens can be kept secret, and the browser goes back to the
oldest, best-hardened mechanism: an HttpOnly, Secure, SameSite cookie.

"BFF" also names the more general idea of one backend per frontend for API aggregation; this note is about the
authentication use of it.

## 3. Mental model

A **concierge desk**. Guests (the browser) never hold the master keys (tokens). They show a wristband (HttpOnly
cookie) at the desk, and the concierge (BFF) opens doors (calls APIs) for them using keys kept behind the desk. A
pickpocket in the lobby (XSS) can make the guest walk up to the desk and ask for things while the guest is there, but
cannot steal the keys and use them from outside.

| Term | Meaning | In HiveSpace |
| :-- | :-- | :-- |
| BFF | Server-side OAuth client on the SPA's origin | The YARP gateway ([gateway/src/Gateway](../../../gateway/src/Gateway)) |
| Session cookie | Encrypted, HttpOnly cookie holding (or pointing to) the tokens | `hs.bff.stf` (storefront), `hs.bff.sel` (seller) |
| Login / logout endpoints | Start the OIDC flow / end everything | `/bff/login`, `/bff/logout` |
| User endpoint | Tells the SPA who is signed in, never the token | `/bff/user` |
| Token relay | BFF attaches the access token when proxying API calls | YARP transform adds `Authorization: Bearer` |

## 4. How it works

```mermaid
sequenceDiagram
    actor B as Browser (SPA JS + cookie jar)
    participant F as BFF (same origin)
    participant AS as Authorization server
    participant API as API

    B->>F: GET /bff/login
    F-->>B: 302 AS /authorize (PKCE, state)
    B->>AS: login
    AS-->>B: 302 /bff/callback?code
    B->>F: GET /bff/callback?code
    F->>AS: POST /token (code, verifier, client secret)
    AS-->>F: access + refresh + id token
    F-->>B: Set-Cookie session (HttpOnly, Secure, SameSite)
    B->>F: GET /bff/user (cookie)
    F-->>B: {name, roles} no tokens
    B->>F: POST /api/orders (cookie + CSRF header)
    F->>F: refresh token if near expiry
    F->>API: POST /orders (Authorization: Bearer)
    API-->>F: 201
    F-->>B: 201
```

The BFF has four jobs: **login** (confidential OIDC client with PKCE), **session** (encrypted cookie, server-side
refresh), **proxy** (token relay to APIs), **logout** (revoke, clear cookie, end the IdP session).

## 5. Variants and when to use each

The IETF draft *OAuth 2.0 for Browser-Based Applications* compares three architectures:

| Pattern | Tokens in browser? | Use when |
| :-- | :-- | :-- |
| **BFF** | None | Highest security: commerce, finance, health, anything with sensitive data. Recommended choice for business apps |
| **Token-mediating backend** | Access token only (the backend does the login, keeps the refresh token, hands access tokens to the SPA) | The SPA must call APIs on other origins directly |
| **Browser-based OAuth client** | All tokens, in JS | No backend possible; lower-risk apps; use PKCE, rotation, short lifetimes, DPoP |

Cookie variants: store tokens **in** the encrypted cookie (stateless BFF, cookie can get large, around 4 KB per
cookie; ASP.NET splits it into chunks) or store a **session id** in the cookie and tokens in a server-side store
(Redis), which makes server-side revocation easy.

## 6. Security and pitfalls

| Pitfall | Effect | Defence |
| :-- | :-- | :-- |
| Cookie auth brings back **CSRF** | Another site can trigger state-changing requests with the user's cookie | `SameSite=Lax/Strict`, a required custom header (forces a CORS preflight), `Sec-Fetch-Site` / `Origin` checks |
| Thinking XSS is solved | XSS can still call the BFF *while the user is on the page* (session riding) | CSP, output encoding, dependency hygiene. The BFF removes token **theft**, not XSS |
| Cookie without HttpOnly / Secure | JS or network can read it | `HttpOnly`, `Secure`, and ideally the `__Host-` prefix (forces Secure, Path=/, no Domain) |
| Encryption keys per instance | Each replica cannot read the others' cookies; restarts sign everyone out | Shared, persisted key ring (ASP.NET Data Protection to blob storage / Key Vault) |
| Open redirect on `returnUrl` | Login bounces the user to a phishing site | Accept only local paths |
| Parallel refresh with rotating refresh tokens | Two requests spend one refresh token; one fails and logs the user out | Single-flight refresh, or a small reuse leeway |
| API also exposed without the BFF | Attackers skip the BFF's checks | Services only reachable via the gateway; strip identity headers from clients |

## 7. Compared with neighbours

| | BFF (cookie) | SPA with tokens in memory | SPA with tokens in localStorage | Classic server-rendered session |
| :-- | :-- | :-- | :-- | :-- |
| Token theft by XSS | Not possible | Possible while page is open | Possible, persistent | Not possible |
| Survives reload | Yes | No (needs silent renew) | Yes | Yes |
| CSRF to handle | Yes | No | No | Yes |
| Extra server component | Yes | No | No | It is the server |
| Calls to other-origin APIs | Through the BFF | Direct | Direct | Through the server |

## 8. Applied in HiveSpace

**FEAT-001 — register and sign in.** The YARP gateway is the BFF (ADR-0008).

- **Login:** `GET /bff/login` sanitises `returnUrl` and issues an OIDC challenge
  ([BffEndpoints.cs:20-30](../../../gateway/src/Gateway/Auth/BffEndpoints.cs)). The confidential OIDC client uses PKCE
  and `SaveTokens = true` ([GatewayAuth.cs:65-104](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)).
- **Session cookie:** tokens are stored **inside** the encrypted cookie (stateless variant). HttpOnly, `SameSite=Lax`,
  Secure outside development, absolute 7 days, no sliding
  ([GatewayAuth.cs:53-64](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)). The ASP.NET Data Protection key ring is
  persisted to blob storage so every gateway instance can read every cookie ([GatewayAuth.cs:185-196](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)).
  One host-only cookie per app (ADR-0027).
- **User endpoint:** `/bff/user` returns `{isAuthenticated, userId, email, displayName, roles, language}`, never a
  token, and returns 200 with `isAuthenticated:false` when signed out (D-9)
  ([BffEndpoints.cs:32-34, 82-102](../../../gateway/src/Gateway/Auth/BffEndpoints.cs)).
- **Refresh:** done server-side 60 s before expiry, single-flight per refresh token
  ([SessionTokens.cs:33-63, 109-119](../../../gateway/src/Gateway/Auth/SessionTokens.cs)).
- **Token relay:** the gateway validates the JWT itself, then forwards `Authorization: Bearer` with `X-User-Id` and
  `X-User-Roles`, after stripping any client-sent copies and the BFF cookie
  ([GatewayTransforms.cs:14-48](../../../gateway/src/Gateway/Proxy/GatewayTransforms.cs)).
- **CSRF:** `X-HS-CSRF: 1` required on non-GET `/v1/*`, no CORS configured, plus `Sec-Fetch-Site: same-origin` on the
  logout form post ([GatewayAuth.cs:208-225](../../../gateway/src/Gateway/Auth/GatewayAuth.cs),
  [BffEndpoints.cs:50-56](../../../gateway/src/Gateway/Auth/BffEndpoints.cs)).
- **Logout:** revoke refresh token, delete cookie, RP-initiated logout at Identity
  ([BffEndpoints.cs:51-75](../../../gateway/src/Gateway/Auth/BffEndpoints.cs)).

Where HiveSpace differs or could improve:
- The BFF is **the API gateway itself**, not a separate small service. That saves a hop and a deployable unit, but
  the gateway now owns session state and auth logic.
- Cookie names do not use the `__Host-` prefix (development runs over plain HTTP, where `Secure` cannot be set). A
  production hardening candidate.
- Tokens in the cookie, not a server-side store: no Redis needed, but a copied cookie stays usable until its access
  token expires, and server-side "kill this session" needs extra work (see FEAT-001 §5 item 3).
- The refresh single-flight is per process: correct for one replica only.

## 9. Interview questions

1. **What is the BFF pattern and why use it for an SPA?**
   <details><summary>Answer</summary>

   A server component on the SPA's origin acts as the OAuth/OIDC **confidential client**. It does the login, keeps the
   access and refresh tokens server-side, and gives the browser only an HttpOnly session cookie. API calls go through it,
   and it attaches the access token. Reason: a public SPA cannot keep tokens safe from XSS. With a BFF, an XSS bug cannot
   exfiltrate tokens. It is the approach the IETF browser-apps guidance favours for sensitive apps.
   </details>

2. **The BFF uses cookies again. Doesn't that reintroduce CSRF? How do you handle it?**
   <details><summary>Answer</summary>

   Yes. Cookies are sent automatically, so CSRF must be handled explicitly. HiveSpace layers three defences:
   `SameSite=Lax` cookies (no cookie on cross-site POSTs and sub-requests); a required custom header `X-HS-CSRF: 1` on
   every non-GET `/v1/*` call (a form cannot set it, and a cross-site `fetch` with it needs a CORS preflight, which
   fails because the gateway configures no CORS); and for the logout form, which cannot carry the header, the browser's
   `Sec-Fetch-Site: same-origin`.
   </details>

3. **Does a BFF protect you from XSS?**
   <details><summary>Answer</summary>

   Only from **token theft**. Injected script can still make requests through the BFF with the user's cookie while the
   page is open (session riding): place an order, change a profile. It cannot take a token away and use it later from
   another machine, and the damage ends when the session ends. You still need CSP, escaping and dependency hygiene.
   Re-authentication (`max_age`) for sensitive actions limits session riding further.
   </details>

4. **What breaks when you scale the BFF to several instances?**
   <details><summary>Answer</summary>

   (1) **Cookie encryption keys:** each instance must decrypt every cookie, so the key ring must be shared and persisted
   (HiveSpace: Data Protection keys in blob storage). (2) **Refresh races:** single-flight in memory works per instance;
   two instances can still spend the same rotating refresh token, so you need a reuse leeway, sticky sessions or a
   distributed lock. (3) **Rate limiting** in memory is per instance (HiveSpace notes this as risk R-5). (4) With a
   server-side token store, it must be shared (Redis).
   </details>

5. **Why does `/bff/user` return 200 with `isAuthenticated:false` instead of 401?**
   <details><summary>Answer</summary>

   The SPA calls it on every page load to decide what to show. For a visitor, "not signed in" is a normal state, not
   an error. A 401 would show up as a failed request in monitoring and in the browser console, and HTTP clients and
   interceptors tend to treat it as a failure. Protected API routes still return a real `401 common.unauthenticated`
   (decision D-9).
   </details>

6. **Why did HiveSpace put tokens in the cookie instead of a Redis session store?**
   <details><summary>Answer</summary>

   Simplicity and cost: no extra stateful infrastructure, any gateway instance can serve any request once the key ring is
   shared, and the solo-builder and budget constraints matter here. Trade-offs: bigger cookies (chunked), and no
   server-side "revoke this session now": a copied cookie works until its access token expires (≤15 min) because the
   refresh token is revoked at logout. A Redis session store would allow instant revocation and small cookies, at the
   cost of one more dependency on the hot path.
   </details>

## 10. References

- [OAuth 2.0 for Browser-Based Applications (IETF draft)](https://datatracker.ietf.org/doc/draft-ietf-oauth-browser-based-apps/) — the BFF, token-mediating backend and browser-client patterns compared.
- [RFC 9700 — OAuth 2.0 Security Best Current Practice](https://www.rfc-editor.org/rfc/rfc9700) — threats to tokens in browsers.
- [OWASP CSRF Prevention Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Cross-Site_Request_Forgery_Prevention_Cheat_Sheet.html) — custom headers, SameSite, Fetch Metadata.
- [MDN — Set-Cookie (HttpOnly, SameSite, `__Host-` prefix)](https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Set-Cookie).
- [ASP.NET Core Data Protection](https://learn.microsoft.com/aspnet/core/security/data-protection/introduction) — how the cookie is encrypted and why keys must be shared.
