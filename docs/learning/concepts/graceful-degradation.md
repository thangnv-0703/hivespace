# Graceful degradation

> Related: [federated-login](federated-login.md) · [event-carried-state-transfer](event-carried-state-transfer.md) · [outbox-pattern](outbox-pattern.md) · [test-doubles](test-doubles.md)
> Applied in: [FEAT-004](../features/FEAT-004-google-sign-in.md), [FEAT-018](../features/FEAT-018-keyword-search-category-browse-and-home.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

When a part your app depends on fails, the app keeps doing everything that does **not** need that part, and says clearly
what is missing.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Dependency** | Anything you call that can fail: Google, a database, another service. |
| **Critical / optional** | Without it nothing makes sense / without it one feature is missing. |
| **Timeout** | The longest you are willing to wait. |
| **Fallback** | What you do instead. |
| **Cascading failure** | One slow part makes its callers slow, then their callers. |
| **Backoff** | Waiting longer before each new try. |
| **Circuit breaker** | After many failures, stop calling for a while. |

## The story: life without it

A shop offers "Sign in with Google". One evening Google answers very slowly.

1. Every click on the button holds a server request open for 100 seconds.
2. After a few minutes all request slots are waiting for Google.
3. People who use a **password** cannot sign in either. Then the product pages stop answering.
4. At last the page shows "500 Internal Server Error".

An optional button took down the whole shop. What we want instead: the button fails quickly with a helpful message, and
everything else does not notice.

## The idea in plain words

The lift in a hotel breaks.

| Hotel | Software |
| :-- | :-- |
| Stairs still work | Password sign-in still works |
| "Lift out of order, please use the stairs" | A clear message with an alternative |
| Not waiting an hour in front of the lift door | A timeout |
| A technician checks every half hour | Retry with a pause |
| The kitchen does not need the lift | Independent features |

## Step by step, with real messages

### 1. Sort your dependencies

| Dependency | Needed for | When it is down |
| :-- | :-- | :-- |
| Identity's database | Every sign-in | Really broken: 5xx |
| Google | One sign-in method | Others go on |
| Email provider | Sending mails | Mails wait, registration works |
| Catalog (for search) | Refreshing categories | Search uses its stored copy |

### 2. Test the dependency early, with a limit

The browser asks to start Google sign-in. Before redirecting, the server fetches Google's configuration, and waits **5
seconds** at most:

```csharp
timeout.CancelAfter(ExternalLoginSetup.ProviderTimeout);          // 5 s
await oidc.Get(registered.Scheme).ConfigurationManager!.GetConfigurationAsync(timeout.Token);
```

### 3. Turn the failure into a useful page

```http
HTTP/1.1 302 Found
Location: /signin?error=identity.external_login_unavailable&returnUrl=%2Fconnect%2Fauthorize%3Fclient_id%3Dhivespace-storefront
```

| Part | Why |
| :-- | :-- |
| `/signin` | The page that has the other sign-in methods |
| `error=` a stable code | The page shows "Google is not available, use your password" |
| `returnUrl` | The user does not lose their place |

### 4. Recover without a restart

A successful configuration is cached. After a failure the next try is allowed after 30 seconds, so recovery is automatic.

## Worked example

200 people click "Sign in with Google" within one minute while Google hangs. How many requests are stuck at once?
Average = arrival rate × waiting time (Little's law).

| Timeout | Arrivals | Stuck at once | Others affected |
| :-- | :-- | :-- | :-- |
| 100 s (the .NET `HttpClient` default) | 3.33 per second | 333 | Very likely |
| 5 s | 3.33 per second | **17** | No |

A timeout is not only about the user's patience. It limits how much of your server a sick dependency can occupy.

The tests measure this: start must answer in under 6 seconds, and Google sign-in must work again within 33 seconds after the
provider is back.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| It means hiding errors | It means an **honest** smaller service. Operators must still see the failure. |
| Retry until it works | Many clients retrying at once keep a sick service down. Limit, wait, add randomness. |
| A fallback is always good | An old price at checkout is worse than an error. |
| Down is the bad case | **Slow** is worse: it uses up your resources. |
| `catch` is enough | Untested fallbacks usually do not work on the day. |

## Try it yourself

1. Stop the `fake-idp` resource in the Aspire dashboard and click "Sign in with Google". Then sign in with a password.
2. Stop the Catalog service and search for a product. What works, and what would be missing after a fresh start?
3. For the checkout page, list its dependencies and mark each critical or optional.

# Part 2 — Reference and interview

## Variants and when to use each

| Technique | Use when | Avoid when |
| :-- | :-- | :-- |
| Timeout | **Always** | |
| Retry with backoff and jitter | Short failures, idempotent calls | The user is waiting, or the call is not idempotent |
| Circuit breaker | Many calls to one dependency | Rare calls: a timeout is enough |
| Stale copy | Slightly old data is fine: categories | Prices and stock at payment |
| Queue it | Work can happen later: emails | The user needs the answer now |
| Hide the feature | Optional parts such as recommendations | The user came for exactly that |
| Bulkhead (separate pools) | One dependency must not use up all connections | Small apps |

## Security and pitfalls

- **Fail open or closed?** Extras may fail open. Security checks must fail **closed**: if you cannot verify a token, refuse
  it.
- **Health checks that include optional dependencies.** The orchestrator then restarts a healthy service because Google is
  down.
- **Every failure called "unavailable".** A forged token is not an outage. Classify before you answer.
- **Nested retries.** Three layers with three tries each make 27 calls.
- **No signal.** Log and count the degraded state.

## Compared with neighbours

| | Graceful degradation | High availability | Fail fast |
| :-- | :-- | :-- | :-- |
| Idea | Do less, stay useful | Do not fail: more copies | Report the problem at once |
| Example | Password instead of Google | Two database nodes | Refuse to start without a key |

They work together: fail fast on the **call**, degrade on the **page**.

## Applied in HiveSpace

**The rule.** NFR-REL-008: failure of the LLM, email, image storage, Google or shipping must not break checkout, cart, browse,
keyword search or password sign-in.

**FEAT-004.**

- Configuration is prefetched under a 5-second timeout before the redirect
  ([ExternalLoginEndpoints.cs:49-62](../../../services/identity/src/Identity.Api/External/ExternalLoginEndpoints.cs#L49)).
- [ExternalFailure.cs](../../../services/identity/src/Identity.Api/External/ExternalFailure.cs) separates *denied*,
  *unavailable* and *failed*, by provider error and exception type.
- Without a configured client id, Google is simply off and the rest starts normally.
- [GoogleUnavailableTests.cs](../../../services/identity/tests/Identity.IntegrationTests/GoogleUnavailableTests.cs) stops the
  fake provider in three places and checks that password sign-in works.

**FEAT-018.** Search answers from its own database, so Catalog, Identity and Inventory may be down. The category tree loads in
the background with backoff from 1 s to 60 s. When its **own** database fails or is too slow, a per-transaction
`statement_timeout` cuts the query and the API says `503 common.dependency_unavailable`
([router.py:100-122](../../../services/search-ai/src/search_ai/features/keyword_search/router.py#L100)). That dependency is
critical, so an honest error is right.

**Emails** go through the [outbox](outbox-pattern.md): registration works while the mail provider is down.

## Interview questions

1. **A third-party dependency fails. How do you keep your app useful?**
   <details><summary>Answer</summary>

   Decide first whether it is critical. For an optional one: a short timeout, classify the error, offer an alternative or a
   stale copy, recover automatically, and alert the operators. Then test it by really switching it off. In HiveSpace, Google
   being down leads back to the sign-in page with a message, and password sign-in continues.
   </details>

2. **Why is slow worse than down?**
   <details><summary>Answer</summary>

   Down fails in milliseconds. Slow holds threads, connections and memory for the whole waiting time, so callers run out of
   resources and the failure spreads upward. Timeouts bound this: stuck requests ≈ arrival rate × timeout.
   </details>

3. **When would you not use a fallback?**
   <details><summary>Answer</summary>

   When a wrong answer is worse than none: prices and stock at payment, permissions, token validation. Security checks fail
   closed. Also when the fallback itself is untested or adds load to another part that is already struggling.
   </details>

4. **Do you need a circuit breaker if you have timeouts?**
   <details><summary>Answer</summary>

   With many calls, yes: even 5 seconds per call adds up, and a breaker fails instantly and gives the dependency room to
   recover. With few calls, as in Google sign-in, a timeout plus a minimum retry interval gives nearly the same effect.
   </details>

5. **Should the health check fail when Google is down?**
   <details><summary>Answer</summary>

   No. Liveness answers "is this process healthy?" and readiness "can it serve traffic?". If an optional dependency fails the
   check, the platform restarts or removes healthy instances and turns a small problem into an outage. Report it as a metric.
   </details>

## References

- [Google SRE Book: Addressing Cascading Failures](https://sre.google/sre-book/addressing-cascading-failures/) — how overload spreads and how to stop it.
- [Amazon Builders' Library: Timeouts, retries and backoff with jitter](https://aws.amazon.com/builders-library/timeouts-retries-and-backoff-with-jitter/) — choosing the numbers.
- [Azure Architecture Center: Circuit Breaker](https://learn.microsoft.com/en-us/azure/architecture/patterns/circuit-breaker) — states and settings.
- [Microsoft: resilient HTTP apps in .NET](https://learn.microsoft.com/dotnet/core/resilience/http-resilience) — the built-in handlers.
