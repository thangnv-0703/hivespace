# FEAT-003 — Change password: what I learned

> Built: 2026-11-23 (PR #6, commit `7b86d8d`) · Status: accepted ·
> Design: [technical-design](../../features/FEAT-003-change-password/technical-design.md) ·
> Acceptance: [acceptance-report](../../features/FEAT-003-change-password/acceptance-report.md) ·
> Decisions: [ADR-0008](../../adr/0008-oidc-identity-and-bff-gateway.md), [ADR-0002](../../adr/0002-event-bus-abstraction-outbox-inbox.md)

New to the words used here (authorization, refresh token, rotation, IdP cookie)? Read Part 1 of
[OAuth 2.0](../concepts/oauth2.md), [refresh tokens](../concepts/refresh-token-rotation.md) and
[BFF](../concepts/bff-pattern.md) first. This feature builds on [FEAT-001](FEAT-001-register-and-sign-in.md) (the
credential, the `hs.idp` cookie, OpenIddict) and [FEAT-002](FEAT-002-profile-and-language.md) (`/v1/me`, bearer
validation in Identity, `POST /bff/session/refresh`).

## 1. The 60-second pitch

- **Situation:** users could register and sign in, but not change their password. The real reason to change a password
  is "someone else may know it", so a change that leaves the attacker's sessions alive is worthless.
- **Task:** build `PUT /v1/me/password`. The interesting constraint: **every other session must be cut off, but the
  current one must keep working**, and two requirements seemed to disagree. FR-AUTH-024 says "revoke the *other*
  sessions"; NFR-SEC-015 says "every refresh token issued *before* the change is rejected", including mine.
- **Action:**
  1. In **one database transaction**: the new Argon2id hash, every OpenIddict authorization of the user *except the
     current one* set to `revoked` (with all its tokens), and a `PasswordChanged` event in the outbox. I wrote directly
     to OpenIddict's tables through the shared `DbContext` instead of its manager API, because the manager saves per call
     and a crash could leave a new password with live old sessions.
  2. The current session survives through **rotation, not exemption**: right after the 204, the SPA forces a refresh,
     so the current pre-change refresh token is spent at once. Both requirements hold.
  3. A **password stamp** (`pwd_at`) in the Identity cookie `hs.idp`. Without it, another browser whose refresh token
     was revoked would be signed straight back in by its 7-day `hs.idp` cookie at `/connect/authorize`.
  4. A security email ("your password was changed") through the outbox and the idempotent Notification consumer.
- **Result:** all 12 acceptance criteria pass (227 .NET tests, 47 Gherkin contract scenarios). The two-session
  revocation is proven on real OpenIddict code flows with the storefront and seller-centre clients, and a mutation check
  (leaving token status `valid`) turned the tests red.

## 2. Concepts used

| Concept | Role in this feature | Note |
| :-- | :-- | :-- |
| Session revocation | Revoke every OpenIddict authorization except the current one; tokens follow their authorization | [session-revocation](../concepts/session-revocation.md) |
| Refresh-token rotation | The current session's pre-change token is spent by a forced refresh, so NFR-SEC-015 holds for it too | [refresh-token-rotation](../concepts/refresh-token-rotation.md) |
| Password stamp / security stamp | `pwd_at` in `hs.idp` must equal the credential's `updated_at`; otherwise the cookie is no session | [session-revocation](../concepts/session-revocation.md) |
| SSO session cookie | `hs.idp` is the IdP's own session; it signs the user in silently to both SPAs | [sso](../concepts/sso.md), [cookie-security](../concepts/cookie-security.md) |
| Password hashing (Argon2id) | Verify the current password against the stored PHC string, hash the new one | [password-hashing](../concepts/password-hashing.md) |
| Re-authentication for sensitive actions | A valid session is not enough: the user proves they know the current password | [step-up-authentication](../concepts/step-up-authentication.md) |
| Object-level authorization | The user is always `sub` of the token; a spoofed `X-User-Id` changes nothing | [object-level-authorization](../concepts/object-level-authorization.md) |
| PUT on a sub-resource | `PUT /v1/me/password`, not POST (project rule), and why it is still not idempotent | [put-vs-patch](../concepts/put-vs-patch.md) |
| Transactional outbox | Hash, revocations and `PasswordChanged` commit in one `SaveChangesAsync` | [outbox-pattern](../concepts/outbox-pattern.md) |
| Idempotent consumer | `email_records` unique on `(event_id, template)`: a redelivered event sends one email | [idempotent-consumer](../concepts/idempotent-consumer.md) |
| Security notifications | Tell the owner about the change, with no link or token in the email | [session-revocation](../concepts/session-revocation.md) |
| Time zones | `changedAt` is UTC in the event and shown in `Asia/Ho_Chi_Minh` in the email | [time-zones](../concepts/time-zones.md) |
| Secrets in logs | The request body is never logged; a test captures Trace-level logs and searches for both passwords | [password-hashing](../concepts/password-hashing.md) |

## 3. How it works in HiveSpace

### 3.1 Flow

Session A changes the password; session B is another browser or the seller centre, signed in as the same user.

```mermaid
sequenceDiagram
    actor A as "Browser A (this session)"
    participant GW as "Gateway / BFF"
    participant ID as "Identity"
    participant DB as "identitydb"
    participant SB as "Service Bus"
    participant NT as "Notification"
    actor B as "Browser B (other session)"

    A->>GW: "PUT /v1/me/password (hs.bff.stf + hs.idp cookies, X-HS-CSRF: 1)"
    GW->>ID: "same body + Authorization: Bearer (oi_au_id = A)"
    ID->>ID: "verify current password (Argon2id), check policy on newPassword"
    ID->>DB: "one tx: new hash + updated_at, revoke authorizations != A and their tokens, outbox row"
    ID-->>A: "204 + Set-Cookie hs.idp (new pwd_at)"
    A->>GW: "POST /bff/session/refresh"
    GW->>ID: "POST /connect/token (A's pre-change refresh token)"
    ID-->>GW: "new tokens; the old refresh token is now redeemed"
    ID->>SB: "OutboxRelay publishes PasswordChanged"
    SB->>NT: "deliver"
    NT->>NT: "inbox + email_records, then send the email"
    B->>GW: "any API call after its access token expires"
    GW->>ID: "POST /connect/token (B's refresh token)"
    ID-->>GW: "400 invalid_grant (authorization revoked)"
    GW-->>B: "session cleared; /connect/authorize with the old hs.idp goes to /signin"
```

### 3.2 Walkthrough

1. **The request arrives at the gateway.** The existing route `/v1/me/{**rest}` requires a session and the CSRF header
   (FEAT-002). The gateway swaps its cookie for a bearer token. No gateway change was needed for this feature.
2. **Identity reads the current authorization id.** The endpoint takes the user from `sub` and the current session from
   the token's `oi_au_id` claim, which OpenIddict puts in every token of one sign-in
   ([MeEndpoints.cs:63](../../../services/identity/src/Identity.Api/Endpoints/MeEndpoints.cs#L63)). The body is a typed
   record of two strings, and it is never logged.
3. **No password on the account → 409.** A Google-created account (FEAT-004) has no credential, so the handler returns
   `identity.password_not_set` before checking anything else
   ([ChangeMyPasswordHandler.cs:56](../../../services/identity/src/Identity.Application/Features/Password/ChangeMyPasswordHandler.cs#L56)).
4. **All violations together.** An empty current password, a wrong one (Argon2id verify), and every unmet policy rule of
   `newPassword` are collected into one list. `PasswordPolicy.Evaluate` gained a field parameter so the errors say
   `newPassword`, not `password`
   ([ChangeMyPasswordHandler.cs:67](../../../services/identity/src/Identity.Application/Features/Password/ChangeMyPasswordHandler.cs#L67)).
   Any violation → `400 common.validation_failed` and nothing is written.
5. **The transaction.** `credential.ChangePassword(hash, now)`, then `ISessionRevoker.RevokeOtherSessionsAsync`, then
   `outbox.Enqueue(PasswordChanged)`, then **one** `SaveChangesAsync`
   ([ChangeMyPasswordHandler.cs:101](../../../services/identity/src/Identity.Application/Features/Password/ChangeMyPasswordHandler.cs#L101)).
6. **How revocation works.** `OpenIddictSessionRevoker` loads the user's authorizations where `Subject == userId`,
   `Status == valid` and `Id != keep`, then their tokens that are `valid` or `inactive`, and sets all of them to
   `revoked` as tracked changes on the shared `IdentityDbContext`
   ([OpenIddictSessionRevoker.cs:14](../../../services/identity/src/Identity.Infrastructure/Persistence/OpenIddictSessionRevoker.cs#L14)).
   OpenIddict already rejects a refresh token whose token entry or authorization is not `valid`, so no new table or check
   was needed. When `keep` is null (a token without `oi_au_id`), every authorization is revoked; that is the safe side.
7. **The password stamp.** `Credential.Stamp` is `UpdatedAt` in Unix **milliseconds**
   ([Credential.cs:18](../../../services/identity/src/Identity.Domain/Users/Credential.cs#L18)). Milliseconds, because
   Postgres stores microseconds and .NET stores 100 ns ticks, so a full-precision value would differ after a round trip
   and every cookie would look stale.
8. **Keep this browser signed in.** After the handler succeeds, the endpoint reads this browser's `hs.idp`; if it belongs
   to the same user, it signs it in again with the new stamp, copying `auth_time` and `amr` unchanged
   ([MeEndpoints.cs:66](../../../services/identity/src/Identity.Api/Endpoints/MeEndpoints.cs#L66)). The claim is built in
   `ToPrincipal` ([UsersEndpoints.cs:116](../../../services/identity/src/Identity.Api/Endpoints/UsersEndpoints.cs#L116)).
9. **Rotation spends A's old token.** On 204 the page clears the form and calls `session.refresh()`, which is
   `POST /bff/session/refresh` ([ChangePasswordPage.vue:196](../../../web/apps/storefront/src/features/profile/ChangePasswordPage.vue#L196)).
   The gateway exchanges A's pre-change refresh token; with zero reuse leeway, that token can never be used again.
10. **The other browser is cut off.** B keeps its access token until it expires (at most 15 minutes: access tokens are
    self-contained JWTs and are not checked against the store). Its next refresh gets `invalid_grant`, and the gateway
    clears its session.
11. **And not signed back in.** B's browser is redirected to `/connect/authorize`, which compares the cookie's `pwd_at`
    with the credential's stamp. They differ, so the cookie is cleared and the user goes to `/signin`
    ([ConnectEndpoints.cs:68](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs#L68), used at
    [ConnectEndpoints.cs:38](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs#L38)).
12. **The email.** Notification's template table maps `PasswordChanged` to the `password_changed` template
    ([service.py:113](../../../services/notification/src/notification/features/emails/service.py#L113)). The context
    validates the payload with pydantic and formats `changedAt` in Vietnam time
    ([service.py:68](../../../services/notification/src/notification/features/emails/service.py#L68)). The record is
    unique on `(event_id, template)`, so a redelivery sends nothing new.

**Where the code differs from the design today.** FEAT-005 later added lockout to this handler: a locked account is
refused first, a wrong current password counts as a failed attempt, a correct one clears the counter, and the whole
handler retries up to 3 times on a concurrency conflict with a parallel failed sign-in
([ChangeMyPasswordHandler.cs:35](../../../services/identity/src/Identity.Application/Features/Password/ChangeMyPasswordHandler.cs#L35)).
The design's `CorrelationId` field on the command is not in the built record. FEAT-004 also made the stamp rule an
**exact match**: a cookie with a `pwd_at` for an account that no longer has a password is also refused.

## 4. Decisions and trade-offs

| Decision | Alternatives considered | Why this one | Cost accepted | Source |
| :-- | :-- | :-- | :-- | :-- |
| `PUT /v1/me/password` | `POST` (the plan's wording) | Project rule: updates are PUT; the credential is a write-only sub-resource of `me` | PUT here is not idempotent: a repeat fails on the (changed) current password, so the UI never retries | D-1 |
| Revoke by writing OpenIddict's tables in Identity's transaction | `IOpenIddictAuthorizationManager.TryRevokeAsync`; a deny-list table; a per-user token version checked on refresh | Atomic with the hash and the event; reuses the status checks OpenIddict already does | Depends on OpenIddict's EF entity shapes | D-2 |
| Keep the current session through rotation | Revoke everything and send the browser through a silent re-login | Both FR-AUTH-024 and NFR-SEC-015 hold without a full-page redirect | If the forced refresh is lost, A's old token stays redeemable until the next refresh (it lives only in A's own encrypted cookie) | D-3 |
| `pwd_at` stamp in `hs.idp` from `credentials.updated_at` | Nothing (B gets signed back in silently); server-side session table | No migration; one claim and one compare | Every pre-feature `hs.idp` stopped signing in silently once after deployment | D-4 |
| Email rendered from the event's own data | Read Notification's `contacts` projection | Same as `UserRegistered`; the projection might lag | Contact data travels in one more event | D-5 |
| Move `PasswordField` and the client rules to `packages/` | Copy them into `features/profile` | Features may not import each other (Sheriff); one copy of the rules | A refactor of FEAT-001 code inside this feature | D-6 |

## 5. What went wrong / gotchas

1. **The Password card on the profile page did nothing.**
   - Symptom: clicking it did not navigate. Found after the audit (M-5).
   - Root cause: `@click.prevent="navigate"` cancels the click before vue-router acts on it. No test clicked the card,
     and the browser check had opened `/profile/password` by URL.
   - Fix: a click test on `ProfilePage` that fails without the fix (commit `7b86d8d`, last part).
   - Lesson: a browser check that types the URL skips the entry point; test the link the user actually clicks.
2. **Clearing the form reported "required" on every field.**
   - Root cause: clearing the fields while one still had focus fired its blur on an empty value.
   - Fix: move focus to the heading first, wait a tick, then reset (commit "move focus before clearing the form";
     [ChangePasswordPage.vue:193](../../../web/apps/storefront/src/features/profile/ChangePasswordPage.vue#L193)).
3. **A test that did not test its criterion.** AC-9 says the password route is 401 without a session and 403 without
   `X-HS-CSRF`, but the gateway tests covered only the profile routes. The acceptance audit added the password path
   (commit `64a2f3c`). Lesson: "the route is protected the same way" is a claim to test per route.
4. **The secret scanner flagged `pwd_at`.** It is a claim name, not a credential; it is allowlisted with a comment at
   [UsersEndpoints.cs:28](../../../services/identity/src/Identity.Api/Endpoints/UsersEndpoints.cs#L28).
5. **Timestamp precision.** A stamp compared for equality must survive a database round trip. Microseconds (Postgres)
   and 100 ns ticks (.NET) do not agree, so the stamp is milliseconds.
6. **The access token is not revoked.** Revocation only stops the *refresh*. B can still call APIs for up to 15 minutes
   with its JWT. That is the accepted price of self-contained access tokens; say it out loud in an interview.
7. **Not idempotent, on purpose.** Sending the same change twice fails the second time with
   `identity.current_password_incorrect`. The button is disabled while a request is in flight.

## 6. Interview questions

### Fundamentals

1. **After a password change, why is it not enough to only update the hash?**
   <details><summary>Answer</summary>

   The hash protects **future sign-ins**. Sessions that already exist do not re-check the password: a refresh token
   or session cookie keeps working until it expires or is **revoked**. If an attacker signed in with the stolen
   password, they still hold a refresh token. So a password change must also revoke existing sessions (refresh tokens,
   IdP session cookies), and usually tell the owner by email.
   </details>

2. **What is the difference between revoking a refresh token and revoking an access token?**
   <details><summary>Answer</summary>

   A refresh token is checked against the authorization server's store at every use, so marking it `revoked` takes
   effect at the next refresh. A self-contained **JWT access token** is validated locally by signature and expiry, with
   no store lookup, so it stays usable until `exp`. To cut it off sooner you need short lifetimes, **token
   introspection** (RFC 7662) on each call, or a deny-list. Most systems accept a short window (here 15 minutes).
   </details>

3. **What is a security stamp, and why put it in a session cookie?**
   <details><summary>Answer</summary>

   A value that changes whenever the user's credentials change (ASP.NET Identity calls it `SecurityStamp`). The session
   cookie carries the stamp it was issued with; on each use the server compares it with the current one. A mismatch
   means "issued before the change", so the session is treated as signed out. It turns "log out everywhere" into one
   cheap comparison instead of a session table.
   </details>

4. **Why ask for the current password when the user already has a valid session?**
   <details><summary>Answer</summary>

   A session proves "this browser signed in once", not "the account owner is here now". A stolen or unattended session
   could otherwise lock the owner out by changing the password. **Re-authentication** for sensitive actions (OWASP
   Authentication Cheat Sheet) limits what a hijacked session can do. Wrong attempts should count toward lockout, which
   HiveSpace added in FEAT-005.
   </details>

5. **Why must the hash change, the revocation and the event be in one transaction?**
   <details><summary>Answer</summary>

   Without it, a crash between steps leaves a broken state: a new password with live old sessions (the attacker keeps
   access), or revoked sessions with the old password, or a change with no email. One transaction makes it all or
   nothing; the **transactional outbox** lets the event join that transaction instead of being a second write to the
   broker.
   </details>

6. **Is `PUT /v1/me/password` idempotent?**
   <details><summary>Answer</summary>

   Not in practice. HTTP says PUT should be idempotent (RFC 9110 §9.2.2), but the request contains the current
   password, which the first call changes, so a repeat fails with `current_password_incorrect`. The resource ends in the
   same state, which is the part that matters for safety, but the client must not retry blindly. The project still uses
   PUT because its rule is "updates are PUT" and the credential is replaced as a whole.
   </details>

### Applied (about this project)

1. **How does HiveSpace revoke the other sessions but keep the current one?**
   <details><summary>Answer</summary>

   Each sign-in creates an OpenIddict **authorization**, and every token of that sign-in carries its id as `oi_au_id`.
   The endpoint reads `oi_au_id` from the bearer token, and `OpenIddictSessionRevoker` sets every other `valid`
   authorization of the user, and its `valid`/`inactive` tokens, to `revoked`
   ([OpenIddictSessionRevoker.cs:14](../../../services/identity/src/Identity.Infrastructure/Persistence/OpenIddictSessionRevoker.cs#L14)).
   The storefront and seller centre are separate clients, so one browser signed in to both has two authorizations, and
   the other one is revoked too.
   </details>

2. **NFR-SEC-015 says every refresh token issued before the change is rejected, including the current one. How do you
   keep the user signed in then?**
   <details><summary>Answer</summary>

   Rotation, not exemption (D-3). The current authorization is kept, and right after the 204 the SPA calls
   `POST /bff/session/refresh`. That redeems the pre-change refresh token for a new one; with zero reuse leeway the old
   one can never be used again, and a replay makes OpenIddict revoke the chain. AC-3 tests exactly this replay. The
   residual risk (the forced refresh is lost) is limited because the old token sits only in this session's own
   encrypted cookie.
   </details>

3. **Why did you write to OpenIddict's tables directly instead of calling its manager?**
   <details><summary>Answer</summary>

   `IOpenIddictAuthorizationManager.TryRevokeAsync` saves on each call, in its own unit of work. A crash in the middle
   could leave a new password with some sessions still alive. Loading the OpenIddict EF entities through the shared
   `IdentityDbContext` and setting `Status` makes them tracked changes that commit in the same `SaveChangesAsync` as the
   credential and the outbox row (D-2). The cost is coupling to OpenIddict's entity shapes.
   </details>

4. **What would go wrong without `pwd_at`?**
   <details><summary>Answer</summary>

   Browser B's refresh would fail and the gateway would send it to `/connect/authorize`. There, its 7-day `hs.idp`
   cookie is still a valid Identity session, so OpenIddict would issue new tokens silently, and the revocation would be
   undone within seconds. With the stamp, `PasswordStampMatchesAsync` sees the old value, clears the cookie and
   redirects to `/signin` ([ConnectEndpoints.cs:68](../../../services/identity/src/Identity.Api/Oidc/ConnectEndpoints.cs#L68)).
   AC-7 tests both cookies.
   </details>

5. **How is the security email made reliable and sent only once?**
   <details><summary>Answer</summary>

   Identity writes `PasswordChanged` to the outbox in the same transaction as the change; `OutboxRelay` publishes it
   later, so a broker outage delays but never loses it. Notification records the inbox entry and an `email_records` row
   unique on `(event_id, template)` in one transaction and sends after commit, so a redelivery finds the row and sends
   nothing. The event carries name, email, language and time, but no password, hash or token, and the email has no link.
   </details>

6. **How do you know no password ends up in the logs?**
   <details><summary>Answer</summary>

   The body is bound to a typed record and never logged, and an integration test captures logs at Trace level during
   successful and failed changes and searches them for the four secrets used (AC-10). The OpenAPI schema marks both
   fields `format: password`.
   </details>

### Deep-dive and follow-ups

1. **B is still able to call APIs for up to 15 minutes. How would you close that window?**
   <details><summary>Answer</summary>

   Options, cheapest first: shorten the access-token lifetime (more refresh traffic); have the gateway **introspect** or
   look up a per-user "revoked after" timestamp on each call (one cache read per request); push a revocation event to
   the gateway that drops cached sessions; or use reference (opaque) tokens checked on every call. Each trades latency
   or load for a smaller window. HiveSpace accepts 15 minutes because the gateway refreshes on demand and the attacker
   loses the long-lived token.
   </details>

2. **Why a timestamp as the stamp, and not a random value or a counter?**
   <details><summary>Answer</summary>

   `credentials.updated_at` already existed, so no migration was needed, and it changes exactly when the password does.
   Its weakness is precision and clock behaviour: two changes in the same millisecond would share a stamp (not a real
   risk for a human action), and the value must survive a database round trip (hence milliseconds). A random GUID
   (ASP.NET Identity's `SecurityStamp`) avoids both, at the cost of a new column. A counter works too.
   </details>

3. **Your forced refresh request is lost after the 204. What exactly is exposed?**
   <details><summary>Answer</summary>

   Session A's pre-change refresh token stays redeemable until the gateway's next refresh of A, which then rotates it.
   It is stored only inside A's own encrypted `hs.bff.stf` cookie, so whoever could use it already controls session A.
   No third party gains anything, which is why D-3 accepted this instead of a forced re-login.
   </details>

4. **The current session's token has no `oi_au_id`. What happens?**
   <details><summary>Answer</summary>

   `keep` is null, so `a.Id != null` is true for every row and every authorization is revoked, including the current
   one. The current session then signs out at its next refresh. That is the fail-safe direction: it can sign the user
   out unexpectedly, but never leaves an attacker's session alive.
   </details>

5. **A wrong current password and a parallel wrong sign-in race on the lockout counter. What does the code do?**
   <details><summary>Answer</summary>

   Since FEAT-005, both update the same lockout row, which has an optimistic concurrency token. The loser gets a
   `ConcurrencyConflictException`, and `HandleAsync` reruns the whole decision on fresh reads, up to 3 attempts
   ([ChangeMyPasswordHandler.cs:35](../../../services/identity/src/Identity.Application/Features/Password/ChangeMyPasswordHandler.cs#L35)).
   Rerunning everything, not just the save, matters: the second read may find the account now locked.
   </details>

## 7. Try it yourself

1. Sign in to the storefront and the seller centre in the same browser, change the password on the storefront, then
   query `"OpenIddictAuthorizations"` for your user id: predict which row is `valid` and which is `revoked` before you
   look.
2. Copy the `hs.idp` cookie before a change and replay it to `/connect/authorize` afterwards (curl with `-b`). Predict the
   redirect target, then compare with AC-7 in
   [ChangePasswordOidcTests.cs](../../../services/identity/tests/Identity.IntegrationTests/ChangePasswordOidcTests.cs).
3. Comment out the `token.Status = Revoked` loop in `OpenIddictSessionRevoker` and run the Identity integration tests:
   which ones turn red, and why does the authorization status alone not catch it?
4. Read the Gherkin [change-password.feature](../../../contracts/features/identity/change-password.feature) and find the
   scenario that sends a bad current password and a bad new one together.

## 8. References

- [RFC 6749 §10.4](https://www.rfc-editor.org/rfc/rfc6749#section-10.4) and
  [RFC 9700 §4.14](https://www.rfc-editor.org/rfc/rfc9700#section-4.14) — refresh-token protection, rotation and reuse
  detection.
- [RFC 7009](https://www.rfc-editor.org/rfc/rfc7009) — OAuth token revocation; [RFC 7662](https://www.rfc-editor.org/rfc/rfc7662)
  — introspection, the usual answer to "revoke an access token now".
- [OWASP Authentication Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html) —
  re-authentication for sensitive features and password change.
- [OWASP Session Management Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Session_Management_Cheat_Sheet.html)
  — invalidating sessions after a password change.
- [OWASP Password Storage Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html) —
  Argon2id parameters.
- [OpenIddict documentation](https://documentation.openiddict.com/) — authorizations, token entries and their statuses.
