# FEAT-001 — Register, verify email, sign in and sign out: what I learned

> Built: 2026-11-20 (PR #1, commit `ddab0a9`) · Status: accepted ·
> Design: [technical-design](../../features/FEAT-001-register-and-sign-in/technical-design.md) ·
> Acceptance: [acceptance-report](../../features/FEAT-001-register-and-sign-in/acceptance-report.md) ·
> Decisions: [ADR-0008](../../adr/0008-oidc-identity-and-bff-gateway.md), [ADR-0002](../../adr/0002-event-bus-abstraction-outbox-inbox.md), [ADR-0027](../../adr/0027-seller-centre-own-host-and-oidc-client.md)

Note: the code has grown since FEAT-001 (lockout and `max_age` re-auth from FEAT-005, password stamps from FEAT-003/004,
the second OIDC client from ADR-0027). Links point at today's code; those later parts are marked when they appear.

New to these terms? Read Part 1 ("Learn it from scratch") of each concept note first, in this order:
[OAuth 2.0](../concepts/oauth2.md) → [OIDC](../concepts/oidc.md) → [PKCE](../concepts/pkce.md) →
[JWT](../concepts/jwt.md) → [refresh tokens](../concepts/refresh-token-rotation.md) → [BFF](../concepts/bff-pattern.md).

## 1. The 60-second pitch

- **Situation:** HiveSpace is a microservice marketplace (storefront plus seller centre). Every later feature needs a
  signed-in user with roles, so authentication had to come first and had to be secure from day one.
- **Task:** build register → verify email → sign in → sign out, with our own identity provider, without ever putting
  tokens in the browser, and send the verification email through a different service (Python) without losing or
  duplicating it.
- **Action:**
  1. An **OpenID Connect provider** (OpenIddict in the Identity service) issuing 15-minute ES256 JWT access tokens and
     7-day **rotating refresh tokens**, using the **authorization code flow with PKCE**.
  2. The gateway acts as a **Backend-for-Frontend (BFF)**: it is the confidential OIDC client, keeps tokens in an
     encrypted HttpOnly cookie, refreshes them silently, validates the JWT itself against the JWKS and relays it to
     services. The SPA only sees `/bff/user`.
  3. Registration writes the user and a `UserRegistered` event in **one transaction (transactional outbox)**; the
     Notification service consumes it **idempotently (inbox)** and sends exactly one email.
  4. Passwords hashed with **Argon2id**; email-verification tokens stored only as a SHA-256 hash; same error and similar
     timing for unknown email vs wrong password (**no user enumeration**); CSRF header; open-redirect checks.
- **Result:** 19 acceptance criteria, all covered by unit, integration, Gherkin contract, system and Playwright tests,
  accepted on 2026-11-20. Later the seller centre got its own host and client, and **SSO between the two hosts** worked
  with no change to the protocol design.

## 2. Concepts used

| Concept | Role in this feature | Note |
| :-- | :-- | :-- |
| OAuth 2.0 | Delegation framework: client, authorization server, tokens, grants | [oauth2](../concepts/oauth2.md) |
| OpenID Connect | Identity layer on OAuth: ID token, discovery, `sub`, end-session | [oidc](../concepts/oidc.md) |
| Authorization code + PKCE | The only grant the browser flow uses; PKCE required even for a confidential client | [pkce](../concepts/pkce.md) |
| Backend-for-Frontend (BFF) | Gateway holds tokens; browser holds only an encrypted cookie | [bff-pattern](../concepts/bff-pattern.md) |
| JWT, JWS, JWKS | Access token format; gateway checks ES256 signature with keys from `/.well-known/jwks` | [jwt](../concepts/jwt.md) |
| Refresh tokens and rotation | Short access token, long session; each refresh issues a new refresh token, reuse leeway 0 | [refresh-token-rotation](../concepts/refresh-token-rotation.md) |
| Single sign-on (SSO) | Identity's `hs.idp` session shared by the storefront and seller clients | [sso](../concepts/sso.md) |
| Session cookies vs tokens | Two cookies: `hs.idp` (IdP session) and `hs.bff.*` (app session, holds tokens) | [cookie-security](../concepts/cookie-security.md) |
| Password hashing | Argon2id, PHC string, OWASP minimum parameters, dummy hash for timing | [password-hashing](../concepts/password-hashing.md) |
| CSRF protection | Custom header `X-HS-CSRF: 1` plus `SameSite=Lax`; `Sec-Fetch-Site` for the logout form | [csrf](../concepts/csrf.md) |
| Open redirect and user enumeration | `returnUrl` must be local; one error for every sign-in failure | [auth-attack-defences](../concepts/auth-attack-defences.md) |
| Transactional outbox | User row and event row in one DB transaction; relay publishes later | [outbox-pattern](../concepts/outbox-pattern.md) |
| Idempotent consumer (inbox) | `(event_id, consumer)` primary key turns at-least-once into effectively-once | [idempotent-consumer](../concepts/idempotent-consumer.md) |
| One-time tokens | Verification link token: 32 random bytes, only its hash stored, 24 h expiry | [secure-random-tokens](../concepts/secure-random-tokens.md) |

## 3. How it works in HiveSpace

### 3.1 Flow — register and verify

```mermaid
sequenceDiagram
    actor B as Browser (storefront SPA)
    participant G as Gateway
    participant I as Identity
    participant DB as identitydb
    participant SB as Service Bus
    participant N as Notification (Python)
    participant M as Mailpit

    B->>G: POST /v1/users (X-HS-CSRF: 1, Accept-Language)
    G->>I: proxy (anonymous route)
    I->>I: validate all rules at once, Argon2id hash
    I->>DB: one transaction: user, credential, Buyer role, token HASH, outbox row
    I-->>B: 201 userId
    loop every 1 s
        I->>DB: read unsent outbox rows
        I->>SB: publish UserRegistered (plain token inside)
        I->>DB: mark sent_at
    end
    SB->>N: deliver (at least once)
    N->>N: one transaction: inbox row, contact upsert, email_records pending
    N->>M: send email after commit, mark sent or failed
    B->>G: POST /v1/users/verify-email {token}
    G->>I: proxy
    I->>DB: find by SHA-256(token), check expiry, mark used
    I-->>B: 204
```

### 3.2 Flow — sign in (OIDC code + PKCE through the BFF)

```mermaid
sequenceDiagram
    actor B as Browser
    participant G as Gateway (BFF, OIDC client)
    participant I as Identity (OpenIddict)

    B->>G: GET /bff/login?returnUrl=/cart
    G-->>B: 302 /connect/authorize (code_challenge, state, nonce)
    B->>I: GET /connect/authorize (via gateway, no hs.idp yet)
    I-->>B: 302 /signin?returnUrl=/connect/authorize...
    B->>I: POST /v1/users/sign-in {email, password, returnUrl}
    I-->>B: 200 redirectUrl + Set-Cookie hs.idp
    B->>I: GET /connect/authorize (hs.idp present)
    I-->>B: 302 /bff/callback?code=...&state=...
    B->>G: GET /bff/callback
    G->>I: POST /connect/token (code, code_verifier, client secret) server to server
    I-->>G: access token 15 min, refresh token 7 d, id token
    G-->>B: Set-Cookie hs.bff.stf (encrypted, HttpOnly), 302 /cart
    B->>G: GET /v1/... (cookie only)
    G->>G: refresh if under 60 s left, validate JWT via JWKS
    G->>I: proxied call with Authorization: Bearer, X-User-Id, X-User-Roles
```

### 3.3 Walkthrough

**Registration**

1. **Validation collects every failure.** [RegisterUserHandler.cs:30-47](../../../services/identity/src/Identity.Application/Features/Registration/RegisterUserHandler.cs)
   builds a list of violations from the `Email` and `DisplayName` value objects and
   [PasswordPolicy.cs:11](../../../services/identity/src/Identity.Domain/Users/PasswordPolicy.cs) and returns them all
   in one `400 common.validation_failed`, so the form can show every problem at once.
2. **Password hashing.** [Argon2idPasswordHasher.cs:25-32](../../../services/identity/src/Identity.Infrastructure/Security/Argon2idPasswordHasher.cs):
   16-byte random salt, 19 MiB memory, 2 iterations, 1 lane (the OWASP minimum), stored as a self-describing PHC string
   `$argon2id$v=19$m=19456,t=2,p=1$salt$hash`, so the parameters can be raised later without breaking old hashes.
3. **Verification token.** [Sha256TokenGenerator.cs:10-16](../../../services/identity/src/Identity.Infrastructure/Security/Sha256TokenGenerator.cs):
   32 bytes from a CSPRNG, base64url for the link. Only `SHA-256(token)` goes into the database. If the DB leaks, the
   attacker cannot verify emails. A fast hash is enough here, unlike passwords, because the token has 256 bits of entropy.
4. **One transaction, user and event.** [RegisterUserHandler.cs:60-74](../../../services/identity/src/Identity.Application/Features/Registration/RegisterUserHandler.cs)
   adds user, credential, token and an outbox row, then calls `SaveChangesAsync` once. Two concurrent registrations hit
   the unique index on `normalized_email`, and the loser gets `409 identity.email_in_use`. The check before the insert is
   only for a nice error message. The index is what makes it correct.
5. **Outbox relay.** [Outbox.cs:146-216](../../../libs/dotnet/HiveSpace.BuildingBlocks.Messaging/Outbox.cs) polls
   every second, publishes unsent rows in batches, then sets `SentAt`. If the broker is down, registration still answers
   201 and the event goes out later. If the process crashes after publishing but before saving `SentAt`, the event is
   sent twice, so delivery is **at least once**. A cleanup job deletes sent rows after 24 h because they contain the
   plain token (risk R-6).
6. **Idempotent consumer.** [dispatch.py:26-49](../../../services/notification/src/notification/dispatch.py): in one
   transaction, insert the inbox row ([inbox.py:29-38](../../../libs/python/hivespace_common/src/hivespace_common/inbox.py)),
   upsert the contact and insert a `pending` email record with a unique `(event_id, template)`
   ([service.py:161-192](../../../services/notification/src/notification/features/emails/service.py)). A duplicate
   delivery conflicts and is skipped. The email is sent **after** commit; a failed send is recorded as `failed` with the
   exception type only, because SMTP error text could echo the token.
7. **Verify.** [VerifyEmailHandler.cs:17-46](../../../services/identity/src/Identity.Application/Features/Registration/VerifyEmailHandler.cs)
   hashes the presented token, looks it up, and checks it with
   [VerificationToken.cs](../../../services/identity/src/Identity.Domain/Verification/VerificationToken.cs) (expired,
   used or invalidated by a resend).

**Sign in**

8. **BFF starts the OIDC challenge.** [BffEndpoints.cs:20-30](../../../gateway/src/Gateway/Auth/BffEndpoints.cs) sanitises
   `returnUrl` with `LocalPath.OrHome` ([BffEndpoints.cs:105-117](../../../gateway/src/Gateway/Auth/BffEndpoints.cs):
   rejects `//evil.com`, `/\evil.com` and CR/LF) and returns `Results.Challenge`. The ASP.NET OIDC handler is configured in
   [GatewayAuth.cs:65-104](../../../gateway/src/Gateway/Auth/GatewayAuth.cs): `ResponseType = "code"`, `UsePkce = true`,
   scopes `openid email profile roles offline_access`, `SaveTokens = true`.
9. **Identity's authorize endpoint.** [ConnectEndpoints.cs:30-54](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs):
   no `hs.idp` session → redirect to the storefront's `/signin` page with the full authorize URL as `returnUrl`.
   *Differs from the textbook:* the login page is an SPA page, not a page served by the IdP (decision D-1). It still
   works because the gateway serves both on the same origin, so `hs.idp` is a first-party cookie.
10. **Password sign-in.** [SignInHandler.cs:31-65](../../../services/identity/src/Identity.Application/Features/Registration/SignInHandler.cs):
    always runs one Argon2id verification, against a dummy hash when the user has no credential (line 49), so unknown
    email and wrong password take about the same time and return the same `401 identity.invalid_credentials`. Then
    [UsersEndpoints.cs:60-64](../../../services/identity/src/Identity.Api/Endpoints/UsersEndpoints.cs) sets the
    `hs.idp` cookie. `SafeRedirect` (line 68) only accepts `/connect/authorize...` as the next hop. *(Lockout and audit
    in the same handler came with FEAT-005.)*
11. **Code issued, then exchanged server to server.** With the session present, authorize builds the principal
    ([ConnectEndpoints.cs:114-147](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs): `sub`,
    `email`, `email_verified`, `name`, `role`, `lang`, audience `hivespace-api`) and OpenIddict returns a code. The
    gateway's callback exchanges it at `/connect/token` with the **code verifier and the client secret**. Claims are
    reloaded from the database on every exchange (line 84), so a newly verified email shows up on the next refresh.
12. **Server configuration.** [OpenIddictSetup.cs:73-119](../../../services/identity/src/Identity.Api/Oidc/OpenIddictSetup.cs):
    code + refresh flows only, `RequireProofKeyForCodeExchange`, 15 min / 7 days, `SetRefreshTokenReuseLeeway(Zero)`,
    no sliding expiry, ES256 signing key from PEM configuration, and `DisableAccessTokenEncryption` *(differs from the
    OpenIddict default: access tokens are left unencrypted so the gateway can validate them with the public JWKS).*
    Clients are seeded from configuration as confidential, PKCE required, implicit consent (first-party).
13. **Issuer vs internal address.** The issuer is the public origin (`http://localhost:5080`), but the gateway fetches
    discovery from Identity's internal address (`MetadataAddress`) and rewrites the authorize URL to the public origin
    ([GatewayAuth.cs:88-100](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)). This is a common container-networking
    problem: the browser and the backend reach the same IdP at different URLs, but `iss` must be one value.

**Every request after sign-in**

14. **Silent refresh with single-flight.** [SessionTokens.cs:33-63](../../../gateway/src/Gateway/Auth/SessionTokens.cs):
    if the access token expires in under 60 s, refresh first and rewrite the cookie. Because refresh tokens rotate with
    zero reuse leeway, two parallel requests carrying the same old cookie would both try to spend the same refresh token,
    and the second would fail and log the user out. The `ConcurrentDictionary<string, Lazy<Task>>` at lines 21-22 and
    109-119 makes them share one exchange. The `Lazy` matters because `GetOrAdd` can run its factory twice.
15. **JWT validation at the gateway.** [AccessTokenValidator.cs:32-68](../../../gateway/src/Gateway/Auth/AccessTokenValidator.cs):
    issuer, audience, lifetime (5 s skew), **algorithm pinned to ES256**, keys from the JWKS. On an unknown `kid` it
    refreshes the JWKS once, which handles key rotation.
16. **Token relay and header hygiene.** [GatewayTransforms.cs:14-48](../../../gateway/src/Gateway/Proxy/GatewayTransforms.cs)
    first **removes** any inbound `X-User-Id`, `X-User-Roles` and `Authorization`, then adds the validated values, and
    strips the `hs.bff*` cookie so services never see it. Without the removal, any client could claim to be any user.
17. **Default deny and CSRF.** [GatewayAuth.cs:199-225](../../../gateway/src/Gateway/Auth/GatewayAuth.cs): every proxy
    route without an explicit policy becomes `authenticated`, and every non-GET `/v1/*` call needs `X-HS-CSRF: 1`. A
    cross-site form cannot set a custom header, and a cross-site `fetch` with one triggers a CORS preflight. The gateway
    configures no CORS at all, so that preflight fails.

**Sign out**

18. [BffEndpoints.cs:51-75](../../../gateway/src/Gateway/Auth/BffEndpoints.cs): accepts only `Sec-Fetch-Site: same-origin`
    (a plain form POST cannot add the CSRF header), **revokes the refresh token** at `/connect/revoke` (RFC 7009),
    deletes the BFF cookie, then redirects to Identity's `/connect/logout` (OIDC RP-initiated logout with
    `id_token_hint`), which clears `hs.idp` ([ConnectEndpoints.cs:95-102](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs)).
    Without that last step, the next `/bff/login` would silently sign the user back in from the IdP session.

## 4. Decisions and trade-offs

| Decision | Alternatives considered | Why this one | Cost accepted | Source |
| :-- | :-- | :-- | :-- | :-- |
| Run our own OIDC provider (OpenIddict) | Auth0/Entra/Keycloak; plain cookie auth with no OAuth | Learning goal; full control; no per-user cost (NFR-COST-001) | We own security bugs, key management and upgrades | ADR-0008 |
| BFF: tokens stay in the gateway | SPA as a public client holding tokens in memory or localStorage | No token reachable by XSS; refresh tokens stay server-side; matches the IETF browser-apps guidance | Gateway is stateful-ish (cookie encryption keys shared via Data Protection in blob storage); CSRF must be handled | ADR-0008, design §3.3 |
| PKCE even though the client is confidential | Code flow with client secret only | Protects against code injection and interception; OAuth 2.1 and RFC 9700 recommend it for all clients | A few lines of config | design §3.2 |
| 15 min access JWT + 7 day rotating refresh | Long-lived access token; server-side sessions only | Stateless validation at the gateway and in services, short exposure if a token leaks | Logout does not kill an access token already issued (up to 15 min) | NFR-SEC-004 |
| Gateway validates the JWT itself | Only services validate; or introspection on every call | One place rejects bad tokens (FR-AUTH-015); no call to Identity per request | Access tokens must be unencrypted JWS | design §3.4 |
| Sign-in pages in the SPA, not IdP-hosted | Razor pages inside Identity (ADR-0008 originally) | One UI stack and one design system | IdP has to redirect to a storefront route; ADR text needed an amendment | D-1 |
| Argon2id via Konscious behind `IPasswordHasher` | bcrypt; ASP.NET Core Identity's hasher and stores | Memory-hard (GPU-resistant); keeps the domain free of `IdentityUser` | Manual PHC parsing; parameters must be checked on the container size | D-3 |
| Outbox + inbox instead of calling Notification directly | gRPC call during registration; publish to the broker directly after commit | Registration never fails or slows down because email is down; no lost event between DB commit and publish | Eventual consistency (email arrives a second or two later); duplicates must be handled | ADR-0002 |
| Plain token inside the event | Event carries only `userId`; Notification asks Identity for a link | Notification can build the link without a sync call | A secret travels through the broker; mitigated by no logging, 24 h outbox cleanup, nothing stored in Notification | R-6, design §3.6 |
| Separate `VerificationEmailRequested` event for resend | Re-publish `UserRegistered` | Consumers that treat `UserRegistered` as "new account" are not triggered again | One more event schema | D-6 |
| `/bff/user` returns 200 `{isAuthenticated:false}` | 401 when signed out | The SPA probes on every page load; a signed-out visitor is not an error | Slightly unusual API | D-9 |
| Two OIDC clients, one per host, sharing one IdP session | One client and one cookie domain for both apps | Host-only cookies per app; SSO comes from `hs.idp` | Two secrets and two callback paths | ADR-0027 |

## 5. What went wrong / gotchas

1. **The inbox never detected duplicates.** *Symptom:* while building the email feature, dedupe tests behaved as if
   every event was new. *Root cause:* `hivespace_common.inbox.record` used `rowcount` after
   `INSERT ... ON CONFLICT DO NOTHING`, and psycopg through SQLAlchemy reports `-1` there. *Fix:* use `RETURNING` and
   check whether a row came back ([inbox.py:37-38](../../../libs/python/hivespace_common/src/hivespace_common/inbox.py)),
   and the same in `emails.prepare`. *Lesson:* idempotency code must have a test that delivers the same event twice;
   driver details can silently break "exactly once".
2. **A test that could not fail (AC-15).** *Symptom:* the sign-out test passed, but it only checked that the client's
   cookie jar was empty. The fake Identity accepted a refresh token even after it was revoked, so replaying the pre-logout
   cookie was never exercised. *Fix (acceptance step):* the fake honours revocation, and a new test captures the cookie
   before sign-out, replays it with a near-expiry access token and expects 401. A **mutation check** (ignore revocation
   → test fails) proved it works. *Lesson:* test the attacker's move (replay), not only the happy path's side effect.
3. **Logout does not end an access token.** The Playwright journey could not assert "old cookie is useless right after
   logout", because the access token inside stays valid for up to 15 minutes (stateless validation). Only the refresh is
   revoked. *Lesson:* know and state this trade-off. Options to shorten it: shorter access tokens, a revocation list or
   `jti` deny list at the gateway, or token introspection for sensitive routes.
4. **Rotation race.** With reuse leeway zero, two parallel requests at token expiry would each try to spend the same
   refresh token, and one would fail. Solved with the single-flight dictionary in `SessionTokens`. *Lesson:* refresh-token
   rotation is a concurrency problem as soon as a browser fires parallel requests.
5. **Dev vs container URLs.** The browser reaches Identity at `localhost:5080/connect/*` through the gateway, the gateway
   reaches it at an internal address. Fixed with `Authority` = public, `MetadataAddress` = internal, and a rewrite of the
   authorize endpoint (decision D-7). Also: `ResponseMode = query` instead of `form_post`, so the callback is a top-level
   GET and `SameSite=Lax` correlation cookies survive over plain HTTP in dev
   ([GatewayAuth.cs:74-75](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)).
6. **Ephemeral signing keys were rejected.** Dev certificates generated at start-up would sign out everyone on every
   restart. The keys load from PEM configuration instead (decision D-7).
7. **Smaller ones:** migration task T4 was blocked on Docker and committed as an honest WIP; CI needed `pip-audit` to skip
   the editable local package and a gitleaks allowlist for a test token marker (it looked like a secret).

## 6. Interview questions

### Fundamentals

1. **What is the difference between OAuth 2.0 and OpenID Connect?**
   <details><summary>Answer</summary>

   **OAuth 2.0** is an **authorization** framework: it lets a client get an **access token** to call an API on behalf of a
   user, without the user's password. It says nothing standard about *who* the user is. **OpenID Connect** is an
   **authentication** layer on top of OAuth 2.0: the `openid` scope makes the provider also return an **ID token** (a
   signed JWT with `sub`, `iss`, `aud`, `exp`, `nonce`, `auth_time`), plus standard discovery
   (`/.well-known/openid-configuration`), a UserInfo endpoint and logout. Short version: OAuth answers "what may this
   client do", OIDC adds "who signed in". The access token is for the API; the ID token is for the client.
   </details>

2. **Walk me through the authorization code flow with PKCE.**
   <details><summary>Answer</summary>

   1. The client creates a random **code_verifier** and sends `code_challenge = BASE64URL(SHA256(verifier))`,
      `code_challenge_method=S256`, `state`, `redirect_uri`, `scope` to `/authorize`.
   2. The user authenticates at the authorization server, which redirects back with a short-lived, one-time **code**
      and the same `state` (the client checks `state` against CSRF).
   3. The client posts the code **plus the verifier** (and its secret, if confidential) to `/token`.
   4. The server hashes the verifier, compares it to the stored challenge, and only then issues tokens.

   PKCE means a stolen code is useless without the verifier, which never left the client.
   </details>

3. **Why are access tokens short-lived and refresh tokens long-lived? What is refresh token rotation?**
   <details><summary>Answer</summary>

   Access tokens are **bearer** tokens, usually validated statelessly, so they cannot easily be revoked. A short lifetime
   (15 min here) limits the damage if one leaks. Refresh tokens are sent only to the authorization server, which can check
   and revoke them, so they can live longer (7 days here). **Rotation** issues a new refresh token on every use and
   invalidates the old one. If an old one is ever presented again, that signals theft, and the server can revoke the
   whole token family. HiveSpace sets reuse leeway to zero.
   </details>

4. **What is a JWT and how do you validate one?**
   <details><summary>Answer</summary>

   A JSON Web Token is `header.payload.signature` in base64url. The header names the algorithm (`alg`) and key (`kid`),
   and the payload holds claims. To validate: check the **signature** with the issuer's public key (from the **JWKS**,
   chosen by `kid`), **pin the algorithm** (never trust `alg` blindly: the `none` and RS/HS confusion attacks), then check
   `iss`, `aud`, `exp`/`nbf` with small clock skew, and any required claims. A JWT is signed, **not encrypted**, so anyone
   can read the payload. Never put secrets in it.
   </details>

5. **How should passwords be stored?**
   <details><summary>Answer</summary>

   Never encrypted and never with a fast hash (SHA-256 is far too fast). Use a slow, salted, **memory-hard** password
   hash: **Argon2id** is the first choice (OWASP minimum: 19 MiB, 2 iterations, 1 lane), then scrypt, then bcrypt. Use a
   unique random salt per password, store a self-describing format (PHC string) so you can raise the cost later and
   re-hash on next login, and compare in constant time.
   </details>

6. **What is CSRF and how do you prevent it in a cookie-based app?**
   <details><summary>Answer</summary>

   Cross-Site Request Forgery: another site makes the victim's browser send a request to your site, and the browser
   attaches your cookies automatically. Defences: **SameSite** cookies (`Lax` blocks cross-site sub-requests and POSTs),
   a **custom request header** that only same-origin JavaScript can add (cross-origin needs a CORS preflight), synchroniser
   or double-submit tokens, and checking `Origin` / `Sec-Fetch-Site`. Use more than one, because `SameSite=Lax` still
   allows top-level GET navigation.
   </details>

### Applied (about this project)

1. **Where are the tokens stored in HiveSpace, and why not in localStorage?**
   <details><summary>Answer</summary>

   Only in the gateway, inside an **encrypted, HttpOnly, SameSite=Lax cookie** (`hs.bff.stf` / `hs.bff.sel`) produced by
   ASP.NET cookie auth with `SaveTokens = true` ([GatewayAuth.cs:53-79](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)).
   The SPA calls `/bff/user` and gets claims, never a token
   ([BffEndpoints.cs:82-102](../../../gateway/src/Gateway/Auth/BffEndpoints.cs)). localStorage can be read by any
   script on the page, so one XSS bug would leak a refresh token that works for 7 days. With the BFF, XSS can still act
   while the user is on the page, but cannot steal a token. AC-12 tests that no token reaches the browser.
   </details>

2. **The gateway is a confidential client with a secret. Why use PKCE as well?**
   <details><summary>Answer</summary>

   Defence in depth, as OAuth 2.1 and RFC 9700 recommend. The client secret proves *which client* redeems the code; PKCE
   proves it is *the same login attempt* that started the flow. That stops **authorization code injection**, where an
   attacker gets their own code into a victim's callback. Identity enforces it with `RequireProofKeyForCodeExchange()`
   and a per-client requirement ([OpenIddictSetup.cs:86](../../../services/identity/src/Identity.Api/Oidc/OpenIddictSetup.cs),
   line 197), and the gateway sets `UsePkce = true`.
   </details>

3. **How does a downstream service know who the user is, and why can't a client fake it?**
   <details><summary>Answer</summary>

   The gateway validates the access token (ES256 signature via JWKS, issuer, audience `hivespace-api`, lifetime) and
   forwards `Authorization: Bearer <jwt>` plus `X-User-Id` and `X-User-Roles`
   ([GatewayTransforms.cs:33-41](../../../gateway/src/Gateway/Proxy/GatewayTransforms.cs)). Before that it **removes**
   any inbound copies of those headers (lines 17-19), so a client sending `X-User-Id: someone-else` loses it. This only
   holds if services are reachable solely through the gateway (internal network / internal ingress), which is the
   follow-up an interviewer will ask about. Every route is `authenticated` unless configured
   `anonymous` (`AuthenticatedByDefaultFilter`), so a new route is safe by default.
   </details>

4. **Registration has to send an email from another service. How do you avoid losing or duplicating it?**
   <details><summary>Answer</summary>

   **Transactional outbox** in Identity: the user rows and an outbox row are saved in one transaction
   ([RegisterUserHandler.cs:60-69](../../../services/identity/src/Identity.Application/Features/Registration/RegisterUserHandler.cs)),
   so either both exist or neither does. A relay publishes unsent rows every second
   ([Outbox.cs:177-216](../../../libs/dotnet/HiveSpace.BuildingBlocks.Messaging/Outbox.cs)). That is at-least-once,
   so Notification is an **idempotent consumer**: the inbox row, contact and email record go in one transaction, keyed
   by event id and `(event_id, template)`, and the email is sent after commit
   ([dispatch.py:26-49](../../../services/notification/src/notification/dispatch.py)). A redelivery hits the key and
   is skipped. The system test asserts one email for a duplicated event.
   </details>

5. **How do you stop attackers from finding out which emails are registered?**
   <details><summary>Answer</summary>

   Sign-in returns the same `401 identity.invalid_credentials` for unknown email, wrong password and no-password accounts,
   and it always runs one Argon2id verification, against a dummy hash when needed, so timing is similar
   ([SignInHandler.cs:48-55](../../../services/identity/src/Identity.Application/Features/Registration/SignInHandler.cs),
   [Argon2idPasswordHasher.cs:34-47](../../../services/identity/src/Identity.Infrastructure/Security/Argon2idPasswordHasher.cs)).
   "Resend verification email" always answers `202`, whether or not the address exists. Registration *does* reveal
   `email_in_use` (409). That is a deliberate UX trade-off; the usual mitigation is rate limiting on the auth
   endpoints (the limiter hook from FEAT-001 got real limits in FEAT-005).
   </details>

6. **What happens when a user clicks "Sign out"?**
   <details><summary>Answer</summary>

   A same-origin form POST to `/bff/logout` (checked with `Sec-Fetch-Site`). The gateway **revokes the refresh token**
   at `/connect/revoke`, deletes its cookie and redirects to Identity's `/connect/logout` with `id_token_hint` and
   `post_logout_redirect_uri`. Identity clears its own `hs.idp` session cookie, then returns to `/`
   ([BffEndpoints.cs:51-75](../../../gateway/src/Gateway/Auth/BffEndpoints.cs)). Both cookies must go: if only the BFF
   cookie went, the next login would silently reuse the IdP session. Caveat: an access token already issued stays valid
   until it expires (≤15 min).
   </details>

### Deep-dive and follow-ups

1. **"Sign-out leaves the access token valid for 15 minutes. Is that acceptable? How would you fix it?"**
   <details><summary>Answer</summary>

   In HiveSpace the browser never holds the access token. It lives only in the cookie, which is deleted, so a normal user
   cannot use it after logout. The risk is a cookie copied *before* logout. Options, from cheap to expensive: shorter
   access tokens (5 min); a deny list of revoked `jti` / session ids at the gateway (Redis, TTL = token lifetime); check
   a session id against Identity only on sensitive routes; token introspection (RFC 7662) on every call, which removes
   the benefit of stateless JWTs. Also mention OIDC back-channel logout to tell other clients. Pick by risk: checkout and
   payouts deserve stricter checks than browsing.
   </details>

2. **"Two browser tabs refresh at the same moment with rotating refresh tokens. What breaks?"**
   <details><summary>Answer</summary>

   Both send the same refresh token. The first gets a new pair; the second presents a now-used token. With zero reuse
   leeway that looks like theft, so it fails (and a strict server may revoke the whole family), and the user is logged
   out. HiveSpace avoids this inside one gateway process with a single-flight map keyed by the refresh token
   ([SessionTokens.cs:109-119](../../../gateway/src/Gateway/Auth/SessionTokens.cs)). It does **not** cover two gateway
   replicas: for that you need a small reuse leeway, a distributed lock, or sticky sessions. Good follow-up: why
   `Lazy<Task>` (because `ConcurrentDictionary.GetOrAdd` may run the factory twice).
   </details>

3. **"Your signing key leaks. What do you do, and how do clients cope with key rotation?"**
   <details><summary>Answer</summary>

   Generate a new key, publish it in the JWKS alongside the old one, start signing with the new one, then remove the
   compromised key, which invalidates every token it signed (users re-login via refresh, or fully if refresh tokens are
   also affected). Verifiers pick the key by `kid`; the gateway refreshes the JWKS when it sees an unknown `kid`
   ([AccessTokenValidator.cs:35-40](../../../gateway/src/Gateway/Auth/AccessTokenValidator.cs)) and otherwise every
   hour. Keys come from configuration (Key Vault in Azure), not generated at start-up. Also rotate the client secrets and
   the cookie Data Protection keys if they may be exposed.
   </details>

4. **"Why put the plain verification token in an event? Isn't that leaking a secret?"**
   <details><summary>Answer</summary>

   It is a conscious trade-off (risk R-6). The alternative is an event with only `userId` and a synchronous call from
   Notification to Identity to get a link, which couples the services and fails when Identity is down. Mitigations: the
   token is single-use, expires in 24 h, is never logged (tested in AC-8), Identity stores only its SHA-256 hash, the
   outbox row is deleted after 24 h, Notification stores no token and records only the exception type on send failure.
   With a stricter threat model, you could encrypt the field for Notification, or send a signed link (HMAC) that
   Notification can build without a stored secret.
   </details>

5. **"How would this design change if a mobile app needed to sign in?"**
   <details><summary>Answer</summary>

   A native app cannot keep a client secret, so it is a **public client**. It uses authorization code + PKCE through the
   system browser (RFC 8252, never an embedded WebView), a custom-scheme or claimed HTTPS redirect URI, and stores the
   refresh token in the OS keychain/keystore. It would call the API with a bearer token directly, so the API side
   (gateway validation) stays the same. Register a new client in Identity with its own redirect URIs and no secret.
   </details>

## 7. Try it yourself

1. Run the AppHost, open the browser dev tools Network tab, click **Sign in**, and identify each hop from §3.2: find
   `code_challenge` on the authorize redirect, the `code` on `/bff/callback`, and confirm that no response body
   contains a token.
2. Set a breakpoint in `AccessTokenValidator.ValidateAsync`, copy the `jwt` argument (local dev only), decode it with a
   local JWT decoder, and match every claim to `BuildPrincipal` in `ConnectEndpoints.cs`.
3. Send `curl -X POST http://localhost:5080/v1/users -H "Content-Type: application/json" -d "{}"` with and without
   `-H "X-HS-CSRF: 1"`, and explain both responses.
4. Register, then look at the `email_records` and `inbox` tables in `notificationdb` and the outbox in `identitydb`.
   Predict what happens if you delete the `inbox` row and redeliver the same event.

## 8. References

- [RFC 6749 — OAuth 2.0](https://www.rfc-editor.org/rfc/rfc6749) — roles, grants, the code flow.
- [RFC 7636 — PKCE](https://www.rfc-editor.org/rfc/rfc7636) — verifier, challenge, S256.
- [RFC 9700 — OAuth 2.0 Security Best Current Practice](https://www.rfc-editor.org/rfc/rfc9700) — why PKCE for all clients, refresh rotation, no implicit grant.
- [RFC 7009 — Token Revocation](https://www.rfc-editor.org/rfc/rfc7009) — what `/connect/revoke` does.
- [RFC 7519 — JWT](https://www.rfc-editor.org/rfc/rfc7519) and [RFC 7517 — JWK](https://www.rfc-editor.org/rfc/rfc7517) — token format and the JWKS.
- [OpenID Connect Core 1.0](https://openid.net/specs/openid-connect-core-1_0.html) — ID token, `max_age`, `auth_time`, claims.
- [OpenID Connect RP-Initiated Logout 1.0](https://openid.net/specs/openid-connect-rpinitiated-1_0.html) — `id_token_hint`, `post_logout_redirect_uri`.
- [OAuth 2.0 for Browser-Based Applications (IETF draft)](https://datatracker.ietf.org/doc/draft-ietf-oauth-browser-based-apps/) — the BFF pattern and why tokens should stay out of the browser.
- [OWASP Password Storage Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html) — Argon2id parameters.
- [OWASP CSRF Prevention Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Cross-Site_Request_Forgery_Prevention_Cheat_Sheet.html) — custom headers, SameSite, Fetch Metadata.
- [OpenIddict documentation](https://documentation.openiddict.com/) — the server used here.
- [Transactional outbox (microservices.io)](https://microservices.io/patterns/data/transactional-outbox.html) and [Idempotent consumer](https://microservices.io/patterns/communication-style/idempotent-consumer.html).
