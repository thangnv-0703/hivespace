# Rate limiting

> Related: [account-lockout](account-lockout.md) · [bff-pattern](bff-pattern.md) · [one-time-codes](one-time-codes.md) · [user-enumeration](user-enumeration.md)
> Applied in: [FEAT-005](../features/FEAT-005-account-hardening.md), [FEAT-006](../features/FEAT-006-email-code-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Rate limiting means counting how many requests each **client** (an IP address, a user, an API key) makes in a period
of time, and refusing the extra ones with "too many requests, try again in N seconds".

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Client** | Whoever sends the request. "Who" is decided by a **key** you choose: the IP address, the signed-in user id, an API key. |
| **Partition** | One counter per key. "10 per minute per IP" means one counter for each IP address. |
| **Window** | The period the counter covers, for example one minute. |
| **Permit** | One allowed request. A limiter "leases" a permit to a request or refuses it. |
| **429 Too Many Requests** | The HTTP status for "you are over the limit" (RFC 6585). |
| **`Retry-After`** | A response header saying how many seconds to wait before trying again. |
| **Reverse proxy / ingress** | A server in front of yours that receives the browser's connection and forwards it. Your server then sees the **proxy's** IP, not the browser's. |
| **`X-Forwarded-For`** | A header a proxy adds with the address it received the request from. Each proxy appends one entry. Clients can also write anything into it. |
| **Credential stuffing** | Trying username/password pairs leaked from another site against yours, many accounts at a time. |

## The story: life without it

Mallory has a list of 50,000 email/password pairs leaked from another shop. She writes a script that posts them to
`POST /v1/users/sign-in`, 200 per second, from her one server.

1. In about four minutes she has tried every pair. People reuse passwords, so a few hundred work.
2. Each try runs Argon2id (deliberately slow and memory-hungry), so the Identity service's CPU is pinned at 100 %, and
   real customers cannot sign in.
3. The per-account [lockout](account-lockout.md) never triggers: she tries each account **once**.

What we want instead:

1. One client can make only a few sign-in attempts per minute, so a 50,000-line list takes weeks, not minutes.
2. The limit is enforced **before** the expensive work, at the edge.
3. A real user who mistypes twice is never blocked.
4. The refusal says how long to wait.
5. Mallory cannot dodge the limit by lying about who she is.

## The idea in plain words

A **ticket machine at a museum door**: each visitor (key) may take 10 tickets per hour. When the hour turns over, the
machine resets. Someone asking for an 11th ticket is told "come back in 12 minutes".

| Museum | Rate limiting |
| :-- | :-- |
| The visitor's face | The partition key (IP or user id) |
| 10 tickets per hour | Permit limit and window |
| "Come back in 12 minutes" | `429` with `Retry-After: 720` |
| The guard at the door | The gateway, which refuses before the request reaches the service |
| A visitor in a mask, claiming to be someone new each time | A client forging `X-Forwarded-For` |

## Step by step, with real messages

```mermaid
sequenceDiagram
    actor M as "Client 203.0.113.7"
    participant IN as "Ingress proxy"
    participant GW as "Gateway (limiter)"
    participant ID as "Identity"

    M->>IN: "POST /v1/users/sign-in (request 1..10)"
    IN->>GW: "same + X-Forwarded-For: 203.0.113.7"
    GW->>GW: "partition ip:203.0.113.7 → permit granted"
    GW->>ID: "relay"
    ID-->>M: "401 or 200"
    M->>IN: "request 11 in the same minute"
    IN->>GW: "X-Forwarded-For: 203.0.113.7"
    GW-->>M: "429 common.rate_limited, Retry-After: 37"
```

### Step 1: decide the key

The gateway sees the ingress's address as the TCP peer, so it reads the client from `X-Forwarded-For`, but only the
entry the trusted ingress added:

```http
POST /v1/users/sign-in HTTP/1.1
Host: localhost:5080
X-Forwarded-For: 198.51.100.99, 203.0.113.7
Content-Type: application/json
X-HS-CSRF: 1

{"email":"an.nguyen@example.com","password":"wrong-guess-1"}
```

| Entry | Who wrote it | Trust it? |
| :-- | :-- | :-- |
| `198.51.100.99` | The client itself (Mallory typed it) | No: anyone can send any value |
| `203.0.113.7` | The ingress, which appended the address it actually saw | Yes: it is the **last** entry, added by your own proxy |

Rule: count from the **right**, skip as many entries as you have trusted proxies, and stop. With one trusted proxy, the
last entry is the client.

### Step 2: count in the partition

For a **fixed window** of 10 per minute, the limiter keeps one counter per key and resets it each minute:

```text
partition ip:203.0.113.7   window 10:03:00–10:04:00   count 10 / 10
```

### Step 3: refuse with a reason

```http
HTTP/1.1 429 Too Many Requests
Retry-After: 37
Content-Type: application/json

{"code":"common.rate_limited","message":"Too many requests. Please wait a minute and try again."}
```

| Part | Why it is there |
| :-- | :-- |
| `429` | The standard status, so clients and tools understand it |
| `Retry-After: 37` | Seconds until the window resets (10:04:00 − 10:03:23), so the client can wait instead of hammering |
| `code` | A stable error code the SPA translates (vi/en) |

### Step 4: browser navigations get a page, not JSON

Some limited endpoints are **page navigations** (Google's callback). A JSON body would show raw text in the browser, so
those get `302 /signin?error=common.rate_limited` instead.

## Worked example

The weakness of a fixed window, with a limit of 10 per minute. For readability the windows here start on the clock
minute; .NET's `FixedWindowRateLimiter` starts each partition's window when that partition is first used, but the edge
effect is the same.

| Time | Requests | Window | Count after | Result |
| :-- | :-- | :-- | :-- | :-- |
| 10:00:59.0 | 10 | 10:00–10:01 | 10 | all allowed |
| 10:01:00.0 | 10 | 10:01–10:02 | 10 | all allowed (new window) |
| | **20 requests in 1 second** | | | the "boundary burst" |
| 10:01:00.5 | 1 | 10:01–10:02 | 11 | 429, `Retry-After: 60` (ceil of 59.5) |

The same traffic with a **token bucket** of capacity 10 refilling 1 token every 6 seconds (full at 10:00:59, first
refill at 10:01:05):

| Time | Tokens before | Requests | Tokens after | Result |
| :-- | :-- | :-- | :-- | :-- |
| 10:00:59 | 10 | 10 | 0 | allowed |
| 10:01:00 | 0 (refill not due yet) | 10 | 0 | **all 10 refused** |
| 10:01:05 | 1 (one refill at 10:01:05) | 1 | 0 | allowed |

Over a long period both allow about 10 per minute; the bucket just does not allow the double burst.

What the limit does to Mallory's list of 50,000 pairs from one IP: 10 per minute = 14,400 per day, so about **3.5
days** instead of 4 minutes, and Identity never sees more than 10 Argon2 checks per minute from her. With 1,000 botnet
IPs it is 5 minutes again, which is why rate limits are one layer, not the whole defence.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "Rate limiting stops brute force." | It slows one client. A botnet with many IPs needs other layers (lockout, breached-password checks, anomaly alerts, MFA). |
| "Use the IP from `X-Forwarded-For`." | Only the entries your own proxies added. The leftmost entry is whatever the client wrote. |
| "In-memory counters are fine." | Only with one instance. Two gateway replicas each allow the full limit. |
| "A 429 means the server is overloaded." | It means **this client** is over **its** limit. Overload is usually `503`. |
| "Per-IP limits are fair." | Many users can share one IP (a university, mobile carrier NAT). Prefer per-user keys where the user is known. |

## Try it yourself

1. With the AppHost running, send 11 sign-in requests in a minute and read the 11th response:

   ```bash
   for i in $(seq 1 11); do
     curl -s -o /dev/null -w "%{http_code} " -X POST http://localhost:5080/v1/users/sign-in \
       -H "Content-Type: application/json" -H "X-HS-CSRF: 1" \
       -d '{"email":"nobody@example.com","password":"x"}'
   done
   ```

2. Repeat with `-H "X-Forwarded-For: 1.2.3.4"`. Explain why the count still runs out (locally the header is not trusted).
3. Read the limiter setup in [GatewayAuth.cs](../../../gateway/src/Gateway/Auth/GatewayAuth.cs) and find the two policy
   names and their keys.

# Part 2 — Reference and interview

## Variants and when to use each

| Algorithm | How it works | Use when | Avoid when |
| :-- | :-- | :-- | :-- |
| Fixed window | One counter per key per clock window | Simple auth limits; one instance | Bursts at the window edge matter |
| Sliding window (log) | Keep a timestamp per request; count those in the last N seconds | Exact limits, low volume | High volume (memory per request) |
| Sliding window (counter) | Weighted mix of the current and previous window's counts | A smooth limit cheaply (.NET's `SlidingWindowRateLimiter` splits the window into segments) | You need exact counts |
| Token bucket | Tokens refill at a steady rate up to a capacity; each request takes one | APIs that allow short bursts but a steady average | You need "N per calendar minute" semantics |
| Leaky bucket | Requests queue and drain at a fixed rate | Smoothing traffic to a fragile backend | Latency-sensitive calls |
| Concurrency limit | At most N requests in flight | Protecting expensive endpoints | Counting attempts over time |

Keys: IP (anonymous endpoints), user id (signed-in endpoints), API key (partners), and combinations (per user per
endpoint). A **global** limit protects capacity regardless of key.

## Security and pitfalls

- **Spoofable keys.** Trust `X-Forwarded-For` only behind known proxies, and only the hops they added (`ForwardLimit`
  or known-proxy lists).
- **Limit after the expensive work.** Put the limiter at the edge, before hashing passwords or calling databases.
- **Per-instance state.** Use a shared store (Redis `INCR` + `EXPIRE`, or a Lua script) or the platform's limiter when
  you run more than one replica.
- **Test suites hitting real limits.** Make limits configurable and raise them only in test stacks, so the defaults stay
  the real requirement.
- **Information in the response.** `Retry-After` is fine; do not reveal internal counters per account.
- **Shared IPs.** Corporate NAT and mobile networks put many users behind one address; set per-IP limits with that in
  mind and prefer per-user keys after sign-in.

## Compared with neighbours

| | Rate limiting | Account lockout | CAPTCHA |
| :-- | :-- | :-- | :-- |
| Counts | Requests per client | Failures per account | — |
| Stops | One client trying many accounts; overload | Many clients trying one account | Automated clients |
| Side effect on real users | A shared IP may be throttled | The owner can be locked out (DoS) | Friction for everyone |
| Where | Gateway / edge | The identity service (needs the account) | The UI |

| | 429 Too Many Requests | 503 Service Unavailable |
| :-- | :-- | :-- |
| Meaning | This client is over its limit | The server cannot serve anyone right now |
| `Retry-After` | When this client may retry | When the service may be back |

## Applied in HiveSpace

**FEAT-005.** The gateway registers two fixed-window policies, 10 per minute, no queue
([GatewayAuth.cs](../../../gateway/src/Gateway/Auth/GatewayAuth.cs)): `auth`, keyed by client IP, on the anonymous
`/v1/users*` routes (register, verify, resend, sign-in) and on Google's callback; `auth-user`, keyed by the BFF session's
`sub` (falling back to IP), on `/v1/me/password*`. The limiter runs after authentication so `sub` is known. A rejection
is the standard error envelope with `Retry-After`, or a redirect to `/signin?error=common.rate_limited` for the Google
callback. `UseForwardedHeaders` with `ForwardLimit = 1` runs only when `Gateway:TrustForwardedFor` is true (the Azure
deployment); locally the TCP peer is used (D-6). Limits come from configuration; only the E2E and system-test stacks
raise them (D-9). The counters are in memory, so the gateway runs as one replica (risk R-5).

**FEAT-006.** The two code endpoints live under `/v1/users/sign-in/`, so the `auth` policy covers them with no gateway
change. Identity adds a **per-address** rule of its own: one code per email per 60 seconds, answered with
`429 identity.sign_in_code_too_soon` and `Retry-After`. That rule needs the database (it must work for addresses with no
account), so it lives in Identity, not the gateway (D-9). To put `Retry-After` on an error thrown from an endpoint,
`ApiException` gained `RetryAfterSeconds`
([ApiException.cs](../../../libs/dotnet/HiveSpace.BuildingBlocks.Errors/ApiException.cs)).

## Interview questions

1. **Design a rate limiter for a login endpoint.**
   <details><summary>Answer</summary>

   Limit at the edge, before the password hash. Key anonymous requests by client IP taken safely from the trusted
   proxy's `X-Forwarded-For` hop, and add a per-account counter in the identity service (lockout or throttling). Use a
   fixed window or token bucket with a small limit (HiveSpace: 10 per minute). Respond `429` with `Retry-After`. Store
   counters in Redis when you have several instances. Make limits configurable, monitor rejections, and add a global
   failure-rate alert for distributed attacks.
   </details>

2. **Fixed window vs sliding window vs token bucket?**
   <details><summary>Answer</summary>

   Fixed window is simplest but allows up to 2× the limit across a window boundary. A sliding window smooths that by
   counting the last N seconds (exact with a log, approximate with weighted counters). A token bucket refills steadily
   and allows bursts up to its capacity while holding the average. For APIs, token bucket is common; for auth, fixed
   window is usually good enough.
   </details>

3. **How do you rate-limit correctly behind a load balancer?**
   <details><summary>Answer</summary>

   Get the real client address from `X-Forwarded-For` (or `Forwarded`), trusting only the entries your known proxies
   appended: configure known proxies or a forward limit equal to the trusted hop count, and read from the right. Never
   trust the header when there is no proxy. HiveSpace turns it on only in Azure, with `ForwardLimit = 1`.
   </details>

4. **Your in-memory limiter works on one instance. What changes with three?**
   <details><summary>Answer</summary>

   Each instance counts alone, so a client gets 3× the limit (or more with round-robin). Move counters to a shared
   store: Redis `INCR key` + `EXPIRE` for a fixed window, a sorted set or Lua script for sliding windows or token
   buckets. Or let the ingress/API gateway product enforce it. Cost: a network round trip per limited request and a
   dependency whose outage you must decide to fail open or closed on.
   </details>

5. **Why does HiveSpace have both a per-IP gateway limit and a per-address rule in Identity for sign-in codes?**
   <details><summary>Answer</summary>

   They key on different things and need different data. The gateway counts requests per IP and knows nothing about
   emails. The "one code per address per 60 seconds" rule must remember addresses, including ones with no account, so it
   needs the database; Identity stores a SHA-256 of the address for it. One stops a client from hammering, the other
   stops one mailbox from being flooded from many IPs.
   </details>

## References

- [OWASP Authentication Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html) —
  protecting against automated attacks (credential stuffing, brute force).
- [OWASP Credential Stuffing Prevention Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Credential_Stuffing_Prevention_Cheat_Sheet.html)
  — why per-IP limits are only one layer.
- [ASP.NET Core rate limiting middleware](https://learn.microsoft.com/aspnet/core/performance/rate-limit) — the four
  limiter algorithms, partitions and `OnRejected`.
- [ASP.NET Core: configure for proxy servers and load balancers](https://learn.microsoft.com/aspnet/core/host-and-deploy/proxy-load-balancer)
  — `UseForwardedHeaders`, `ForwardLimit`, known proxies.
- [RFC 6585 §4](https://www.rfc-editor.org/rfc/rfc6585#section-4) — 429 Too Many Requests.
- [RFC 9110 §10.2.3](https://www.rfc-editor.org/rfc/rfc9110#section-10.2.3) — the `Retry-After` header.
- [MDN: X-Forwarded-For](https://developer.mozilla.org/docs/Web/HTTP/Headers/X-Forwarded-For) — format and the security
  notes about trusting it.
