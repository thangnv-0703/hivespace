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

## Concepts

| Concept | Note | Used in | Status | Last quizzed | Missed questions |
| :-- | :-- | :-- | :-- | :-- | :-- |
| OAuth 2.0 | [oauth2](concepts/oauth2.md) | FEAT-001 | new | | |
| OpenID Connect | [oidc](concepts/oidc.md) | FEAT-001 | new | | |
| PKCE | [pkce](concepts/pkce.md) | FEAT-001 | new | | |
| BFF pattern | [bff-pattern](concepts/bff-pattern.md) | FEAT-001, FEAT-002 | new | | |
| JWT, JWS, JWKS | [jwt](concepts/jwt.md) | FEAT-001, FEAT-002 | new | | |
| Refresh token rotation | [refresh-token-rotation](concepts/refresh-token-rotation.md) | FEAT-001, FEAT-002 | new | | |
| Single sign-on | `concepts/sso.md` | FEAT-001 | planned | | |
| Cookie security | `concepts/cookie-security.md` | FEAT-001 | planned | | |
| Password hashing | `concepts/password-hashing.md` | FEAT-001 | planned | | |
| CSRF | `concepts/csrf.md` | FEAT-001, FEAT-002 | planned | | |
| Auth attack defences (open redirect, enumeration) | `concepts/auth-attack-defences.md` | FEAT-001 | planned | | |
| Transactional outbox | [outbox-pattern](concepts/outbox-pattern.md) | FEAT-001, FEAT-002 | new | | |
| Idempotent consumer (inbox) | [idempotent-consumer](concepts/idempotent-consumer.md) | FEAT-001, FEAT-002 | new | | |
| Secure random tokens | `concepts/secure-random-tokens.md` | FEAT-001 | planned | | |
| Object-level authorization (IDOR) | [object-level-authorization](concepts/object-level-authorization.md) | FEAT-002 | new | | |
| PUT vs PATCH, idempotency | `concepts/put-vs-patch.md` | FEAT-002 | planned | | |
| Mass assignment | [mass-assignment](concepts/mass-assignment.md) | FEAT-002 | new | | |
| Value objects and validation | `concepts/value-objects.md` | FEAT-002 | planned | | |
| Time zones | `concepts/time-zones.md` | FEAT-002 | planned | | |
| Event-carried state transfer | `concepts/event-carried-state-transfer.md` | FEAT-002 | planned | | |
| Data minimisation | `concepts/data-minimisation.md` | FEAT-002 | planned | | |
| Internationalisation (i18n) | `concepts/i18n.md` | FEAT-002 | planned | | |
| Optimistic UI | `concepts/optimistic-ui.md` | FEAT-002 | planned | | |
| Single-flight concurrency | [single-flight](concepts/single-flight.md) | FEAT-001, FEAT-002 | new | | |
| Contract-first API | `concepts/contract-first-api.md` | FEAT-002 | planned | | |
| Database migrations | `concepts/database-migrations.md` | FEAT-002 | planned | | |
