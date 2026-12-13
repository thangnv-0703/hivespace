# Single sign-on (SSO)

> Related: [oidc](oidc.md) · [cookie-security](cookie-security.md) · [session-revocation](session-revocation.md) · [step-up-authentication](step-up-authentication.md) · [bff-pattern](bff-pattern.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-003](../features/FEAT-003-change-password.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Single sign-on means you type your password **once**, in one place, and several apps then know who you are.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Identity provider (IdP)** | The one service that checks passwords. In HiveSpace: the Identity service. |
| **Client** | An app that asks the IdP "who is this?". HiveSpace has two: the storefront and the seller centre. |
| **Session** | "This browser is signed in." Usually remembered with a cookie. |
| **Cookie** | A small value the browser stores for a host and sends back to it on every request. |
| **IdP session** | The browser's session **with the IdP** (cookie `hs.idp`). |
| **App session** | The browser's session **with one app** (cookies `hs.bff.stf` and `hs.bff.sel`). |
| **Authorize endpoint** | The IdP page every sign-in starts at: `/connect/authorize`. See [oidc](oidc.md). |

## The story: life without it

Lan buys and sells on HiveSpace. She signs in at `hivespace.vn`, then opens `seller.hivespace.vn` to check her stock.

1. The seller centre is another host. It cannot see the storefront's cookie, so it asks for her password again.
2. Each app now has its own password form, its own password checks and its own bugs.
3. Lan gets used to typing her password on any page that looks right. Mallory's fake page looks right.

What we want instead:

- one place that handles passwords;
- the second app opens without asking again;
- the apps do not share cookies or secrets with each other.

## The idea in plain words

A festival with many stages. At the gate, staff check your ticket and ID and give you a **wristband**. Each stage has
its own stamp. To get a stage's stamp you show the wristband, not your ID.

| Festival | SSO |
| :-- | :-- |
| The gate | The identity provider |
| Checking your ID | Typing the password |
| The wristband | The IdP session cookie (`hs.idp`) |
| A stage | A client app |
| The stage's stamp | The app's own session cookie |
| Showing the wristband at a new stage | A redirect to `/connect/authorize` that finds `hs.idp` |

The stages never see each other's stamps. The shared thing is the wristband, and only the gate reads it.

## Step by step, with real messages

```mermaid
sequenceDiagram
    actor B as Browser (Lan)
    participant S as Storefront host (gateway + Identity)
    participant C as Seller host (gateway)

    Note over B,S: Already signed in to the storefront: hs.idp and hs.bff.stf exist
    B->>C: 1. GET /bff/login?returnUrl=/products
    C-->>B: 2. 302 to storefront /connect/authorize?client_id=hivespace-seller
    B->>S: 3. GET /connect/authorize (cookie hs.idp)
    S-->>B: 4. 302 to seller /bff/callback/seller?code=... (no password asked)
    B->>C: 5. GET /bff/callback/seller?code=...
    C->>S: 6. POST /connect/token (server to server)
    C-->>B: 7. Set-Cookie hs.bff.sel, 302 /products
```

### 1–2. The second app sends the browser to the IdP

```http
GET /bff/login?returnUrl=%2Fproducts HTTP/1.1
Host: seller.localhost:5080
```

```http
HTTP/1.1 302 Found
Location: http://localhost:5080/connect/authorize?client_id=hivespace-seller&response_type=code&scope=openid%20email%20profile%20roles%20offline_access&redirect_uri=http%3A%2F%2Fseller.localhost%3A5080%2Fbff%2Fcallback%2Fseller&code_challenge=FAKE&code_challenge_method=S256&state=FAKE&nonce=FAKE
```

| Part | What it is | Why it is there |
| :-- | :-- | :-- |
| `Location` host | The storefront host | The IdP lives there, and so does its cookie |
| `client_id` | The seller app | The IdP issues tokens for **this** app, not the storefront's |
| `redirect_uri` | The seller callback | Must match the registered one exactly |

### 3–4. The IdP recognises the browser

```http
GET /connect/authorize?client_id=hivespace-seller&... HTTP/1.1
Host: localhost:5080
Cookie: hs.idp=CfDJ8FAKE; hs.bff.stf=CfDJ8FAKE
```

```http
HTTP/1.1 302 Found
Location: http://seller.localhost:5080/bff/callback/seller?code=FAKECODE&state=FAKE
```

This is the whole trick. `hs.idp` is valid, so there is no sign-in page. Without it the answer would be a redirect to
`/signin`.

The cookie arrives because this is a **top-level GET navigation** (the address bar changes). `SameSite=Lax` cookies are
sent on those, even when the browser comes from another site ([cookie-security](cookie-security.md)).

### 5–7. The second app makes its own session

The seller gateway swaps the code for tokens and sets its **own** cookie, `hs.bff.sel`, on its own host. From here the
two sessions live separate lives.

## Worked example

Which cookies exist, and where they are sent:

| Step | `hs.idp` (storefront host) | `hs.bff.stf` (storefront host) | `hs.bff.sel` (seller host) | Password typed? |
| :-- | :-- | :-- | :-- | :-- |
| Fresh browser | — | — | — | — |
| Signs in on the storefront | yes | yes | — | **yes** |
| Opens the seller centre | yes | yes | yes | **no** |
| Signs out of the seller centre | **gone** | yes | gone | — |
| Opens the seller centre again | — | yes | — | **yes** |

Look at row 4. Signing out of one app also ends the IdP session, but the storefront's own session still works until its
next token refresh fails. That is **single sign-on without single logout**.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| SSO means the apps share one cookie | They share an **IdP session**. Each app has its own cookie. |
| SSO means the same password in many apps | That is "same sign-on". With SSO the apps never see the password. |
| Signing out of one app signs out of all | Only if you build single logout. |
| SSO is only for companies (SAML, Okta) | Two web apps and one OIDC provider is already SSO. |
| Deleting the app cookie is a sign-out | If the IdP cookie is still there, the next click signs you in silently. |

## Try it yourself

1. With the AppHost running, sign in at `http://localhost:5080`. Open DevTools → Network, tick "Preserve log", then open
   `http://seller.localhost:5080` and press Sign in. Count the redirects and find the one that skips `/signin`.
2. Delete only `hs.bff.stf` in DevTools → Application → Cookies, then press Sign in. Predict whether you type a
   password. Do the same after deleting only `hs.idp`.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| OIDC with one IdP session | New web and mobile apps | A partner only speaks SAML |
| SAML 2.0 | Enterprise customers with an existing IdP | New apps, mobile, APIs |
| Shared parent-domain cookie (`Domain=.example.com`) | Very small, fully trusted set of subdomains | Any subdomain is less trusted: **every** subdomain receives the cookie |
| Federated SSO (Google, Entra ID) | Users already have that account | You need to work without the third party; see [federated-login](federated-login.md) |

## Security and pitfalls

- **The IdP session is a master key.** Whoever steals `hs.idp` can open every app. Protect it more than app cookies.
- **Silent re-entry.** Revoking an app's tokens is not enough while the IdP cookie still works. HiveSpace adds a
  password stamp to it ([session-revocation](session-revocation.md)).
- **No single logout.** Users on shared computers expect one sign-out to end everything. Say clearly what it does.
- **Old sign-ins reused for sensitive actions.** A session from last week should not be enough to set a password. Use
  `max_age` ([step-up-authentication](step-up-authentication.md)).
- **Third-party-cookie blocking** breaks SSO done in hidden iframes (`prompt=none` in an iframe). Top-level redirects
  keep working.

## Compared with neighbours

| | SSO | Federated login | Shared cookie |
| :-- | :-- | :-- | :-- |
| Who checks the password | Your IdP | Someone else's IdP | The app |
| Apps see each other's session | No | No | Yes |
| Works across unrelated domains | Yes | Yes | No |

| | OIDC | SAML 2.0 |
| :-- | :-- | :-- |
| Format | JSON, JWT | XML, signed assertions |
| Typical use | Web, mobile, APIs | Enterprise web apps |
| Transport | Redirect plus back-channel token call | Redirect and form POST |

## Applied in HiveSpace

**FEAT-001.** Identity creates `hs.idp` after a password check
([UsersEndpoints.cs:64](../../../services/identity/src/Identity.Api/Endpoints/UsersEndpoints.cs#L64)); it lasts 7 days
([Program.cs:23-35](../../../services/identity/src/Identity.Api/Program.cs#L23)). `/connect/authorize` reads it and
either issues a code or redirects to `/signin`
([ConnectEndpoints.cs:30-54](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs#L30)).

**Two hosts (ADR-0027).** Each host has its own OIDC client, secret, callback and cookie
([GatewayAuthOptions.cs:22-26](../../../gateway/src/Gateway/Auth/GatewayAuthOptions.cs#L22)). The authorize redirect is
always built on the storefront origin, because that is where `hs.idp` lives
([GatewayAuth.cs:88-100](../../../gateway/src/Gateway/Auth/GatewayAuth.cs#L88)). A shared `Domain=` cookie was rejected:
every subdomain would receive it. See [ADR-0027](../../adr/0027-seller-centre-own-host-and-oidc-client.md).

**FEAT-003.** A password change must also end silent re-entry, so `hs.idp` carries a password stamp that authorize
compares with the database
([ConnectEndpoints.cs:68](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs#L68)).

**Where it stops.** Sign-out is per app plus the IdP session; single logout across both apps is a named follow-up in the
ADR.

## Interview questions

1. **How does SSO work between two web apps with OIDC?**
   <details><summary>Answer</summary>

   Both apps redirect to the same IdP. The first time, the user signs in and the IdP sets **its own** session cookie.
   When the second app redirects to the authorize endpoint, the browser sends that cookie, the IdP sees a valid session
   and returns a code for the second client with no password. Each app then keeps its own session. They share the IdP
   session, never a cookie or a token.
   </details>

2. **Why not set one cookie on `.hivespace.vn` for both apps?**
   <details><summary>Answer</summary>

   Every subdomain would receive it, so one weak or taken-over subdomain could read the session. It also rules out the
   `__Host-` prefix, gives both apps the same audience and lifetime, and does not work across unrelated domains.
   HiveSpace uses host-only cookies and two OIDC clients (ADR-0027).
   </details>

3. **A user signs out of the storefront. Are they signed out of the seller centre?**
   <details><summary>Answer</summary>

   Not at once. Sign-out revokes the storefront's refresh token, clears its cookie and ends `hs.idp`. The seller cookie
   still holds its own tokens until a refresh fails. Real single logout needs **back-channel logout** (the IdP calls each
   client) or **front-channel logout** (hidden iframes, weakened by third-party-cookie rules).
   </details>

4. **The IdP is down. What still works?**
   <details><summary>Answer</summary>

   Users with a valid access token keep working, because the gateway checks the JWT with cached keys. New sign-ins and
   refreshes fail, so everyone drops out within one access-token lifetime (15 minutes). The IdP is a single point of
   failure: run several instances and monitor it first.
   </details>

5. **SSO or the same password everywhere: what is the security difference?**
   <details><summary>Answer</summary>

   With SSO one hardened service sees passwords, and lockout, audit and MFA are added once. With shared passwords every
   app handles them, and the weakest app leaks them for all. The price of SSO is concentration: a stolen IdP session
   opens everything, so it needs short re-authentication rules for sensitive actions.
   </details>

## References

- [OpenID Connect Core 1.0](https://openid.net/specs/openid-connect-core-1_0.html) — §3.1.2.1: `prompt` and `max_age`, which control reuse of the IdP session.
- [OpenID Connect Back-Channel Logout 1.0](https://openid.net/specs/openid-connect-backchannel-1_0.html) — the server-to-server way to do single logout.
- [OpenID Connect RP-Initiated Logout 1.0](https://openid.net/specs/openid-connect-rpinitiated-1_0.html) — what HiveSpace's sign-out uses.
- [OWASP Session Management Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Session_Management_Cheat_Sheet.html) — session lifetime and cookie scope.
