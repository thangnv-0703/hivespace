# PUT vs PATCH, and idempotency

> Related: [mass-assignment](mass-assignment.md) · [contract-first-api](contract-first-api.md) · [idempotent-consumer](idempotent-consumer.md) · [concurrency-control](concurrency-control.md)
> Applied in: [FEAT-002](../features/FEAT-002-profile-and-language.md), [FEAT-003](../features/FEAT-003-change-password.md), [FEAT-005](../features/FEAT-005-account-hardening.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

**PUT** means "make the resource look exactly like this", **PATCH** means "apply these changes to it".

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Resource** | A thing with an address: `/v1/me/profile`. |
| **Representation** | The resource written down, here as JSON. |
| **Idempotent** | Sending the request twice leaves the **server** in the same state as sending it once. |
| **Safe** | Changes nothing at all, like GET. |
| **Sub-resource** | A part with its own address: `/v1/me/profile/language`. |
| **Absent vs null** | The key is not there at all, or it is there with the value `null`. In JSON these are different. |

## The story: life without it

Nam builds "edit profile". The body is whatever the form sends, and the server updates what it finds.

An wants to remove her phone number. The form sends `{"displayName":"An"}`. Does the missing `phone` mean "leave it" or
"delete it"? The server leaves it, and An cannot remove her number. Nam changes the rule to "missing means delete". The
next day the mobile app, which does not know about `phone`, deletes everyone's number.

What we want instead: a rule, agreed in the contract, for what a missing field means, and requests that are safe to send
again after a timeout.

## The idea in plain words

| Painting a room | HTTP |
| :-- | :-- |
| "The walls must be white, the door blue." | PUT: the full final state |
| Saying it twice changes nothing | Idempotent |
| "Paint the door blue." | PATCH: one change |
| "Add one more coat." | A change that is **not** idempotent |
| "Just the door, please": a separate order form for the door | PUT on a sub-resource |

## Step by step, with real messages

### 1. PUT the whole profile

```http
PUT /v1/me/profile HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"displayName":"An Nguyen","phone":null,"gender":"female","dateOfBirth":"1998-04-12"}
```

| Field | Meaning |
| :-- | :-- |
| `"phone": null` | Explicitly: no phone. This removes it |
| A missing `phone` | **An error**, not a guess |
| An extra `email` | An error: that field cannot be edited here |

### 2. What a missing field gets

```http
HTTP/1.1 400 Bad Request
Content-Type: application/json

{"code":"common.validation_failed","message":"...","details":[{"field":"phone","code":"common.validation_failed","message":"..."}]}
```

### 3. Change only one thing

The language switcher does not know the phone number and should not need it. It has its own address:

```http
PUT /v1/me/profile/language HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"language":"en"}
```

```http
HTTP/1.1 200 OK

{"language":"en"}
```

Still PUT: this is the **complete** representation of a very small resource.

### 4. The same change as PATCH (for comparison, HiveSpace does not do this)

```http
PATCH /v1/me/profile HTTP/1.1
Content-Type: application/merge-patch+json

{"phone":null}
```

In JSON Merge Patch, `null` means "remove" and absent means "keep".

## Worked example

The network drops the answer, so the client sends the request again. Stored value before: `stock = 10`.

| Request | After 1st | After 2nd | Idempotent |
| :-- | :-- | :-- | :-- |
| `PUT /stock {"value": 7}` | 7 | 7 | yes |
| `PATCH` merge patch `{"value": 7}` | 7 | 7 | in effect yes, but PATCH does not **promise** it |
| `PATCH` with "subtract 3" | 7 | **4** | no |
| `POST /adjustments {"delta": -3}` | 7 | **4** | no |
| `DELETE /items/5` | gone (204) | gone (404) | yes: the answers differ, the state does not |

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| Idempotent means "same response" | It means same **state**. A second DELETE may say 404. |
| PATCH is the modern PUT | They mean different things. Many "PATCH" endpoints are undefined partial updates. |
| PATCH is never idempotent | It can be, but the method does not guarantee it. |
| PUT is only for creating at a known URL | It creates **or** replaces. |
| PUT makes parallel edits safe | No: the last one wins. Use a version or `If-Match`. |

## Try it yourself

1. Signed in on the storefront, run this in the Console and read the error, then add `"phone": null` and the others:

   ```js
   await (await fetch('/v1/me/profile', { method: 'PUT', headers: { 'Content-Type': 'application/json', 'X-HS-CSRF': '1' }, body: '{"displayName":"An"}' })).json()
   ```
2. Send the same language PUT twice. Does a second event appear? See the worked example in
   [event-carried-state-transfer](event-carried-state-transfer.md).
3. Add a `patch:` operation to a spec in `contracts/openapi/`, run Spectral, read the message, then undo it.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| PUT full representation | Small resources edited in one form | Huge documents |
| PUT on a sub-resource (HiveSpace) | One part changes on its own | It would create dozens of tiny endpoints |
| PATCH with JSON Merge Patch (RFC 7396) | Simple partial updates | You need a real `null` value, or to change one array item |
| PATCH with JSON Patch (RFC 6902) | Precise edits and arrays, with `test` checks | Simple forms: clumsy |
| POST for an action (`/orders/5/cancel`) | A business action with rules, not an edit | Plain data changes |

## Security and pitfalls

- **Quietly ignoring unknown fields** hides client mistakes and invites [mass assignment](mass-assignment.md).
- **Old clients and PUT.** A client that does not know a new optional field will omit it. HiveSpace answers with an
  error, so nothing is deleted by accident, but the old client must be updated.
- **Lost updates.** Two tabs each send the full profile. Protect with an ETag and `If-Match` when it matters.
- **Retrying something not idempotent.** Use an idempotency key for payments and orders.

## Compared with neighbours

| Method | Safe | Idempotent | Meaning |
| :-- | :-- | :-- | :-- |
| GET | yes | yes | Read |
| PUT | no | yes | Replace or create at this address |
| PATCH | no | not promised | Change part |
| POST | no | no | Process this; often "create" |
| DELETE | no | yes | Remove |

## Applied in HiveSpace

**The rule.** Updates use PUT, never PATCH ([dev-standards §6, rule 7](../../dev-standards.md)), and CI enforces it: the
Spectral rule `hs-no-patch` fails any spec with a `patch` operation
([.spectral.yaml](../../../contracts/.spectral.yaml)). Why: one clear meaning, idempotent by definition, and no
"absent or null?" question.

**FEAT-002.** The profile endpoint reads raw JSON so that it can **see** unknown and missing keys
([MeEndpoints.cs:114-149](../../../services/identity/src/Identity.Api/Endpoints/MeEndpoints.cs#L114)). Language is a
sub-resource (lines 44-52). Saving the same language twice changes nothing and sends no event.

**FEAT-003: where the theory bends.** `PUT /v1/me/password` is **not** idempotent. After the first call the current
password is different, so a retry fails with "current password is wrong". The UI never retries it.

**FEAT-005.** `PUT /v1/me/password/initial` sets a first password. A second call gets `409 identity.password_already_set`.
The state stays the same; only the answer differs.

## Interview questions

1. **PUT or PATCH, and which is idempotent?**
   <details><summary>Answer</summary>

   PUT **replaces** the resource with the representation you send and is idempotent by definition. PATCH applies a
   **partial** change described by its media type, and idempotency is not guaranteed. PUT answers "what does a missing
   field mean?" clearly; PATCH must define it.
   </details>

2. **How do you update one field in an API that forbids PATCH?**
   <details><summary>Answer</summary>

   Give that part its own address and PUT it: `PUT /v1/me/profile/language`. It stays a complete representation, and it
   can have its own rules and events. If the change is a business action, a POST to an action resource is clearer.
   </details>

3. **The client got a timeout on a PUT. Can it retry?**
   <details><summary>Answer</summary>

   Yes in general. Two cautions: a retry can overwrite someone else's newer change (use `If-Match`), and some PUTs are not
   truly idempotent, like change password, where the retry fails because the first one worked. The client then should not
   show "failed" without checking.
   </details>

4. **How do you tell "absent" from "null" in .NET?**
   <details><summary>Answer</summary>

   A plain record cannot: both become `null`. Read a `JsonElement` and check `TryGetProperty`, or use an "optional"
   wrapper type. HiveSpace reads `JsonElement`, so missing keys and unknown keys both become field errors.
   </details>

## References

- [RFC 9110 §9.2.2](https://www.rfc-editor.org/rfc/rfc9110#section-9.2.2) — idempotent methods; [§9.3.4](https://www.rfc-editor.org/rfc/rfc9110#section-9.3.4) — PUT.
- [RFC 5789](https://www.rfc-editor.org/rfc/rfc5789) — PATCH.
- [RFC 7396](https://www.rfc-editor.org/rfc/rfc7396) — JSON Merge Patch. [RFC 6902](https://www.rfc-editor.org/rfc/rfc6902) — JSON Patch.
