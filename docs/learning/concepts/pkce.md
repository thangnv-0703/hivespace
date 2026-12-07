# PKCE (Proof Key for Code Exchange)

> Related: [oauth2](oauth2.md) · [oidc](oidc.md) · [bff-pattern](bff-pattern.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md)

## 1. In one sentence

PKCE (say "pixie", RFC 7636) makes an authorization code usable only by the party that started the login: the client
sends a hash of a one-time secret with the authorize request, then must show the secret itself to exchange the code.

## 2. The problem it solves

An authorization code travels through the browser in a redirect URL. Anyone who sees it might redeem it:
- On **mobile**, another app can register the same custom URL scheme (`myapp://callback`) and receive the code.
- **Public clients** (SPAs, mobile apps) have no client secret, so a stolen code was enough to get tokens.
- **Code injection:** an attacker gets their own code into a victim's callback (or a victim's code into their own),
  mixing up sessions. A client secret does not stop this, because the legitimate client redeems the code.

PKCE ties the code to the exact client instance and login attempt that asked for it.

## 3. Mental model

A **coat check with a torn ticket**. When you hand in your coat (start the login), you keep one half of a ticket
(verifier) and give the attendant a photo of it (challenge). Later someone shows up with the claim slip (code). The
attendant only returns the coat to whoever presents the matching torn half. A thief who copied the slip has no half.

| Term | Meaning |
| :-- | :-- |
| `code_verifier` | High-entropy random string, 43–128 characters (letters, digits, `-._~`), kept by the client |
| `code_challenge` | `BASE64URL(SHA256(code_verifier))` for method `S256` |
| `code_challenge_method` | `S256` (use this) or `plain` (challenge = verifier; only if SHA-256 is impossible) |

## 4. How it works

```mermaid
sequenceDiagram
    participant C as Client
    actor B as Browser
    participant AS as Authorization server

    C->>C: verifier = random 43-128 chars, challenge = BASE64URL(SHA256(verifier))
    C-->>B: 302 /authorize?...&code_challenge=X&code_challenge_method=S256
    B->>AS: /authorize
    AS->>AS: store challenge X with the code it will issue
    AS-->>B: 302 callback?code=C
    B->>C: callback?code=C
    C->>AS: POST /token code=C&code_verifier=verifier
    AS->>AS: SHA256(verifier) == X ? issue tokens : invalid_grant
    AS-->>C: tokens
```

1. Per login attempt, the client generates a fresh verifier and keeps it (in memory, session, or protected state).
2. Only the **challenge** (a hash) goes to the browser and the AS. A hash cannot be reversed into the verifier.
3. The AS remembers the challenge with the code.
4. At the token endpoint, the client sends the **verifier** over the back channel. The AS hashes and compares.
5. Someone who intercepted the code does not have the verifier, so the exchange fails.

## 5. Variants and when to use each

| Situation | PKCE? |
| :-- | :-- |
| Public client (SPA, mobile, desktop, CLI) | **Required**: it is the only proof the client has |
| Confidential client (server-side web app, BFF) | **Recommended** by RFC 9700 and required in OAuth 2.1: stops code injection |
| Client credentials / device grant | Not applicable (no authorization code) |
| `plain` method | Avoid; only if the client truly cannot do SHA-256 |

Servers should **require** PKCE and **reject `plain`**, otherwise an attacker can downgrade.

## 6. Security and pitfalls

| Pitfall | Effect | Defence |
| :-- | :-- | :-- |
| Server accepts requests without PKCE | Attacker strips the challenge and the old attacks work | Server requires PKCE per client (OpenIddict `RequireProofKeyForCodeExchange`) |
| `plain` allowed | Challenge = verifier is visible in the browser URL | Accept `S256` only |
| Reusing a verifier | Defeats the "one attempt" binding | Fresh verifier per authorize request |
| Weak randomness | Guessable verifier | CSPRNG, ≥ 256 bits recommended |
| Thinking PKCE replaces `state` | PKCE binds code to client; `state` also carries app state | RFC 9700 allows PKCE as the CSRF protection when the AS is known to support it; keeping `state` too costs nothing |
| Thinking PKCE protects tokens | PKCE only protects the **code**; tokens stolen later (XSS) are not covered | Keep tokens out of the browser ([BFF](bff-pattern.md)) |

## 7. Compared with neighbours

| | Client secret | PKCE | `state` | `nonce` |
| :-- | :-- | :-- | :-- | :-- |
| Proves | *Which client* redeems the code | *Same attempt* that started the flow | Callback belongs to this browser's flow | ID token belongs to this login |
| Checked by | AS at `/token` | AS at `/token` | Client at callback | Client on the ID token |
| Works for public clients | No | Yes | Yes | Yes |

## 8. Applied in HiveSpace

**FEAT-001 — register and sign in.**

- **Server side:** Identity requires PKCE globally and per client
  ([OpenIddictSetup.cs:86](../../../services/identity/src/Identity.Api/Oidc/OpenIddictSetup.cs) and the
  `Requirements.Features.ProofKeyForCodeExchange` entry at line 197). The gateway always sends `S256`. Whether the
  server would also accept `plain` is not configured explicitly here. Worth checking in the OpenIddict docs and pinning
  (exercise).
- **Client side:** the gateway's OIDC handler sets `UsePkce = true`
  ([GatewayAuth.cs:76](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)). ASP.NET generates the verifier per
  challenge, keeps it inside the **encrypted `state`** (the handler's protected authentication properties), and sends it
  at the code exchange. Nothing about the verifier is visible to the SPA.
- **Why use it when the gateway already has a client secret:** defence in depth against code injection, following
  RFC 9700 and OAuth 2.1. The secret proves the caller is the gateway; PKCE proves the code came from the login the
  gateway started for this browser.
- **Gotcha seen in dev:** the handler's correlation and nonce cookies must come back on the callback. With
  `SameSite=Lax` over plain HTTP, a cross-site `form_post` callback would drop them, so HiveSpace uses
  `ResponseMode = query` (a top-level GET) ([GatewayAuth.cs:74-75](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)).

## 9. Interview questions

1. **What attack does PKCE prevent, and how?**
   <details><summary>Answer</summary>

   **Authorization code interception** (and code injection). The client sends `code_challenge = BASE64URL(SHA256(verifier))`
   with the authorize request and keeps the verifier. To redeem the code it must send the verifier, and the server
   checks the hash. An attacker who intercepted the code, for example a malicious mobile app registered for the same
   redirect scheme, does not have the verifier, so the exchange fails.
   </details>

2. **Why is the challenge a hash and not the verifier itself?**
   <details><summary>Answer</summary>

   The challenge travels through the browser (front channel) and may be seen by the same attacker who can see the code.
   If it were the verifier (`plain`), seeing the URL would reveal it. A SHA-256 hash cannot be reversed, so seeing the
   challenge does not help. `plain` exists only for clients that cannot compute SHA-256.
   </details>

3. **Does a confidential client need PKCE?**
   <details><summary>Answer</summary>

   Recommended (RFC 9700) and required by OAuth 2.1. The secret authenticates the *client*, but does not stop
   **code injection**: an attacker puts a stolen or their own code into the victim's callback, and the legitimate
   client redeems it with its valid secret. PKCE binds the code to the specific authorize request the client made for
   that browser, so the injected code fails. HiveSpace's gateway is confidential and still uses PKCE.
   </details>

4. **Where does the client keep the verifier between the redirect and the callback?**
   <details><summary>Answer</summary>

   Somewhere tied to the user's browser and not readable by attackers: server session, encrypted cookie, or protected
   `state`. ASP.NET's OIDC handler stores it in the authentication properties it encrypts into `state`, validated
   together with a correlation cookie. A pure SPA keeps it in `sessionStorage` for the redirect, a known XSS risk and one
   argument for a BFF.
   </details>

5. **Does PKCE make it safe to store tokens in the browser?**
   <details><summary>Answer</summary>

   No. PKCE protects the **code** during the redirect only. Once tokens are issued, any XSS on the page can read tokens
   stored in JavaScript-reachable places and send them away. Protecting tokens needs other measures: a BFF (tokens never
   in the browser), or in-memory storage with short lifetimes, refresh token rotation and sender-constrained tokens
   (DPoP).
   </details>

## 10. References

- [RFC 7636 — Proof Key for Code Exchange](https://www.rfc-editor.org/rfc/rfc7636) — the mechanism and the original mobile threat.
- [RFC 9700 — OAuth 2.0 Security Best Current Practice](https://www.rfc-editor.org/rfc/rfc9700) — PKCE for all clients, code injection.
- [RFC 8252 — OAuth 2.0 for Native Apps](https://www.rfc-editor.org/rfc/rfc8252) — PKCE with system browsers and redirect schemes.
- [oauth.net/2/pkce](https://oauth.net/2/pkce/) — short readable summary.
