# Optimistic UI

> Related: [i18n](i18n.md) · [concurrency-control](concurrency-control.md) · [put-vs-patch](put-vs-patch.md)
> Applied in: [FEAT-002](../features/FEAT-002-profile-and-language.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

The screen shows the result of a click **immediately**, before the server has confirmed it, and deals with the rare failure
afterwards.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Latency** | The time between the click and the server's answer. |
| **Pessimistic UI** | Wait for the answer, then change the screen. The usual way. |
| **Rollback** | Put the old state back after a failure. |
| **Toast** | A small message that appears and goes away. |
| **Stale response** | An answer to an older request that arrives late. |

## The story: life without it

An is on a slow mobile network. She taps the language switch: English. Nothing happens for two seconds. She taps again.
Now two requests are on the way, and she is not sure what she will get.

The server would have said yes in 999 of 1000 cases. Everybody waits for the one.

What we want instead: the language changes under her finger, and only if something goes wrong does she hear about it.

## The idea in plain words

You hand a letter to the receptionist and walk on. You do not wait until the recipient has read it. If the address was
wrong, someone calls you.

| Letter | Optimistic UI |
| :-- | :-- |
| Walking on | Updating the screen at once |
| The post travels | The request in the background |
| "It came back" | The error path |
| You would **not** do this with a signed contract | Payments wait for confirmation |

## Step by step, with real messages

```mermaid
sequenceDiagram
    actor U as An
    participant P as Page
    participant S as Server

    U->>P: choose English
    P->>P: 1. switch the texts now
    P->>S: 2. PUT /v1/me/profile/language
    alt it worked
        S-->>P: 200, nothing more to show
    else it failed
        S-->>P: error
        P->>U: 3. toast: not saved to your profile
    end
```

### 1. Change the screen

```ts
setLocale(i18n.locale, value)
```

No `await` before it. A visitor who is not signed in is finished here.

### 2. Save in the background

```http
PUT /v1/me/profile/language HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"language":"en"}
```

### 3. Decide what a failure means

| Answer | What HiveSpace does | Why |
| :-- | :-- | :-- |
| 200 | Refreshes the session | The token carries the language too |
| 401 | Marks the user as signed out | The session has ended |
| Anything else | Shows a toast and **keeps** English | She can read the page in the language she asked for |

## Worked example

Two quick clicks, with the answers in the wrong order. The server saved EN first, then VI.

| Time | Event | Screen if you trust the **last answer** | Screen if you trust the **last click** |
| :-- | :-- | :-- | :-- |
| 0 ms | click EN | EN | EN |
| 200 ms | click VI | VI | VI |
| 450 ms | answer "VI saved" | VI | VI |
| 900 ms | answer "EN saved" (late) | **EN**, wrong | VI |

So an old answer must never overwrite a newer click. Ignore answers that do not belong to the latest request, or block the
control while one is running.

HiveSpace never takes the language from the save's answer, so the table's mistake cannot happen that way. But a second click
is **not** blocked: the `busy` flag only sets `aria-busy` on the profile page. Two quick clicks send two requests, and if the
server handles them in the wrong order, the profile keeps the older choice.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| It makes the server faster | It only hides the waiting. |
| You must always roll back | Ask what the user would want. Keeping the choice can be better. |
| It suits every action | Not where failure is likely, or costly: payment, stock, deletion. |
| Failures are rare, so ignore them | Then the user believes something that is not true. |

## Try it yourself

1. Signed in, open DevTools → Network, choose "Slow 3G" and change the language. Then choose "Offline" and change it again.
   What does the page say? What happens after a reload when you are back online?
2. Find in [useLanguagePreference.ts](../../../web/apps/storefront/src/features/profile/useLanguagePreference.ts) the line
   that would have to change for a rollback.
3. Decide for "add to cart", "pay" and "like": optimistic or not? Give one reason each.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| Optimistic with rollback | Like button, cart quantity | The old state would confuse the user |
| Optimistic, keep and tell (HiveSpace) | The change is useful locally even if not saved | The server must be the truth |
| Pessimistic with a spinner | Payment, orders, deletion, validation | Tiny, frequent actions |
| Undo window ("Message sent. Undo") | Actions that are hard to reverse | Immediate effects are needed |
| Local first, sync later | Offline apps | You do not want to solve merge conflicts |

## Security and pitfalls

- **Success shown for something that did not happen.** Never for money or permissions.
- **Temporary ids.** A new item has no server id yet. Replace it when the answer comes.
- **Double clicks.** Make the request idempotent or disable the control.
- **Navigating away** before the failure arrives: the toast must live outside the page.
- **Screen readers** need to be told about a later failure (`aria-live`).

## Compared with neighbours

| | Optimistic UI | Optimistic concurrency |
| :-- | :-- | :-- |
| Where | The browser | The database |
| Assumes | The server will say yes | Nobody else changed the row |
| On failure | Tell or roll back | Read again and retry |

The shared idea is the word: assume success, and check at the end.

## Applied in HiveSpace

**FEAT-002.** [useLanguagePreference.ts:18-33](../../../web/apps/storefront/src/features/profile/useLanguagePreference.ts#L18)
serves both the header switcher and the profile page. FR-LOC-002 asks for "switch the UI at once and save".

**Different from the textbook: no rollback.** On an error the new language stays on this device and the toast says it was not
saved. Switching back would punish the user for a network problem. The cost is that browser and profile now disagree. At the
next start the profile wins ([App.vue](../../../web/apps/storefront/src/app/App.vue)), so the old language returns.

**Not everywhere.** The profile form waits for the server, because validation can say no.

## Interview questions

1. **What is optimistic UI, and when do you use it?**
   <details><summary>Answer</summary>

   Update the screen before the server confirms. Use it when success is very likely, the effect is easy to reverse, and speed
   matters. Do not use it for payments, stock or anything with real validation.
   </details>

2. **The save fails. Roll back or not?**
   <details><summary>Answer</summary>

   It depends on who owns the truth. A like counter must roll back. A language choice is useful locally, so HiveSpace keeps it
   and says that the profile was not updated. In both cases the user must be told.
   </details>

3. **The user clicks three times quickly. What can go wrong?**
   <details><summary>Answer</summary>

   Answers can arrive out of order, and an old one overwrites the newest choice. Keep a request counter and ignore old answers,
   cancel the earlier request with `AbortController`, or disable the control while saving. Note that cancelling does not undo
   what the server already did.
   </details>

4. **Optimistic UI versus optimistic concurrency?**
   <details><summary>Answer</summary>

   Same attitude, different layer. The first is about hiding latency from a person. The second detects conflicting writes with
   a version check. An app can use both: show the edit at once, send the version, and handle a 409 by showing the newer data.
   </details>

## References

- [React: useOptimistic](https://react.dev/reference/react/useOptimistic) — the pattern as a library feature, with rollback.
- [TanStack Query: optimistic updates](https://tanstack.com/query/latest/docs/framework/vue/guides/optimistic-updates) — snapshot, update, roll back.
- [Nielsen Norman Group: response time limits](https://www.nngroup.com/articles/response-times-3-important-limits/) — why 0.1 s feels instant and 1 s does not.
- [MDN: AbortController](https://developer.mozilla.org/en-US/docs/Web/API/AbortController) — cancelling an older request.
