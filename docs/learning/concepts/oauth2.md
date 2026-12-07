# OAuth 2.0

> Related: [oidc](oidc.md) · [pkce](pkce.md) · [bff-pattern](bff-pattern.md) · [jwt](jwt.md) · [refresh-token-rotation](refresh-token-rotation.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md)

## 1. In one sentence

OAuth 2.0 is a framework that lets an application get a limited, expiring **access token** to call an API on behalf
of a user, so the user never hands their password to that application.

## 2. The problem it solves

Before OAuth, a "connect your Gmail contacts" feature asked for your Gmail **password**. The third-party app then had
full access forever: it could read everything, you could not limit it, and the only way to revoke it was changing your
password, which broke every other app too.

OAuth replaces the password with a **token** that is:
- **scoped** (only "read contacts", not "send mail"),
- **short-lived** (minutes, not forever),
- **revocable** per application,
- issued by the service that owns the account, after **the user** says yes on **that service's** page.

## 3. Mental model

A **hotel key card**. Reception (authorization server) checks your passport once, then gives you a card (access
token). The card opens your room and the gym (scopes), not other rooms, and stops working on check-out day (expiry).
Doors (resource servers) never see your passport: they only check that the card is valid.

| Term | Meaning | In HiveSpace |
| :-- | :-- | :-- |
| Resource owner | The user who owns the data | The buyer or seller |
| Client | The app that wants access | The gateway BFF (`hivespace-storefront`, `hivespace-seller`) |
| Authorization server (AS) | Authenticates the user, issues tokens | Identity service (OpenIddict) |
| Resource server (RS) | The API that accepts tokens | Gateway edge + every service behind it |
| Access token | Credential sent to the API, usually a bearer token | ES256 JWT, 15 min, audience `hivespace-api` |
| Refresh token | Credential to get new access tokens without the user | 7 days, rotating, only the gateway holds it |
| Scope | What access is requested | `openid email profile roles offline_access` |
| Grant | The way the client obtains a token | Authorization code (+ PKCE) and refresh token |
| Redirect URI | Where the AS sends the user back | `{host}/bff/callback`, `{host}/bff/callback/seller` |

**Important:** OAuth is about **authorization** (what a client may do). It does not standardise *who the user is*.
That is what [OpenID Connect](oidc.md) adds.

## 4. How it works — the authorization code grant

```mermaid
sequenceDiagram
    actor U as User (browser)
    participant C as Client
    participant AS as Authorization server
    participant RS as Resource server (API)

    U->>C: click "Sign in"
    C-->>U: 302 to AS /authorize (client_id, redirect_uri, scope, state, code_challenge)
    U->>AS: GET /authorize
    AS->>U: login (and consent if third-party)
    U->>AS: credentials
    AS-->>U: 302 redirect_uri?code=...&state=...
    U->>C: GET redirect_uri?code=...&state=...
    C->>C: check state matches
    C->>AS: POST /token (code, redirect_uri, code_verifier, client auth)
    AS-->>C: access_token, refresh_token, expires_in
    C->>RS: GET /api with Authorization: Bearer access_token
    RS-->>C: data
```

1. The client sends the user's browser to the AS **front channel** (redirects through the browser).
2. The user authenticates **at the AS**, never at the client.
3. The AS returns a one-time, short-lived **authorization code** to the redirect URI.
4. The client exchanges the code on the **back channel** (direct server-to-server HTTPS) for tokens. Tokens never
   travel through the browser's address bar.
5. The client calls the API with the access token as a **bearer** token (RFC 6750: whoever holds it can use it).
6. When the access token expires, the client uses the **refresh token** at `/token` (`grant_type=refresh_token`).

Why the two-step code then token? The front channel (URLs, browser history, referrer headers, logs) is leaky. Only a
useless-on-its-own code goes there. The valuable token goes over the back channel with client authentication and PKCE.

## 5. Variants and when to use each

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

## 6. Security and pitfalls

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

## 7. Compared with neighbours

| | OAuth 2.0 | OpenID Connect | SAML 2.0 | API key |
| :-- | :-- | :-- | :-- | :-- |
| Purpose | Delegated authorization | Authentication (on OAuth) | Authentication + attributes (enterprise SSO) | Identify a calling app |
| Token | Access token (opaque or JWT) | ID token (always JWT) + access token | XML assertion | Static string |
| User involved | Usually | Yes | Yes | No |
| Typical use | "App X may read my calendar" | "Sign in with Google" | Corporate SSO to SaaS | Server calls a third-party API |

**Authentication vs authorization:** authentication = proving who you are (password, passkey). Authorization = what
you may do (scopes, roles). OAuth is the second; it *uses* the AS's authentication but does not expose it in a standard
way.

## 8. Applied in HiveSpace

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

## 9. Interview questions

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

## 10. References

- [RFC 6749 — The OAuth 2.0 Authorization Framework](https://www.rfc-editor.org/rfc/rfc6749) — roles, grants, endpoints.
- [RFC 6750 — Bearer Token Usage](https://www.rfc-editor.org/rfc/rfc6750) — the `Authorization: Bearer` header.
- [RFC 9700 — OAuth 2.0 Security Best Current Practice](https://www.rfc-editor.org/rfc/rfc9700) — today's rules: PKCE, exact redirect URIs, no implicit.
- [OAuth 2.1 (IETF draft)](https://datatracker.ietf.org/doc/draft-ietf-oauth-v2-1/) — the consolidated next version.
- [RFC 7009 — Token Revocation](https://www.rfc-editor.org/rfc/rfc7009) and [RFC 7662 — Token Introspection](https://www.rfc-editor.org/rfc/rfc7662).
- [RFC 8628 — Device Authorization Grant](https://www.rfc-editor.org/rfc/rfc8628).
- [oauth.net](https://oauth.net/2/) — readable index of all the OAuth specs.
