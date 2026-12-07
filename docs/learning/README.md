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

## Concepts

| Concept | Note | Used in | Status | Last quizzed | Missed questions |
| :-- | :-- | :-- | :-- | :-- | :-- |
| OAuth 2.0 | [oauth2](concepts/oauth2.md) | FEAT-001 | new | | |
| OpenID Connect | [oidc](concepts/oidc.md) | FEAT-001 | new | | |
| PKCE | [pkce](concepts/pkce.md) | FEAT-001 | new | | |
| BFF pattern | [bff-pattern](concepts/bff-pattern.md) | FEAT-001 | new | | |
| JWT, JWS, JWKS | [jwt](concepts/jwt.md) | FEAT-001 | new | | |
| Refresh token rotation | [refresh-token-rotation](concepts/refresh-token-rotation.md) | FEAT-001 | new | | |
| Single sign-on | `concepts/sso.md` | FEAT-001 | planned | | |
| Cookie security | `concepts/cookie-security.md` | FEAT-001 | planned | | |
| Password hashing | `concepts/password-hashing.md` | FEAT-001 | planned | | |
| CSRF | `concepts/csrf.md` | FEAT-001 | planned | | |
| Auth attack defences (open redirect, enumeration) | `concepts/auth-attack-defences.md` | FEAT-001 | planned | | |
| Transactional outbox | `concepts/outbox-pattern.md` | FEAT-001 | planned | | |
| Idempotent consumer (inbox) | `concepts/idempotent-consumer.md` | FEAT-001 | planned | | |
| Secure random tokens | `concepts/secure-random-tokens.md` | FEAT-001 | planned | | |
