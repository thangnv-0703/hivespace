# HiveSpace learning notes

What each feature taught, written for interview preparation. Generated and
kept up to date by `/learn FEAT-NNN` (see `.claude/skills/learn/`).

- `features/` — one wrap-up per feature: pitch, concepts, how HiveSpace does
  it, decisions, gotchas, interview questions.
- `concepts/` — one shared note per concept (OAuth 2.0, OIDC, outbox...),
  linked from every feature that uses it.
- [question-bank.md](question-bank.md) — every interview question, by concept.

Concept status: `planned` (linked, no note yet) → `new` (note written) →
`read` → `quizzed` → `confident`.

## Features

| Feature | Learning file | Concepts | Written |
| :-- | :-- | :-- | :-- |
| FEAT-001 Register, verify email, sign in and sign out | [FEAT-001](features/FEAT-001-register-and-sign-in.md) | OAuth 2.0, OIDC, PKCE, BFF, JWT, refresh rotation, SSO, cookies, password hashing, CSRF, auth attack defences, outbox, idempotent consumer, secure random tokens | 2026-12-07 |
| FEAT-002 Profile and preferred language | [FEAT-002](features/FEAT-002-profile-and-language.md) | JWT validation at the service, object-level authorization, stale claims and forced refresh, PUT vs PATCH, mass assignment, value objects, time zones, outbox, event-carried state transfer, idempotent consumer, data minimisation, i18n, optimistic UI, single-flight, contract-first API, migrations | 2026-12-08 |
| FEAT-003 Change password | [FEAT-003](features/FEAT-003-change-password.md) | session revocation, password stamp, refresh rotation, SSO cookie, password hashing, re-authentication, object-level authorization, PUT sub-resource, outbox, idempotent consumer, time zones | 2026-12-08 |
| FEAT-004 Google sign-in with auto-link | [FEAT-004](features/FEAT-004-google-sign-in.md) | OIDC as a relying party, federated login, PKCE/state/nonce, ID-token validation, account linking and pre-account hijacking, session revocation, open redirect, SameSite cookies, graceful degradation, concurrency on unique constraints, outbox, idempotent consumer, fake IdP, data minimisation | 2026-12-08 |
| FEAT-005 Account hardening | [FEAT-005](features/FEAT-005-account-hardening.md) | account lockout, rate limiting, trusted proxies, optimistic concurrency, audit logging, data minimisation, step-up authentication (`auth_time`, `amr`, `max_age`), user enumeration, session revocation, PUT sub-resource | 2026-12-08 |
| FEAT-006 Sign in with an email code | [FEAT-006](features/FEAT-006-email-code-sign-in.md) | one-time codes, secure random, hashing secrets, constant-time compare, user enumeration, rate limiting, account lockout, optimistic concurrency, outbox, idempotent consumer, data minimisation, `amr`, audit logging | 2026-12-08 |
| FEAT-011 Public shop page | [FEAT-011](features/FEAT-011-public-shop-page.md) | data minimisation (column projection), anonymous gateway routes and route precedence, reference data, breaking contract change, migration that fails on purpose, read model, composite index, pagination, canonical ids across services, partial failure, stale responses, URL state, stretched link, XSS-safe text, time zones, i18n | 2026-12-16 |
| FEAT-018 Keyword search, category browse and home | [FEAT-018](features/FEAT-018-keyword-search-category-browse-and-home.md) | full-text search, read model, event-carried state transfer, outbox, idempotent consumer, out-of-order events, database indexing, pagination, concurrency control, gRPC, graceful degradation, performance testing, URL state | 2026-12-08 |

## Concepts

| Concept | Note | Used in | Status | Last quizzed | Missed questions |
| :-- | :-- | :-- | :-- | :-- | :-- |
| OAuth 2.0 | [oauth2](concepts/oauth2.md) | FEAT-001 | new | | |
| OpenID Connect | [oidc](concepts/oidc.md) | FEAT-001, FEAT-004, FEAT-005, FEAT-006 | new | | |
| PKCE | [pkce](concepts/pkce.md) | FEAT-001, FEAT-004 | new | | |
| BFF pattern | [bff-pattern](concepts/bff-pattern.md) | FEAT-001, FEAT-002 | new | | |
| JWT, JWS, JWKS | [jwt](concepts/jwt.md) | FEAT-001, FEAT-002, FEAT-004 | new | | |
| Refresh token rotation | [refresh-token-rotation](concepts/refresh-token-rotation.md) | FEAT-001, FEAT-002, FEAT-003 | new | | |
| Single sign-on | [sso](concepts/sso.md) | FEAT-001, FEAT-003 | new | | |
| Cookie security | [cookie-security](concepts/cookie-security.md) | FEAT-001, FEAT-003, FEAT-004 | new | | |
| Password hashing | [password-hashing](concepts/password-hashing.md) | FEAT-001, FEAT-003, FEAT-006 | new | | |
| CSRF | [csrf](concepts/csrf.md) | FEAT-001, FEAT-002, FEAT-003 | new | | |
| Auth attack defences (open redirect, enumeration) | [auth-attack-defences](concepts/auth-attack-defences.md) | FEAT-001 | new | | |
| Transactional outbox | [outbox-pattern](concepts/outbox-pattern.md) | FEAT-001, FEAT-002, FEAT-003, FEAT-004, FEAT-006, FEAT-018 | new | | |
| Idempotent consumer (inbox) | [idempotent-consumer](concepts/idempotent-consumer.md) | FEAT-001, FEAT-002, FEAT-003, FEAT-004, FEAT-006, FEAT-018 | new | | |
| Secure random tokens | [secure-random-tokens](concepts/secure-random-tokens.md) | FEAT-001, FEAT-006 | new | | |
| Object-level authorization (IDOR) | [object-level-authorization](concepts/object-level-authorization.md) | FEAT-002, FEAT-003 | new | | |
| PUT vs PATCH, idempotency | [put-vs-patch](concepts/put-vs-patch.md) | FEAT-002, FEAT-003, FEAT-005 | new | | |
| Mass assignment | [mass-assignment](concepts/mass-assignment.md) | FEAT-002 | new | | |
| Value objects and validation | [value-objects](concepts/value-objects.md) | FEAT-002 | new | | |
| Time zones | [time-zones](concepts/time-zones.md) | FEAT-002, FEAT-003, FEAT-011 | new | | |
| Event-carried state transfer | [event-carried-state-transfer](concepts/event-carried-state-transfer.md) | FEAT-002, FEAT-018, FEAT-011 | new | | |
| Data minimisation | [data-minimisation](concepts/data-minimisation.md) | FEAT-002, FEAT-004, FEAT-005, FEAT-006, FEAT-011 | new | | |
| Internationalisation (i18n) | [i18n](concepts/i18n.md) | FEAT-002, FEAT-011 | new | | |
| Optimistic UI | [optimistic-ui](concepts/optimistic-ui.md) | FEAT-002 | new | | |
| Single-flight concurrency | [single-flight](concepts/single-flight.md) | FEAT-001, FEAT-002 | new | | |
| Contract-first API | [contract-first-api](concepts/contract-first-api.md) | FEAT-002, FEAT-011 | new | | |
| Database migrations | [database-migrations](concepts/database-migrations.md) | FEAT-002, FEAT-011 | new | | |
| Session revocation | [session-revocation](concepts/session-revocation.md) | FEAT-003, FEAT-004, FEAT-005 | new | | |
| Step-up / re-authentication | [step-up-authentication](concepts/step-up-authentication.md) | FEAT-003, FEAT-005 | new | | |
| Federated login | [federated-login](concepts/federated-login.md) | FEAT-004 | new | | |
| Account linking (pre-account hijacking) | [account-linking](concepts/account-linking.md) | FEAT-004 | new | | |
| Open redirect | [open-redirect](concepts/open-redirect.md) | FEAT-001, FEAT-004 | new | | |
| Graceful degradation | [graceful-degradation](concepts/graceful-degradation.md) | FEAT-004, FEAT-018, FEAT-011 | new | | |
| Concurrency control (optimistic, unique constraints) | [concurrency-control](concepts/concurrency-control.md) | FEAT-004, FEAT-005, FEAT-006, FEAT-018 | new | | |
| Test doubles (fake IdP) | [test-doubles](concepts/test-doubles.md) | FEAT-004 | new | | |
| Account lockout | [account-lockout](concepts/account-lockout.md) | FEAT-005, FEAT-006 | new | | |
| Rate limiting | [rate-limiting](concepts/rate-limiting.md) | FEAT-005, FEAT-006 | new | | |
| Audit logging | [audit-logging](concepts/audit-logging.md) | FEAT-005, FEAT-006 | new | | |
| User enumeration | [user-enumeration](concepts/user-enumeration.md) | FEAT-001, FEAT-004, FEAT-005, FEAT-006 | new | | |
| One-time codes | [one-time-codes](concepts/one-time-codes.md) | FEAT-006 | new | | |
| Full-text search | [full-text-search](concepts/full-text-search.md) | FEAT-018 | new | | |
| Read model (CQRS projection) | `concepts/read-model-projection.md` | FEAT-018, FEAT-011 | planned | | |
| Out-of-order events | [event-ordering](concepts/event-ordering.md) | FEAT-018 | new | | |
| Database indexing | [database-indexing](concepts/database-indexing.md) | FEAT-018, FEAT-011 | new | | |
| Pagination | [pagination](concepts/pagination.md) | FEAT-018, FEAT-011 | new | | |
| gRPC | `concepts/grpc.md` | FEAT-018 | planned | | |
| Performance testing | `concepts/load-testing.md` | FEAT-018 | planned | | |
| URL as UI state | `concepts/url-state.md` | FEAT-018, FEAT-011 | planned | | |
| API gateway routing (public routes, precedence) | [api-gateway-routing](concepts/api-gateway-routing.md) | FEAT-011 | new | | |
| Reference data | `concepts/reference-data.md` | FEAT-011 | planned | | |
| Input validation and canonical identifiers | `concepts/input-validation.md` | FEAT-011 | planned | | |
| Stale responses in the UI | `concepts/stale-responses.md` | FEAT-011 | planned | | |
| Stretched link (accessible cards) | `concepts/stretched-link.md` | FEAT-011 | planned | | |
| XSS and safe text rendering | `concepts/xss.md` | FEAT-011 | planned | | |
