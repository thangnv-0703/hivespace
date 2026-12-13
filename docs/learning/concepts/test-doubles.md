# Test doubles

> Related: [federated-login](federated-login.md) · [oidc](oidc.md) · [graceful-degradation](graceful-degradation.md) · [time-zones](time-zones.md)
> Applied in: [FEAT-004](../features/FEAT-004-google-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

A test double is a **stand-in** for a real part, used in tests because the real one is slow, costs money, or will not fail when
you ask it to.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **System under test** | The code you want to check. |
| **Dummy** | Passed only to fill a parameter, never used. |
| **Stub** | Gives fixed answers. |
| **Mock** | Knows which calls it expects, and the test fails if they do not come. |
| **Spy** | Notes the calls so that the test can look later. |
| **Fake** | Really works, but in a simpler way: an in-memory store, a small server. |

People often say "mock" for all of them. In an interview the exact word makes a good impression.

## The story: life without it

Nam wants to test "Sign in with Google" with the real Google.

1. The test needs a real account and its password, in the build system.
2. Google sees a robot and shows a CAPTCHA.
3. Nam asks: what happens if the token has a **wrong signature**? Google will never send one.
4. And if Google is **down**? He would have to wait for that day.

So he replaces the Google code with `return user;`. The tests are green. But the signature check, the `state`, the nonce and
the redirects are never tested, and that is where the bugs are.

What we want instead: something that behaves like Google over real HTTP, and lies when we tell it to.

## The idea in plain words

| Training | Testing |
| :-- | :-- |
| A cardboard figure of a patient | Dummy |
| A doll that always has pulse 80 | Stub |
| A trainer who checks "you must press exactly 30 times" | Mock |
| A camera | Spy |
| A **flight simulator**: real controls, and engine failure at the push of a button | Fake |

## Step by step, with real messages

HiveSpace's fake Google is a small web server of its own.

```mermaid
sequenceDiagram
    participant T as Test
    participant F as Fake IdP
    participant I as Identity (real code)

    T->>F: 1. next answer: bad_signature
    T->>I: 2. GET /connect/external/google/start
    I-->>T: 302 to the fake /authorize
    T->>F: 3. follow the redirect
    F-->>T: 302 back with a code
    T->>I: 4. callback with the code
    I->>F: 5. POST /token, real HTTP
    F-->>I: an ID token signed with the wrong key
    I-->>T: 6. 302 /signin?error=identity.external_login_failed
```

### 1. Tell the fake what to do

```http
POST /__fake/next HTTP/1.1
Content-Type: application/json

{"outcome":"bad_signature","sub":"fake-google-sub-1","email":"an@example.com","name":"An Nguyen"}
```

| Outcome | What it tests |
| :-- | :-- |
| `ok` | The normal way |
| `denied` | The user presses Cancel |
| `unverified`, `no_email` | Rules about the email |
| `bad_signature`, `wrong_audience`, `wrong_issuer`, `expired`, `wrong_nonce` | Each check of the ID token |
| `down` | Google is not available |

### 2–5. The real code runs

Identity does not know that this is a test. Only a setting, the provider's address, is different. The discovery document, the
keys, the code exchange and the signature check are all real.

### 6. Look at the result

The test checks what a user would get: a redirect with a stable error code, and **no** session cookie. It can also ask the fake
what it received (`GET /__fake/last`), for example whether PKCE was sent. That is the spy part.

## Worked example

Which double for which need? All from this repository.

| Need | Double | Kind |
| :-- | :-- | :-- |
| Google with wrong tokens | `tools/fake-idp` | Fake with controls |
| "It is 18:00 UTC on 19 November" | `FakeTimeProvider` | Fake clock |
| Users and shops without a database | `FakeSeedStore` | Fake, in memory |
| Hashing that does not take 24 ms | `FakeHasher` | Stub |
| "Was the secure generator used?" | the replaceable random source of the code generator | Spy-like |
| Constraints, versions, SQL | **none**: a real Postgres in a container | The real thing |

The last row is as important as the others. The [concurrency](concurrency-control.md) tests depend on real conflicts. An
in-memory database has none, so those tests would be green and worth nothing.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| Mock everything except the class under test | Then you test your own assumptions, and each refactoring breaks tests. |
| A fake proves that Google works | It proves that **you** handle what you believe Google does. |
| An in-memory database is nearly the same | Different constraints, transactions and SQL. |
| More doubles mean better isolation | Each one is a place where test and reality can differ. |
| Fakes need no care | A fake that is too friendly hides bugs. |

## Try it yourself

1. Run the AppHost and sign in with Google: you are talking to the fake. Set the outcome to `denied` and try again.
2. Open [FakeIdpState.cs](../../../tools/fake-idp/src/FakeIdp/FakeIdpState.cs). How does `bad_signature` use the same key id,
   and why does that matter?
3. Name one thing the real Google does that this fake does not.

# Part 2 — Reference and interview

## Variants and when to use each

| For an external HTTP service | Use when | Avoid when |
| :-- | :-- | :-- |
| Replace your own port (`IEmailSender`) | Testing your own logic | Testing the adapter itself |
| Fake HTTP handler | One simple call | Redirects, cookies, several steps |
| Stub server (WireMock) | Fixed requests and answers | The protocol has state, such as a nonce |
| Own fake server (HiveSpace) | A protocol worth testing deeply | A simple API: too much work |
| The vendor's test system | A few checks before release | Every build: slow, unstable |
| Recorded answers | Large answers that rarely change | Tokens that expire |

## Security and pitfalls

- **A fake in production would let anyone in.** It must be a separate program that is not part of the deployment, and the
  production configuration must point to the real provider.
- **A fake that says yes too often.** In FEAT-001 the fake Identity server in the gateway tests accepted **revoked** refresh
  tokens, so the logout test could not fail. The fix was to make the fake respect revocation, and then to break the real code on
  purpose and watch the test fail.
- **Drift.** The real service changes. Compare now and then.
- **Shared state between tests.** Give each test its own fake or its own data.
- **Checking calls instead of results.** "Save was called once" is true even if the wrong thing was saved.

## Compared with neighbours

| | Mock | Fake |
| :-- | :-- | :-- |
| Checks | Which calls were made | The result |
| After a refactoring | Often breaks | Usually fine |
| Cost | Low per test | High once, then low |

| | Fake IdP tests | Contract tests | Check against real Google |
| :-- | :-- | :-- | :-- |
| Proves | We handle good and bad answers | Our API keeps its promise | Our picture of Google is right |
| Runs | Every build | Every build | By hand, rarely |

## Applied in HiveSpace

**FEAT-004.** The fake is in `tools/fake-idp`. [FakeIdpApp.cs](../../../tools/fake-idp/src/FakeIdp/FakeIdpApp.cs) offers
discovery, keys, authorize and token, checks the client, the secret, the redirect address and PKCE, and has the two control
addresses. One program serves three places:

- integration tests ([GoogleSignInApiTests.cs](../../../services/identity/tests/Identity.IntegrationTests/GoogleSignInApiTests.cs),
  [GoogleUnavailableTests.cs](../../../services/identity/tests/Identity.IntegrationTests/GoogleUnavailableTests.cs));
- the local AppHost, so development needs no Google account;
- browser tests, where a cookie chooses the outcome **per browser**, so that parallel tests do not disturb each other.

It is strict where it counts: a code works once, and PKCE is verified. A fake without that check would hide a missing
`code_verifier`.

**Why not mock the OIDC handler?** Because the handler's configuration *is* the code of this feature. A wrong cookie setting or a
missing check would not show up.

**What it cannot show:** real Google screens, its rate limits and its future changes.

## Interview questions

1. **Stub, mock, fake: what is the difference?**
   <details><summary>Answer</summary>

   A **stub** gives fixed answers. A **mock** also checks that the expected calls were made. A **fake** is a working, simpler
   implementation, such as an in-memory store or a small server. I prefer fakes and checks on results, because mocks tie the
   test to the implementation.
   </details>

2. **How do you test Google sign-in?**
   <details><summary>Answer</summary>

   With a small OIDC server that behaves like Google over real HTTP and can produce errors on command: wrong signature,
   audience, issuer, nonce, expired, denied, down. The application code is unchanged, only the address differs. Then one manual
   check with the real Google before release.
   </details>

3. **When should you not use a double?**
   <details><summary>Answer</summary>

   When the behaviour you test lives **in** the dependency: unique constraints, transactions, SQL, migrations. HiveSpace runs a
   real Postgres in a container for these. Also when the real thing is fast and simple, like your own value objects.
   </details>

4. **All tests are green. How do you know that a fake is not lying?**
   <details><summary>Answer</summary>

   Break the production code on purpose and see whether a test fails (a mutation check). That is how we found that the fake
   Identity accepted revoked tokens. Keep fakes strict, and compare them with the real service from time to time.
   </details>

5. **How do you test "the link expires after 24 hours"?**
   <details><summary>Answer</summary>

   Do not wait and do not change the system clock. Inject the clock (`TimeProvider`), move the fake clock forward by 24 hours,
   and check just before and exactly at the limit.
   </details>

## References

- [Martin Fowler: Mocks Aren't Stubs](https://martinfowler.com/articles/mocksArentStubs.html) — the classic text on the terms and the two styles.
- [Martin Fowler: TestDouble](https://martinfowler.com/bliki/TestDouble.html) — the five words on one page.
- [Testcontainers for .NET](https://dotnet.testcontainers.org/) — real databases in tests.
- [Microsoft: FakeTimeProvider](https://learn.microsoft.com/dotnet/core/extensions/timeprovider-testing) — controlling time in .NET tests.
- [Software Engineering at Google, chapter 13](https://abseil.io/resources/swe-book/html/ch13.html) — prefer real parts, then fakes, then mocks.
