# OAuth 2.0

> Related: [oidc](oidc.md) · [pkce](pkce.md) · [bff-pattern](bff-pattern.md) · [jwt](jwt.md) · [refresh-token-rotation](refresh-token-rotation.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

OAuth 2.0 is a set of rules that lets one application use your account on another service (for example "read my
Google Photos") **without ever seeing your password**. Instead of your password, the application gets a temporary
pass, called an **access token**, that only allows what you agreed to.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Browser** | The program the user sees (Chrome, Edge). It runs on the user's computer, so anything in it can be seen or changed by the user, by extensions, or by malicious scripts. |
| **Server** | A program running in a data centre. Users cannot see inside it, so it can keep secrets. |
| **HTTP request / response** | How a browser or server talks to a server: a request has a method (`GET` = read, `POST` = send data), a URL, headers (key–value metadata) and maybe a body. The server answers with a status code (`200 OK`, `302 Found`, `401 Unauthorized`) and a body. |
| **Query string** | The part of a URL after `?`: `https://shop.test/search?q=shoes&page=2` has two parameters, `q` and `page`. It is visible in the address bar, in browser history and in server logs. |
| **Redirect (302)** | A response that says "go to this other URL instead" in a `Location` header. The browser follows it automatically. OAuth uses redirects to move the user between websites. |
| **HTTPS / TLS** | HTTP encrypted on the wire, so nobody between the two computers can read or change the messages. |
| **Token** | A string that works like a ticket. Whoever holds it can use it. It is not a password: it is issued for a purpose, expires, and can be cancelled. |
| **Bearer token** | A token that works for "whoever bears (holds) it", with no other proof. Like cash: if someone steals it, they can spend it. Sent as the header `Authorization: Bearer <token>`. |
| **API** | A server endpoint meant for programs, not humans: `GET /api/photos` returns JSON. |
| **Front channel** | Messages that travel **through the browser**, usually as redirects with data in the URL. Easy to see and tamper with. |
| **Back channel** | Messages sent **directly from one server to another** over HTTPS. The browser never sees them. |
| **Authentication vs authorization** | Authentication = proving **who you are** (password, fingerprint). Authorization = deciding **what you may do** (read photos, not delete them). OAuth is about authorization. |

## The story: life without it

Meet **Lan**. She keeps her photos in **PhotoCloud**. She finds a website, **PrintNow**, that prints photo albums.
PrintNow wants to read her photos from PhotoCloud.

Before OAuth, this is how it worked:

1. PrintNow shows a form: "Enter your PhotoCloud email and password."
2. Lan types her password into **PrintNow's** page.
3. PrintNow's server logs in to PhotoCloud **as Lan**, with her password, and downloads the photos.
4. PrintNow keeps the password in its database, so it can do the same next month.

What goes wrong:

- **Too much power.** With the password, PrintNow can also delete photos, change Lan's email or read her messages.
  Lan wanted "read photos", but a password gives everything.
- **No expiry.** PrintNow can keep using it forever.
- **No way to undo just one app.** To stop PrintNow, Lan must change her password, which also breaks every other app
  she gave it to.
- **One leak, total loss.** If PrintNow's database is hacked, the attackers get Lan's real PhotoCloud password, and
  probably her email password too if she reuses it.
- **Lan learns a bad habit.** She gets used to typing her password into other sites. That is exactly what phishing
  sites rely on.

What we want instead:

1. Lan types her password **only on PhotoCloud's own page**.
2. PhotoCloud asks her: "PrintNow wants to **read your photos**. Allow?"
3. PrintNow gets a **ticket** that only allows reading photos, expires soon, and can be cancelled for PrintNow alone.

That ticket is the **access token**, and the rules for getting it are OAuth 2.0.

## The idea in plain words

Think of a **hotel**:

1. You show your passport **at reception** (only reception sees it).
2. Reception gives you a **key card**.
3. The card opens **your room and the gym**, not other rooms.
4. It stops working on check-out day.
5. Doors never see your passport. They only check the card.

| Hotel | OAuth 2.0 | In the story | In HiveSpace |
| :-- | :-- | :-- | :-- |
| You, the guest | **Resource owner**: the user who owns the data | Lan | The buyer or seller |
| Someone you let into your room | **Client**: the app that wants access | PrintNow | The gateway (BFF) |
| Reception | **Authorization server (AS)**: checks who you are, issues tokens | PhotoCloud's login service | The Identity service (OpenIddict) |
| A door with a card reader | **Resource server (RS)**: the API that accepts tokens | PhotoCloud's photo API | The gateway edge and the services behind it |
| The key card | **Access token** | | A 15-minute signed JWT |
| "Room and gym only" | **Scope**: what the token allows | `photos.read` | `openid email profile roles offline_access` |
| A voucher to get a new card without showing your passport again | **Refresh token** | | 7 days, kept by the gateway |

## Step by step, with real messages

The most common way to get a token is the **authorization code flow**. Here it is with PrintNow and PhotoCloud. All
values are fake.

```mermaid
sequenceDiagram
    actor L as Lan's browser
    participant P as PrintNow server (client)
    participant AS as PhotoCloud login (authorization server)
    participant API as PhotoCloud photo API (resource server)

    L->>P: 1. click "Import from PhotoCloud"
    P-->>L: 2. 302 redirect to AS /authorize?...
    L->>AS: 3. GET /authorize?...
    AS-->>L: 4. login page, then "Allow PrintNow to read photos?"
    L->>AS: Lan logs in and clicks Allow
    AS-->>L: 5. 302 redirect to PrintNow /callback?code=...&state=...
    L->>P: 6. GET /callback?code=...&state=...
    P->>AS: 7. POST /token (code + client secret + code_verifier)  [back channel]
    AS-->>P: 8. access_token, refresh_token
    P->>API: 9. GET /photos  Authorization: Bearer <access_token>
    API-->>P: 10. Lan's photos (JSON)
```

### Steps 1–2: PrintNow sends Lan to PhotoCloud

Lan clicks "Import". PrintNow does **not** show a password box. It answers with a redirect to PhotoCloud:

```http
HTTP/1.1 302 Found
Location: https://login.photocloud.test/authorize
  ?response_type=code
  &client_id=printnow
  &redirect_uri=https%3A%2F%2Fprintnow.test%2Fcallback
  &scope=photos.read
  &state=af0ifjsldkj
  &code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM
  &code_challenge_method=S256
```

(Line breaks are added for reading; a real URL is one line.)

| Parameter | What it is | Why it is there |
| :-- | :-- | :-- |
| `response_type=code` | "Send me back an authorization code" | Picks the authorization code flow |
| `client_id=printnow` | PrintNow's public name, registered with PhotoCloud in advance | So PhotoCloud knows which app is asking and can show its name to Lan |
| `redirect_uri` | Where to send Lan back afterwards | PhotoCloud only accepts URIs registered for `printnow`, so a code can't be sent to an attacker's site |
| `scope=photos.read` | What PrintNow asks for | Lan sees it and approves only this |
| `state` | A random value PrintNow remembers for this browser | PrintNow checks it on return, so an attacker can't push their own response into Lan's browser (CSRF, explained in [bff-pattern](bff-pattern.md)) |
| `code_challenge`, `code_challenge_method` | The PKCE challenge, a hash of a secret PrintNow keeps | Ties the code to this exact login attempt (see [pkce](pkce.md)) |

### Steps 3–4: Lan logs in **at PhotoCloud**

The browser follows the redirect. Lan is now on `login.photocloud.test`. She can check the address bar. She types her
password **here**, and PhotoCloud asks "Allow PrintNow to read your photos?" PrintNow never sees any of it.

### Steps 5–6: PhotoCloud sends Lan back with a code

```http
HTTP/1.1 302 Found
Location: https://printnow.test/callback?code=SplxlOBeZQQYbYS6WxSbIA&state=af0ifjsldkj
```

| Parameter | What it is | Why it is there |
| :-- | :-- | :-- |
| `code` | The **authorization code**: a one-time, short-lived (seconds to minutes) ticket that can be swapped for tokens | It travels through the browser, so it is designed to be useless alone: it needs PrintNow's secret and PKCE verifier |
| `state` | The same value PrintNow sent | PrintNow compares it with what it stored. A mismatch means "this response is not from the login I started": reject it |

### Steps 7–8: PrintNow swaps the code for tokens (back channel)

PrintNow's **server** calls PhotoCloud **directly**. The browser is not involved:

```http
POST /token HTTP/1.1
Host: login.photocloud.test
Content-Type: application/x-www-form-urlencoded
Authorization: Basic cHJpbnRub3c6czNjcjN0   (base64 of "printnow:s3cr3t")

grant_type=authorization_code
&code=SplxlOBeZQQYbYS6WxSbIA
&redirect_uri=https%3A%2F%2Fprintnow.test%2Fcallback
&code_verifier=dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk
```

| Parameter | Why it is there |
| :-- | :-- |
| `grant_type=authorization_code` | "I'm swapping a code". The same endpoint also handles other grants, such as refresh |
| `code` | The code from step 6 |
| `redirect_uri` | Must match step 2, so a code issued for one URI can't be redeemed for another |
| `code_verifier` | The PKCE secret. PhotoCloud hashes it and checks that it matches the `code_challenge` from step 2 |
| `Authorization: Basic ...` | The **client secret**: proves this request really comes from PrintNow's server |

The answer:

```http
HTTP/1.1 200 OK
Content-Type: application/json

{
  "access_token": "eyJhbGciOiJFUzI1NiJ9.eyJzdWIiOi...",
  "token_type": "Bearer",
  "expires_in": 900,
  "refresh_token": "8xLOxBtZp8",
  "scope": "photos.read"
}
```

| Field | Meaning |
| :-- | :-- |
| `access_token` | The pass for the API. Often a [JWT](jwt.md) |
| `token_type: Bearer` | Use it as `Authorization: Bearer ...`; whoever holds it can use it |
| `expires_in: 900` | Valid for 900 seconds (15 minutes) |
| `refresh_token` | Used later at `/token` to get a new access token without Lan logging in again ([refresh-token-rotation](refresh-token-rotation.md)) |
| `scope` | What was actually granted (may be less than requested) |

### Steps 9–10: PrintNow calls the API

```http
GET /photos HTTP/1.1
Host: api.photocloud.test
Authorization: Bearer eyJhbGciOiJFUzI1NiJ9.eyJzdWIiOi...
```

The photo API checks the token: is it genuine, not expired, meant for this API, and does it include `photos.read`?
If yes, it returns Lan's photos. It never sees Lan's password.

### Why two steps (code, then token)?

Why not put the access token directly in the step-5 redirect? Because the front channel leaks: URLs are stored in
browser history, sent in `Referer` headers, written in proxy logs, and readable by browser extensions. So only the
**code** goes there, and a code is worthless without the client secret and PKCE verifier. The valuable token travels
only on the **back channel**. (An old flow called "implicit" did put the token in the URL, and it is now forbidden.)

## Worked example

Lan's timeline in minutes:

| Time | What happens |
| :-- | :-- |
| 0:00 | Lan clicks "Import". Redirect to PhotoCloud |
| 0:20 | Lan logs in at PhotoCloud and clicks Allow. Redirect back with `code` (valid ~1 minute, one use) |
| 0:21 | PrintNow swaps the code: gets an access token (valid until 15:21) and a refresh token |
| 0:21–15:21 | PrintNow calls the API with the access token |
| 15:21 | The access token expires; the API answers `401` |
| 15:21 | PrintNow sends the refresh token to `/token` with `grant_type=refresh_token`, gets a new access token. Lan does nothing |
| Day 3 | Lan opens PhotoCloud settings → "Connected apps" → removes PrintNow. PhotoCloud revokes the refresh token. Within 15 minutes PrintNow loses access. Lan's password never changed and her other apps keep working |

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "OAuth is a login protocol." | OAuth is about **access** (authorization). It does not tell the client who the user is in a standard way. Login is added by [OpenID Connect](oidc.md) on top of OAuth. |
| "The access token proves who the user is." | It proves that someone allowed *some* client to call *this* API. It may have been issued to a different app. Use the OIDC ID token for identity. |
| "OAuth encrypts my data." | No. HTTPS protects the messages. OAuth only decides who gets a token. |
| "The client sees my password." | Never, in correct OAuth. You type it only on the authorization server's page. |
| "A token is just a password with a different name." | A token is limited (scopes), short-lived, issued to one app, and revocable without touching your password. |
| "OAuth is only for third-party apps." | It also fits first-party apps with several clients and APIs, like HiveSpace: one login, standard tokens every service can check. |

## Try it yourself

1. Start the stack (`dotnet run --project apphost/HiveSpace.AppHost`) and open http://localhost:5080.
2. Open **DevTools → Network** and tick **Preserve log**. Click **Sign in** and log in.
3. Find the request to `/connect/authorize`. Read its query string and match every parameter to the table in
   steps 1–2. Notice `client_id=hivespace-storefront` and `code_challenge_method=S256`.
4. Find the redirect to `/bff/callback?code=...&state=...`: that is step 5.
5. Look for a request to `/connect/token`. You **won't find one**: the gateway makes it server to server (back
   channel), so the browser never sees the tokens.
6. Open http://localhost:5080/.well-known/openid-configuration. It lists the endpoints (`authorization_endpoint`,
   `token_endpoint`, `revocation_endpoint`) and the supported `grant_types_supported`.

# Part 2 — Reference and interview

## Variants and when to use each

| Grant | Use when | Avoid when |
| :-- | :-- | :-- |
| **Authorization code + PKCE** | Any app with a user: web apps, SPAs, mobile, desktop | Never avoid it; it is the default |
| **Client credentials** | Service to service, no user (a cron job calling an API) | A user is involved |
| **Device authorization** (RFC 8628) | Devices with no browser or keyboard (TV, CLI): user enters a code on a phone | A normal browser is available |
| **Refresh token** | Getting new access tokens without asking the user again | The client cannot store it safely |
| ~~Implicit~~ | Deprecated: token in the URL fragment, no refresh, leaks via history | Always (RFC 9700 says do not use) |
| ~~Resource owner password~~ | Deprecated: the client collects the password | Always (defeats the purpose of OAuth) |

**Client types:** a **confidential** client can keep a secret (a server: HiveSpace's gateway). A **public** client
cannot (an SPA's JavaScript, a mobile app binary), so it relies on PKCE alone.

**OAuth 2.1** (IETF draft) mostly consolidates current best practice: PKCE required for code flow, implicit and
password grants removed, exact redirect URI matching, refresh tokens sender-constrained or rotated for public clients.

## Security and pitfalls

| Pitfall | Attack | Defence |
| :-- | :-- | :-- |
| Loose redirect URI matching (prefix or wildcard) | Attacker registers `https://app.com.evil.io` or an open redirect on the client and receives the code | Exact string match of pre-registered URIs (HiveSpace seeds exact URIs) |
| No `state` / no PKCE | Login CSRF: attacker's code lands in the victim's session | `state` bound to the user's browser, plus PKCE |
| Code interception | A malicious app or proxy grabs the code | [PKCE](pkce.md); short code lifetime; one-time codes |
| Tokens in the browser | XSS steals tokens (especially long-lived refresh tokens) | [BFF](bff-pattern.md), or in-memory only + rotation |
| Token sent to the wrong API | An API accepts a token meant for another API | Validate `aud` (HiveSpace checks `hivespace-api`) |
| Long-lived access tokens | A leaked token works for hours or days | Short lifetime + refresh |
| Using OAuth for login without OIDC | "I got an access token, so the user is X" — tokens can be issued for another client (confused deputy) | Use OIDC's ID token, validate `aud` = your client id |
| Bearer token replay | Anyone with the token can use it | TLS everywhere; short lifetime; sender-constrained tokens (DPoP RFC 9449, mTLS RFC 8705) |

## Compared with neighbours

| | OAuth 2.0 | OpenID Connect | SAML 2.0 | API key |
| :-- | :-- | :-- | :-- | :-- |
| Purpose | Delegated authorization | Authentication (on OAuth) | Authentication + attributes (enterprise SSO) | Identify a calling app |
| Token | Access token (opaque or JWT) | ID token (always JWT) + access token | XML assertion | Static string |
| User involved | Usually | Yes | Yes | No |
| Typical use | "App X may read my calendar" | "Sign in with Google" | Corporate SSO to SaaS | Server calls a third-party API |

## Applied in HiveSpace

**FEAT-001 — register and sign in.** Identity is the authorization server, built with OpenIddict
([OpenIddictSetup.cs:73-119](../../../services/identity/src/Identity.Api/Oidc/OpenIddictSetup.cs)). It allows only the
authorization code and refresh token grants, requires PKCE, issues 15-minute JWT access tokens and 7-day refresh
tokens with zero reuse leeway (rotation), and exposes `/connect/authorize`, `/connect/token`, `/connect/revoke`
(RFC 7009). The clients are seeded at start-up as **confidential**, first-party (implicit consent, no consent screen),
with exact redirect URIs (lines 171-198).

The **client** is the gateway, not the SPA ([GatewayAuth.cs:65-104](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)).
It does the code exchange on the back channel straight to Identity's internal address, and keeps the tokens. See
[bff-pattern](bff-pattern.md).

The **resource server** role is split: the gateway validates every access token at the edge
([AccessTokenValidator.cs](../../../gateway/src/Gateway/Auth/AccessTokenValidator.cs)) and services receive it as a
bearer token plus `X-User-Id` / `X-User-Roles`.

Where HiveSpace departs from the textbook:
- First-party login: the "AS login page" is an SPA screen (`/signin`) served on the same origin, not a page rendered
  by Identity (FEAT-001 decision D-1). The protocol does not care where the page lives, only that the AS sets the
  session before issuing a code.
- No consent screen: allowed for first-party clients; you would add consent for third-party apps.

## Interview questions

1. **What are the four OAuth roles? Map them to a real system.**
   <details><summary>Answer</summary>

   **Resource owner** (the user), **client** (the app wanting access), **authorization server** (authenticates the
   user and issues tokens), **resource server** (the API that accepts tokens). In HiveSpace: the buyer; the gateway
   BFF; the Identity service with OpenIddict; the gateway edge and the services behind it. In "Sign in with Google to
   app X, which reads your calendar": you; app X; Google's accounts server; Google Calendar API.
   </details>

2. **Why does the authorization code flow use a code instead of returning the token directly?**
   <details><summary>Answer</summary>

   The redirect back to the client goes through the **browser** (front channel): URLs end up in history, logs and
   `Referer` headers, and can be intercepted. A code is one-time, short-lived and useless without client authentication
   and the PKCE verifier. The exchange for real tokens happens on the **back channel**, server to server over TLS. The
   deprecated implicit grant returned the token in the URL fragment, which is exactly the leak this avoids.
   </details>

3. **When would you use the client credentials grant?**
   <details><summary>Answer</summary>

   When there is **no user**: a service or job calling an API as itself, for example a nightly report job calling a
   reporting API. The client authenticates with its own secret or certificate and gets a token whose subject is the
   client. No refresh token is needed: it just asks again. Do not use it to act on behalf of a user.
   </details>

4. **Why are the implicit and password grants deprecated?**
   <details><summary>Answer</summary>

   **Implicit** put the access token in the URL fragment: leaks via history and referrers, no client authentication,
   no PKCE, no refresh tokens, and injection attacks. Browsers now support CORS and code + PKCE works in SPAs, so there
   is no reason left. **Password** (ROPC) makes the client collect the user's password, which is the very thing OAuth
   exists to prevent, and it cannot support MFA, passkeys or federation. RFC 9700 and OAuth 2.1 drop both.
   </details>

5. **What is the `state` parameter for?**
   <details><summary>Answer</summary>

   CSRF protection for the redirect: the client generates a random value tied to the user's browser (a cookie or
   session), sends it to `/authorize`, and rejects the callback if the returned `state` does not match. Without it, an
   attacker can make the victim's browser complete a login with the **attacker's** code (login CSRF), so the victim ends
   up in the attacker's account. It also carries client state like the return URL. ASP.NET's OIDC handler encrypts its
   properties (return URL, PKCE verifier) into `state` and pairs it with a correlation cookie.
   </details>

6. **HiveSpace is first-party only. Why use OAuth at all instead of a simple session cookie?**
   <details><summary>Answer</summary>

   A plain session would work for one app. HiveSpace has several clients (storefront and seller centre on separate
   hosts) and many services behind a gateway. OAuth/OIDC gives: **SSO** across hosts from one IdP session; a
   **standard, signed token** every service can verify without calling Identity; short tokens with refresh and
   revocation; and a path to add Google sign-in (FEAT-004), mobile apps or third-party clients without redesign. And
   the project's goal is learning it. Cost: more moving parts.
   </details>

## References

Start here:
- [oauth.net/2](https://oauth.net/2/) — readable index of all the OAuth specs, with short explanations.
- [OAuth 2.0 Simplified (Aaron Parecki)](https://www.oauth.com/) — a free beginner's book on the flows.

Specs:
- [RFC 6749 — The OAuth 2.0 Authorization Framework](https://www.rfc-editor.org/rfc/rfc6749) — roles, grants, endpoints.
- [RFC 6750 — Bearer Token Usage](https://www.rfc-editor.org/rfc/rfc6750) — the `Authorization: Bearer` header.
- [RFC 9700 — OAuth 2.0 Security Best Current Practice](https://www.rfc-editor.org/rfc/rfc9700) — today's rules: PKCE, exact redirect URIs, no implicit.
- [OAuth 2.1 (IETF draft)](https://datatracker.ietf.org/doc/draft-ietf-oauth-v2-1/) — the consolidated next version.
- [RFC 7009 — Token Revocation](https://www.rfc-editor.org/rfc/rfc7009) and [RFC 7662 — Token Introspection](https://www.rfc-editor.org/rfc/rfc7662).
- [RFC 8628 — Device Authorization Grant](https://www.rfc-editor.org/rfc/rfc8628).
