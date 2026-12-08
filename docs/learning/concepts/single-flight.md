# Single-flight (request coalescing)

> Related: [refresh-token-rotation](refresh-token-rotation.md) · [bff-pattern](bff-pattern.md) · [idempotent-consumer](idempotent-consumer.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-002](../features/FEAT-002-profile-and-language.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Single-flight means: when many requests need **the same expensive or one-time operation at the same moment**, run it
**once** and give every waiting request the same result, instead of running it once per request.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Concurrent** | Happening at the same time. A web server handles many requests at once on different threads. |
| **Thread** | One line of execution inside a program. Two threads can run the same code at the same moment. |
| **Race condition** | A bug whose outcome depends on which thread gets there first. |
| **Task (C#) / Promise (JS)** | An object representing work that will finish later. Several callers can `await` the **same** task and all get its result. |
| **`ConcurrentDictionary`** | .NET's thread-safe dictionary. `GetOrAdd(key, factory)` returns the existing value, or creates one with `factory` and stores it. |
| **`Lazy<T>`** | A wrapper that runs its creation function the **first** time `.Value` is read, only once, even if many threads read it together (the default mode is thread-safe). |
| **Rotating refresh token** | A refresh token that works only once ([refresh-token-rotation](refresh-token-rotation.md)). Spending it twice logs the user out. |
| **Cache stampede (thundering herd)** | Many requests miss the cache at once and all hit the slow backend together. |

## The story: life without it

An opens the HiveSpace cart page. The page fires **five API calls at once**: cart, header, recommendations, vouchers,
shipping estimate. All five reach the gateway with the same cookie. The access token inside expires in 40 seconds, so
each request thinks "I must refresh first".

Without coordination:

| Request | Action | Result |
| :-- | :-- | :-- |
| #1 | Sends refresh token RT1 to Identity | Gets AT2 + RT2. RT1 is now spent |
| #2 | Sends RT1 | **`invalid_grant`**: RT1 already used. The gateway thinks the session is dead and clears the cookie |
| #3–#5 | Send RT1 | Same |

An is logged out at random while browsing. Identity also sees one legitimate refresh and four that look like token
theft.

The same shape appears elsewhere: a popular product's cache entry expires, and 1,000 requests all query the database
for it at once (a stampede).

What we want instead:

1. The first request starts the refresh.
2. Requests #2–#5 see "a refresh for RT1 is already running" and **wait for that one**.
3. All five continue with AT2/RT2. Identity sees one exchange.

## The idea in plain words

A **shared taxi rank**: five people in the same office need to go to the same airport at the same time. Instead of
five taxis, the first person calls one, and the others hear "a taxi to the airport is already coming" and get in the
same one. Everyone arrives together, one fare is paid.

| Taxi | Single-flight |
| :-- | :-- |
| "Taxi to the airport" | The key (here, the refresh token value) |
| Calling the taxi | Starting the operation (the HTTP refresh) |
| "One is already coming" | Finding an in-flight task for the key |
| Getting in the same taxi | `await`ing the same task |

## Step by step, with real code

### Attempt 1: a dictionary of tasks

```csharp
private readonly ConcurrentDictionary<string, Task<TokenSet?>> _inFlight = new();

Task<TokenSet?> RefreshOnce(string refreshToken) =>
    _inFlight.GetOrAdd(refreshToken, rt => RefreshAsync(rt));   // start once, share the task
```

It looks right: the second caller finds the task and awaits it. HiveSpace shipped this in FEAT-001.

### The catch (found in FEAT-002)

Microsoft's documentation says that when `GetOrAdd` is called at the same time on different threads, **the factory may
run more than once**. Only one result is stored, but each factory call has already **started** its own
`RefreshAsync`, which means a real HTTP request spending RT1.

```text
Thread A: key missing → runs factory → RefreshAsync(RT1) starts  ─┐
Thread B: key missing → runs factory → RefreshAsync(RT1) starts  ─┤ both HTTP calls are in flight
Dictionary keeps A's task, throws away B's task object             │ but B's request was already sent
```

The dictionary is thread-safe; the **side effect inside the factory** is not protected.

### Attempt 2: store a `Lazy` (HiveSpace today)

```csharp
private readonly ConcurrentDictionary<string, (Lazy<Task<TokenSet?>> Task, DateTimeOffset At)> _inFlight = new();

// Lazy: GetOrAdd may run its factory twice under contention, and a plain task would start a second exchange.
return _inFlight.GetOrAdd(refreshToken,
        _ => (new Lazy<Task<TokenSet?>>(() => RefreshAsync(surface, refreshToken, ct)), now))
    .Task.Value;
```

Now the factory only **creates** a `Lazy` object, which is cheap and has no side effect. Two `Lazy` objects may be
created, but only the one stored in the dictionary is ever `.Value`d, so `RefreshAsync` runs exactly once.

### Remembering results for a short time

HiveSpace keeps finished entries for 30 seconds before removing them. Why: browsers send requests that were already in
flight with the **old** cookie (holding RT1), even after the gateway set a new one. A request arriving 2 seconds later
with RT1 finds the finished task and reuses AT2/RT2 instead of spending RT1 again.

## Worked example

The cart page with `Lazy`:

| Time (ms) | Request | What happens |
| :-- | :-- | :-- |
| 0 | #1 | `GetOrAdd(RT1)`: stores `Lazy L1`, `.Value` starts the HTTP refresh |
| 1 | #2 | `GetOrAdd(RT1)`: finds L1 → `.Value` returns the same running task → awaits |
| 1 | #3 | Race with #2 inside `GetOrAdd`: its factory creates `Lazy L3`, but L1 is already stored; L3 is discarded **without** running |
| 2 | #4, #5 | Find L1, await |
| 80 | all | Refresh completes → all five get AT2/RT2, each rewrites the cookie with the same tokens |
| 2,000 | #6 (old cookie, RT1) | Finds the completed L1 (within 30 s) → AT2/RT2 again, no HTTP call |
| 30,000+ | cleanup | L1's entry is pruned |

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "`ConcurrentDictionary` makes my code thread-safe." | It makes the **dictionary** safe. Factories run outside its lock and can run twice. |
| "`GetOrAdd` with a `Task` is enough." | It shares the stored task, but a losing factory call has already started its work. Wrap in `Lazy`. |
| "A lock around the whole refresh is simpler." | A global lock serialises **all** users' refreshes. A per-key single-flight only groups requests for the same token. |
| "Single-flight works across servers." | It's in memory, per process. Two gateway replicas can still both refresh. |

## Try it yourself

1. Read [SessionTokens.cs:19-22, 109-119](../../../gateway/src/Gateway/Auth/SessionTokens.cs). Find the 30-second
   memory and the pruning loop.
2. Find the gateway test `Two_parallel_refresh_calls_spend_the_refresh_token_once` in `gateway/tests/Gateway.Tests` and
   read how it creates contention.
3. Thought experiment: replace `Lazy<Task<…>>` with `Task<…>` and explain to yourself how the test could still pass
   sometimes. (Races are timing-dependent, which is why such bugs hide.)

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Where | Use when |
| :-- | :-- | :-- |
| `ConcurrentDictionary<K, Lazy<Task<V>>>` | .NET, in process | Coalescing async work per key (HiveSpace) |
| `golang.org/x/sync/singleflight` (`Group.Do`) | Go | The canonical library; results not kept after completion |
| A shared `Promise` map | JavaScript | Client-side token refresh in SPAs ("refresh once, queue the 401s") |
| Cache libraries with stampede protection (`HybridCache` in .NET 9, `IMemoryCache` with locks) | Caching | Many readers of the same expensive value |
| Distributed lock (Redis `SET NX PX`) or a small server-side reuse leeway | Across instances | Several replicas share one rotating token or one cache entry |

## Security and pitfalls

| Pitfall | Effect | Defence |
| :-- | :-- | :-- |
| Side effect inside `GetOrAdd`'s factory | Runs twice under contention | `Lazy<T>` or `GetOrAdd` + `TryAdd` patterns |
| Entries never removed | Memory leak keyed by every refresh token | Prune after a short time (HiveSpace: 30 s) |
| Caching failures | One failed refresh poisons every caller until expiry | Remove failed entries at once, or accept it knowingly |
| The shared operation uses the **first** caller's cancellation token | If the first request is aborted (user navigates away), the shared refresh is cancelled for everyone | Use a token not tied to one request (or `CancellationToken.None` with a timeout) |
| Per-process only | Replicas still race | Leeway at the server, sticky sessions, or a distributed lock |

## Compared with neighbours

| | Single-flight | Lock / mutex | Cache | Idempotency |
| :-- | :-- | :-- | :-- | :-- |
| Goal | Run once for concurrent callers, share the result | Exclusive access | Reuse a result later | Repeating is harmless |
| Others wait? | Yes, for the same result | Yes, then run themselves | No | n/a |
| Scope | Per key, short-lived | Any | Per key, longer | Per operation |

## Applied in HiveSpace

**FEAT-001.** The gateway's `SessionTokens` refreshes the access token when it has under 60 s left. Because Identity's
refresh tokens rotate with **zero reuse leeway**, parallel requests must not both spend one. The first version shared a
`Task` per refresh token in a `ConcurrentDictionary`.

**FEAT-002.** Adding `ForceRefreshAsync` (for `POST /bff/session/refresh`) exposed the `GetOrAdd` factory race. The fix
wraps the task in `Lazy` and adds a test that two parallel refreshes spend the token once
([SessionTokens.cs:19-22, 109-119](../../../gateway/src/Gateway/Auth/SessionTokens.cs)).

Observations worth knowing (not bugs found by tests, but good interview material):
- **Cancellation:** `RefreshAsync` receives the cancellation token of the request that created the entry. If that
  request is aborted, the shared refresh is cancelled; the exception is caught and returns `null`, so the other waiting
  requests see "refresh failed" and their cookie is cleared. A token independent of one request would avoid that.
- **Failures are remembered:** a `null` result stays in the dictionary for up to 30 s, so requests in that window with
  the same refresh token get `null` without retrying. That's consistent (the token is likely dead), but worth knowing.
- **Per process:** correct for one gateway replica; several replicas would need a leeway or a distributed lock
  (FEAT-001 limits).

## Interview questions

1. **What is single-flight, and when do you need it?**
   <details><summary>Answer</summary>

   Coalescing concurrent requests for the same key into one execution whose result all callers share. You need it when
   the operation is expensive (cache rebuild, stampede protection) or **must happen once** (spending a one-time
   rotating refresh token). HiveSpace's gateway uses it so parallel API calls near token expiry share one refresh.
   </details>

2. **What's wrong with `ConcurrentDictionary.GetOrAdd(key, _ => StartWorkAsync())`?**
   <details><summary>Answer</summary>

   The value factory runs outside the dictionary's internal lock, so under contention it can run more than once. Only
   one value is stored, but every factory call has already started its work, so the side effect (an HTTP refresh) can
   happen twice. Store `Lazy<Task<T>>` instead: creating a `Lazy` has no side effect, and only the stored one is ever
   evaluated.
   </details>

3. **Why keep completed entries for 30 seconds instead of removing them right away?**
   <details><summary>Answer</summary>

   Requests that left the browser before the new cookie arrived still carry the old refresh token. If the entry were
   gone, they would try to spend the already-rotated token and fail, logging the user out. Keeping the finished result
   briefly lets those late requests reuse the new tokens. The short window bounds memory and staleness.
   </details>

4. **How would you make the refresh coalescing work across three gateway replicas?**
   <details><summary>Answer</summary>

   Options: (1) a small **reuse leeway** at Identity (OpenIddict `SetRefreshTokenReuseLeeway`), so a just-redeemed
   token is accepted for a few seconds, the simplest; (2) **sticky sessions** so one user's requests hit one replica;
   (3) a **distributed lock** keyed by the token (Redis), with the result shared through the store; (4) move sessions
   server-side (Redis) so refresh happens in one place. Each trades simplicity, security strictness and infrastructure.
   </details>

## References

Start here:
- [.NET — ConcurrentDictionary.GetOrAdd remarks](https://learn.microsoft.com/dotnet/api/system.collections.concurrent.concurrentdictionary-2.getoradd) — the factory may be called more than once.
- [.NET — Lazy&lt;T&gt; and thread safety](https://learn.microsoft.com/dotnet/framework/performance/lazy-initialization).

More:
- [Go — golang.org/x/sync/singleflight](https://pkg.go.dev/golang.org/x/sync/singleflight) — the original idea as a library.
- [.NET — HybridCache](https://learn.microsoft.com/aspnet/core/performance/caching/hybrid) — stampede protection built in.
- [OpenIddict documentation](https://documentation.openiddict.com/) — refresh token reuse leeway.
