# API gateway routing: public and protected routes

> Related: [bff-pattern](bff-pattern.md) · [object-level-authorization](object-level-authorization.md) · [data-minimisation](data-minimisation.md) · [csrf](csrf.md) · [rate-limiting](rate-limiting.md)
> Applied in: [FEAT-011](../features/FEAT-011-public-shop-page.md) (and every feature that added a gateway route)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

An API gateway is the one front door for all your services: it reads each request's address, decides **which service**
gets it and **whether the caller must be signed in first**. When two rules could fit the same address, a fixed order of
"most specific wins" picks one.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **API gateway** | A server that sits in front of the backend services. The browser only talks to it; it forwards ("proxies") each request to the right service. |
| **Reverse proxy** | The technical name for that forwarding. HiveSpace uses **YARP** (Yet Another Reverse Proxy), a .NET library. |
| **Route** | One rule: "requests whose path looks like *this* (and method is *that*) go to service *X*, with policy *Y*". |
| **Cluster** | YARP's name for the service (one or more addresses) a route sends to. |
| **Path template** | The pattern a route matches, for example `/v1/shops/{shopId}`. |
| **Literal segment** | A fixed piece of the path, like `shops` or `me`. Matches only that exact text. |
| **Parameter segment** | A placeholder like `{shopId}`. Matches any **one** segment. |
| **Catch-all** | `{**rest}`. Matches **everything** that follows, any number of segments. |
| **Authorization policy** | A rule checked before forwarding. In HiveSpace: `authenticated` (a valid session is needed) or `anonymous` (anyone). |
| **Session** | The signed-in state the gateway keeps for a browser in a cookie (see [bff-pattern](bff-pattern.md)). |
| **Defence in depth** | Checking the same thing at more than one layer, so one mistake is not enough to open a hole. |

## The story: life without it

Mai runs the backend of a small shop site. The seller's private settings live at `/v1/shops/me`; it returns the seller's
phone and bank account, so it needs a signed-in seller. Everything under `/v1/shops/...` is protected by one rule:

```json
"shops": { "ClusterId": "identity", "Match": { "Path": "/v1/shops/{**rest}" } }
```

Now product wants a **public** shop page: anyone may read `/v1/shops/{shopId}`. Mai adds:

```json
"shop-public": { "ClusterId": "identity", "AuthorizationPolicy": "anonymous",
                 "Match": { "Path": "/v1/shops/{shopId}", "Methods": ["GET"] } }
```

1. A visitor opens `/v1/shops/0193…bb`. Good: public, as wanted.
2. An attacker, with no session, sends `GET /v1/shops/me`.
3. Both routes fit that path. The router picks the **more specific** one: `{shopId}` (one parameter) beats `{**rest}`
   (catch-all). `me` is treated as a shop id.
4. The gateway forwards it **without checking a session**.

If the service behind it also checks the token (HiveSpace's Identity does), the attacker gets a 401 from the service. If it
did not — because "the gateway protects it" — the bank account would be out.

What we want instead:

- New public routes never weaken existing protected ones.
- Every route is protected **unless** someone wrote "anonymous" on purpose.
- Tests that fail when a protected path becomes reachable without a session.
- Services that check access themselves anyway.

## The idea in plain words

An office building with one reception desk.

| Building | Gateway |
| :-- | :-- |
| Reception desk | The gateway |
| Signs: "Floor 3: Accounts", "Floor 3, room 'me': Director" | Routes with path templates |
| A more precise sign wins over a vague one | Route precedence: most specific first |
| "Visitors welcome" sticker on some doors | `AuthorizationPolicy: "anonymous"` |
| Every door needs a badge unless it has the sticker | Authenticated by default |
| The director's door also has its own lock | The service validates the token too (defence in depth) |

The story's bug: the sign "Floor 3, any room: visitors welcome" was more precise than "Floor 3, everything: badge needed",
so the director's room got the visitor sticker. The fix is an even more precise sign: "Floor 3, room 'me': badge needed".

## Step by step, with real messages

```mermaid
flowchart TD
    R[Request: method + path] --> M{Which routes match?}
    M -->|several| P[Pick the most specific: literal > constrained parameter > parameter > catch-all]
    M -->|one| A
    P --> A{Route's policy}
    A -->|anonymous| F[Forward without a session]
    A -->|authenticated, the default| S{Valid session cookie?}
    S -->|no| U[401 common.unauthenticated]
    S -->|yes| T[Forward with Authorization: Bearer access token]
    F --> SV[Service checks its own rules]
    T --> SV
```

### 1. Match the path and method

The gateway compares the request with every route. A route with `"Methods": ["GET"]` matches only GET. A route with no
`Methods` matches any method.

```http
GET /v1/shops/me HTTP/1.1
Host: localhost:5080
```

Routes in HiveSpace's [appsettings.json](../../../gateway/src/Gateway/appsettings.json) that fit this request:

| Route | Template | Fits `GET /v1/shops/me`? |
| :-- | :-- | :-- |
| `shops-me` | `/v1/shops/me` | yes (literal) |
| `shop-public` | `/v1/shops/{shopId}` | yes (`me` is "any one segment") |
| `shops` | `/v1/shops/{**rest}` | yes (catch-all) |

### 2. Pick the most specific route

ASP.NET Core routing, which YARP uses, ranks templates segment by segment:

| Segment kind | Example | Rank |
| :-- | :-- | :-- |
| Literal | `me` | 1 — most specific |
| Parameter with a constraint | `{shopId:guid}` | 2 |
| Parameter without a constraint | `{shopId}` | 3 |
| Catch-all | `{**rest}` | 4 — least specific |

So `shops-me` wins. Without it, `shop-public` would win over `shops`. YARP also has an explicit `Order` field (lower
number wins) to override this; HiveSpace does not use it and relies on specific templates.

### 3. Apply the route's policy

| Route config | Effect |
| :-- | :-- |
| `"AuthorizationPolicy": "anonymous"` | Forwarded without a session, whatever the fallback rule is. |
| No `AuthorizationPolicy` | YARP would use ASP.NET's **fallback** policy, which is empty by default (= open!). HiveSpace adds a filter that turns a missing policy into `authenticated`. |
| `authenticated` | The gateway needs a valid session cookie, else answers 401. |

The 401 a visitor without a session gets:

```http
HTTP/1.1 401 Unauthorized
Content-Type: application/json

{ "code": "common.unauthenticated", "message": "…" }
```

### 4. Forward

For an authenticated route the gateway **removes** any `Authorization`, `X-User-Id` and `X-User-Roles` the browser sent
(they could be forged) and adds its own:

```http
GET /v1/shops/me HTTP/1.1
Host: identity
Authorization: Bearer eyJhbGciOiJSUzI1NiIsImtpZCI6ImZha2UifQ.fake.fake
X-User-Id: 0193a1b2-0000-7000-8000-0000000000aa
```

For an anonymous route nothing is added. The service decides what an anonymous caller may see — on the public shop page,
the same public fields for everyone.

## Worked example

Every request the shop pages can send, and which route handles it (all checked by
[AuthTests.cs](../../../gateway/tests/Gateway.Tests/AuthTests.cs), FEAT-011 TAC-011-2):

| Request | Winning route | Why | Without a session |
| :-- | :-- | :-- | :-- |
| `GET /v1/shops/0198…01` | `shop-public` | parameter beats catch-all | 200 |
| `GET /v1/shops/not-a-uuid` | `shop-public` | still one segment; Identity answers 404 | forwarded |
| `GET /v1/provinces` | `provinces` | literal | 200 |
| `GET /v1/shops/me` | `shops-me` | literal beats parameter | **401** |
| `PUT /v1/shops/me/profile` | `shops` | two segments after `shops`: only the catch-all fits | **401** |
| `POST /v1/shops/0198…01` | `shops` | `shop-public` is GET only | **401** |
| `POST /v1/shops` | `shops-root` | literal, no trailing segment | **401** |

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| Routes are tried top to bottom in the file | They are ranked by specificity (and `Order`), not by position in the JSON. |
| A route without a policy is protected | In plain YARP it gets the fallback policy, which is **none** by default. HiveSpace forces `authenticated`. |
| The gateway checked it, so the service need not | One config mistake then exposes everything. Services validate the token too. |
| `{shopId}` only matches ids | It matches any single segment, including `me`. A `:guid` constraint narrows it, but a literal route is clearer. |
| A public GET route makes the whole path public | Only for the methods listed; writes fall through to the protected catch-all. |

## Try it yourself

1. With the AppHost running and no cookie: `curl -i http://localhost:5080/v1/shops/me` → 401, then
   `curl -i http://localhost:5080/v1/provinces` → 200.
2. In a **local, uncommitted** copy of `appsettings.json`, delete `shops-me`, run
   `dotnet test --project gateway/tests/Gateway.Tests`, and see which test fails. Restore the file.
3. Remove `"AuthorizationPolicy": "anonymous"` from `provinces` locally and predict the status before you call it.

# Part 2 — Reference and interview

## Variants and when to use each

| Approach | Use when | Avoid when |
| :-- | :-- | :-- |
| Authenticated by default, opt-in anonymous (HiveSpace) | Most endpoints need a user | Almost everything is public (then flip it, carefully) |
| Separate path prefix for public APIs (`/public/v1/...`) | Many public endpoints; simple, reviewable rules | You want one resource address for owner and visitor |
| Route constraints (`{shopId:guid}`) | A parameter has a clear format | The literal `me` route is the real intent — say it explicitly |
| Explicit `Order` | Two templates of equal specificity | Specific templates already decide |
| Auth only in services, gateway just routes | Few services, strong shared library | Many teams; you lose a central control point |

## Security and pitfalls

- **Shadowing.** A new, broader-but-more-specific route captures a path a protected route used to own (the story).
  Defence: literal routes for sensitive paths, and tests that list every protected path.
- **Open by default.** A route added without a policy. Defence: a config filter (HiveSpace's `AuthenticatedByDefaultFilter`)
  or a fallback policy that requires authentication.
- **Method gaps.** A public route without `Methods` also opens POST/PUT/DELETE. List methods on every anonymous route.
- **Trusting client headers.** Strip identity headers the gateway owns before forwarding.
- **Path tricks.** Encoded slashes, `..`, case and trailing slashes can make the gateway and the service see different
  paths. Normalise once, at the edge.
- **Gateway-only checks.** Keep token validation and ownership checks in the service ([object-level-authorization](object-level-authorization.md)).

## Compared with neighbours

| | API gateway | BFF | Service mesh |
| :-- | :-- | :-- | :-- |
| Sits between | Clients and services | One client type and services | Service and service |
| Typical jobs | Routing, authn, rate limits, CORS | Same, plus sessions and token handling for a browser | mTLS, retries, traffic policy |
| In HiveSpace | YARP gateway | The same YARP gateway, with BFF session endpoints | Not used |

| | Gateway check | Service check |
| :-- | :-- | :-- |
| Answers | "Is there a signed-in user?" | "May **this** user do **this** to **this** object?" |
| Knows | Session, route | Domain data, ownership |

## Applied in HiveSpace

**FEAT-011.** The public shop page needed two anonymous routes next to protected ones
([appsettings.json:21-23](../../../gateway/src/Gateway/appsettings.json)): `shop-public` (`GET /v1/shops/{shopId}`) and
`provinces` (`GET /v1/provinces`). The literal `shops-me` was added so `/v1/shops/me` keeps its session check, and both
anonymous routes list `GET` only. Every route without a policy becomes `authenticated` through `AuthenticatedByDefaultFilter`
([GatewayAuth.cs:200-206](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)). Forwarding strips client-sent identity
headers and adds the bearer token ([GatewayTransforms.cs](../../../gateway/src/Gateway/Proxy/GatewayTransforms.cs)).
Identity still requires the token on `/v1/shops/me` (`RequireAuthorization(SellerPolicy)` in
[ShopEndpoints.cs](../../../services/identity/src/Identity.Api/Endpoints/ShopEndpoints.cs)), so the gateway is not the only lock.
Tests: `Tac_011_2_*` in [AuthTests.cs](../../../gateway/tests/Gateway.Tests/AuthTests.cs).

## Interview questions

1. **You add a public `GET /items/{id}` next to a protected `GET /items/mine`, both under a protected catch-all. What can go wrong?**
   <details><summary>Answer</summary>

   Route **shadowing**: `/items/mine` matches `{id}` (parameter beats catch-all), so it becomes public at the gateway.
   Fix with a **literal** `/items/mine` route (literal beats parameter), or a constraint like `{id:guid}`, and a test that
   `/items/mine` without a session is 401. Keep the service's own auth check as a second lock.
   </details>

2. **How does ASP.NET Core / YARP choose between overlapping routes?**
   <details><summary>Answer</summary>

   By template **specificity**, segment by segment: literal > parameter with constraint > parameter > catch-all; YARP's
   `Order` (lower wins) overrides it. **Not** by position in the config file. HTTP method filters apply too: a GET-only
   route does not match POST, so the POST falls to the next matching route.
   </details>

3. **What happens to a YARP route with no `AuthorizationPolicy`?**
   <details><summary>Answer</summary>

   ASP.NET's **fallback policy** applies — and by default there is none, so the route is open. Either set a fallback policy
   that requires an authenticated user, or, as HiveSpace does, rewrite every route without a policy to `authenticated` with an
   `IProxyConfigFilter`. Public routes must say `anonymous` explicitly.
   </details>

4. **If the gateway already checks the session, why check the token again in the service?**
   <details><summary>Answer</summary>

   **Defence in depth**: one wrong route (shadowing, a missing policy) should not expose data. Also the gateway only knows
   "someone is signed in"; the service knows ownership and roles. And a service may be reached another way (internal call,
   misconfigured ingress). Cost: validating a JWT is cheap with cached keys.
   </details>

5. **How would you test that adding a route never opens a protected path?**
   <details><summary>Answer</summary>

   An integration test over the real gateway config that sends each **protected method + path** without a session and
   expects 401, and each public one and expects it forwarded — HiveSpace's `Tac_011_2_*` theories. Include edge paths
   (`/me`, writes on the public path, the bare root). A stronger version enumerates every route and asserts its effective
   policy.
   </details>

## References

- [YARP — Authentication and authorization](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/yarp/authn-authz) — the `anonymous` and `default` policy values, and the fallback policy for routes without one.
- [YARP — Configuration files](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/yarp/config-files) — route and cluster config, the `Order` field.
- [ASP.NET Core routing](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/routing) — section "Route template precedence and endpoint selection order".
- [OWASP API Security Top 10 2023 — API5 Broken Function Level Authorization](https://owasp.org/API-Security/editions/2023/en/0xa5-broken-function-level-authorization/) — what an unprotected route leads to.
