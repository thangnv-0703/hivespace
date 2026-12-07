# Interview question bank

All questions from the feature and concept notes, grouped by concept. Each
links back to where the full answer lives. Maintained by `/learn`.

Level: **F** fundamentals · **A** applied to HiveSpace · **D** deep-dive / follow-up.

## OAuth 2.0 and OpenID Connect

- **F** What is the difference between OAuth 2.0 and OpenID Connect? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)
- **F** Walk me through the authorization code flow with PKCE. — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)
- **A** The gateway is a confidential client with a secret. Why use PKCE as well? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)
- **D** How would this design change if a mobile app needed to sign in? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#deep-dive-and-follow-ups)
- **F** What are the four OAuth roles? Map them to a real system. — [oauth2 §9](concepts/oauth2.md#9-interview-questions)
- **F** Why does the authorization code flow use a code instead of returning the token directly? — [oauth2 §9](concepts/oauth2.md#9-interview-questions)
- **F** When would you use the client credentials grant? — [oauth2 §9](concepts/oauth2.md#9-interview-questions)
- **F** Why are the implicit and password grants deprecated? — [oauth2 §9](concepts/oauth2.md#9-interview-questions)
- **F** What is the `state` parameter for? — [oauth2 §9](concepts/oauth2.md#9-interview-questions)
- **A** HiveSpace is first-party only. Why use OAuth at all instead of a simple session cookie? — [oauth2 §9](concepts/oauth2.md#9-interview-questions)
- **F** What does an ID token contain, and how must a client validate it? — [oidc §9](concepts/oidc.md#9-interview-questions)
- **F** ID token vs access token: which goes where? — [oidc §9](concepts/oidc.md#9-interview-questions)
- **F** Why identify users by `sub` and not by email? — [oidc §9](concepts/oidc.md#9-interview-questions)
- **F** What is the `nonce` for, and how is it different from `state`? — [oidc §9](concepts/oidc.md#9-interview-questions)
- **A** How does logout work in OIDC, and what did HiveSpace implement? — [oidc §9](concepts/oidc.md#9-interview-questions)
- **D** What is `max_age` and when would you use it? — [oidc §9](concepts/oidc.md#9-interview-questions)

## PKCE

- **F** What attack does PKCE prevent, and how? — [pkce §9](concepts/pkce.md#9-interview-questions)
- **F** Why is the challenge a hash and not the verifier itself? — [pkce §9](concepts/pkce.md#9-interview-questions)
- **A** Does a confidential client need PKCE? — [pkce §9](concepts/pkce.md#9-interview-questions)
- **D** Where does the client keep the verifier between the redirect and the callback? — [pkce §9](concepts/pkce.md#9-interview-questions)
- **D** Does PKCE make it safe to store tokens in the browser? — [pkce §9](concepts/pkce.md#9-interview-questions)

## Refresh tokens, sessions and logout

- **F** Why are access tokens short-lived and refresh tokens long-lived? What is refresh token rotation? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)
- **A** What happens when a user clicks "Sign out"? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)
- **D** Sign-out leaves the access token valid for 15 minutes. Is that acceptable? How would you fix it? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#deep-dive-and-follow-ups)
- **D** Two browser tabs refresh at the same moment with rotating refresh tokens. What breaks? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#deep-dive-and-follow-ups)
- **F** Why have both access tokens and refresh tokens? Why not one long-lived access token? — [refresh-token-rotation §9](concepts/refresh-token-rotation.md#9-interview-questions)
- **F** What is refresh token rotation and how does reuse detection work? — [refresh-token-rotation §9](concepts/refresh-token-rotation.md#9-interview-questions)
- **A** Rotation with zero leeway: what goes wrong in a real browser app, and how did you solve it? — [refresh-token-rotation §9](concepts/refresh-token-rotation.md#9-interview-questions)
- **A** Absolute or sliding session lifetime? Which did HiveSpace choose and why? — [refresh-token-rotation §9](concepts/refresh-token-rotation.md#9-interview-questions)
- **D** The user changes their password. What should happen to existing refresh tokens? — [refresh-token-rotation §9](concepts/refresh-token-rotation.md#9-interview-questions)

## BFF pattern and token storage

- **A** Where are the tokens stored in HiveSpace, and why not in localStorage? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)
- **A** How does a downstream service know who the user is, and why can't a client fake it? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)
- **F** What is the BFF pattern and why use it for an SPA? — [bff-pattern §9](concepts/bff-pattern.md#9-interview-questions)
- **A** The BFF uses cookies again. Doesn't that reintroduce CSRF? How do you handle it? — [bff-pattern §9](concepts/bff-pattern.md#9-interview-questions)
- **D** Does a BFF protect you from XSS? — [bff-pattern §9](concepts/bff-pattern.md#9-interview-questions)
- **D** What breaks when you scale the BFF to several instances? — [bff-pattern §9](concepts/bff-pattern.md#9-interview-questions)
- **A** Why does `/bff/user` return 200 with `isAuthenticated:false` instead of 401? — [bff-pattern §9](concepts/bff-pattern.md#9-interview-questions)
- **A** Why did HiveSpace put tokens in the cookie instead of a Redis session store? — [bff-pattern §9](concepts/bff-pattern.md#9-interview-questions)

## JWT and key management

- **F** What is a JWT and how do you validate one? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)
- **D** Your signing key leaks. What do you do, and how do clients cope with key rotation? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#deep-dive-and-follow-ups)
- **F** Is a JWT encrypted? What can an attacker do with one they intercepted? — [jwt §9](concepts/jwt.md#9-interview-questions)
- **F** Explain the `alg: none` and RS256/HS256 confusion attacks. — [jwt §9](concepts/jwt.md#9-interview-questions)
- **D** How does a resource server get the issuer's keys, and how do you rotate signing keys without downtime? — [jwt §9](concepts/jwt.md#9-interview-questions)
- **A** Why ES256 rather than HS256 in HiveSpace? — [jwt §9](concepts/jwt.md#9-interview-questions)
- **D** JWTs can't be revoked. How do you deal with that? — [jwt §9](concepts/jwt.md#9-interview-questions)
- **F** What do you check, in what order, when validating a JWT? — [jwt §9](concepts/jwt.md#9-interview-questions)

## Password hashing and auth attack defences

- **F** How should passwords be stored? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)
- **A** How do you stop attackers from finding out which emails are registered? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)

## CSRF

- **F** What is CSRF and how do you prevent it in a cookie-based app? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#fundamentals)

## Outbox, inbox and reliable events

- **A** Registration has to send an email from another service. How do you avoid losing or duplicating it? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#applied-about-this-project)
- **D** Why put the plain verification token in an event? Isn't that leaking a secret? — [FEAT-001 §6](features/FEAT-001-register-and-sign-in.md#deep-dive-and-follow-ups)
