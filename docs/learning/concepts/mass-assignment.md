# Mass assignment (over-posting)

> Related: [object-level-authorization](object-level-authorization.md) · [put-vs-patch](put-vs-patch.md) · [value-objects](value-objects.md)
> Applied in: [FEAT-002](../features/FEAT-002-profile-and-language.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Mass assignment is when an API copies **every field the client sends** onto a database record, so a user can set
fields they were never meant to control, such as their role, their verified flag or their balance, just by adding them
to the JSON.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Request body** | The data sent with a `POST` or `PUT`, usually JSON: `{"displayName":"An"}`. The client controls every byte of it. |
| **Model binding / deserialisation** | The framework turning JSON into an object in your code. ASP.NET, Spring and Rails all do it automatically. |
| **Entity** | The class that maps to a database table (`User` with `Id`, `Email`, `Role`, `IsVerified`...). |
| **DTO (data transfer object)** | A small class made only for one request or response, with exactly the fields that endpoint accepts. |
| **Allow-list / deny-list** | Allow-list: "only these fields are accepted". Deny-list: "everything except these". Allow-lists are safer because new fields are blocked by default. |
| **Read-only field** | A field the user may see but not change through this endpoint (HiveSpace: email on the profile). |
| **Over-posting** | ASP.NET's name for sending more fields than the form showed. Same thing. |

## The story: life without it

**QuickShop**'s "edit profile" endpoint binds the JSON straight onto the database entity:

```csharp
app.MapPut("/api/users/me", async (User input, Db db, ClaimsPrincipal me) =>
{
    var user = await db.Users.FindAsync(me.GetUserId());
    db.Entry(user).CurrentValues.SetValues(input);   // copy every property from the request
    await db.SaveChangesAsync();
});
```

The profile form only shows **name** and **phone**. But `User` also has `Role`, `IsEmailVerified`, `Email`,
`WalletBalance`. An attacker opens DevTools and sends:

```json
{ "displayName": "Lan", "phone": "0912345678",
  "role": "Admin", "isEmailVerified": true, "walletBalance": 1000000 }
```

The framework happily binds all five fields, and the attacker is now an admin with a verified email and a full wallet.

This is a real, famous bug class: in 2012 someone used it on GitHub (a Rails app) to add his own SSH key to another
organisation's repository.

A quieter variant: the endpoint uses a DTO without `email`, so `{"email":"new@x.com"}` is **silently dropped**. Nothing
breaks, but the user sees "Saved" and believes the email changed. That's a correctness bug and a support headache.

What we want instead:

1. The endpoint accepts an **explicit list** of fields.
2. Sensitive fields can only change through their own protected flows (change email with verification; roles by an
   admin).
3. Unexpected fields are **rejected with a clear error**, not silently bound or silently ignored.

## The idea in plain words

A **bank form**: the "change your address" form has boxes for street and city. If you write "and add 1,000,000 to my
balance" in the margin, the clerk doesn't do it. A good clerk hands the form back: "this field isn't part of this
form". The form decides what can change, not what you write on it.

| Bank form | API |
| :-- | :-- |
| The printed boxes | The DTO / allow-list of accepted fields |
| Writing in the margin | Extra JSON keys (`role`, `email`) |
| A clerk copying everything | Binding the body onto the entity |
| A clerk handing it back | `400` with a field error for each unknown key |
| A separate "change your email" counter | A dedicated endpoint with its own checks |

## Step by step, with real messages

### The safe shape

1. Define exactly what the endpoint accepts (contract: `additionalProperties: false` in OpenAPI).
2. Read the request into that shape, not into the entity.
3. Reject unknown keys, with a specific error code for known-but-read-only fields.
4. Validate each accepted field.
5. Copy **named** fields onto the entity in domain code (`user.UpdateProfile(name, phone, gender, dob)`).

### What HiveSpace sends back

```http
PUT /v1/me/profile HTTP/1.1
Content-Type: application/json

{"displayName":"Lan","phone":"12345","gender":"female","dateOfBirth":null,"email":"new@example.com","role":"Seller"}
```

```http
HTTP/1.1 400 Bad Request
Content-Type: application/json

{
  "code": "common.validation_failed",
  "message": "...",
  "details": [
    { "field": "email", "code": "identity.email_read_only" },
    { "field": "role",  "code": "common.validation_failed" },
    { "field": "phone", "code": "identity.phone_invalid" }
  ]
}
```

(The response body is shortened; the exact error shape is in `contracts/openapi`.)

| Part | Why |
| :-- | :-- |
| `email` → `identity.email_read_only` | The UI can say "email can't be changed here" instead of a generic error |
| `role` → `common.validation_failed` | Any key outside the contract is an error, so nothing is silently ignored |
| All errors in one response | The user fixes everything at once; nothing is saved |

## Worked example

How the three approaches handle the attacker's body `{"displayName":"Lan","role":"Admin"}`:

| Approach | Result |
| :-- | :-- |
| Bind to the entity | `role` becomes `Admin`: **vulnerable** |
| Bind to a DTO without `role` | `role` silently dropped: safe, but the client never learns it was wrong |
| Read the raw JSON, compare keys to an allow-list (HiveSpace) | `400`, `details: [{field: role, ...}]`: safe and explicit |

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "The form doesn't show the field, so users can't send it." | The client controls the whole request. Assume every field of the entity will be tried. |
| "We use a DTO, so we're done." | Mostly. But reusing one DTO for create, update and admin endpoints puts admin-only fields back. One DTO per use case. |
| "Ignoring unknown fields is fine." | Safe, but it hides client bugs and confuses users. Rejecting is clearer for update APIs. (For public APIs that evolve, ignoring unknowns can be a deliberate compatibility choice.) |
| "It's a Rails/PHP problem." | Any framework with automatic binding has it: ASP.NET, Spring, Express with an ORM, Django. |

## Try it yourself

1. Signed in at http://localhost:5080, in the DevTools Console:
   ```js
   fetch("/v1/me/profile", { method: "PUT", headers: { "Content-Type": "application/json", "X-HS-CSRF": "1" },
     body: JSON.stringify({ displayName: "Lan", phone: null, gender: null, dateOfBirth: null, email: "x@y.z" }) })
     .then(r => r.json()).then(console.log)
   ```
   Predict the `details` array first.
2. Remove the `dateOfBirth` key and send again: a missing key is an error too, because PUT carries the whole
   representation ([put-vs-patch](put-vs-patch.md)).
3. Read [MeEndpoints.cs:114-149](../../../services/identity/src/Identity.Api/Endpoints/MeEndpoints.cs) and find the
   allow-list.

# Part 2 — Reference and interview

## Variants and when to use each

| Defence | Use when |
| :-- | :-- |
| **Input DTO per use case** | Always; the baseline |
| **Explicit allow-list** (`[Bind("Name,Phone")]`, Rails strong parameters `permit`) | Framework-level binding onto models is unavoidable |
| **Reject unknown fields** (`additionalProperties: false`, `JsonUnmappedMemberHandling.Disallow` in .NET 8+, raw-JSON key check) | Update APIs where silent drops confuse users |
| **Domain methods instead of setters** (`user.UpdateProfile(...)`) | Rich domain models; makes "what may change together" explicit |
| **Separate endpoints for sensitive fields** | Email, password, roles, money |

## Security and pitfalls

| Pitfall | Effect | Defence |
| :-- | :-- | :-- |
| Binding to the entity | Privilege escalation, data tampering | DTOs and domain methods |
| Shared DTO between user and admin endpoints | Admin fields writable by users | One DTO per endpoint |
| Nested objects bound automatically (`address.ownerId`) | Reassigning ownership of child records | Allow-list nested fields too |
| Response returns the entity | Leaks fields (password hash, internal flags), OWASP API3 "excessive data exposure" | Response DTOs as allow-lists |
| Deny-list | A new sensitive column is writable by default | Allow-lists |

## Compared with neighbours

| | Mass assignment | BOLA ([object-level-authorization](object-level-authorization.md)) |
| :-- | :-- | :-- |
| Attacker changes | **Which fields** of their own record | **Which record** |
| Example | `"role":"Admin"` on my profile | `PUT /users/43` instead of `/users/42` |
| OWASP API Top 10 2023 | API3 Broken Object Property Level Authorization | API1 Broken Object Level Authorization |

## Applied in HiveSpace

**FEAT-002 — profile and language.**
- `PUT /v1/me/profile` reads the body as a raw `JsonElement`, compares keys with the allow-list `displayName, phone,
  gender, dateOfBirth`, and turns every other key into a field error. `email` gets its own code
  `identity.email_read_only` (FR-PROF-004)
  ([MeEndpoints.cs:26-27, 114-149](../../../services/identity/src/Identity.Api/Endpoints/MeEndpoints.cs),
  [UpdateMyProfileHandler.cs:27-32](../../../services/identity/src/Identity.Application/Features/Profile/UpdateMyProfileHandler.cs)).
- The contract says the same thing: `ProfileUpdate` has `additionalProperties: false`
  ([identity.yaml](../../../contracts/openapi/identity.yaml)).
- The entity changes only through `User.UpdateProfile(...)` with named value objects
  ([User.cs:92-116](../../../services/identity/src/Identity.Domain/Users/User.cs)); there are no public setters for
  email or roles.
- Email, password and roles each have their own flow: password change (FEAT-003), seller role (FEAT-009).
- Tested by `ProfileApiTests.Ac4` (email in the body → 400, email unchanged).

## Interview questions

1. **What is mass assignment, and how do you prevent it?**
   <details><summary>Answer</summary>

   Automatic binding copies client-supplied fields onto a model, letting users set fields the UI never offered (role,
   verified flag, balance). Prevent it with input DTOs per use case (an allow-list), domain methods that change named
   fields, separate protected endpoints for sensitive data, and ideally reject unknown fields. Never bind requests
   directly onto entities.
   </details>

2. **Ignore or reject unknown fields?**
   <details><summary>Answer</summary>

   Both are safe if you use a DTO. **Rejecting** gives clients clear feedback and catches bugs (a renamed field, a
   user trying to change their email), which suits update APIs like HiveSpace's profile. **Ignoring** is kinder to
   evolving public APIs, where old clients may send fields a newer server dropped (Postel's law). Pick per API and
   document it in the contract (`additionalProperties`).
   </details>

3. **How does HiveSpace stop a user from changing their email through the profile API?**
   <details><summary>Answer</summary>

   The body is read as raw JSON and every key is checked against the allow-list. `email` produces
   `{field: email, code: identity.email_read_only}` inside a `400 common.validation_failed`, and nothing is saved. A
   typed DTO would have dropped it silently; the design wanted the user to be told. The contract (`ProfileUpdate`,
   `additionalProperties: false`) and `ProfileApiTests.Ac4` pin the behaviour.
   </details>

4. **Mass assignment vs IDOR?**
   <details><summary>Answer</summary>

   IDOR/BOLA: you touch **another record** (change the id). Mass assignment: you change **forbidden fields** of a
   record you may edit. OWASP's 2023 list files mass assignment under API3 (object **property** level authorization)
   and IDOR under API1 (object level).
   </details>

## References

Start here:
- [OWASP Mass Assignment Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Mass_Assignment_Cheat_Sheet.html) — framework-by-framework defences.
- [OWASP API Security Top 10 2023 — API3 Broken Object Property Level Authorization](https://owasp.org/API-Security/editions/2023/en/0xa3-broken-object-property-level-authorization/).

More:
- [ASP.NET Core — Prevent over-posting](https://learn.microsoft.com/aspnet/core/data/ef-rp/crud#overposting).
- [.NET — Handle unmapped JSON members](https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/missing-members) — `JsonUnmappedMemberHandling.Disallow`.
