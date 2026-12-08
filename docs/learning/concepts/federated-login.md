# Federated login ("Sign in with Google")

> Related: [oidc](oidc.md) · [pkce](pkce.md) · [jwt](jwt.md) · [account-linking](account-linking.md) · [oauth2](oauth2.md)
> Applied in: [FEAT-004](../features/FEAT-004-google-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Federated login means your app lets **another company prove who the user is** (Google, Microsoft, Apple), and then
gives the user **its own** account and session based on that proof.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Identity provider (IdP) / OpenID provider (OP)** | The service that checks the user's password and vouches for them. Here: Google. |
| **Relying party (RP)** | The app that trusts the IdP's word. Here: HiveSpace's Identity service. |
| **OpenID Connect (OIDC)** | The standard protocol for this, built on OAuth 2.0 ([oidc](oidc.md)). |
| **ID token** | A signed JWT from the IdP that says "this is user `sub`, signed in for client `aud`, at time `iat`" ([jwt](jwt.md)). |
| **`sub` (subject)** | The IdP's permanent id for the user, for example `"110248495921238986420"`. Unique per IdP and never reused. |
| **`iss` (issuer)** | Who issued the token, for example `https://accounts.google.com`. `(iss, sub)` together identify a user globally. |
| **Discovery document** | A JSON file at `/.well-known/openid-configuration` listing the IdP's endpoints and key location. |
| **JWKS** | The IdP's public keys, used to check ID-token signatures. |
| **`state`, `nonce`, PKCE** | Three random values that tie the IdP's answer to **this** browser and **this** request ([pkce](pkce.md)). |
| **Callback / redirect URI** | The address on your side that the IdP sends the browser back to. It must be registered at the IdP exactly. |

HiveSpace is unusual: its Identity service is an **OpenID provider** for its own apps (FEAT-001) and at the same time a
**relying party** to Google (FEAT-004).

## The story: life without it

Bình wants to buy a phone case on HiveSpace. The sign-up form asks for an email, a password and a verification click.

1. Bình has 40 accounts already and reuses one password for all of them.
2. He gives up at the verification email and buys elsewhere.

A developer tries a shortcut: "call Google's user-info API with whatever access token the browser sends, and sign in as
that email".

3. Mallory runs a quiz app that also uses Google. When Bình used it, her app received an access token for him.
4. She sends **that** token to HiveSpace. The user-info API happily says "this is binh@gmail.com". HiveSpace signs her
   in as Bình.

What we want instead:

1. One click with an account the user already has, no new password.
2. A proof that was issued **to HiveSpace**, for **this** sign-in, that nobody else can replay.
3. HiveSpace still owns the account, the session and the data; Google only vouches for identity.
4. If Google is down, password sign-in still works.

## The idea in plain words

A **hotel that accepts passports**. The hotel does not issue passports; a government does. At check-in the clerk checks
the passport is genuine (hologram), issued by a country it trusts, not expired, and that the photo matches. Then the
hotel gives you **its own** room key. The passport is not your room key.

| Hotel | Federated login |
| :-- | :-- |
| Government | Google (the IdP) |
| Passport | ID token |
| Hologram check | Signature check against Google's JWKS |
| "Issued by a country we trust" | `iss` equals Google's issuer |
| "This booking is for this hotel" | `aud` equals HiveSpace's client id |
| Expiry date | `exp` |
| Passport number | `sub` (stable for life) |
| Your hotel room key | HiveSpace's own session cookie `hs.idp`, then its own tokens |

## Step by step, with real messages

```mermaid
sequenceDiagram
    actor B as "Bình's browser"
    participant RP as "HiveSpace Identity (RP)"
    participant G as "Google (OP)"

    B->>RP: "GET /connect/external/google/start"
    RP->>G: "GET /.well-known/openid-configuration (cached)"
    RP-->>B: "302 to Google authorize (state, nonce, code_challenge) + correlation cookie"
    B->>G: "sign in, consent"
    G-->>B: "302 /connect/external/google/callback?code=…&state=…"
    B->>RP: "callback with code and state (cookie comes back)"
    RP->>G: "POST token (code + code_verifier + client secret)"
    G-->>RP: "id_token"
    RP->>RP: "validate signature, iss, aud, exp, nonce"
    RP-->>B: "HiveSpace's own session (hs.idp)"
```

### Step 1: discovery

```http
GET /.well-known/openid-configuration HTTP/1.1
Host: accounts.google.com
```

```json
{
  "issuer": "https://accounts.google.com",
  "authorization_endpoint": "https://accounts.google.com/o/oauth2/v2/auth",
  "token_endpoint": "https://oauth2.googleapis.com/token",
  "jwks_uri": "https://www.googleapis.com/oauth2/v3/certs",
  "code_challenge_methods_supported": ["plain", "S256"]
}
```

(Shortened.) The RP caches this, so key rotation and endpoint changes are picked up without config changes.

### Step 2: send the browser to Google

```http
HTTP/1.1 302 Found
Location: https://accounts.google.com/o/oauth2/v2/auth
  ?client_id=1234-fake.apps.googleusercontent.com
  &redirect_uri=http%3A%2F%2Flocalhost%3A5080%2Fconnect%2Fexternal%2Fgoogle%2Fcallback
  &response_type=code
  &scope=openid%20email%20profile
  &state=CfDJ8-FAKE-protected-state
  &nonce=638680000000000000.FAKE-nonce
  &code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM
  &code_challenge_method=S256
  &prompt=select_account
Set-Cookie: .AspNetCore.Correlation.FAKE=N; path=/connect/external/google/callback; samesite=lax; httponly
Set-Cookie: .AspNetCore.OpenIdConnect.Nonce.FAKE=N; path=/connect/external/google/callback; samesite=lax; httponly
```

| Parameter | What it is | Why it is there |
| :-- | :-- | :-- |
| `client_id` | HiveSpace's id at Google | Google knows which app is asking; becomes the ID token's `aud` |
| `redirect_uri` | Where to come back | Must match a registered URI exactly, so codes go only to HiveSpace |
| `response_type=code` | Authorization code flow | The token never travels through the browser |
| `scope=openid email profile` | What HiveSpace asks for | `openid` makes it OIDC; `email` and `profile` give `email`, `email_verified`, `name` |
| `state` | Random, bound to the correlation cookie | Stops login CSRF: a callback without the matching cookie is refused |
| `nonce` | Random, bound to the nonce cookie | Must come back inside the ID token: stops replaying an old token |
| `code_challenge` (S256) | SHA-256 of a secret verifier | Only the party holding the verifier can redeem the code ([pkce](pkce.md)) |
| `prompt=select_account` | Show Google's account chooser | Users with several Google accounts pick the right one |

### Step 3: the callback and the back-channel token request

```http
GET /connect/external/google/callback?code=4/0AfJohXn-FAKE&state=CfDJ8-FAKE-protected-state HTTP/1.1
Cookie: .AspNetCore.Correlation.FAKE=N; .AspNetCore.OpenIdConnect.Nonce.FAKE=N
```

HiveSpace then calls Google directly (the "back channel", server to server):

```http
POST /token HTTP/1.1
Host: oauth2.googleapis.com
Content-Type: application/x-www-form-urlencoded

grant_type=authorization_code&code=4/0AfJohXn-FAKE
&redirect_uri=http%3A%2F%2Flocalhost%3A5080%2Fconnect%2Fexternal%2Fgoogle%2Fcallback
&client_id=1234-fake.apps.googleusercontent.com&client_secret=FAKE-SECRET
&code_verifier=dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk
```

```json
{ "access_token": "ya29.FAKE", "expires_in": 3599, "token_type": "Bearer",
  "scope": "openid email profile", "id_token": "eyJhbGciOiJSUzI1NiIsImtpZCI6IkZBS0UifQ.FAKE.FAKE" }
```

### Step 4: validate the ID token

Decoded payload (fake values):

```json
{
  "iss": "https://accounts.google.com",
  "aud": "1234-fake.apps.googleusercontent.com",
  "sub": "110248495921238986420",
  "email": "binh@gmail.com",
  "email_verified": true,
  "name": "Trần Bình",
  "nonce": "638680000000000000.FAKE-nonce",
  "iat": 1795430400,
  "exp": 1795434000
}
```

| Check | Against | Stops |
| :-- | :-- | :-- |
| Signature | Google's key from JWKS (matching `kid`) | Forged tokens |
| `iss` | The discovered issuer | Tokens from another IdP |
| `aud` | HiveSpace's client id | **Mallory's quiz-app token**: its `aud` is her app |
| `exp` (with small skew) | Now | Old tokens |
| `nonce` | The value in the nonce cookie | Replaying a token from another sign-in |

Only after all of these does HiveSpace read `sub`, `email`, `email_verified` and `name`, and decide which HiveSpace
account this is ([account-linking](account-linking.md)). The Google access token is thrown away: HiveSpace does not
call Google APIs.

## Worked example

Why `aud` stops the "token from another app" attack, with the two tokens side by side:

| Claim | Token Google issued to Mallory's quiz app | Token Google issued to HiveSpace |
| :-- | :-- | :-- |
| `iss` | `https://accounts.google.com` | `https://accounts.google.com` |
| `sub` | `110248495921238986420` (Bình) | `110248495921238986420` (Bình) |
| `aud` | `9999-quiz.apps.googleusercontent.com` | `1234-fake.apps.googleusercontent.com` |
| Signature | valid | valid |
| HiveSpace's verdict | **refused**: `aud` is not ours | accepted |

Both tokens are real and correctly signed, and both name Bình. Only the audience check tells them apart. An OAuth-only
"call user-info with the access token" design has no audience to check, which is the whole vulnerability.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "Sign in with Google is OAuth." | OAuth 2.0 alone is for API access. Login needs OIDC's ID token with `aud` and `nonce`. |
| "Match users by email." | Match by `(iss, sub)`. Emails change and are not guaranteed unique or verified at every IdP. |
| "Store Google's tokens in case we need them." | If you never call Google APIs, keep nothing: less to leak. |
| "If Google is down, sign-in is down." | Only if federated login is the only method. Degrade: keep password or code sign-in working. |
| "The library handles everything." | It handles the protocol. Linking accounts, trusting `email_verified`, and safe redirects are your business rules. |

## Try it yourself

1. Open `https://accounts.google.com/.well-known/openid-configuration` in a browser and find `issuer`, `jwks_uri` and
   `code_challenge_methods_supported`.
2. Run the AppHost (it starts the fake IdP when no real Google client is configured), click "Sign in with Google" with
   DevTools open, and find `state`, `nonce` and `code_challenge` on the first redirect.
3. Paste a decoded ID token's claims next to the table in Step 4 and tick each check.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| OIDC code flow with PKCE, confidential RP (HiveSpace) | A server-side RP can keep a client secret | — (this is the default) |
| OIDC code flow with PKCE, public client (SPA/mobile) | No secret can be kept | You can use a BFF instead |
| OAuth 2.0 + user-info ("social login" the old way) | Never for authentication | Always: no audience binding |
| SAML 2.0 | Enterprise SSO where customers' IdPs speak SAML | Consumer apps and mobile |
| An identity broker (Auth0, Keycloak, Entra External ID) | Many IdPs, little in-house auth code | You want to learn the protocol or control the data |

## Security and pitfalls

- **Skipping ID-token checks.** Signature, `iss`, `aud`, `exp` and `nonce` are all required (OIDC Core §3.1.3.7).
- **Missing `state`.** Login CSRF: an attacker makes the victim's browser finish the attacker's sign-in.
- **Loose redirect URIs.** Register exact URIs; build them from configuration, not from the request host behind a proxy.
- **Trusting `email_verified` blindly.** Decide per provider whether its emails are verified, and handle unverified ones
  ([account-linking](account-linking.md)).
- **Open redirects on the way back.** Allow-list the `returnUrl`.
- **Cookie `SameSite` mistakes.** Correlation and nonce cookies must come back on the IdP's redirect; `Lax` works for a
  top-level GET, `None` needs `Secure`.
- **Hard dependency.** Timeouts, cached metadata, and a clear "Google is unavailable, use your password" message.

## Compared with neighbours

| | OAuth 2.0 | OpenID Connect | SAML 2.0 |
| :-- | :-- | :-- | :-- |
| Purpose | Delegated API access | Authentication on top of OAuth | Authentication (enterprise) |
| Proof of identity | None standard | ID token (JWT) | Signed XML assertion |
| Audience binding | No | `aud` | `Audience` restriction |
| Typical use | "Let this app read my calendar" | "Sign in with Google" | "Sign in with your company account" |

## Applied in HiveSpace

**FEAT-004.** Identity registers the generic ASP.NET Core OpenID Connect handler as scheme `google` behind a small
provider registry ([ExternalLoginSetup.cs](../../../services/identity/src/Identity.Api/External/ExternalLoginSetup.cs),
[ExternalLoginProviders.cs](../../../services/identity/src/Identity.Api/External/ExternalLoginProviders.cs)): code flow,
PKCE, scope `openid email profile`, `SaveTokens = false`, no user-info call, 5 s timeouts, metadata retry after 30 s,
`SameSite=Lax` correlation and nonce cookies, and a `redirect_uri` built from `Identity:Issuer` because Identity sits
behind the gateway (D-8). The handler validates the protocol and writes four claims to a 10-minute cookie `hs.ext`; a
separate `complete` endpoint reads it once and runs the account decision in the Application layer (D-2,
[ExternalLoginEndpoints.cs](../../../services/identity/src/Identity.Api/External/ExternalLoginEndpoints.cs)). Every
failure becomes `/signin?error=<code>` and password sign-in keeps working. Tests and local runs use `tools/fake-idp`, a
real small OIDC server that can be told to fail in ten ways (D-7). The `Microsoft.AspNetCore.Authentication.Google`
package was rejected because it does not validate an ID token (D-1).

## Interview questions

1. **Why is "OAuth login" with the user-info endpoint insecure?**
   <details><summary>Answer</summary>

   An access token says "the bearer may call this API", not "this user signed in to you". A token issued to any other
   app works on the user-info endpoint, so a malicious app can replay its users' tokens to you. The ID token has `aud`
   (your client id) and `nonce` (your request), which bind it to you and to this sign-in.
   </details>

2. **Which ID-token checks must a relying party do?**
   <details><summary>Answer</summary>

   Signature with the IdP's current key (from JWKS), `iss` equals the issuer, `aud` contains your client id (and `azp`
   if there are several audiences), `exp` not passed (small skew), `nonce` equals the one you sent (OIDC Core
   §3.1.3.7). With the code flow over TLS, some checks such as `at_hash` are optional.
   </details>

3. **Why do you need `state`, `nonce` and PKCE together?**
   <details><summary>Answer</summary>

   `state` binds the callback to the browser that started it (login CSRF). `nonce` binds the ID token to the request
   (replay). PKCE binds the code to the party holding the verifier (code interception or injection). RFC 9700 now
   recommends PKCE for every client; `state` and `nonce` remain useful for their own threats.
   </details>

4. **How do you keep the app working when the IdP is down?**
   <details><summary>Answer</summary>

   Timeouts on every IdP call, cached discovery and keys, a quick retry interval after failures, and mapping errors to
   a clear "unavailable" code shown on the sign-in page, with other methods still working. HiveSpace fetches metadata
   under a 5 s timeout in `start` so a down IdP never produces a 500.
   </details>

5. **How do you test federated login without the real IdP?**
   <details><summary>Answer</summary>

   Run a small real OIDC server you control (discovery, JWKS, authorize, token) and let tests choose its next outcome:
   bad signature, wrong audience, expired, wrong nonce, denied, down. Stubbing the handler would skip the very checks
   you need to test. HiveSpace's `tools/fake-idp` serves integration tests, the AppHost and E2E.
   </details>

## References

- [OpenID Connect Core 1.0](https://openid.net/specs/openid-connect-core-1_0.html) — §3.1.2.1 authentication request,
  §3.1.3.7 ID token validation, §5.7 claim stability (`iss` + `sub`).
- [OpenID Connect Discovery 1.0](https://openid.net/specs/openid-connect-discovery-1_0.html) — the discovery document.
- [Google Identity: OpenID Connect](https://developers.google.com/identity/openid-connect/openid-connect) — Google's
  endpoints, claims and validation advice.
- [RFC 7636](https://www.rfc-editor.org/rfc/rfc7636) — PKCE; [RFC 9700](https://www.rfc-editor.org/rfc/rfc9700) —
  OAuth 2.0 Security Best Current Practice.
- [ASP.NET Core: configure OpenID Connect web authentication](https://learn.microsoft.com/aspnet/core/security/authentication/configure-oidc-web-authentication)
  — the handler's options and events.
