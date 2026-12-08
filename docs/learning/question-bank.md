# Interview question bank

All questions from the feature and concept notes, grouped by concept. Each
links back to where the full answer lives. Maintained by `/learn`.

Level: **F** fundamentals · **A** applied to HiveSpace · **D** deep-dive / follow-up.

## OAuth 2.0 and OpenID Connect

- **F** What is the difference between OAuth 2.0 and OpenID Connect? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)
- **F** Walk me through the authorization code flow with PKCE. — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)
- **A** The gateway is a confidential client with a secret. Why use PKCE as well? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)
- **D** How would this design change if a mobile app needed to sign in? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#deep-dive-and-follow-ups)
- **F** What are the four OAuth roles? Map them to a real system. — [oauth2 §9](concepts/oauth2.md#interview-questions)
- **F** Why does the authorization code flow use a code instead of returning the token directly? — [oauth2 §9](concepts/oauth2.md#interview-questions)
- **F** When would you use the client credentials grant? — [oauth2 §9](concepts/oauth2.md#interview-questions)
- **F** Why are the implicit and password grants deprecated? — [oauth2 §9](concepts/oauth2.md#interview-questions)
- **F** What is the `state` parameter for? — [oauth2 §9](concepts/oauth2.md#interview-questions)
- **A** HiveSpace is first-party only. Why use OAuth at all instead of a simple session cookie? — [oauth2 §9](concepts/oauth2.md#interview-questions)
- **F** What does an ID token contain, and how must a client validate it? — [oidc §9](concepts/oidc.md#interview-questions)
- **F** ID token vs access token: which goes where? — [oidc §9](concepts/oidc.md#interview-questions)
- **F** Why identify users by `sub` and not by email? — [oidc §9](concepts/oidc.md#interview-questions)
- **F** What is the `nonce` for, and how is it different from `state`? — [oidc §9](concepts/oidc.md#interview-questions)
- **A** How does logout work in OIDC, and what did HiveSpace implement? — [oidc §9](concepts/oidc.md#interview-questions)
- **D** What is `max_age` and when would you use it? — [oidc §9](concepts/oidc.md#interview-questions)
- **F** What is the difference between "Sign in with Google" built on OAuth 2.0 and on OpenID Connect? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#fundamentals)
- **F** What do `state`, `nonce` and PKCE each protect against? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#fundamentals)
- **F** Which ID-token checks are mandatory for a relying party? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#fundamentals)
- **A** Why did you split the Google flow into a callback and a `complete` endpoint? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#applied-about-this-project)
- **A** How do you test an OIDC integration without Google? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#applied-about-this-project)
- **D** Why not just use the `Google` authentication package? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#deep-dive-and-follow-ups)
- **D** Google rotates its signing keys. What happens? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#deep-dive-and-follow-ups)
- **F** What do `auth_time`, `amr` and `max_age` mean in OIDC? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#fundamentals)
- **D** Could a refresh make an old session look recent and bypass the re-auth check? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#deep-dive-and-follow-ups)
- **A** What does the session look like after a code sign-in, and why `amr=otp`? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#applied-about-this-project)
- **F** Why is "OAuth login" with the user-info endpoint insecure? — [federated-login](concepts/federated-login.md#interview-questions)
- **F** Which ID-token checks must a relying party do? — [federated-login](concepts/federated-login.md#interview-questions)
- **F** Why do you need `state`, `nonce` and PKCE together? — [federated-login](concepts/federated-login.md#interview-questions)
- **A** How do you keep the app working when the IdP is down? — [federated-login](concepts/federated-login.md#interview-questions)
- **A** How do you test federated login without the real IdP? — [federated-login](concepts/federated-login.md#interview-questions)

## PKCE

- **F** What attack does PKCE prevent, and how? — [pkce §9](concepts/pkce.md#interview-questions)
- **F** Why is the challenge a hash and not the verifier itself? — [pkce §9](concepts/pkce.md#interview-questions)
- **A** Does a confidential client need PKCE? — [pkce §9](concepts/pkce.md#interview-questions)
- **D** Where does the client keep the verifier between the redirect and the callback? — [pkce §9](concepts/pkce.md#interview-questions)
- **D** Does PKCE make it safe to store tokens in the browser? — [pkce §9](concepts/pkce.md#interview-questions)

## Refresh tokens, sessions and logout

- **F** Why are access tokens short-lived and refresh tokens long-lived? What is refresh token rotation? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)
- **A** What happens when a user clicks "Sign out"? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)
- **D** Sign-out leaves the access token valid for 15 minutes. Is that acceptable? How would you fix it? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#deep-dive-and-follow-ups)
- **D** Two browser tabs refresh at the same moment with rotating refresh tokens. What breaks? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#deep-dive-and-follow-ups)
- **F** Why have both access tokens and refresh tokens? Why not one long-lived access token? — [refresh-token-rotation §9](concepts/refresh-token-rotation.md#interview-questions)
- **F** What is refresh token rotation and how does reuse detection work? — [refresh-token-rotation §9](concepts/refresh-token-rotation.md#interview-questions)
- **A** Rotation with zero leeway: what goes wrong in a real browser app, and how did you solve it? — [refresh-token-rotation §9](concepts/refresh-token-rotation.md#interview-questions)
- **A** Absolute or sliding session lifetime? Which did HiveSpace choose and why? — [refresh-token-rotation §9](concepts/refresh-token-rotation.md#interview-questions)
- **D** The user changes their password. What should happen to existing refresh tokens? — [refresh-token-rotation §9](concepts/refresh-token-rotation.md#interview-questions)
- **F** Why do JWT claims go stale, and what are the options? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#fundamentals)
- **A** The user changes their name. Why doesn't the header update immediately, and how did you fix it? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#applied-about-this-project)
- **D** The forced refresh fails (Identity down). What does the user see, and is that right? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#deep-dive-and-follow-ups)
- **D** A role is removed from a user. Is "force refresh" enough? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#deep-dive-and-follow-ups)
- **A** When would you refresh tokens before they expire, on purpose? — [refresh-token-rotation §9](concepts/refresh-token-rotation.md#interview-questions)
- **F** After a password change, why is it not enough to only update the hash? — [FEAT-003 §6](features/FEAT-003-change-password.md#fundamentals)
- **F** What is the difference between revoking a refresh token and revoking an access token? — [FEAT-003 §6](features/FEAT-003-change-password.md#fundamentals)
- **F** What is a security stamp, and why put it in a session cookie? — [FEAT-003 §6](features/FEAT-003-change-password.md#fundamentals)
- **A** How does HiveSpace revoke the other sessions but keep the current one? — [FEAT-003 §6](features/FEAT-003-change-password.md#applied-about-this-project)
- **A** NFR-SEC-015 rejects every pre-change refresh token, including the current one. How do you keep the user signed in? — [FEAT-003 §6](features/FEAT-003-change-password.md#applied-about-this-project)
- **A** Why did you write to OpenIddict's tables directly instead of calling its manager? — [FEAT-003 §6](features/FEAT-003-change-password.md#applied-about-this-project)
- **A** What would go wrong without `pwd_at`? — [FEAT-003 §6](features/FEAT-003-change-password.md#applied-about-this-project)
- **D** B can still call APIs for up to 15 minutes. How would you close that window? — [FEAT-003 §6](features/FEAT-003-change-password.md#deep-dive-and-follow-ups)
- **D** Why a timestamp as the stamp, and not a random value or a counter? — [FEAT-003 §6](features/FEAT-003-change-password.md#deep-dive-and-follow-ups)
- **D** Your forced refresh request is lost after the 204. What exactly is exposed? — [FEAT-003 §6](features/FEAT-003-change-password.md#deep-dive-and-follow-ups)
- **D** The current session's token has no `oi_au_id`. What happens? — [FEAT-003 §6](features/FEAT-003-change-password.md#deep-dive-and-follow-ups)
- **F** A user changes their password. List everything that must happen to end an attacker's existing session. — [session-revocation](concepts/session-revocation.md#interview-questions)
- **F** Why are JWT access tokens hard to revoke, and what are the options? — [session-revocation](concepts/session-revocation.md#interview-questions)
- **F** What is a security stamp and how does ASP.NET Core Identity use it? — [session-revocation](concepts/session-revocation.md#interview-questions)
- **A** Why revoke by OpenIddict authorization rather than by token? — [session-revocation](concepts/session-revocation.md#interview-questions)
- **D** How would you add "sign out of all other devices" as a button? — [session-revocation](concepts/session-revocation.md#interview-questions)

## BFF pattern and token storage

- **A** Where are the tokens stored in HiveSpace, and why not in localStorage? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)
- **A** How does a downstream service know who the user is, and why can't a client fake it? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)
- **F** What is the BFF pattern and why use it for an SPA? — [bff-pattern §9](concepts/bff-pattern.md#interview-questions)
- **A** The BFF uses cookies again. Doesn't that reintroduce CSRF? How do you handle it? — [bff-pattern §9](concepts/bff-pattern.md#interview-questions)
- **D** Does a BFF protect you from XSS? — [bff-pattern §9](concepts/bff-pattern.md#interview-questions)
- **D** What breaks when you scale the BFF to several instances? — [bff-pattern §9](concepts/bff-pattern.md#interview-questions)
- **A** Why does `/bff/user` return 200 with `isAuthenticated:false` instead of 401? — [bff-pattern §9](concepts/bff-pattern.md#interview-questions)
- **A** Why did HiveSpace put tokens in the cookie instead of a Redis session store? — [bff-pattern §9](concepts/bff-pattern.md#interview-questions)

## JWT and key management

- **F** What is a JWT and how do you validate one? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)
- **D** Your signing key leaks. What do you do, and how do clients cope with key rotation? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#deep-dive-and-follow-ups)
- **F** Is a JWT encrypted? What can an attacker do with one they intercepted? — [jwt §9](concepts/jwt.md#interview-questions)
- **F** Explain the `alg: none` and RS256/HS256 confusion attacks. — [jwt §9](concepts/jwt.md#interview-questions)
- **D** How does a resource server get the issuer's keys, and how do you rotate signing keys without downtime? — [jwt §9](concepts/jwt.md#interview-questions)
- **A** Why ES256 rather than HS256 in HiveSpace? — [jwt §9](concepts/jwt.md#interview-questions)
- **D** JWTs can't be revoked. How do you deal with that? — [jwt §9](concepts/jwt.md#interview-questions)
- **F** What do you check, in what order, when validating a JWT? — [jwt §9](concepts/jwt.md#interview-questions)
- **A** Why does Identity validate the token when the gateway already did? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#applied-about-this-project)
- **A** Your token carries the user's name. They change it. What happens, and what are your options? — [jwt §9](concepts/jwt.md#interview-questions)

## Password hashing and auth attack defences

- **F** How should passwords be stored? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)
- **A** How do you stop attackers from finding out which emails are registered? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)
- **F** Why ask for the current password when the user already has a valid session? — [FEAT-003 §6](features/FEAT-003-change-password.md#fundamentals)
- **A** How do you know no password ends up in the logs? — [FEAT-003 §6](features/FEAT-003-change-password.md#applied-about-this-project)
- **F** What is an open redirect and how is `returnUrl` handled safely? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#fundamentals)
- **D** What if the attacker controls the `returnUrl` on the Google flow? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#deep-dive-and-follow-ups)

## CSRF

- **F** What is CSRF and how do you prevent it in a cookie-based app? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)

## Outbox, inbox and reliable events

- **A** Registration has to send an email from another service. How do you avoid losing or duplicating it? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)
- **D** Why put the plain verification token in an event? Isn't that leaking a secret? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#deep-dive-and-follow-ups)
- **F** What is the transactional outbox, and what problem does it solve? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#fundamentals)
- **A** How does a language change reach emails sent by another service? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#applied-about-this-project)
- **A** What exactly is in the `UserProfileChanged` event, and why not more? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#applied-about-this-project)
- **D** Outbox gives at-least-once. What if the consumer receives events out of order? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#deep-dive-and-follow-ups)
- **F** What is the dual-write problem? — [outbox-pattern](concepts/outbox-pattern.md#interview-questions)
- **F** How does the transactional outbox solve it, and what does it cost? — [outbox-pattern](concepts/outbox-pattern.md#interview-questions)
- **D** Polling vs CDC (log tailing) for the outbox? — [outbox-pattern](concepts/outbox-pattern.md#interview-questions)
- **A** Where exactly can HiveSpace's relay create a duplicate? — [outbox-pattern](concepts/outbox-pattern.md#interview-questions)
- **D** How do you test that the event really commits atomically with the data? — [outbox-pattern](concepts/outbox-pattern.md#interview-questions)
- **F** Why do consumers need to be idempotent? — [idempotent-consumer](concepts/idempotent-consumer.md#interview-questions)
- **F** How does an inbox table make a consumer idempotent, and why must it be in the same transaction? — [idempotent-consumer](concepts/idempotent-consumer.md#interview-questions)
- **D** Two copies of the same event hit two pods at the same millisecond. What happens? — [idempotent-consumer](concepts/idempotent-consumer.md#interview-questions)
- **F** How do you handle side effects like sending an email that can't be rolled back? — [idempotent-consumer](concepts/idempotent-consumer.md#interview-questions)
- **A** What bug did you have with the inbox, and what did it teach you? — [idempotent-consumer](concepts/idempotent-consumer.md#interview-questions)
- **F** Why must the hash change, the revocation and the event be in one transaction? — [FEAT-003 §6](features/FEAT-003-change-password.md#fundamentals)
- **A** How is the security email made reliable and sent only once? — [FEAT-003 §6](features/FEAT-003-change-password.md#applied-about-this-project)
- **F** Why send the code through an outbox instead of calling the email service directly? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#fundamentals)

## API authorization (IDOR, mass assignment)

- **F** What is IDOR, and how do you prevent it? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#fundamentals)
- **F** What is mass assignment (over-posting)? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#fundamentals)
- **A** How does Identity know which user's profile to return, and why can't a client fake it? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#applied-about-this-project)
- **F** What is BOLA/IDOR and why is it #1 in the OWASP API Top 10? — [object-level-authorization](concepts/object-level-authorization.md#interview-questions)
- **F** How do you design an API so IDOR is impossible for user-owned data? — [object-level-authorization](concepts/object-level-authorization.md#interview-questions)
- **A** Your gateway already authenticates users and sets `X-User-Id`. Why not just trust that in the services? — [object-level-authorization](concepts/object-level-authorization.md#interview-questions)
- **F** 403 or 404 when a user asks for someone else's order? — [object-level-authorization](concepts/object-level-authorization.md#interview-questions)
- **F** Are UUIDs enough to stop enumeration? — [object-level-authorization](concepts/object-level-authorization.md#interview-questions)
- **F** What is mass assignment, and how do you prevent it? — [mass-assignment](concepts/mass-assignment.md#interview-questions)
- **F** Ignore or reject unknown fields? — [mass-assignment](concepts/mass-assignment.md#interview-questions)
- **A** How does HiveSpace stop a user from changing their email through the profile API? — [mass-assignment](concepts/mass-assignment.md#interview-questions)
- **F** Mass assignment vs IDOR? — [mass-assignment](concepts/mass-assignment.md#interview-questions)

## REST API design and validation

- **F** PUT vs PATCH: what's the difference, and which is idempotent? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#fundamentals)
- **A** What does the profile PUT return when several fields are wrong? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#applied-about-this-project)
- **F** Is `PUT /v1/me/password` idempotent? — [FEAT-003 §6](features/FEAT-003-change-password.md#fundamentals)
- **A** How does the 429 carry `Retry-After` when the endpoint throws? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#applied-about-this-project)
- **D** Why keep the challenge id out of the URL? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#deep-dive-and-follow-ups)

## Time zones

- **F** Why validate "date of birth not in the future" in a specific time zone? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#fundamentals)

## Concurrency

- **D** Your single-flight uses `ConcurrentDictionary.GetOrAdd`. What's the catch? — [FEAT-002 §6](features/FEAT-002-profile-and-language.md#deep-dive-and-follow-ups)
- **F** What is single-flight, and when do you need it? — [single-flight](concepts/single-flight.md#interview-questions)
- **F** What's wrong with `ConcurrentDictionary.GetOrAdd(key, _ => StartWorkAsync())`? — [single-flight](concepts/single-flight.md#interview-questions)
- **A** Why keep completed entries for 30 seconds instead of removing them right away? — [single-flight](concepts/single-flight.md#interview-questions)
- **D** How would you make the refresh coalescing work across three gateway replicas? — [single-flight](concepts/single-flight.md#interview-questions)
- **D** A wrong current password and a parallel wrong sign-in race on the lockout counter. What does the code do? — [FEAT-003 §6](features/FEAT-003-change-password.md#deep-dive-and-follow-ups)
- **A** How are two simultaneous first sign-ins handled? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#applied-about-this-project)
- **A** Ten wrong passwords arrive in parallel for one account. What happens? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#applied-about-this-project)
- **D** Why not hold a database row lock while you verify the password, instead of optimistic concurrency? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#deep-dive-and-follow-ups)
- **A** A wrong code must count on the challenge and on the account. How do you keep them consistent? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#applied-about-this-project)

## Federated login and account linking

- **F** Why match federated users by `sub` and not by email? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#fundamentals)
- **F** What is pre-account hijacking? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#fundamentals)
- **A** Someone registered `victim@gmail.com` with a password; the real owner then signs in with Google. Walk me through it. — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#applied-about-this-project)
- **A** How does Google being down not break sign-in? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#applied-about-this-project)
- **A** What does HiveSpace store from Google? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#applied-about-this-project)
- **D** Is `email_verified: true` from Google enough to auto-link? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#deep-dive-and-follow-ups)
- **D** How would you add "unlink Google" safely? — [FEAT-004 §6](features/FEAT-004-google-sign-in.md#deep-dive-and-follow-ups)
- **A** What is pre-account hijacking, and how does your Google sign-in defend against it? — [account-linking](concepts/account-linking.md#interview-questions)
- **F** Why link by `(provider, sub)` and only use the email for the first link? — [account-linking](concepts/account-linking.md#interview-questions)
- **D** When would you not auto-link? — [account-linking](concepts/account-linking.md#interview-questions)
- **A** Two first Google sign-ins for the same new user arrive together. What happens? — [account-linking](concepts/account-linking.md#interview-questions)
- **A** A user created by Google wants a password. What do you require? — [account-linking](concepts/account-linking.md#interview-questions)

## Lockout, rate limiting and audit

- **F** What is the difference between account lockout and rate limiting? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#fundamentals)
- **F** What is the risk of account lockout, and how do you reduce it? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#fundamentals)
- **F** Fixed window, sliding window, token bucket: what is the difference? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#fundamentals)
- **F** Why is `X-Forwarded-For` dangerous to trust? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#fundamentals)
- **F** What should an audit log record, and what should it not? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#fundamentals)
- **A** Why is the lockout in its own table and not a column on `credentials`? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#applied-about-this-project)
- **A** How does setting a first password prove the user is really there? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#applied-about-this-project)
- **A** How does the gateway find the client's IP in Azure but not get fooled locally? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#applied-about-this-project)
- **A** Why does a locked account get 423 instead of the usual 401? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#applied-about-this-project)
- **A** What does the audit log store, and why not the IP? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#applied-about-this-project)
- **D** Your limiter is in memory. How would you run two gateway replicas? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#deep-dive-and-follow-ups)
- **D** An attacker sprays one common password across 10,000 accounts from a botnet. What stops them? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#deep-dive-and-follow-ups)
- **D** Does the lockout leak whether an email is registered? — [FEAT-005 §6](features/FEAT-005-account-hardening.md#deep-dive-and-follow-ups)
- **D** Design a rate limiter for a login endpoint. — [rate-limiting](concepts/rate-limiting.md#interview-questions)
- **F** Fixed window vs sliding window vs token bucket? — [rate-limiting](concepts/rate-limiting.md#interview-questions)
- **F** How do you rate-limit correctly behind a load balancer? — [rate-limiting](concepts/rate-limiting.md#interview-questions)
- **D** Your in-memory limiter works on one instance. What changes with three? — [rate-limiting](concepts/rate-limiting.md#interview-questions)
- **A** Why does HiveSpace have both a per-IP gateway limit and a per-address rule in Identity for sign-in codes? — [rate-limiting](concepts/rate-limiting.md#interview-questions)
- **F** What is the difference between account lockout and rate limiting? — [account-lockout](concepts/account-lockout.md#interview-questions)
- **F** How do you prevent lockout from becoming a denial-of-service tool? — [account-lockout](concepts/account-lockout.md#interview-questions)
- **A** Ten wrong passwords arrive in parallel. How do you count them all? — [account-lockout](concepts/account-lockout.md#interview-questions)
- **D** Why not hold a row lock across the password check? — [account-lockout](concepts/account-lockout.md#interview-questions)
- **F** Does NIST recommend account lockout? — [account-lockout](concepts/account-lockout.md#interview-questions)

## One-time codes and user enumeration

- **F** "Enter your email and we'll send a code": how do you avoid revealing who has an account? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#fundamentals)
- **F** Why hash a 6-digit code at all, and why is SHA-256 acceptable here when it is not for passwords? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#fundamentals)
- **F** What is a constant-time comparison, and why use it? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#fundamentals)
- **F** Why must one-time codes come from a CSPRNG? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#fundamentals)
- **F** What limits do you put on an OTP flow, and why each? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#fundamentals)
- **A** How does HiveSpace make the answers identical for unknown and real addresses? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#applied-about-this-project)
- **A** How does the 60-second rule work for an email that has no account? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#applied-about-this-project)
- **A** Why does a locked account still receive a code? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#applied-about-this-project)
- **D** How likely is an attacker to guess a code for one account? Work it out. — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#deep-dive-and-follow-ups)
- **D** Your request handler does slightly different work for unknown addresses. Is there a timing leak? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#deep-dive-and-follow-ups)
- **D** Why not make the code longer, or alphanumeric? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#deep-dive-and-follow-ups)
- **D** An attacker controls the victim's mailbox. What does this feature give them? — [FEAT-006 §6](features/FEAT-006-email-code-sign-in.md#deep-dive-and-follow-ups)
- **D** Design an "email me a sign-in code" feature. — [one-time-codes](concepts/one-time-codes.md#interview-questions)
- **F** Why is SHA-256 acceptable for codes when it is not for passwords? — [one-time-codes](concepts/one-time-codes.md#interview-questions)
- **D** How likely is a guesser to succeed? — [one-time-codes](concepts/one-time-codes.md#interview-questions)
- **F** What is constant-time comparison and do you need it when comparing hashes? — [one-time-codes](concepts/one-time-codes.md#interview-questions)
- **F** Email OTP vs TOTP vs passkeys? — [one-time-codes](concepts/one-time-codes.md#interview-questions)
- **F** How do you stop attackers from finding out which emails are registered? — [user-enumeration](concepts/user-enumeration.md#interview-questions)
- **F** Your sign-in returns the same message for both cases. Is that enough? — [user-enumeration](concepts/user-enumeration.md#interview-questions)
- **D** Registration must say "email already in use". Doesn't that defeat everything else? — [user-enumeration](concepts/user-enumeration.md#interview-questions)
- **A** How does HiveSpace keep an emailed-code flow from leaking existence across several steps? — [user-enumeration](concepts/user-enumeration.md#interview-questions)
- **D** Is enumeration really a vulnerability, or just information? — [user-enumeration](concepts/user-enumeration.md#interview-questions)
