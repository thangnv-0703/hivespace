# FEAT-002 — Profile and preferred language: what I learned

> Built: 2026-11-21 (PR #2, commit `cf8548e`) · Status: accepted ·
> Design: [technical-design](../../features/FEAT-002-profile-and-language/technical-design.md) ·
> Acceptance: [acceptance-report](../../features/FEAT-002-profile-and-language/acceptance-report.md) ·
> Decisions: [ADR-0008](../../adr/0008-oidc-identity-and-bff-gateway.md), [ADR-0002](../../adr/0002-event-bus-abstraction-outbox-inbox.md)

New to the auth words used here (access token, claim, BFF, refresh)? Read Part 1 of [OAuth 2.0](../concepts/oauth2.md),
[JWT](../concepts/jwt.md), [refresh tokens](../concepts/refresh-token-rotation.md) and [BFF](../concepts/bff-pattern.md)
first. This feature builds directly on [FEAT-001](FEAT-001-register-and-sign-in.md).

## 1. The 60-second pitch

- **Situation:** HiveSpace is a Vietnamese marketplace in two languages. After FEAT-001 users could sign in, but not
  edit their profile, and the language they picked lived only in one browser, so emails and other devices ignored it.
- **Task:** build "my profile" (name, phone, gender, date of birth) and a saved language. Two things made it
  interesting: it was the **first endpoint a service protected on its own** (not only the gateway), and the **first time
  a token claim changed during a session**. The name and language are inside the 15-minute access token, so the header
  would show the old name for up to 15 minutes.
- **Action:**
  1. Identity validates the bearer JWT itself and always takes the user from the token's `sub`, never from a path id
     or a header. That rules out "edit someone else's profile" bugs by construction.
  2. Updates are **PUT** with the full editable representation, plus a separate PUT sub-resource for the language.
     Every invalid field is reported in one response, and a phone number is normalised to E.164 (`+84…`).
  3. After a save, the SPA calls a new `POST /bff/session/refresh`, so the gateway exchanges the refresh token at once
     and the new name and language appear immediately.
  4. A `UserProfileChanged` event goes through the transactional outbox, carrying only the email, name and language.
     Notification keeps its own copy of each contact from it. Later emails go out in the saved language, because
     Identity builds every email event from the saved profile.
- **Result:** all 12 acceptance criteria pass: 194 .NET tests, 35 Gherkin contract scenarios, and the e2e journey on
  desktop and at 360 px. While building it I found and fixed a real concurrency bug in the gateway's refresh
  single-flight (`GetOrAdd` can run its factory twice).

## 2. Concepts used

| Concept | Role in this feature | Note |
| :-- | :-- | :-- |
| JWT validation at the resource server | Identity validates the access token itself (`UseLocalServer`, audience `hivespace-api`) | [jwt](../concepts/jwt.md) |
| Object-level authorization ("me" endpoints, IDOR) | The user is always `sub` from the token; no id in the URL; `X-User-Id` is ignored | [object-level-authorization](../concepts/object-level-authorization.md) |
| Stale claims and forced refresh | Name and language are claims; a forced refresh-token exchange makes them current | [refresh-token-rotation](../concepts/refresh-token-rotation.md) |
| BFF and CSRF | `/bff/session/refresh` is a cookie-authenticated POST, so it checks `X-HS-CSRF` itself | [bff-pattern](../concepts/bff-pattern.md), [csrf](../concepts/csrf.md) |
| PUT vs PATCH, idempotency | Full replacement with PUT, a sub-resource for the language, repeated PUT = no new event | [put-vs-patch](../concepts/put-vs-patch.md) |
| Mass assignment / over-posting | Unknown body keys (`email`) become field errors instead of being silently bound or dropped | [mass-assignment](../concepts/mass-assignment.md) |
| Validation and value objects | `PhoneNumber`, `Gender`, `DateOfBirth`, `Language` parse and normalise; all violations collected at once | [value-objects](../concepts/value-objects.md) |
| Time zones and "today" | "Date of birth not in the future" uses today in Vietnam (UTC+7), not server UTC | [time-zones](../concepts/time-zones.md) |
| Transactional outbox | Profile row and event committed in one `SaveChangesAsync` | [outbox-pattern](../concepts/outbox-pattern.md) |
| Event-carried state transfer | Notification keeps a `contacts` projection from Identity's events instead of calling Identity | [event-carried-state-transfer](../concepts/event-carried-state-transfer.md) |
| Idempotent consumer (inbox) | A duplicate `UserProfileChanged` updates the contact once | [idempotent-consumer](../concepts/idempotent-consumer.md) |
| Data minimisation in events | The event schema forbids phone, gender and date of birth (`additionalProperties: false`) | [data-minimisation](../concepts/data-minimisation.md) |
| Internationalisation (i18n) | Locale precedence (profile > browser storage > `Accept-Language`); error messages in vi/en | [i18n](../concepts/i18n.md) |
| Optimistic UI | The language switches before the save request finishes; a failure keeps it and shows a toast | [optimistic-ui](../concepts/optimistic-ui.md) |
| Single-flight concurrency | One refresh per refresh token, shared by parallel requests (`ConcurrentDictionary` + `Lazy`) | [single-flight](../concepts/single-flight.md) |
| Contract-first API | OpenAPI first, a Spectral rule bans PATCH, the TypeScript client is generated | [contract-first-api](../concepts/contract-first-api.md) |
| Database migrations | Widen a column, add nullable columns, a down step that fails loudly instead of truncating | [database-migrations](../concepts/database-migrations.md) |

## 3. How it works in HiveSpace

### 3.1 Flow

Changing the language while signed in (the profile save follows the same path, with `PUT /v1/me/profile`):

```mermaid
sequenceDiagram
    actor U as Browser (SPA)
    participant GW as Gateway (BFF)
    participant ID as Identity
    participant DB as identitydb
    participant SB as Service Bus
    participant NT as Notification

    U->>U: 1. setLocale('en'): UI switches at once, saved in localStorage
    U->>GW: 2. PUT /v1/me/profile/language {"language":"en"} (cookie, X-HS-CSRF: 1)
    GW->>GW: 3. CSRF header, cookie → access token, validate JWT, strip client X-User-*
    GW->>ID: 4. PUT ... Authorization: Bearer <access token>
    ID->>ID: 5. "me" policy: validate token locally, user = sub
    ID->>DB: 6. update users + insert outbox row (one transaction)
    ID-->>U: 7. 200 {"language":"en"}
    U->>GW: 8. POST /bff/session/refresh (X-HS-CSRF: 1)
    GW->>ID: 9. POST /connect/token grant_type=refresh_token (single-flight)
    ID-->>GW: 10. new tokens, claims re-read from DB: lang=en
    GW-->>U: 11. Set-Cookie hs.bff.stf + /bff/user body with language "en"
    ID->>SB: 12. outbox relay publishes UserProfileChanged
    SB->>NT: 13. deliver
    NT->>NT: 14. inbox row + upsert contacts (one transaction)
```

### 3.2 Walkthrough

1. **Optimistic switch.** `useLanguagePreference.change()` calls `setLocale` first, so the UI changes before any
   request ([useLanguagePreference.ts:18-33](../../../web/apps/storefront/src/features/profile/useLanguagePreference.ts)).
   `setLocale` writes `hs-locale` to localStorage
   ([i18n.ts:32-38](../../../web/packages/core/src/i18n.ts)). A visitor stops here: no request. *Optimistic UI.*
2. **The save request.** Signed in, the SPA calls `PUT /v1/me/profile/language`. The gateway route `me` sends
   `/v1/me/{**rest}` to Identity, with the default policy `authenticated`
   ([appsettings.json:17](../../../gateway/src/Gateway/appsettings.json)).
3. **Gateway checks.** The non-GET `/v1/*` request must carry `X-HS-CSRF: 1`. The gateway takes the access token from
   the encrypted cookie, validates it, removes any client-sent `X-User-*` headers and relays `Authorization: Bearer`.
   This is FEAT-001 machinery ([bff-pattern](../concepts/bff-pattern.md)).
4. **Identity validates the token too.** The `me` policy accepts **only** the OpenIddict validation scheme (bearer),
   never the `hs.idp` cookie ([Program.cs:38-42](../../../services/identity/src/Identity.Api/Program.cs)). Validation is
   local because Identity is the issuer: `UseLocalServer()` with audience `hivespace-api`, no JWKS download
   ([OpenIddictSetup.cs:113-119](../../../services/identity/src/Identity.Api/Oidc/OpenIddictSetup.cs)). *Defence in
   depth: a request that bypassed the gateway still needs a valid token.*
5. **Who is "me"?** Every handler gets `user.GetUserId()`, the token's `sub`
   ([MeEndpoints.cs:29-52](../../../services/identity/src/Identity.Api/Endpoints/MeEndpoints.cs)). There is no
   `{userId}` in the path, and `X-User-Id` or a body field never picks the user. *Object-level authorization by
   construction: you cannot even express "someone else's profile".*
6. **Validate, change, record.** For the full profile, the body is read as a raw `JsonElement`. Unknown keys become
   field errors (`email` → `identity.email_read_only`), and a missing optional key is an error too, because PUT carries
   the whole representation ([MeEndpoints.cs:114-149](../../../services/identity/src/Identity.Api/Endpoints/MeEndpoints.cs)).
   The handler collects **every** violation before touching the database
   ([UpdateMyProfileHandler.cs:22-64](../../../services/identity/src/Identity.Application/Features/Profile/UpdateMyProfileHandler.cs)).
   Value objects normalise: the phone `0912 345 678` becomes `+84912345678`
   ([PhoneNumber.cs:16-32](../../../services/identity/src/Identity.Domain/Users/PhoneNumber.cs)), and "today" for the
   date of birth is today in Vietnam
   ([ProfileView.cs:36-37](../../../services/identity/src/Identity.Application/Features/Profile/ProfileView.cs)).
   `User.UpdateProfile` / `ChangeLanguage` return the fields that changed
   ([User.cs:92-128](../../../services/identity/src/Identity.Domain/Users/User.cs)). An event is queued only if
   something consumers care about changed (name or language), and the outbox row commits with the user row in one
   `SaveChangesAsync`. *Transactional outbox; idempotent PUT.*
7. **Response.** `200 {"language":"en"}`. Repeating it gives the same 200 and writes no event.
8. **Make the claims current.** The access token in the cookie still says `lang=vi` and the old `name`. The SPA calls
   `POST /bff/session/refresh`. The endpoint checks `X-HS-CSRF` itself, because the `/v1/*` CSRF middleware does not
   cover `/bff/*` ([BffEndpoints.cs:36-48](../../../gateway/src/Gateway/Auth/BffEndpoints.cs)).
9. **Forced, single-flight refresh.** `ForceRefreshAsync` skips the usual "refresh only within 60 s of expiry" check
   ([SessionTokens.cs:27-50](../../../gateway/src/Gateway/Auth/SessionTokens.cs)) and reuses the single-flight
   exchange, now wrapped in `Lazy` (see §5, item 1).
10. **Fresh claims.** Identity re-reads the user from the database on every token exchange, so the new token carries
    `lang=en` ([ConnectEndpoints.cs:84-92](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs)).
11. **Cookie rewritten.** The gateway stores the new tokens in the cookie and keeps the original expiry (absolute
    7-day session), then returns the `/bff/user` body.
12. **Publish.** The outbox relay publishes `UserProfileChanged` with only `userId, email, displayName, language,
    changedFields`. The schema has `additionalProperties: false`, so a private field can't slip in
    ([v1.schema.json](../../../contracts/events/UserProfileChanged/v1.schema.json)).
13. **Consume.** Notification validates the event against its model, records the inbox row and upserts `contacts`,
    all in one transaction ([dispatch.py:26-46](../../../services/notification/src/notification/dispatch.py),
    [repository.py:38-50](../../../services/notification/src/notification/features/contacts/repository.py)). A duplicate
    delivery hits the inbox and does nothing. *Idempotent consumer; event-carried state transfer.*
    Note what the code does **today**: nothing reads `contacts` yet. Each email event (`VerificationEmailRequested`,
    `PasswordChanged`...) carries its own `language` and `displayName`, which Identity takes from the saved profile, and
    the email is rendered from that. The projection is ready for future emails triggered by events from other services,
    which won't carry a language.
14. **Other browsers.** On the next page load anywhere, `/bff/user` returns `language: "en"` and the app shell applies
    it over whatever the browser had saved: the profile wins (D-7,
    [App.vue:22-26](../../../web/apps/storefront/src/app/App.vue)).

Where HiveSpace differs from the textbook:
- Textbook resource servers trust a token and **don't** care about claim freshness. HiveSpace shows profile data from
  token claims (FEAT-001's `/bff/user`), so it needed a forced refresh. The alternative, reading the profile on every
  `/bff/user`, costs a call per page load (D-4).
- Both the gateway and Identity validate the same token. That is intentional defence in depth (architecture §8.1),
  not duplication by accident.

## 4. Decisions and trade-offs

| Decision | Alternatives considered | Why this one | Cost accepted | Source |
| :-- | :-- | :-- | :-- | :-- |
| D-1 Updates are PUT, never PATCH; language is a PUT sub-resource | `PATCH` with absent-vs-null semantics | One clear meaning: the body **is** the new state; easy to validate and idempotent; enforced by Spectral `hs-no-patch` | Client must send all four fields; a separate endpoint for language | [design §7](../../features/FEAT-002-profile-and-language/technical-design.md), [.spectral.yaml](../../../contracts/.spectral.yaml) |
| D-2 Display name 1–80 everywhere | Keep FEAT-001's 60 | 80 is the only limit the SRS states; 60 had no requirement behind it | A migration, and FEAT-001's test moved from 61 to 81 | design §7 |
| D-3 Phone stored as E.164 `+84…`, own regex | libphonenumber-csharp | One country; a canonical form for later uses (shipping) | Revisit if other countries arrive | design §7 |
| D-4 Forced session refresh after a profile change | Read the profile on every `/bff/user`; a magic response header the gateway acts on | No extra call per page; no hidden coupling through the proxy | The SPA must remember to call it; one extra token exchange per save | design §7 |
| D-5 Identity validates the bearer token locally; user = `sub` | Trust `X-User-Id` from the gateway | Every service validates the JWT (architecture §8.1); no network call since Identity is the issuer | Each future service needs the validation setup (built later for FEAT-009/012) | design §7 |
| D-6 Event carries only email, name, language | Send the whole profile | Data minimisation (NFR-LEG-001): no consumer needs phone, gender or birth date | A future consumer needing more must change the contract (v2) | [schema](../../../contracts/events/UserProfileChanged/v1.schema.json) |
| D-7 After sign-in, the profile language beats the browser's saved choice | Browser wins | The profile is the store for signed-in users; otherwise two browsers disagree | A user who switched while signed out sees the profile language again after signing in | design §7 |

## 5. What went wrong / gotchas

1. **The single-flight wasn't really single.**
   - *Symptom:* the forced refresh adds another path into the refresh code, so parallel refreshes with the same cookie
     become more likely. While building it (task T6, "single-flight race fix"), the existing code turned out to allow two
     exchanges with one rotating refresh token. With zero reuse leeway, the second one fails and logs the user out.
   - *Root cause:* `ConcurrentDictionary.GetOrAdd(key, factory)` is thread-safe for the **dictionary**, but under
     contention it may call the **factory** more than once and keep only one result. The factory started the HTTP
     exchange, so two exchanges could start.
   - *Fix:* store a `Lazy<Task<…>>`. Only the winning `Lazy` is ever `.Value`d, so only one exchange starts
     ([SessionTokens.cs:116-118](../../../gateway/src/Gateway/Auth/SessionTokens.cs)), covered by
     `Two_parallel_refresh_calls_spend_the_refresh_token_once`.
   - *Lesson:* "thread-safe collection" doesn't mean "side effects run once". Read the docs for factory guarantees.
2. **Claims are a cache.**
   - *Symptom:* during design, it turned out the header would show the old name for up to 15 minutes after a save.
   - *Root cause:* `/bff/user` reads claims from the access token, and tokens are only refreshed near expiry.
   - *Fix:* D-4, the forced refresh endpoint.
   - *Lesson:* anything you put in a token is a snapshot. Decide how stale it may be before you put it there.
3. **A new endpoint escaped the CSRF middleware.**
   - *Symptom/root cause:* the CSRF check is a middleware on `/v1/*`, and the new endpoint lives under `/bff/*`.
   - *Fix:* an explicit header check in `/bff/session/refresh`, with a comment saying why.
   - *Lesson:* path-based security middleware needs a review whenever a route is added outside its path.
4. **Silent dropping of `email`.**
   - *Symptom:* with a normal typed DTO, `{"email": "new@x.com", ...}` would be bound to nothing and ignored. The
     request "succeeds" and the user thinks the email changed.
   - *Fix:* read the body as `JsonElement`, report unknown keys as field errors, with a specific code for `email`.
   - *Lesson:* for an update API, rejecting unexpected fields is clearer and safer than ignoring them.
5. **Requirement drift.** FEAT-001 had chosen a 60-character limit with no requirement behind it, while the SRS said 80
   (D-2). The plan said `PATCH`, but the user had just made "updates use PUT" a project rule (D-1). Both were caught by
   reading the code and the requirements side by side, and recorded as divergences instead of being silently
   "fixed".
6. **E2E steps that could race the app.** Two step edits made the journey stricter: wait for the language save **and**
   the session refresh before reloading (otherwise the reload can beat the save), and assert **both** `account-name`
   elements (the header renders one for desktop and one for mobile). See the acceptance report's independence caveat.
   Lesson: an e2e step after an optimistic UI change must wait for the request, not for the screen.
7. **"Same transaction" proven by structure, not by a test.** The acceptance audit noted (M-1) that no test forces a
   failure between the profile write and the outbox write. It holds because there is one `SaveChangesAsync`. A
   hardening test would make the second write fail and assert the first rolled back.
8. **A projection nobody reads (yet).** The design says the contacts upsert makes "later emails use the saved
   language" (FR-LOC-005). In the code, emails take the language from their own event, and `contacts` is only written.
   The requirement still holds, because Identity builds those events from the saved profile, and the integration test
   `test_a_later_email_is_sent_in_the_language_saved_in_the_profile` proves the outcome. But the projection is
   currently unused. Lesson: check *which* data path a test exercises, not just that the outcome is right.
9. **Docker-only checks in a cloud session.** T10 and T11 were committed as WIP because Testcontainers, the contract
   tests and the e2e run need Docker. They were run locally afterwards. Lesson: separate "checks I ran" from "checks
   pending" honestly.

## 6. Interview questions

### Fundamentals

1. **PUT vs PATCH: what's the difference, and which is idempotent?**
   <details><summary>Answer</summary>

   **PUT** replaces the resource with the representation you send: the body *is* the new state. **PATCH** sends a set
   of changes. PUT is **idempotent** by definition (RFC 9110): sending it twice leaves the same state as once. PATCH may
   or may not be, depending on the patch format (a JSON Merge Patch that sets fields is idempotent; "append to list" is
   not). PATCH also needs rules for "absent" vs `null`. HiveSpace uses PUT only, and a sub-resource
   (`/v1/me/profile/language`) for the field the UI changes on its own.
   </details>

2. **What is IDOR, and how do you prevent it?**
   <details><summary>Answer</summary>

   **Insecure Direct Object Reference** (OWASP API Security calls it **Broken Object Level Authorization**, API1): the
   API takes an object id from the client (`GET /users/42/profile`) and doesn't check that the caller may access
   object 42, so changing the id exposes someone else's data. Prevent it by checking ownership on **every** access, or
   by removing the id altogether: `/me/...` endpoints take the user from the validated token's `sub`. Never trust ids
   from headers or bodies for ownership.
   </details>

3. **What is mass assignment (over-posting)?**
   <details><summary>Answer</summary>

   A framework binds request fields straight onto a model, so a client sends fields it shouldn't control
   (`"role":"admin"`, `"email":...`, `"isVerified":true`) and they get saved. Defences: bind to a dedicated input DTO
   with only the allowed fields (an allow-list), never to the entity; reject unknown fields instead of silently
   ignoring them; keep sensitive fields on separate, protected endpoints.
   </details>

4. **Why do JWT claims go stale, and what are the options?**
   <details><summary>Answer</summary>

   A JWT is a signed snapshot taken when it was issued. If the user's name, role or language changes, tokens already
   issued still carry the old values until they expire. Options: keep access tokens short; force a refresh after a
   known change; don't put volatile data in tokens and look it up instead (UserInfo or a profile API, possibly cached);
   for security-critical changes (role removed), revoke the refresh token and accept the remaining access-token lifetime,
   or check a deny list.
   </details>

5. **What is the transactional outbox, and what problem does it solve?**
   <details><summary>Answer</summary>

   The **dual-write problem**: saving to the database and publishing to a broker are two systems, so a crash between
   them leaves one done and the other not. The outbox writes the event as a row **in the same database transaction** as
   the business change. A relay then reads unsent rows and publishes them, retrying until it succeeds. The result is
   **at-least-once** delivery with no lost events, so consumers must be idempotent.
   </details>

6. **Why validate "date of birth not in the future" in a specific time zone?**
   <details><summary>Answer</summary>

   "Today" depends on where you are. Servers run in UTC. At 01:00 in Vietnam (UTC+7) it is still yesterday in UTC, so
   a Vietnamese user born "today" would be rejected as being born in the future, or the other way round near midnight.
   The rule must use the **business** time zone. HiveSpace converts the clock to UTC+7 (Vietnam has no daylight saving)
   and passes "today" into the domain rule, which keeps the rule testable.
   </details>

### Applied (about this project)

1. **How does Identity know which user's profile to return, and why can't a client fake it?**
   <details><summary>Answer</summary>

   From the `sub` of the validated bearer token only: `user.GetUserId()` in
   [MeEndpoints.cs](../../../services/identity/src/Identity.Api/Endpoints/MeEndpoints.cs). There's no id in the path.
   The `me` policy accepts only the OpenIddict validation scheme, never the `hs.idp` cookie. The gateway strips
   client-sent `X-User-Id`, and Identity doesn't read it anyway. To forge it you would need a token signed by Identity's
   private key with audience `hivespace-api`. The AC-9 tests send no token, a tampered token and a wrong-audience token,
   plus a spoofed `X-User-Id`. All fail or are ignored.
   </details>

2. **The user changes their name. Why doesn't the header update immediately, and how did you fix it?**
   <details><summary>Answer</summary>

   The header comes from `/bff/user`, which reads claims from the access token in the BFF cookie. That token was issued
   up to 15 minutes ago with the old name. Fix (D-4): after a successful save, the SPA calls `POST /bff/session/refresh`.
   The gateway forces a refresh-token exchange (`ForceRefreshAsync`, skipping the 60 s window), Identity rebuilds the
   claims from the database, and the gateway rewrites the cookie and returns the new user body. Rejected alternatives:
   reading the profile on every `/bff/user` (a call per page load), or a response header that makes the proxy refresh
   (hidden coupling).
   </details>

3. **Why does Identity validate the token when the gateway already did?**
   <details><summary>Answer</summary>

   Defence in depth and the architecture rule "every service validates the JWT" (§8.1). If the gateway is
   misconfigured, a route is added with the wrong policy, or something inside the network calls Identity directly, the
   service still refuses unauthenticated requests. Identity is the issuer, so `UseLocalServer()` validates with its own
   keys and costs no network call. Trusting `X-User-Id` from the gateway was explicitly rejected (D-5).
   </details>

4. **How does a language change reach emails sent by another service?**
   <details><summary>Answer</summary>

   Two ways, and it's worth being precise. (1) **Today's emails:** every email-triggering event Identity publishes
   (verification, password changed) is built from the saved profile, so it carries `language: "en"`, and Notification
   renders the email in that language. (2) **The projection:** Identity also publishes `UserProfileChanged` through the
   outbox. Notification's dispatcher records the inbox row, validates the payload and upserts its own `contacts` table
   in one transaction ([dispatch.py](../../../services/notification/src/notification/dispatch.py)). Nothing reads
   `contacts` yet. It is there for future emails triggered by other services' events (orders), which won't carry a
   language. Notification will then read it locally instead of calling Identity: **event-carried state transfer**, which
   keeps Notification working when Identity is down.
   </details>

5. **What exactly is in the `UserProfileChanged` event, and why not more?**
   <details><summary>Answer</summary>

   `userId, email, displayName, language, changedFields`, with `additionalProperties: false`
   ([schema](../../../contracts/events/UserProfileChanged/v1.schema.json)). Phone, gender and date of birth never leave
   Identity: no consumer needs them, and NFR-LEG-001 requires data minimisation (privacy law: collect and share only
   what's needed). An event is written only when the name or language changed. A phone-only change writes none, and
   `changedFields` must have at least one item.
   </details>

6. **What does the profile PUT return when several fields are wrong?**
   <details><summary>Answer</summary>

   One `400 common.validation_failed` with a `details` entry per invalid field, for example
   `{field: phone, code: identity.phone_invalid}`. All rules are checked before returning, so the user fixes everything
   in one go, and nothing is saved. Messages come back in the request's language (vi or en). Unknown keys are errors
   too: `email` gets `identity.email_read_only`.
   </details>

### Deep-dive and follow-ups

1. **Your single-flight uses `ConcurrentDictionary.GetOrAdd`. What's the catch?**
   <details><summary>Answer</summary>

   `GetOrAdd` is atomic for the **insert**, but the value factory runs **outside** the lock. Under contention two
   threads can both run it, and one result is thrown away. If the factory has a side effect (starting an HTTP refresh),
   it happens twice. Wrapping the value in `Lazy<T>` (thread-safe by default) means only the stored `Lazy` is ever
   evaluated. HiveSpace hit exactly this in FEAT-002. Follow-up: it is still per process; with several gateway replicas
   you'd need a small reuse leeway, sticky sessions or a distributed lock.
   </details>

2. **The forced refresh fails (Identity down). What does the user see, and is that right?**
   <details><summary>Answer</summary>

   The gateway treats a failed refresh as "no usable session": it clears the cookie and `/bff/session/refresh` returns
   `200 {isAuthenticated:false}`, so the user is signed out even though the profile **was** saved. That's safe but
   harsh. Alternatives: on a transport error (as opposed to `invalid_grant`), keep the current tokens and let claims
   catch up at the next normal refresh. That's a fair interview discussion about telling "revoked" apart from
   "unavailable".
   </details>

3. **A role is removed from a user (seller banned). Is "force refresh" enough?**
   <details><summary>Answer</summary>

   No. Force refresh only helps the user's **own** browser after **their** action. An attacker or the banned user's
   other sessions keep their access tokens until expiry (≤ 15 min) and could refresh again. For security-relevant
   changes you revoke the refresh tokens/authorizations (as FEAT-003 does on a password change) so no new token is
   issued, and accept up to one access-token lifetime, or add a server-side deny list or check the role from the
   database for critical operations.
   </details>

4. **Outbox gives at-least-once. What if the consumer receives events out of order?**
   <details><summary>Answer</summary>

   Two quick changes (name A, then B) could arrive as B then A, and the projection would end at A. The inbox stops
   duplicates, not reordering. Options: a version or timestamp in the event, and upsert only if it's newer
   (`WHERE contacts.version < :version`); partition or session ordering per user in the broker (Service Bus sessions);
   or re-read the source of truth when it matters. Today the event carries the **full** current name and language (not
   a delta), which makes reordering less harmful than with "changed from X to Y" events, but not impossible.
   </details>

## 7. Try it yourself

1. Sign in, open DevTools → Network, change the language in the header. Watch the order: the UI changes first, then
   `PUT /v1/me/profile/language`, then `POST /bff/session/refresh`. Open the refresh response and find the new
   `language`.
2. In the Console, send `PUT /v1/me/profile` with an extra `"email"` key and an invalid phone, with the `X-HS-CSRF: 1`
   header. Predict the `details` array before you look.
3. Switch your language to English, then change your password (FEAT-003 sends a "password changed" email). Open
   Mailpit (its link is in the Aspire dashboard) and check the email is in English with your new name. Then look at
   Notification's `contacts` table: the same values are there, but the email was rendered from the event's own
   `language` field. Find where in [service.py](../../../services/notification/src/notification/features/emails/service.py).
4. Read [SessionTokens.cs:109-119](../../../gateway/src/Gateway/Auth/SessionTokens.cs) and explain to yourself, out
   loud, why removing `Lazy` would break `Two_parallel_refresh_calls_spend_the_refresh_token_once`.

## 8. References

- [RFC 9110 — HTTP Semantics, §9.3.4 PUT and §9.2.2 Idempotent Methods](https://www.rfc-editor.org/rfc/rfc9110) — what PUT promises.
- [RFC 5789 — PATCH Method for HTTP](https://www.rfc-editor.org/rfc/rfc5789) and [RFC 7396 — JSON Merge Patch](https://www.rfc-editor.org/rfc/rfc7396) — the PATCH alternative.
- [OWASP API Security Top 10 — API1:2023 Broken Object Level Authorization](https://owasp.org/API-Security/editions/2023/en/0xa1-broken-object-level-authorization/) — IDOR.
- [OWASP Mass Assignment Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Mass_Assignment_Cheat_Sheet.html) — allow-lists and DTOs.
- [microservices.io — Transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html) and [Idempotent consumer](https://microservices.io/patterns/communication-style/idempotent-consumer.html).
- [Martin Fowler — What do you mean by "Event-Driven"?](https://martinfowler.com/articles/201701/event-driven.html) — event notification vs event-carried state transfer.
- [ITU-T E.164](https://www.itu.int/rec/T-REC-E.164) — the international phone number format.
- [.NET docs — ConcurrentDictionary.GetOrAdd](https://learn.microsoft.com/dotnet/api/system.collections.concurrent.concurrentdictionary-2.getoradd) — the remark that the factory can run more than once.
- [OpenIddict documentation](https://documentation.openiddict.com/) — validation handler and `UseLocalServer`.
