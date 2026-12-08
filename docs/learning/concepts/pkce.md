# PKCE (Proof Key for Code Exchange)

> Related: [oauth2](oauth2.md) · [oidc](oidc.md) · [bff-pattern](bff-pattern.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md)
> New to this? Read [OAuth 2.0](oauth2.md) Part 1 first (especially "authorization code"). Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

PKCE (say "pixie") is a trick that makes an OAuth **authorization code** useless to anyone who steals it: the app
that starts the login keeps a random secret, sends only a **fingerprint** (hash) of it at the start, and must show the
secret itself to redeem the code at the end.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Authorization code** | The one-time ticket the login server sends back through the browser after the user logs in. The app swaps it for tokens. See [oauth2](oauth2.md). |
| **Hash function** | A function that turns any input into a fixed-size "fingerprint". The same input always gives the same output; you **cannot** go back from the output to the input; and changing one character changes the whole output. **SHA-256** is the standard one: it always outputs 256 bits (32 bytes). |
| **Base64url** | A way to write bytes as text using only `A–Z a–z 0–9 - _`, so it is safe inside URLs. 32 bytes become 43 characters. |
| **Random / CSPRNG** | "Cryptographically secure pseudo-random number generator": the random source an attacker cannot predict (`RandomNumberGenerator` in .NET, `crypto.getRandomValues` in browsers). |
| **Public client** | An app that **cannot keep a secret**: a mobile app or a browser SPA. Anyone can download it and read any "secret" inside. |
| **Confidential client** | An app running on a server, which **can** keep a client secret. HiveSpace's gateway is one. |
| **Custom URL scheme** | On a phone, an app can register links like `myapp://callback` so the OS opens that app. Two apps can register the same scheme. |
| **Front channel / back channel** | Through the browser (visible, leaky) / server to server (private). See [oauth2](oauth2.md). |

## The story: life without it

**Minh** uses **BankApp** on his phone, which logs in with OAuth. BankApp is a public client: it has no secret.

1. BankApp opens the system browser at the login server: `/authorize?client_id=bankapp&redirect_uri=bankapp://callback`.
2. Minh logs in. The login server redirects to `bankapp://callback?code=XYZ`.
3. The phone's OS must decide which app opens `bankapp://`. A malicious **FlashlightApp** Minh installed last week
   also registered `bankapp://`. The OS gives the link **to FlashlightApp**.
4. FlashlightApp now has `code=XYZ`. It calls `/token` with `client_id=bankapp&code=XYZ`. There's no secret to check,
   because BankApp has none.
5. The login server returns tokens for Minh's account **to the attacker**.

The code was the only thing needed. Anyone who saw it could use it.

A related attack hits even apps **with** a secret, called **code injection**: an attacker logs in to their own account,
gets a code, and tricks the victim's browser into delivering that code to the real app's callback. The real app
redeems it with its real secret, and the victim is now working inside the attacker's account (for example, saving a
card into it).

What we want instead:

1. A stolen code is worthless without something the thief can't have.
2. That "something" must never travel through the browser where the thief can see it.
3. It must work without a client secret (phones, SPAs).

## The idea in plain words

A **coat check with a torn ticket**:

1. You give your coat to the attendant and tear a ticket in half.
2. You keep one half (**verifier**). You give the attendant a **photo** of your half (**challenge**). The photo is
   enough to recognise the half later, but you can't make the half from the photo.
3. Later, someone shows up with the claim slip (the **code**). The attendant only returns the coat if they also
   present the real torn half that matches the photo.
4. A thief who copied the claim slip, or even saw the photo, doesn't have your half.

| Coat check | PKCE |
| :-- | :-- |
| Your torn half | `code_verifier`: a random string the app keeps |
| The photo of it | `code_challenge` = `BASE64URL(SHA256(code_verifier))` |
| The claim slip | The authorization code |
| Attendant compares half with photo | The server hashes the verifier and compares it to the stored challenge |

## Step by step, with real messages

```mermaid
sequenceDiagram
    participant C as App (client)
    actor B as Browser
    participant AS as Login server

    C->>C: 1. verifier = random, challenge = BASE64URL(SHA256(verifier))
    C-->>B: 2. 302 /authorize?...&code_challenge=CH&code_challenge_method=S256
    B->>AS: 3. /authorize (user logs in)
    AS->>AS: 4. store CH next to the code it issues
    AS-->>B: 5. 302 callback?code=C
    B->>C: callback?code=C
    C->>AS: 6. POST /token code=C & code_verifier=verifier   [back channel]
    AS->>AS: 7. SHA256(verifier) == CH ? tokens : invalid_grant
    AS-->>C: tokens
```

### Step 1: the app makes a secret and its fingerprint

The app generates a fresh random **verifier** for **this login attempt only** (43–128 characters from
`A–Z a–z 0–9 - . _ ~`), then hashes it. Using the example from RFC 7636 Appendix B:

```text
code_verifier  = dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk
SHA-256 (hex)  = 13d31e961a1ad8ec2f16b10c4c982e0876a878ad6df144566ee1894acb70f9c3
code_challenge = E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM   (the 32 bytes above, base64url)
```

The app keeps the verifier **private** (on a server, in memory or in encrypted state). Only the challenge leaves.

### Step 2: only the fingerprint goes through the browser

```http
HTTP/1.1 302 Found
Location: http://localhost:5080/connect/authorize?client_id=hivespace-storefront
  &response_type=code&redirect_uri=...&scope=openid...&state=...
  &code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM
  &code_challenge_method=S256
```

| Parameter | Why it is there |
| :-- | :-- |
| `code_challenge` | The fingerprint. Safe to show: you can't compute the verifier from it |
| `code_challenge_method=S256` | "I used SHA-256". The other value, `plain`, means challenge = verifier, which leaks the secret into the URL; avoid it |

### Steps 3–5: the login server remembers the challenge

The user logs in. The server stores `E9Melhoa...` **together with** the code it issues, then redirects with `code=C`.
Anyone may see `C` now. That is fine.

### Step 6: the app proves it started this login

```http
POST /connect/token HTTP/1.1
Content-Type: application/x-www-form-urlencoded

grant_type=authorization_code&code=C&redirect_uri=...
&code_verifier=dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk
```

This goes on the **back channel**: the browser never sees the verifier.

### Step 7: the server checks

It computes `BASE64URL(SHA256("dBjftJeZ...EjXk"))` = `E9Melhoa...-cM`, compares it with what it stored for code `C`,
and issues tokens only if they are equal. Otherwise it answers `400 invalid_grant`.

## Worked example

The same theft as the story, now with PKCE:

| Step | Without PKCE | With PKCE |
| :-- | :-- | :-- |
| BankApp starts login | Sends nothing secret | Keeps verifier `dBjf...EjXk`, sends challenge `E9Me...-cM` |
| FlashlightApp steals `code=XYZ` | Has everything it needs | Has the code and could even see the challenge in the URL |
| FlashlightApp calls `/token` | Gets Minh's tokens | Must send a `code_verifier`. It doesn't have one; it can't reverse the hash. Gets `invalid_grant` |
| BankApp calls `/token` | (Too late, already used) | Sends the real verifier, gets the tokens |

Code injection with PKCE: the attacker's code was issued with the **attacker's** challenge. The real app redeems it
with **its own** verifier for the victim's login attempt, so the hashes don't match and the server refuses.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "PKCE is only for mobile apps." | It started there, but today's best practice (RFC 9700) and OAuth 2.1 use it for **every** client, including server apps with a secret. |
| "PKCE replaces the client secret." | They prove different things: the secret proves **which app**; PKCE proves **which login attempt**. Confidential clients use both. |
| "PKCE protects my tokens." | It only protects the **code** on its trip through the browser. Once tokens exist, you protect them separately ([bff-pattern](bff-pattern.md)). |
| "The challenge must be kept secret." | No, it is a hash; showing it is safe. The **verifier** is the secret. |
| "I can reuse one verifier." | Each login attempt needs a fresh one, otherwise a stolen verifier works again. |

## Try it yourself

1. Compute the RFC example yourself (Python):
   ```bash
   python -c "import hashlib,base64;v=b'dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk';print(base64.urlsafe_b64encode(hashlib.sha256(v).digest()).rstrip(b'=').decode())"
   ```
   It prints `E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM`. Change one letter of the verifier and see the whole output change.
2. Sign in on http://localhost:5080 with DevTools → Network open. Find `code_challenge` in the `/connect/authorize`
   URL. Sign out and in again: the challenge is different each time (a fresh verifier per attempt).
3. Search the network log for the verifier. You won't find it: the gateway sends it server to server.

# Part 2 — Reference and interview

## Variants and when to use each

| Situation | PKCE? |
| :-- | :-- |
| Public client (SPA, mobile, desktop, CLI) | **Required**: it is the only proof the client has |
| Confidential client (server-side web app, BFF) | **Recommended** by RFC 9700 and required in OAuth 2.1: stops code injection |
| Client credentials / device grant | Not applicable (no authorization code) |
| `plain` method | Avoid; only if the client truly cannot do SHA-256 |

Servers should **require** PKCE and **reject `plain`**, otherwise an attacker can downgrade.

## Security and pitfalls

| Pitfall | Effect | Defence |
| :-- | :-- | :-- |
| Server accepts requests without PKCE | Attacker strips the challenge and the old attacks work | Server requires PKCE per client (OpenIddict `RequireProofKeyForCodeExchange`) |
| `plain` allowed | Challenge = verifier is visible in the browser URL | Accept `S256` only |
| Reusing a verifier | Defeats the "one attempt" binding | Fresh verifier per authorize request |
| Weak randomness | Guessable verifier | CSPRNG, ≥ 256 bits recommended |
| Thinking PKCE replaces `state` | PKCE binds code to client; `state` also carries app state | RFC 9700 allows PKCE as the CSRF protection when the AS is known to support it; keeping `state` too costs nothing |
| Thinking PKCE protects tokens | PKCE only protects the **code**; tokens stolen later (XSS) are not covered | Keep tokens out of the browser ([BFF](bff-pattern.md)) |

## Compared with neighbours

| | Client secret | PKCE | `state` | `nonce` |
| :-- | :-- | :-- | :-- | :-- |
| Proves | *Which client* redeems the code | *Same attempt* that started the flow | Callback belongs to this browser's flow | ID token belongs to this login |
| Checked by | AS at `/token` | AS at `/token` | Client at callback | Client on the ID token |
| Works for public clients | No | Yes | Yes | Yes |

## Applied in HiveSpace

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

## Interview questions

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

## References

- [RFC 7636 — Proof Key for Code Exchange](https://www.rfc-editor.org/rfc/rfc7636) — the mechanism and the original mobile threat.
- [RFC 9700 — OAuth 2.0 Security Best Current Practice](https://www.rfc-editor.org/rfc/rfc9700) — PKCE for all clients, code injection.
- [RFC 8252 — OAuth 2.0 for Native Apps](https://www.rfc-editor.org/rfc/rfc8252) — PKCE with system browsers and redirect schemes.
- [oauth.net/2/pkce](https://oauth.net/2/pkce/) — short readable summary.
