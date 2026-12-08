# JWT, JWS and JWKS

> Related: [oidc](oidc.md) · [oauth2](oauth2.md) · [refresh-token-rotation](refresh-token-rotation.md) · [bff-pattern](bff-pattern.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-002](../features/FEAT-002-profile-and-language.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

A JWT (JSON Web Token, say "jot") is a string made of three parts, `header.payload.signature`. The payload holds facts
about the user as JSON, and the signature lets any service check, **without calling anyone**, that the facts were
written by the login server and not changed.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **JSON** | A text format for data: `{"name": "An", "roles": ["Buyer"]}`. |
| **Claim** | One name–value pair in the payload, a fact about the token or the user: `"sub": "0b6f..."`. |
| **Encoding vs encryption** | **Encoding** changes how data is written so it fits somewhere (anyone can reverse it, no key needed). **Encryption** hides data so only someone with the key can read it. A normal JWT is **encoded and signed, not encrypted**. |
| **Base64url** | An encoding that writes any bytes using only `A–Z a–z 0–9 - _`, safe in URLs and headers. `{"alg":"ES256"}` becomes `eyJhbGciOiJFUzI1NiJ9`. Anyone can decode it. |
| **Hash** | A one-way fingerprint of data (SHA-256): same input, same output; can't be reversed. See [pkce](pkce.md). |
| **Key pair (private / public key)** | Two linked keys. The **private key** is secret and is used to **sign**. The **public key** is shared with everyone and can only **verify**. Knowing the public key doesn't let you sign. |
| **Digital signature** | A value computed from the data with the private key. Verifying it with the public key proves (1) the owner of the private key made it and (2) the data hasn't changed by even one character. |
| **HMAC** | A "signature" made with one **shared secret**: whoever can verify can also sign. |
| **Unix time** | A time written as seconds since 1970-01-01 00:00 UTC. `1796647500` = 2026-12-07 12:45:00 UTC. |
| **Issuer, audience** | Who made the token (`iss`) and who it is meant for (`aud`). |
| **Opaque token** | A random string with no meaning inside, like a cloakroom number. Only the server that issued it can look up what it means. |

## The story: life without it

HiveSpace has a gateway and many services. Imagine access tokens were **opaque** random strings like
`8f3a9c1e7b...`:

1. A buyer opens the cart page. The browser makes 8 API calls.
2. For each call, the gateway must ask Identity: "Is `8f3a9c1e7b...` valid? Who is it? What roles?"
3. That's 8 extra network calls per page, for every user. Identity becomes a bottleneck: if it is slow, every page is
   slow; if it is down, **nothing** works, even browsing products for signed-in users.

What if the token itself **said** who the user is? A naive try: put plain JSON in it, `{"sub":"user-1","role":"Buyer"}`.
But then a user could edit it to `"role":"Seller"` or `"sub":"user-2"`. Nothing would detect it.

What we want instead:

1. The token carries the facts (user id, roles, expiry), so services don't need to ask Identity.
2. Nobody can change those facts without being detected.
3. Services can check this with a key they can download publicly, so only Identity can **create** tokens.

That is a signed JWT.

## The idea in plain words

A **letter of introduction with a wax seal**:

- Anyone can **read** the letter. It is not hidden.
- The **seal** proves who wrote it and that nobody edited it: a broken or wrong seal means "reject".
- You check the seal against the writer's **published stamp design** (the public key), which everyone can get.
- The letter says until when it is valid.

| Letter | JWT | In HiveSpace |
| :-- | :-- | :-- |
| The envelope label: "sealed with stamp k1, style ES256" | **Header**: `alg`, `kid` | `{"alg":"ES256","kid":"...","typ":"at+jwt"}` |
| The letter text | **Payload**: claims | `sub`, `email`, `role`, `exp`... |
| The wax seal | **Signature** | ES256 (ECDSA with P-256 and SHA-256) |
| The writer's published stamp designs | **JWKS**: the public keys as JSON | `/.well-known/jwks` |
| "Valid until" | `exp` | 15 minutes after issue |

## Step by step, with real messages

```mermaid
sequenceDiagram
    participant I as Identity (issuer)
    participant G as Gateway (verifier)
    participant B as Browser / client

    G->>I: 0. GET /.well-known/openid-configuration, then GET /.well-known/jwks (cached)
    I-->>G: public keys
    I->>I: 1. build header + payload, sign with PRIVATE key
    I-->>G: 2. access token (after login or refresh)
    B->>G: 3. request (cookie)
    G->>G: 4. verify signature with PUBLIC key, check iss, aud, exp
    G->>G: 5. use claims: X-User-Id, X-User-Roles
```

### Step 0: the verifier downloads the public keys (JWKS)

```http
GET /.well-known/jwks HTTP/1.1
Host: localhost:5080
```

Response (the `x` and `y` values are sample values, not HiveSpace's key):

```json
{
  "keys": [
    { "kty": "EC", "use": "sig", "kid": "k1", "alg": "ES256", "crv": "P-256",
      "x": "f83OJ3D2xF1Bg8vub9tLe1gHMzV76e8Tus9uPHvRVEU",
      "y": "x_FEzRu9m36HLN_tue659LNpXW6pCyStikYjKIWI5a0" }
  ]
}
```

| Field | Meaning |
| :-- | :-- |
| `kty: EC`, `crv: P-256` | An elliptic-curve key on the P-256 curve |
| `kid` | Key id. A token's header says which `kid` signed it, so the verifier picks the right key, even while an old and a new key coexist during rotation |
| `x`, `y` | The public key itself. Safe to publish |
| `use: sig` | For checking signatures |

The private key never leaves Identity.

### Step 1: the issuer builds and signs the token

1. Write the header JSON and base64url it.
2. Write the payload JSON and base64url it.
3. Join them with a dot: `header.payload`. Sign that text with the private key.
4. Base64url the signature and append it: `header.payload.signature`.

### Step 4: the verifier checks it, in this order

1. Split on the dots. Decode the header. **Check `alg` is one you allow** (HiveSpace: only `ES256`). Never let the token
   choose the algorithm.
2. Find the key whose `kid` matches. Unknown `kid`? Re-download the JWKS once (the issuer may have rotated keys).
3. Verify the signature over `header.payload`. If it fails, **stop**: nothing in the payload can be trusted.
4. Now read the payload and check: `iss` = the expected issuer; `aud` contains this API (`hivespace-api`); `exp` is in
   the future and `nbf` (if present) in the past, allowing a small clock skew.
5. Accept, and use the claims.

## Worked example

A simplified HiveSpace-style access token (fake data; the signature part is not a real signature):

```text
eyJhbGciOiJFUzI1NiIsImtpZCI6ImsxIiwidHlwIjoiYXQrand0In0
.eyJpc3MiOiJodHRwOi8vbG9jYWxob3N0OjUwODAvIiwic3ViIjoiMGI2ZjFjMmUtNWQ0YS00ZjdlLTlhNTEtM2MyZDhlN2YxYTkwIiwiYXVkIjoiaGl2ZXNwYWNlLWFwaSIsImlhdCI6MTc5NjY0NzUwMCwiZXhwIjoxNzk2NjQ4NDAwLCJlbWFpbCI6ImFuQGV4YW1wbGUuY29tIiwiZW1haWxfdmVyaWZpZWQiOiJ0cnVlIiwibmFtZSI6IkFuIE5ndXllbiIsImxhbmciOiJ2aSIsInJvbGUiOiJCdXllciJ9
.FAKE-SIGNATURE
```

(It is one line in reality; split here at the dots.)

**Part 1, the header**, decoded:

```json
{"alg":"ES256","kid":"k1","typ":"at+jwt"}
```

`ES256` = signed with ECDSA on curve P-256 using SHA-256. `kid` = which JWKS key. `typ: at+jwt` = "this is an access
token" (RFC 9068), so it can't be confused with an ID token.

**Part 2, the payload**, decoded:

| Claim | Value | Meaning |
| :-- | :-- | :-- |
| `iss` | `http://localhost:5080/` | Issued by HiveSpace Identity (public origin) |
| `sub` | `0b6f1c2e-5d4a-4f7e-9a51-3c2d8e7f1a90` | The user's id |
| `aud` | `hivespace-api` | Meant for HiveSpace's APIs |
| `iat` | `1796647500` | Issued 2026-12-07 12:45:00 UTC |
| `exp` | `1796648400` | Expires 13:00:00 UTC, 900 s = 15 min later |
| `email`, `email_verified` | `an@example.com`, `"true"` | From the `email` scope |
| `name`, `lang` | `An Nguyen`, `vi` | Profile |
| `role` | `Buyer` | Becomes `X-User-Roles` for the services |

Real HiveSpace tokens also carry `scope`, `auth_time`, `amr` and OpenIddict's own housekeeping claims.

**Part 3, the signature.** If an attacker changes `"role":"Buyer"` to `"role":"Seller"`, the payload's base64url
changes, the signature no longer matches, and step 4.3 rejects the token. To make a matching signature they'd need
Identity's private key.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "JWTs are encrypted." | Signed JWTs (JWS) are just encoded. Anyone holding one can read it at jwt.io. Never put secrets in a JWT. (Encrypted JWTs, JWE, exist but are a different format.) |
| "A JWT is a session." | It's a self-contained token. You can't end it early; it stays valid until `exp`. That's why access tokens are short. |
| "Decoding = validating." | Decoding just reads it. Validation means checking signature, `alg`, `iss`, `aud`, `exp`. Skipping any one is a vulnerability. |
| "The header tells me which algorithm to use." | The verifier must decide the allowed algorithms. Trusting the header enabled the `alg: none` and RS256/HS256 confusion attacks. |
| "Logout deletes the JWT." | It deletes your copy. Another copy keeps working until `exp`. |
| "Bigger claims are free." | The token travels with every request. Keep it small. |

## Try it yourself

1. Decode the worked example yourself, no website needed:
   ```bash
   python -c "import base64,sys;s=sys.argv[1];print(base64.urlsafe_b64decode(s+'='*(-len(s)%4)).decode())" eyJhbGciOiJFUzI1NiIsImtpZCI6ImsxIiwidHlwIjoiYXQrand0In0
   ```
   Do the same with the payload part.
2. Open http://localhost:5080/.well-known/jwks with the AppHost running and compare its fields to step 0.
3. Put a breakpoint in [AccessTokenValidator.cs](../../../gateway/src/Gateway/Auth/AccessTokenValidator.cs), sign in,
   and inspect a real token's claims and the `TokenValidationParameters`. (The tokens never reach the browser, so
   that's the place to see one.) Don't paste real tokens into online tools.

# Part 2 — Reference and interview

## Algorithm families

| | HS256 | RS256 | ES256 |
| :-- | :-- | :-- | :-- |
| Type | HMAC, shared secret | RSA signature | ECDSA P-256 signature |
| Who can verify | Only holders of the secret (who can also *sign*) | Anyone with the public key | Anyone with the public key |
| Key / signature size | — | 2048+ bit key, 256-byte signature | 256-bit key, 64-byte signature, similar strength to RSA 3072 |
| Fits | One service signing for itself | Many verifiers | Many verifiers, compact tokens |

## Variants and when to use each

| Choice | Use when | Avoid when |
| :-- | :-- | :-- |
| JWT access token (self-contained) | Many APIs, high traffic, verify locally | You need instant revocation on every call |
| Opaque access token + introspection (RFC 7662) | Instant revocation, tokens must reveal nothing | Latency or AS availability is a concern |
| JWS (signed only) | Claims are not secret | Claims are sensitive (use JWE, or keep them out) |
| JWE (encrypted) | Token passes through parties that must not read it | The receiver must validate with a public key only |
| Asymmetric (ES256/RS256) | Issuer and verifiers are different services | — |
| Symmetric (HS256) | Signer and verifier are the same service | Several services verify (each could forge) |

## Security and pitfalls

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

## Compared with neighbours

| | JWT access token | Opaque token | Server session id |
| :-- | :-- | :-- | :-- |
| Verify | Locally with public key | Call introspection | Look up in session store |
| Revoke instantly | No (wait for `exp`) | Yes | Yes |
| Size | Hundreds of bytes to KBs | Small | Small |
| Leaks claims if intercepted | Yes (readable) | No | No |
| Cross-service | Easy | Needs AS on every call | Needs shared store |

## Applied in HiveSpace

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

**FEAT-002 — profile and language.**

- **A second verifier.** Identity now validates the same access token for its own `/v1/me/*` API. Because Identity is
  the issuer, it uses OpenIddict's `UseLocalServer()`: its own signing keys and issuer, no JWKS download, audience
  `hivespace-api` ([OpenIddictSetup.cs:113-119](../../../services/identity/src/Identity.Api/Oidc/OpenIddictSetup.cs)).
  The `me` policy accepts only this bearer scheme ([Program.cs:38-42](../../../services/identity/src/Identity.Api/Program.cs)).
- **Claims are snapshots.** `name` and `lang` are claims, so after a profile edit the token is stale until it is
  replaced. FEAT-002 added a forced refresh (see [refresh-token-rotation](refresh-token-rotation.md)).
- **Tests of the validation:** `ProfileApiTests.Ac9` sends a tampered token and a token re-signed with the server's own
  key but the wrong audience; both are rejected, proving the `aud` check is real, not just the signature.

## Interview questions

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

7. **Your token carries the user's name. They change it. What happens, and what are your options?**
   <details><summary>Answer</summary>

   Every token already issued keeps the old name until it expires, because a JWT is a signed snapshot. Options: short
   lifetimes (HiveSpace: 15 min); force a refresh right after a change the user made themselves (HiveSpace's
   `POST /bff/session/refresh` in FEAT-002); keep volatile data out of tokens and read it from an API; and for
   security-relevant changes (roles removed), revoke refresh tokens and accept one access-token lifetime or add a deny
   list.
   </details>

## References

- [RFC 7519 — JSON Web Token](https://www.rfc-editor.org/rfc/rfc7519) — claims and format.
- [RFC 7515 — JWS](https://www.rfc-editor.org/rfc/rfc7515), [RFC 7516 — JWE](https://www.rfc-editor.org/rfc/rfc7516), [RFC 7517 — JWK](https://www.rfc-editor.org/rfc/rfc7517), [RFC 7518 — JWA](https://www.rfc-editor.org/rfc/rfc7518).
- [RFC 8725 — JWT Best Current Practices](https://www.rfc-editor.org/rfc/rfc8725) — the attack list and defences.
- [RFC 9068 — JWT Profile for OAuth 2.0 Access Tokens](https://www.rfc-editor.org/rfc/rfc9068) — `typ: at+jwt`, required claims.
- [OWASP JSON Web Token Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/JSON_Web_Token_for_Java_Cheat_Sheet.html) — practical pitfalls.
