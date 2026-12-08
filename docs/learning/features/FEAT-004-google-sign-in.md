# FEAT-004 — Google sign-in with auto-link: what I learned

> Built: 2026-11-23 (PR #7, commit `a24a172`) · Status: accepted ·
> Design: [technical-design](../../features/FEAT-004-google-sign-in/technical-design.md) ·
> Acceptance: [acceptance-report](../../features/FEAT-004-google-sign-in/acceptance-report.md) ·
> Decisions: [ADR-0008](../../adr/0008-oidc-identity-and-bff-gateway.md), [ADR-0027](../../adr/0027-seller-centre-own-host-and-oidc-client.md)

New to the words used here (OpenID provider, relying party, ID token, `state`, `nonce`, PKCE)? Read Part 1 of
[OAuth 2.0](../concepts/oauth2.md), [OIDC](../concepts/oidc.md), [PKCE](../concepts/pkce.md) and [JWT](../concepts/jwt.md)
first. This feature builds on [FEAT-001](FEAT-001-register-and-sign-in.md) (the `/signin` page, `hs.idp`, OpenIddict)
and [FEAT-003](FEAT-003-change-password.md) (the `pwd_at` stamp, `ISessionRevoker`, `identity.password_not_set`).

## 1. The 60-second pitch

- **Situation:** HiveSpace had email-and-password sign-in only. Most Vietnamese shoppers already have a Google account,
  and every extra sign-up form loses buyers.
- **Task:** "Sign in with Google" that creates a verified Buyer for a new email and **links** to the existing account
  when the email is already registered. What made it interesting: in FEAT-001 HiveSpace is the OpenID **provider**; here
  it is also an OpenID **relying party** to Google, in the same service. And auto-linking by email opens a real
  account-takeover hole if done naively.
- **Action:**
  1. The ASP.NET Core OpenID Connect handler does the protocol (code flow, PKCE S256, `state`, `nonce`, ID-token
     signature, `iss`, `aud`, expiry). A separate `complete` endpoint and an Application handler make the **account
     decision**, so the business rules are unit-testable and free of OIDC types.
  2. Match by **`(provider, sub)` first**, and by verified email only for the first link. Google's `sub` is stable; its
     email can change.
  3. **Pre-account-hijacking defence:** linking to an account whose email was never verified deletes that account's
     password and revokes its sessions, because Google proved the email but nobody proved the password.
  4. Google being down, slow or refusing **never blocks password sign-in**: every failure becomes a redirect to
     `/signin?error=<stable code>`, with a 5-second timeout on every Google call.
  5. A real OIDC server for tests, `tools/fake-idp`, shared by integration tests, the AppHost and E2E.
- **Result:** 16 acceptance criteria; 308 .NET tests, 58 Gherkin scenarios, and both UC-025 journeys pass in E2E on
  desktop and at 360 px, all against the fake IdP. No Google token is stored anywhere.

## 2. Concepts used

| Concept | Role in this feature | Note |
| :-- | :-- | :-- |
| OpenID Connect, as a relying party | HiveSpace's Identity is the client of Google; the ID token proves who signed in | [oidc](../concepts/oidc.md) |
| Federated login | Trust an external IdP for authentication, keep your own account and session | [federated-login](../concepts/federated-login.md) |
| PKCE, `state` and `nonce` | Code-injection, CSRF and replay protection on the Google round trip | [pkce](../concepts/pkce.md), [oidc](../concepts/oidc.md) |
| ID-token validation | Signature (JWKS), `iss`, `aud`, `exp` with 60 s skew, `nonce` | [jwt](../concepts/jwt.md) |
| Account linking and pre-account hijacking | Link by `(provider, sub)`, then by verified email; drop an unproven password | [account-linking](../concepts/account-linking.md) |
| Passwordless accounts | A Google-created user has no `credentials` row; password sign-in fails like an unknown email | [account-linking](../concepts/account-linking.md) |
| Session revocation | Linking an unverified account revokes every authorization; the exact `pwd_at` rule stops old `hs.idp` cookies | [session-revocation](../concepts/session-revocation.md) |
| Open redirect prevention | `returnUrl` kept only when it is a local `/connect/authorize…` path | [open-redirect](../concepts/open-redirect.md) |
| Cookie security (SameSite) | `hs.ext`, correlation and nonce cookies are `SameSite=Lax`, HttpOnly, path-scoped | [cookie-security](../concepts/cookie-security.md) |
| Graceful degradation | Timeouts, cached metadata with a 30 s retry, a stable `unavailable` code; password sign-in unaffected | [graceful-degradation](../concepts/graceful-degradation.md) |
| Concurrency on unique constraints | Two first sign-ins race: unique indexes decide, the loser retries once | [concurrency-control](../concepts/concurrency-control.md) |
| Transactional outbox | User, link and `ExternalLoginLinked` in one `SaveChangesAsync` | [outbox-pattern](../concepts/outbox-pattern.md) |
| Idempotent consumer | The notice email is sent once per event | [idempotent-consumer](../concepts/idempotent-consumer.md) |
| Fake IdP (test doubles) | A real OIDC server in `tools/fake-idp` that can be told to fail in ten ways | [test-doubles](../concepts/test-doubles.md) |
| Data minimisation | Only `sub`, `email`, `email_verified`, `name` cross into HiveSpace; Google tokens are discarded | [data-minimisation](../concepts/data-minimisation.md) |

## 3. How it works in HiveSpace

### 3.1 Flow

```mermaid
sequenceDiagram
    actor U as "Browser"
    participant GW as "Gateway / BFF"
    participant ID as "Identity"
    participant G as "Google (or tools/fake-idp)"
    participant DB as "identitydb"
    participant NT as "Notification (via outbox + bus)"

    U->>GW: "GET /connect/external/google/start?returnUrl=/connect/authorize?..."
    GW->>ID: "relay (anonymous /connect route)"
    ID->>G: "GET discovery metadata (5 s timeout, cached)"
    ID-->>U: "302 Google authorize (code, PKCE S256, state, nonce, openid email profile) + correlation and nonce cookies"
    U->>G: "consent, choose account"
    G-->>U: "302 /connect/external/google/callback?code&state"
    U->>GW: "GET callback (cookies come back: SameSite=Lax, top-level GET)"
    GW->>ID: "relay"
    ID->>G: "POST token (code + code_verifier + client secret)"
    G-->>ID: "ID token"
    ID->>ID: "validate signature, iss, aud, exp, nonce; keep 4 claims"
    ID-->>U: "302 /connect/external/google/complete + Set-Cookie hs.ext (10 min)"
    U->>GW: "GET complete"
    GW->>ID: "relay"
    ID->>ID: "read hs.ext once and clear it; decide: known sub / link / create"
    ID->>DB: "one tx: user? link? credential removed? revocations? outbox + audit row"
    ID-->>U: "302 returnUrl + Set-Cookie hs.idp (amr=google, pwd_at only if a password exists)"
    U->>GW: "/connect/authorize ... normal FEAT-001 code flow to the BFF cookie"
    ID-)NT: "ExternalLoginLinked: notice email only when linked to an existing account"
```

### 3.2 Walkthrough

1. **The button is a navigation, not a fetch.** The SPA calls
   `goTo('/connect/external/google/start?returnUrl=…')`: a full-page redirect flow has no JSON body, so there is no
   generated client call and no OpenAPI operation (the design describes the three endpoints and a Gherkin feature covers
   them).
2. **`start` checks before it challenges.** An unknown provider name is a 404; a known but unconfigured one (no
   `ClientId`) redirects with `identity.external_login_unavailable`
   ([ExternalLoginEndpoints.cs:35](../../../services/identity/src/Identity.Api/External/ExternalLoginEndpoints.cs#L35)).
   It then fetches Google's metadata **under a 5-second timeout** so that Google being down gives the friendly redirect
   instead of a 500 from inside the handler
   ([ExternalLoginEndpoints.cs:49](../../../services/identity/src/Identity.Api/External/ExternalLoginEndpoints.cs#L49)).
   `returnUrl` is kept only when `SafeRedirect` accepts it.
3. **The OIDC handler's settings are the security checklist.** Code flow, query response mode, `UsePkce = true`, scope
   exactly `openid email profile`, `SaveTokens = false`, no user-info call, 5 s back-channel timeout, 30 s metadata
   retry, 60 s clock skew, `MapInboundClaims = false` so claim names stay `sub` and `email`
   ([ExternalLoginSetup.cs:73](../../../services/identity/src/Identity.Api/External/ExternalLoginSetup.cs#L73)).
4. **A fixed `redirect_uri`.** Identity runs behind the gateway, so the incoming host is internal. The handler's
   redirect event writes the public `{Issuer}/connect/external/google/callback`, and the handler reuses that same value
   when it redeems the code (D-8,
   [ExternalLoginSetup.cs:103](../../../services/identity/src/Identity.Api/External/ExternalLoginSetup.cs#L103)).
5. **Cookies that survive the round trip.** The correlation cookie (which binds `state`) and the nonce cookie are
   `SameSite=Lax`: the callback is a top-level GET from Google, so Lax cookies are sent, and Lax also works on plain
   `http://localhost`, where `SameSite=None` without `Secure` would be dropped
   ([ExternalLoginSetup.cs:97](../../../services/identity/src/Identity.Api/External/ExternalLoginSetup.cs#L97)).
6. **Keep only four claims.** After validation, `OnTokenValidated` replaces the principal with just `sub`, `email`,
   `email_verified` and `name`, and the handler writes it to the short-lived `hs.ext` cookie (HttpOnly, path
   `/connect/external`, 10 minutes)
   ([ExternalLoginSetup.cs:110](../../../services/identity/src/Identity.Api/External/ExternalLoginSetup.cs#L110),
   [ExternalLoginSetup.cs:47](../../../services/identity/src/Identity.Api/External/ExternalLoginSetup.cs#L47)).
7. **Failures become stable codes.** `OnRemoteFailure` calls `ExternalFailure.Classify`: `access_denied` → `denied`;
   `temporarily_unavailable`/`server_error` or any HTTP, timeout or I/O exception → `unavailable`; everything else,
   including every validation failure, → `failed`
   ([ExternalFailure.cs:16](../../../services/identity/src/Identity.Api/External/ExternalFailure.cs#L16)). The visitor
   lands on `/signin?error=…` and the password form still works.
8. **`complete` reads `hs.ext` exactly once.** It authenticates the cookie and signs it out before anything else, so
   a replayed `complete` finds nothing and fails
   ([ExternalLoginEndpoints.cs:90](../../../services/identity/src/Identity.Api/External/ExternalLoginEndpoints.cs#L90)).
9. **The account decision** in `ExternalSignInHandler`
   ([ExternalSignInHandler.cs:77](../../../services/identity/src/Identity.Application/Features/ExternalLogin/ExternalSignInHandler.cs#L77)):
   - a known `(provider, sub)` signs in and writes only an audit row, even if the Google email has changed;
   - otherwise `email_verified` must be true;
   - an account with that email → **link**; none → **create** a verified Buyer with no password, named after the Google
     name (cut to 80 characters) or the email's local part.
10. **The D-5 branch.** When the existing account's email was never verified, the link also verifies it, removes the
    credential, invalidates pending verification tokens and revokes every authorization (`keep = null`)
    ([ExternalSignInHandler.cs:120](../../../services/identity/src/Identity.Application/Features/ExternalLogin/ExternalSignInHandler.cs#L120)).
    The event says `passwordRemoved: true`, and the notice email explains why.
11. **A lost race is retried once.** Two first sign-ins for the same new Google identity both try to insert; the unique
    indexes on `(provider, subject)` and on the email make one fail with a conflict exception, and the handler decides
    again, now finding the identity known
    ([ExternalSignInHandler.cs:51](../../../services/identity/src/Identity.Application/Features/ExternalLogin/ExternalSignInHandler.cs#L51)).
12. **The Identity session.** `complete` signs in `hs.idp` with `amr=google`, `auth_time=now` and `pwd_at` only when
    the account has a password
    ([ExternalLoginEndpoints.cs:111](../../../services/identity/src/Identity.Api/External/ExternalLoginEndpoints.cs#L111)),
    then redirects to `returnUrl`. From there it is the normal FEAT-001 flow: `/connect/authorize` → code → BFF cookie.
13. **The exact stamp rule.** FEAT-004 tightened FEAT-003's check: `pwd_at` must equal the credential's stamp, *and*
    a cookie with a `pwd_at` for an account with no credential no longer passes. That is what stops an attacker's old
    `hs.idp` after D-5 removes the password
    ([ConnectEndpoints.cs:68](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs#L68)).
14. **Notification.** `KINDS["ExternalLoginLinked"]` has an `applies` check that is true only when
    `accountCreated` is false, so a new Google account gets no email but still gets a contact row
    ([service.py:120](../../../services/notification/src/notification/features/emails/service.py#L120)).

**Where the code differs from the design today.** FEAT-005 added audit rows to this handler (one `sign_in_succeeded` or
`sign_in_failed` row per outcome, method `google`) and the set-a-password link in the notice email. Google's
`email_verified` is read as the string `"true"` because `MapInboundClaims = false` keeps claims as strings
([ExternalLoginProviders.cs:30](../../../services/identity/src/Identity.Api/External/ExternalLoginProviders.cs#L30)).

## 4. Decisions and trade-offs

| Decision | Alternatives considered | Why this one | Cost accepted | Source |
| :-- | :-- | :-- | :-- | :-- |
| ASP.NET Core OIDC handler behind a provider registry | `Microsoft.AspNetCore.Authentication.Google` (OAuth 2.0 + user-info, no ID-token validation); a hand-written client | PKCE, state, nonce and ID-token checks already implemented and tested; a second provider is config plus a claim map | Learning how remote handlers, correlation cookies and `OnRemoteFailure` fit together | D-1 |
| Handler authenticates, `complete` decides | Decide inside handler events | Business rules testable without OIDC types; layers stay clean | One extra redirect and a short-lived cookie | D-2 |
| One event `ExternalLoginLinked` with `accountCreated` | Reuse `UserRegistered` (needs a verification token, triggers a verification email); a new event | Matches the architecture event table; feeds contacts for new users | Two flags the table does not describe | D-3 |
| `(provider, sub)` first, email only for the first link | Match by email every time | `sub` is the only stable Google identifier; an email change must not re-link | A user who changes their Google email keeps the old HiveSpace email | D-4 |
| Linking an unverified account drops its password and sessions | Keep the password; refuse to link unverified accounts | Closes pre-account hijacking; still honours FR-AUTH-021 | A genuine owner who never verified loses their password and must set one (FEAT-005) | D-5 (confirmed by the user) |
| Errors as `?error=<code>` on `/signin` | A flash-message cookie | No JSON body in a redirect chain; stable codes localised by the SPA | Codes are visible in the URL (they carry no secret) | D-6 |
| A real fake OIDC server in `tools/fake-idp` | Stub the handler in tests | Exercises discovery, PKCE, signatures and nonce for real | One more small app to maintain | D-7 |
| `redirect_uri` from `Identity:Issuer` | From the incoming request | Behind the gateway the request host is internal; Google needs one exact registered URI | Configuration must be right per environment | D-8 |

## 5. What went wrong / gotchas

The squash commit carries no task history, so these come from the design, the acceptance report and the code.

1. **Flaky full-solution run.** The acceptance audit's first `dotnet test` failed 23 of 308 tests across three
   Testcontainers projects; the re-run and each project alone passed. Likely container resource contention; recorded
   as a flake to watch, not investigated.
2. **`SameSite=None` breaks on localhost.** The handler's defaults for correlation and nonce cookies are
   `SameSite=None`, which browsers drop without `Secure`, and local dev is plain `http`. The callback is a top-level
   GET, so `Lax` is enough and works everywhere. Lesson: know which navigation type carries your cookie.
3. **The request host lies behind a gateway.** Building `redirect_uri` from the request would give the internal host,
   and Google rejects an unregistered URI. The fix (D-8) must set it on both the authorize and the token request;
   AC-7 tests both.
4. **A downstream dependency turned into a 500.** Without the explicit metadata fetch under a timeout in `start`, a
   down Google would throw inside the challenge. Lesson: degrade at the edge you control.
5. **FEAT-003's stamp rule was not strict enough.** "No credential → pass" was fine until accounts could *lose* their
   password. D-5 made it an exact match, and FEAT-003's design was amended.
6. **Two first sign-ins at once.** A naive "find, else insert" creates two users. The unique indexes make the database
   the referee, and the handler retries the decision once (AC-11).
7. **Not verified with real Google.** Everything ran against the fake IdP by design; a real Google test client (OQ-32)
   is still needed before a demo.

## 6. Interview questions

### Fundamentals

1. **What is the difference between "Sign in with Google" built on OAuth 2.0 and on OpenID Connect?**
   <details><summary>Answer</summary>

   OAuth 2.0 gives an **access token** to call an API; it says nothing standard about who the user is. Using it for
   login ("call the user-info API and trust the result") is the classic mistake: a token issued to another app could be
   replayed to you. **OIDC** adds the **ID token**, a signed JWT whose `aud` is your client id, `iss` is Google, and
   `nonce` ties it to your request. Validating those makes it an authentication protocol.
   </details>

2. **What do `state`, `nonce` and PKCE each protect against?**
   <details><summary>Answer</summary>

   **`state`**: login CSRF; the callback must match a value bound to this browser (here by the correlation cookie).
   **`nonce`**: ID-token replay; the token must echo the random value sent in the request. **PKCE**: authorization-code
   interception or injection; only the party with the `code_verifier` can redeem the code. They overlap partly, and
   current guidance (RFC 9700) recommends PKCE even for confidential clients.
   </details>

3. **Which ID-token checks are mandatory for a relying party?**
   <details><summary>Answer</summary>

   OpenID Connect Core §3.1.3.7: the **signature** with the provider's keys (from its JWKS), **`iss`** equals the
   provider's issuer, **`aud`** contains your client id, **`exp`** in the future (with a small skew), and **`nonce`**
   equals the one you sent. For the code flow the token comes from the back channel over TLS, which is why a library
   can trust the transport for some checks, but signature, issuer and audience are still checked.
   </details>

4. **Why match federated users by `sub` and not by email?**
   <details><summary>Answer</summary>

   `sub` is the provider's **stable, never-reassigned** identifier for the user (unique per issuer); the pair
   `(iss, sub)` is the real key. An email can change, and at some providers be reassigned or be unverified. Matching
   by email every time would let an email change move a login to another account.
   </details>

5. **What is pre-account hijacking?**
   <details><summary>Answer</summary>

   The attacker **creates** an account with the victim's email before the victim does (for example with a password,
   never verifying the email). Later the victim signs in with a federated login, and the service links it to the
   existing account. The attacker still holds a working password or session on what is now the victim's account. The
   defence: never trust a credential on an account whose email was never proved, and drop or re-verify it when a
   proven identity claims the email.
   </details>

6. **What is an open redirect and how is `returnUrl` handled safely?**
   <details><summary>Answer</summary>

   A page that redirects to any URL from a parameter lets an attacker build a link on your domain that lands on
   theirs (phishing, token leakage). The defence is an **allow-list**: only relative, local paths, and here only
   `/connect/authorize…`. Anything else falls back to `/` and is dropped from error redirects.
   </details>

### Applied (about this project)

1. **Why did you split the Google flow into a callback and a `complete` endpoint?**
   <details><summary>Answer</summary>

   The ASP.NET OIDC handler owns `/callback` and does the protocol; it writes the validated principal (four claims) to
   `hs.ext`. `complete` is ours: it reads `hs.ext` once, clears it, and calls `ExternalSignInHandler` in the Application
   layer, which has no OIDC types and is unit-tested (D-2). Deciding inside handler events would mix protocol and
   business rules and could not be tested in isolation.
   </details>

2. **Walk me through what happens when someone registered `victim@gmail.com` with a password and the real owner then
   signs in with Google.**
   <details><summary>Answer</summary>

   The registration left the email unverified. On the Google sign-in, the handler finds the account by email and sees
   `IsEmailVerified == false`. In one transaction it verifies the email, deletes the credential, invalidates pending
   verification tokens, revokes every OpenIddict authorization (`keep = null`), adds the link and enqueues
   `ExternalLoginLinked` with `passwordRemoved: true`
   ([ExternalSignInHandler.cs:120](../../../services/identity/src/Identity.Application/Features/ExternalLogin/ExternalSignInHandler.cs#L120)).
   The attacker's password now fails like an unknown email, their refresh tokens get `invalid_grant`, and their `hs.idp`
   is refused by the exact `pwd_at` rule. The owner gets an email saying the password was removed. AC-3 tests all of it.
   </details>

3. **How does Google being down not break sign-in?**
   <details><summary>Answer</summary>

   Every Google call has a 5 s timeout; `start` fetches metadata under that timeout before challenging; metadata is
   cached with a 30 s retry after failure; `Classify` maps HTTP, timeout and I/O exceptions and Google's
   `temporarily_unavailable`/`server_error` to `identity.external_login_unavailable`. The visitor lands on `/signin` with
   a message pointing to email and password. AC-8 runs a password sign-in in the same test while the fake IdP is down.
   </details>

4. **What does HiveSpace store from Google?**
   <details><summary>Answer</summary>

   One `external_logins` row: provider, `sub` and the link time. Not the Google email (the account's own email is the
   one address), not the picture, and no Google token (`SaveTokens = false`, no user-info call). `hs.ext` holds four
   claims for at most 10 minutes and is cleared at `complete`. Logs carry provider, outcome code and user id only.
   </details>

5. **How do you test an OIDC integration without Google?**
   <details><summary>Answer</summary>

   `tools/fake-idp` is a real, small OIDC server: discovery, JWKS, authorize (checks client id, redirect URI and the S256
   challenge) and token (checks the secret and the verifier, signs an ID token echoing the nonce). `POST /__fake/next`
   sets the next outcome: `ok`, `denied`, `unverified`, `no_email`, `bad_signature`, `wrong_audience`, `wrong_issuer`,
   `expired`, `wrong_nonce`, `down`. The same server runs in-process for integration tests, in the AppHost and in E2E
   (D-7), so the real handler's checks are exercised.
   </details>

6. **How are two simultaneous first sign-ins handled?**
   <details><summary>Answer</summary>

   Both find nothing and both insert. Unique indexes on `external_logins (provider, subject)`, `(user_id, provider)`
   and on the normalised email make one commit fail; the repository maps that to `ExternalLoginConflictException` or
   `EmailInUseException`, and the handler runs the decision once more, now finding the identity known. A second conflict
   gives `identity.external_login_failed` (AC-11).
   </details>

### Deep-dive and follow-ups

1. **Why not just use the `Google` authentication package?**
   <details><summary>Answer</summary>

   `Microsoft.AspNetCore.Authentication.Google` is an OAuth 2.0 handler that calls the user-info endpoint; it does not
   validate an ID token, and it is Google-only. The generic OIDC handler validates the ID token (signature, `iss`,
   `aud`, `nonce`), supports PKCE, and adding Microsoft or Apple later is a registration plus a claim map (D-1).
   </details>

2. **Is `email_verified: true` from Google enough to auto-link?**
   <details><summary>Answer</summary>

   For Google, yes in practice: Google asserts it controls or verified the address. It is still a trust decision per
   provider: some IdPs let users set an unverified email or omit the claim, and linking on that would be account
   takeover. That is why the check is explicit, a missing email or `false` fails with
   `identity.external_email_unverified`, and the policy belongs to the provider entry if more providers arrive.
   </details>

3. **How would you add "unlink Google" safely?**
   <details><summary>Answer</summary>

   Require a recent re-authentication (FEAT-005's `max_age` step), refuse to unlink the **last** way to sign in (an
   account with no password and one link would be locked out), revoke sessions whose `amr` is `google` if the threat
   model calls for it, emit an event and notify the owner. D-9 kept it out because no requirement asks for it.
   </details>

4. **What if the attacker controls the `returnUrl` on the Google flow?**
   <details><summary>Answer</summary>

   `start` keeps it only when `SafeRedirect` accepts a local `/connect/authorize…` path; otherwise it is dropped. It
   travels inside the handler's protected properties, so it cannot be changed on the way back, and `complete` checks it
   again before redirecting. `https://evil.example/…` and `/cart` end at `/` (AC-10).
   </details>

5. **Google rotates its signing keys. What happens?**
   <details><summary>Answer</summary>

   The handler's configuration manager caches discovery and JWKS and refreshes them periodically, and on an unknown
   `kid` it can refresh the keys. HiveSpace set a 30 s refresh interval after failures so recovery is quick. Keys are
   never pinned in config, which is why discovery matters.
   </details>

## 7. Try it yourself

1. Run the AppHost (it starts the fake IdP when no real Google secret exists), click "Sign in with Google" and watch the
   redirects in the browser's network panel: find `code_challenge_method=S256`, `state`, `nonce` and the `Set-Cookie`
   for `hs.ext`.
2. Set the fake IdP's next outcome to `wrong_nonce` and to `down`
   ([FakeIdpApp.cs](../../../tools/fake-idp/src/FakeIdp/FakeIdpApp.cs)). Predict the `?error=` code for each before you
   try.
3. Register with a password, do not verify, then sign in with Google using the same email. Try the old password and
   look at the `"OpenIddictAuthorizations"` rows for the user.
4. Read OpenID Connect Core §3.1.3.7 and tick each check against the options in
   [ExternalLoginSetup.cs](../../../services/identity/src/Identity.Api/External/ExternalLoginSetup.cs).

## 8. References

- [OpenID Connect Core 1.0](https://openid.net/specs/openid-connect-core-1_0.html) — §3.1.2.1 (authentication request,
  `nonce`, `prompt`), §3.1.3.7 (ID token validation), §5.7 (claim stability: use `iss` + `sub`).
- [RFC 7636](https://www.rfc-editor.org/rfc/rfc7636) — PKCE.
- [RFC 9700](https://www.rfc-editor.org/rfc/rfc9700) — OAuth 2.0 Security Best Current Practice (PKCE for every client,
  open redirectors, CSRF).
- [Google Identity: OpenID Connect](https://developers.google.com/identity/openid-connect/openid-connect) — Google's
  discovery document, claims, `email_verified` and `sub`.
- [Sudhodanan and Paverd, "Pre-hijacked accounts" (USENIX Security 2022)](https://www.usenix.org/conference/usenixsecurity22/presentation/sudhodanan)
  — the attack class D-5 defends against.
- [OWASP Unvalidated Redirects and Forwards Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Unvalidated_Redirects_and_Forwards_Cheat_Sheet.html).
- [ASP.NET Core: OpenID Connect authentication](https://learn.microsoft.com/aspnet/core/security/authentication/configure-oidc-web-authentication)
  — the handler's options and events.
