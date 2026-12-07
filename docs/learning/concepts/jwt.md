# JWT, JWS and JWKS

> Related: [oidc](oidc.md) · [oauth2](oauth2.md) · [refresh-token-rotation](refresh-token-rotation.md) · [bff-pattern](bff-pattern.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md)

## 1. In one sentence

A JSON Web Token is a compact, URL-safe string `header.payload.signature` that carries claims and is signed (JWS), so
anyone with the issuer's public key can check it was not forged or changed, without asking the issuer.

## 2. The problem it solves

With **opaque** tokens (random strings), every API must ask the authorization server "is this token valid, who is
it?" on every request (introspection), which adds a network call, latency and a single point of failure. A
**self-contained** signed token carries its own claims and expiry: the API verifies the signature locally with a public
key it cached, and needs no call. That is what lets the HiveSpace gateway validate every request without calling
Identity.

The price: a self-contained token **cannot be recalled**. It stays valid until `exp`, whatever happens at the issuer.

## 3. Mental model

A **sealed letter of introduction**. Anyone can read it (it is not encrypted), but the wax seal (signature) proves who
wrote it and that nobody edited it. You check the seal against the issuer's published stamp (public key in the JWKS).
The letter has a date after which nobody should accept it (`exp`).

| Term | Meaning |
| :-- | :-- |
| JWT (RFC 7519) | The claims format: a JSON object of claims, encoded as JWS or JWE |
| JWS (RFC 7515) | Signed: `base64url(header).base64url(payload).base64url(signature)` — readable by anyone |
| JWE (RFC 7516) | Encrypted: five parts, payload hidden |
| JWK / JWKS (RFC 7517) | A public key as JSON / a set of them, published at `jwks_uri` |
| `alg` | Signing algorithm in the header: `ES256`, `RS256`, `HS256`, ... |
| `kid` | Key id in the header, selects which JWKS key verifies it |
| Registered claims | `iss` issuer, `sub` subject, `aud` audience, `exp` expiry, `nbf` not before, `iat` issued at, `jti` unique id |

Example decoded access token from HiveSpace (shape, illustrative values):

```json
// header
{ "alg": "ES256", "kid": "…", "typ": "at+jwt" }
// payload
{ "iss": "http://localhost:5080/", "sub": "0193…", "aud": "hivespace-api",
  "exp": 1765100000, "iat": 1765099100, "email": "…", "email_verified": "true",
  "name": "…", "role": ["Buyer"], "lang": "vi", "scope": "openid email profile roles offline_access" }
```

## 4. How it works — validation

```mermaid
sequenceDiagram
    participant V as Verifier (gateway)
    participant D as Issuer discovery + JWKS
    V->>D: GET /.well-known/openid-configuration (cached)
    V->>D: GET jwks_uri (cached, refreshed hourly or on unknown kid)
    Note over V: on each request
    V->>V: split token, parse header (alg, kid)
    V->>V: alg in allow-list? key with this kid in JWKS?
    V->>V: verify signature over header.payload
    V->>V: check iss, aud, exp/nbf with small clock skew
    V->>V: accept and use claims
```

Order matters: **verify the signature before trusting anything in the payload**, and decide the algorithm from your
configuration, not from the token.

Algorithm families:

| | HS256 | RS256 | ES256 |
| :-- | :-- | :-- | :-- |
| Type | HMAC, shared secret | RSA signature | ECDSA P-256 signature |
| Who can verify | Only holders of the secret (who can also *sign*) | Anyone with the public key | Anyone with the public key |
| Key / signature size | — | 2048+ bit key, 256-byte signature | 256-bit key, 64-byte signature, similar strength to RSA 3072 |
| Fits | One service signing for itself | Many verifiers | Many verifiers, compact tokens |

## 5. Variants and when to use each

| Choice | Use when | Avoid when |
| :-- | :-- | :-- |
| JWT access token (self-contained) | Many APIs, high traffic, verify locally | You need instant revocation on every call |
| Opaque access token + introspection (RFC 7662) | Instant revocation, tokens must reveal nothing | Latency or AS availability is a concern |
| JWS (signed only) | Claims are not secret | Claims are sensitive (use JWE, or keep them out) |
| JWE (encrypted) | Token passes through parties that must not read it | The receiver must validate with a public key only |
| Asymmetric (ES256/RS256) | Issuer and verifiers are different services | — |
| Symmetric (HS256) | Signer and verifier are the same service | Several services verify (each could forge) |

## 6. Security and pitfalls

| Pitfall / attack | What happens | Defence |
| :-- | :-- | :-- |
| `alg: none` | Library accepts an unsigned token | Pin allowed algorithms |
| RS256 → HS256 confusion | Attacker signs with HMAC using the *public* key as secret; a naive library verifies it with that same public key | Pin algorithm per key; never let the token choose |
| `jku` / `x5u` / embedded `jwk` header | Token points to the attacker's own keys | Ignore them; keys only from the configured JWKS |
| `kid` injection | `kid` used in a file path or SQL lookup | Treat `kid` as a lookup key in an in-memory set only |
| Missing `aud` / `iss` checks | Token for another API or issuer accepted | Always validate both |
| Long `exp` | Stolen token useful for a long time | Short lifetimes (minutes) + refresh |
| Secrets in the payload | JWS is only base64url: readable by anyone | Put only what the receiver needs; never PII beyond that, never secrets |
| Tokens can't be revoked | Logout or ban doesn't stop an issued token | Short `exp`, `jti` deny list, or introspection for critical routes |
| Clock skew too large | Expired tokens accepted | Small skew (seconds) |
| Key rotation breaks verifiers | New `kid` unknown | Publish new key first, refetch JWKS on unknown `kid`, retire old key later |

RFC 8725 (*JWT Best Current Practices*) lists most of these.

## 7. Compared with neighbours

| | JWT access token | Opaque token | Server session id |
| :-- | :-- | :-- | :-- |
| Verify | Locally with public key | Call introspection | Look up in session store |
| Revoke instantly | No (wait for `exp`) | Yes | Yes |
| Size | Hundreds of bytes to KBs | Small | Small |
| Leaks claims if intercepted | Yes (readable) | No | No |
| Cross-service | Easy | Needs AS on every call | Needs shared store |

## 8. Applied in HiveSpace

**FEAT-001 — register and sign in.**

- **Signing:** Identity signs with an **ES256** key loaded from PEM configuration, so keys survive restarts and every
  instance signs with the same key ([OpenIddictSetup.cs:68-71, 101](../../../services/identity/src/Identity.Api/Oidc/OpenIddictSetup.cs)).
  Ephemeral development keys were rejected because every restart would have signed out everyone (D-7).
- **Plain JWS access tokens:** `DisableAccessTokenEncryption()` (line 104). OpenIddict would otherwise encrypt them, and
  the gateway could no longer validate them with the public JWKS alone. The encryption key is still used for the tokens
  only Identity itself reads.
- **Claims:** `sub`, `email`, `email_verified`, `name`, `role`, `lang`, `auth_time`, `amr`, audience `hivespace-api`
  ([ConnectEndpoints.cs:114-147](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs)).
- **Validation at the gateway:** [AccessTokenValidator.cs](../../../gateway/src/Gateway/Auth/AccessTokenValidator.cs)
  - keys from discovery on Identity's **internal** address, auto-refreshed hourly (lines 23-29);
  - issuer = public origin (with and without trailing slash), audience `hivespace-api`, **algorithms pinned to ES256**,
    lifetime required, 5 s clock skew (lines 57-66);
  - on `SecurityTokenSignatureKeyNotFoundException` (unknown `kid`) it refreshes the JWKS once and retries, which
    handles key rotation (lines 35-40).
- **Downstream:** services receive the same JWT as `Authorization: Bearer`, plus `X-User-Id` / `X-User-Roles` derived
  from it ([GatewayTransforms.cs:33-41](../../../gateway/src/Gateway/Proxy/GatewayTransforms.cs)).
- **Known limit:** after sign-out an issued access token remains valid until `exp` (≤ 15 min). It sits only in the
  deleted cookie, so the exposure is a copied cookie. See [refresh-token-rotation](refresh-token-rotation.md) and
  FEAT-001 §5 item 3.

## 9. Interview questions

1. **Is a JWT encrypted? What can an attacker do with one they intercepted?**
   <details><summary>Answer</summary>

   A normal JWT is a **JWS**: signed, not encrypted. The header and payload are just base64url, readable by anyone. An
   attacker who intercepts it can read the claims and, because it is a **bearer** token, use it until it expires
   against any API that accepts its audience. They cannot change it without breaking the signature. Hence: TLS, short
   expiry, no secrets in claims, and sender-constrained tokens (DPoP, mTLS) when replay matters.
   </details>

2. **Explain the `alg: none` and RS256/HS256 confusion attacks.**
   <details><summary>Answer</summary>

   **`none`:** the attacker sets `alg` to `none` and removes the signature. A library that honours the header accepts an
   unsigned token. **Key confusion:** the server expects RS256 and verifies with its RSA **public** key. The attacker
   creates a token with `alg: HS256` and signs it with HMAC using that public key, which is public, as the secret. A
   library that picks the algorithm from the header runs HMAC with the same key bytes and the signature matches. Defence
   for both: the verifier decides the algorithm (HiveSpace pins `ES256`), never the token.
   </details>

3. **How does a resource server get the issuer's keys, and how do you rotate signing keys without downtime?**
   <details><summary>Answer</summary>

   From the issuer's discovery document (`jwks_uri`), cached. Each token's `kid` selects the key. Rotation: add the new
   key to the JWKS **before** signing with it, so caches pick it up; switch signing to the new key; keep the old key
   published until every token it signed has expired; then remove it. Verifiers refresh the JWKS on an unknown `kid`, as
   HiveSpace's gateway does. For a **compromised** key, remove it at once and accept that its tokens become invalid.
   </details>

4. **Why ES256 rather than HS256 in HiveSpace?**
   <details><summary>Answer</summary>

   The signer (Identity) and the verifiers (gateway, later services) are different processes. With HS256 every verifier
   would need the shared secret and could therefore also **forge** tokens. An asymmetric algorithm lets anyone verify
   with the public key while only Identity can sign. ES256 over RS256: much smaller keys and signatures for similar
   security, so smaller tokens and cookies.
   </details>

5. **JWTs can't be revoked. How do you deal with that?**
   <details><summary>Answer</summary>

   Keep access tokens short (HiveSpace: 15 min) and put revocation on the **refresh token**, which the issuer checks on
   every use. If you need faster cut-off: a deny list of `jti` or session ids at the gateway (cache with TTL = token
   lifetime), a "tokens issued before T are invalid" timestamp per user, or introspection for sensitive routes. Each
   step trades back some of the stateless benefit.
   </details>

6. **What do you check, in what order, when validating a JWT?**
   <details><summary>Answer</summary>

   Parse the header; reject if `alg` is not in your allow-list; find the key by `kid` in your configured JWKS (refresh
   once if unknown); verify the signature; only then read claims: `iss` equals the expected issuer, `aud` contains your
   audience, `exp` (and `nbf`) with small skew, and any required claims or scopes. HiveSpace's
   `AccessTokenValidator` does exactly this with `JsonWebTokenHandler`.
   </details>

## 10. References

- [RFC 7519 — JSON Web Token](https://www.rfc-editor.org/rfc/rfc7519) — claims and format.
- [RFC 7515 — JWS](https://www.rfc-editor.org/rfc/rfc7515), [RFC 7516 — JWE](https://www.rfc-editor.org/rfc/rfc7516), [RFC 7517 — JWK](https://www.rfc-editor.org/rfc/rfc7517), [RFC 7518 — JWA](https://www.rfc-editor.org/rfc/rfc7518).
- [RFC 8725 — JWT Best Current Practices](https://www.rfc-editor.org/rfc/rfc8725) — the attack list and defences.
- [RFC 9068 — JWT Profile for OAuth 2.0 Access Tokens](https://www.rfc-editor.org/rfc/rfc9068) — `typ: at+jwt`, required claims.
- [OWASP JSON Web Token Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/JSON_Web_Token_for_Java_Cheat_Sheet.html) — practical pitfalls.
