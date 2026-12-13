# CSRF (cross-site request forgery)

> Related: [cookie-security](cookie-security.md) · [bff-pattern](bff-pattern.md) · [auth-attack-defences](auth-attack-defences.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-002](../features/FEAT-002-profile-and-language.md), [FEAT-003](../features/FEAT-003-change-password.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

CSRF is when another website makes **your** browser send a request to a site where you are signed in, and the site
believes you meant it.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Cookie** | A value the browser sends to its host **automatically**, whoever caused the request. |
| **Origin** | Scheme, host and port: `https://hivespace.vn`. |
| **Same-origin policy** | A page may *send* many requests to other origins, but may not *read* the answers. |
| **Simple request** | A request an old HTML form could make: GET or POST, form-like content type, no custom header. |
| **CORS** | The rules a server uses to allow other origins. |
| **Preflight** | An `OPTIONS` request the browser sends first, to ask "may this origin do this?". |
| **Safe method** | GET, HEAD, OPTIONS: must not change anything. |

## The story: life without it

An is signed in to a shop. Changing the email there is one form POST, checked only by the session cookie.

An opens `https://free-gifts.example`. The page contains:

```html
<form action="https://shop.example/account/email" method="post">
  <input type="hidden" name="email" value="mallory@evil.example">
</form>
<script>document.forms[0].submit()</script>
```

1. The browser posts the form to the shop.
2. It attaches An's shop cookie, because it always does.
3. The shop sees a valid session and changes the email.
4. Mallory presses "forgot password" and owns the account.

Mallory never saw the cookie and never read the answer. Sending was enough.

What we want instead: a request that changes something must prove it came from **our own page**.

## The idea in plain words

A bank that accepts any letter with your signature stamp on it. Your stamp lies on your desk, and anyone who visits can
use it. The fix: letters must also carry a word that only people inside your house know.

| Letter | Web |
| :-- | :-- |
| The stamp anyone nearby can press | The cookie, attached automatically |
| A letter you did not write | The forged request |
| The word only your household knows | A token or header only your own page can add |
| The postmark | `Origin` / `Sec-Fetch-Site`, written by the browser |

## Step by step, with real messages

### 1. A normal request from the SPA

```http
PUT /v1/me/profile/language HTTP/1.1
Host: hivespace.vn
Cookie: hs.bff.stf=CfDJ8FAKE
X-HS-CSRF: 1
Sec-Fetch-Site: same-origin
Content-Type: application/json

{"language":"en"}
```

| Part | Who adds it | Can another site add it? |
| :-- | :-- | :-- |
| `Cookie` | The browser | Yes, this is the problem (`SameSite=Lax` removes most cases) |
| `X-HS-CSRF: 1` | Our JavaScript | **No**, not without a preflight we never allow |
| `Sec-Fetch-Site` | The browser | No, scripts may not set `Sec-*` headers |

The value `1` is no secret. What counts is that the header **is there**, because only our own page can add one.

### 2. The attacker tries a form

A form can set fields, but never headers:

```http
POST /v1/shops HTTP/1.1
Host: hivespace.vn
Origin: https://free-gifts.example
Sec-Fetch-Site: cross-site
Content-Type: application/x-www-form-urlencoded
```

```http
HTTP/1.1 403 Forbidden
Content-Type: application/json

{"code":"common.forbidden","message":"..."}
```

Two layers worked: `SameSite=Lax` kept the cookie away, and the header is missing.

### 3. The attacker tries `fetch` with the header

A custom header makes the request "not simple", so the browser asks first:

```http
OPTIONS /v1/shops HTTP/1.1
Host: hivespace.vn
Origin: https://free-gifts.example
Access-Control-Request-Method: POST
Access-Control-Request-Headers: x-hs-csrf
```

HiveSpace sends no `Access-Control-Allow-*` headers at all, so the browser stops. The real POST is never sent.

### 4. The special case: sign-out

Sign-out must be a real form POST, because the browser has to follow redirects through Identity. A form cannot add
`X-HS-CSRF`, so this endpoint checks the browser's own header:

```http
POST /bff/logout HTTP/1.1
Host: hivespace.vn
Sec-Fetch-Site: same-origin
```

Anything else, including a missing header, gets 403.

## Worked example

| Attack on HiveSpace | Cookie sent? | `X-HS-CSRF`? | Result |
| :-- | :-- | :-- | :-- |
| Cross-site form POST to `/v1/*` | No (Lax) | No | 403 |
| Cross-site `fetch` without the header | No | No | 403 |
| Cross-site `fetch` with the header | — | — | Preflight fails, nothing sent |
| Form on a hacked `seller.hivespace.vn` posting to the **storefront** host | **Yes**: same site | No | 403: here only the header saves us |
| Link to a GET that changes data | Yes (Lax allows it) | Not checked | **Would work.** So GETs must never change anything |
| XSS on our own page | Yes | Yes | **Works.** CSRF defences do not stop XSS |

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| CORS protects against CSRF | CORS controls **reading** and preflights. Simple requests are still sent. |
| HTTPS stops it | The forged request is perfectly encrypted. |
| `SameSite=Lax` is enough | Not against sibling subdomains or GETs with side effects. |
| A JSON API is safe because forms cannot send JSON | `text/plain` forms can carry JSON text, and some servers accept it. |
| APIs with bearer tokens need CSRF tokens | If the browser does not attach the credential itself, there is no CSRF. |
| The header value must be secret | With a custom-header check, presence is the proof. |

## Try it yourself

1. Signed in on the storefront, run these in the Console and compare:

   ```js
   await fetch('/v1/me/profile/language', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: '{"language":"en"}' })
   await fetch('/v1/me/profile/language', { method: 'PUT', headers: { 'Content-Type': 'application/json', 'X-HS-CSRF': '1' }, body: '{"language":"en"}' })
   ```
2. Open `https://example.com`, and from its Console call the second one with the full `http://localhost:5080` address. Look
   at the Network tab: which request was sent, and which was not?
3. Find the `Sec-Fetch-Site` value for a click on Sign out.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| Synchroniser token (random value in the page and the session) | Server-rendered forms | Stateless SPAs: extra plumbing |
| Double-submit cookie (same random value in a cookie and a header) | No server session. Sign the value and bind it to the session | Subdomains you do not trust, if unsigned |
| Custom header (HiveSpace) | SPA and API on one origin, all writes by `fetch` | Plain HTML forms |
| Fetch Metadata (`Sec-Fetch-Site`) | A cheap rule in middleware; plain forms | As the only check where old browsers matter: fall back to `Origin` |
| `SameSite` cookies | Always, as a second layer | As the only layer |

## Security and pitfalls

- **State-changing GETs.** The largest hole, because every layer lets GETs through.
- **Routes outside the middleware.** A rule on `/v1/*` does not cover `/bff/*`. HiveSpace met this in FEAT-002.
- **Loose CORS.** `Access-Control-Allow-Origin` that echoes any origin, plus credentials, removes the custom-header
  defence.
- **Login CSRF.** The attacker signs the victim in to the **attacker's** account and collects what they type. Protect
  the login request too; in OAuth this is the job of `state`.
- **Method override** (`_method=DELETE` in a form) can turn a simple request into a dangerous one.

## Compared with neighbours

| | CSRF | XSS |
| :-- | :-- | :-- |
| Attacker's code runs on | Another site | **Your** page |
| Can read responses | No | Yes |
| Defence | Header, token, SameSite | Output encoding, CSP |
| If present | Other defences hold | All CSRF defences are useless |

| | CSRF | Clickjacking | SSRF |
| :-- | :-- | :-- | :-- |
| Tricks | The browser | The user's clicks, through a frame | The server |

## Applied in HiveSpace

**FEAT-001.** `CsrfHeaderMiddleware` runs before authentication. Any request that is not GET, HEAD or OPTIONS under
`/v1` without `X-HS-CSRF: 1` gets `403 common.forbidden`
([GatewayAuth.cs:208-225](../../../gateway/src/Gateway/Auth/GatewayAuth.cs#L208)). Cookies are `SameSite=Lax`, and the
gateway configures no CORS. Sign-out checks `Sec-Fetch-Site`
([BffEndpoints.cs:50-56](../../../gateway/src/Gateway/Auth/BffEndpoints.cs#L50)). The SPA sets the header once on the
generated client ([api.ts:6](../../../web/apps/storefront/src/features/profile/api.ts#L6)).

**FEAT-002.** `POST /bff/session/refresh` sits outside `/v1`, so it repeats the check itself
([BffEndpoints.cs:36-48](../../../gateway/src/Gateway/Auth/BffEndpoints.cs#L36)).

**FEAT-003.** The acceptance audit found that the 403 was tested only for the profile routes and added the password
route. "It is protected the same way" is a claim to test per route.

**FEAT-004.** The Google round trip uses `state` with a correlation cookie, which is the OAuth form of CSRF protection
([oauth2](oauth2.md)).

**Residual.** `/connect/logout` accepts GET and clears `hs.idp`, so another site can force a sign-out by navigating the
browser there. That is a nuisance, not a takeover.

## Interview questions

1. **Explain CSRF and how you prevent it in an SPA with cookies.**
   <details><summary>Answer</summary>

   Another site triggers a request and the browser attaches the session cookie. Prevent it in layers: **no side effects
   on GET**, `SameSite=Lax` cookies, and a **custom header** on every write. A form cannot add headers, and a cross-origin
   `fetch` with one needs a CORS preflight that the server refuses. Optionally check `Sec-Fetch-Site` or `Origin`.
   </details>

2. **Why does a header with the constant value `1` work? An attacker knows it.**
   <details><summary>Answer</summary>

   Knowing it does not help. The attacker must make the **victim's browser** send it. Forms and images cannot set
   headers, and scripts from another origin trigger a preflight. The defence is "only same-origin code can add headers",
   so it depends on strict CORS.
   </details>

3. **Cookies are SameSite=Lax. Why keep the header?**
   <details><summary>Answer</summary>

   SameSite works per **site**. `seller.hivespace.vn` and `hivespace.vn` are one site, so a hacked or taken-over subdomain
   can still send the storefront cookie. OWASP treats SameSite as defence in depth. The header also protects against a
   future change to the cookie settings.
   </details>

4. **Does a mobile app calling the API with `Authorization: Bearer` need CSRF protection?**
   <details><summary>Answer</summary>

   No. CSRF needs a credential that the **browser attaches automatically**. A bearer header is added by code. If the same
   API also accepts a cookie, the cookie path still needs protection.
   </details>

5. **Why is sign-out treated differently in HiveSpace?**
   <details><summary>Answer</summary>

   It must be a browser navigation, so that redirects can pass Identity and clear `hs.idp`. A form POST cannot carry the
   header, so the gateway checks `Sec-Fetch-Site: same-origin`, which the browser writes and scripts cannot fake. A `fetch`
   with the header was rejected because it could not complete that redirect chain.
   </details>

## References

- [OWASP CSRF Prevention Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Cross-Site_Request_Forgery_Prevention_Cheat_Sheet.html) — tokens, custom headers, Fetch Metadata, and why SameSite is a supplement.
- [MDN: Sec-Fetch-Site](https://developer.mozilla.org/en-US/docs/Web/HTTP/Reference/Headers/Sec-Fetch-Site) — the values and what each means.
- [MDN: CORS](https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/CORS) — simple requests and preflights.
- [RFC 9110 §9.2.1](https://www.rfc-editor.org/rfc/rfc9110#section-9.2.1) — safe methods.
