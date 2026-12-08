# Object-level authorization (IDOR / BOLA)

> Related: [mass-assignment](mass-assignment.md) · [jwt](jwt.md) · [bff-pattern](bff-pattern.md) · [oauth2](oauth2.md)
> Applied in: [FEAT-002](../features/FEAT-002-profile-and-language.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Object-level authorization means checking, on **every** request, that the signed-in user is allowed to touch **the
specific record** they asked for, not just that they are signed in. Forgetting it is the most common API security bug:
change `42` to `43` in a URL and you see someone else's data.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Authentication** | Proving who you are. After sign-in, the server knows "this request is from user 42". |
| **Authorization** | Deciding what that user may do. There are levels: "may use the API at all", "may call this endpoint" (role), and "may touch **this** record" (object level). |
| **Object / resource** | One record the API exposes: an order, a profile, an address, a shop. Usually identified by an **id** in the URL, like `/orders/1001`. |
| **IDOR** | "Insecure Direct Object Reference": the API takes an object id from the client and uses it **directly** without checking ownership. The classic name. |
| **BOLA** | "Broken Object Level Authorization": OWASP's newer name for the same thing. It is **#1** in the OWASP API Security Top 10 (2019 and 2023). |
| **Enumeration** | Trying many ids in a row (`1000, 1001, 1002...`) to harvest data. Sequential ids make it trivial. |
| **Claim `sub`** | The user id inside the validated access token ([jwt](jwt.md)). The server can trust it because the token is signed. |
| **Header** | A key–value line sent with an HTTP request. **Any client can set any header** with a tool like `curl`. |
| **Owner** | The user a record belongs to, for example `orders.buyer_id`. |

## The story: life without it

**QuickShop** has an endpoint to show an order:

```http
GET /api/orders/1001 HTTP/1.1
Authorization: Bearer eyJ...   (token for user Lan)
```

The code:

```csharp
app.MapGet("/api/orders/{id}", async (long id, Db db) =>
    await db.Orders.FindAsync(id));   // signed in? yes, the framework checked. Done.
```

The endpoint requires a valid token, so the developer thinks it is "protected". Then:

1. Lan opens her order 1001 and notices the number in the URL.
2. She changes it to 1002. The API returns **Minh's** order: his address, phone and what he bought.
3. A script tries 1 to 50,000. The attacker downloads every order ever placed.

Nothing was "hacked": the token was valid, the API did exactly what it was told. The check that was missing is
"**does order 1002 belong to Lan?**".

A variant: the API trusts **who the client says it is**:

```http
GET /api/profile HTTP/1.1
X-User-Id: 7          ← set by the client, or "only by our gateway"
```

If any path lets a client reach the service with its own `X-User-Id` header (a misconfigured route, an internal call,
a gateway that forwards client headers), they can be anyone.

What we want instead:

1. The user's identity comes **only** from something the client can't forge (the validated token's `sub`).
2. Every access to a record checks the record's owner against that identity, or the API is designed so the user can
   only ever name their own records.
3. Unknown or foreign records look the same to the caller (usually `404`), so ids can't be probed.

## The idea in plain words

A **hotel front desk**. Showing a valid room key proves you're a guest (authentication). If you ask "give me the bill
for room 305", a good receptionist checks that **you** are in room 305 before handing it over (object-level
authorization). A better design: you ask "give me **my** bill", and the receptionist looks up your room from your key.
There's no room number for you to get wrong or fake.

| Hotel | API |
| :-- | :-- |
| Room key proves you're a guest | Valid access token |
| "Bill for room 305" | `GET /orders/305` (id chosen by the client) |
| Receptionist checks you're in 305 | `WHERE id = 305 AND buyer_id = :sub` |
| "My bill" | `GET /me/...` (id taken from the token) |
| Someone shouting "I'm room 305!" | A client-supplied `X-User-Id` header: never trust it |

## Step by step, with real messages

There are two safe designs. HiveSpace uses both, depending on the resource.

```mermaid
sequenceDiagram
    actor C as Client
    participant S as Service

    Note over C,S: Design A: "me" endpoint, no id from the client
    C->>S: GET /v1/me/profile  (Bearer token, sub = U1)
    S->>S: validate token, user = sub (U1)
    S-->>C: U1's profile. There is no way to ask for U2

    Note over C,S: Design B: id in the URL, ownership checked
    C->>S: GET /v1/orders/O9  (Bearer token, sub = U1)
    S->>S: load O9 WHERE buyer_id = U1
    S-->>C: 404 if O9 isn't U1's (same as "doesn't exist")
```

### Design A: take the user from the token ("me" endpoints)

```http
PUT /v1/me/profile HTTP/1.1
Authorization: Bearer eyJ...      (sub = 0b6f1c2e-...)
X-User-Id: 11111111-...           (attacker added this; ignored)
Content-Type: application/json

{"displayName":"An","phone":null,"gender":null,"dateOfBirth":null}
```

| Part | Why it is safe |
| :-- | :-- |
| No `{userId}` in the path | There is nothing to change to reach another user |
| User = `sub` of the **validated** token | Only Identity can sign tokens, so `sub` can't be forged |
| `X-User-Id` ignored | Headers come from the client; they are input, not identity |

### Design B: id in the URL, ownership in the query

```sql
SELECT * FROM orders WHERE id = @id AND buyer_id = @sub;   -- not: WHERE id = @id
```

- No row → `404 Not Found`, whether the order doesn't exist or belongs to someone else. Answering `403` for "exists but
  not yours" would tell an attacker which ids are real.
- Put the owner condition **in the query**, not as an `if` after loading. It is harder to forget and doesn't load other
  people's data into memory.

### Random ids help, but are not the fix

UUIDs (HiveSpace uses UUID v7) make **guessing** ids hard, but ids leak (shared links, logs, emails, other APIs). Random
ids reduce enumeration; only the ownership check prevents the attack.

## Worked example

The same attack against HiveSpace's profile API:

| Attempt | Request | Result |
| :-- | :-- | :-- |
| Change the id | There is no id: `GET /v1/me/profile` | Always returns the caller's own profile |
| Spoof the header via the gateway | `X-User-Id: <Minh>` on `PUT /v1/me/profile` | The gateway **removes** client `X-User-Id` / `X-User-Roles` before proxying; Identity ignores the header anyway |
| Call Identity directly, no token | `GET http://identity/v1/me/profile` | `401`: the `me` policy needs a valid bearer token |
| Tampered token (`sub` edited) | Token with a changed payload | `401`: signature check fails |
| Token for another API (`aud` ≠ `hivespace-api`) | Re-signed with a valid key but wrong audience | `401` |

All of these are automated in `ProfileApiTests.Ac9` and the gateway's AC-9 tests.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| "The endpoint requires login, so it's protected." | Login answers "who are you", not "is this yours". BOLA happens on fully authenticated endpoints. |
| "UUIDs fix IDOR." | They make guessing harder. A leaked id still works without an ownership check. |
| "Our gateway sets `X-User-Id`, so services can trust it." | Only if nothing can ever reach the service another way, and the gateway always strips the client's copy. Validating the token in the service removes that assumption. |
| "Return 403 for other people's records." | 403 confirms the record exists. Prefer 404 for "not yours" on private resources. |
| "Checking roles is enough." | A role says what **kind** of thing you may do ("sellers edit products"); object-level says **which** ones ("your products"). |

## Try it yourself

1. Sign in on http://localhost:5080. In DevTools → Console, run:
   `fetch("/v1/me/profile", {headers: {"X-User-Id": "00000000-0000-0000-0000-000000000000"}}).then(r => r.json())`.
   You still get your own profile.
2. Read [MeEndpoints.cs](../../../services/identity/src/Identity.Api/Endpoints/MeEndpoints.cs) and find every place
   the user id comes from. It is always `user.GetUserId()`.
3. Read [GatewayTransforms.cs:14-19](../../../gateway/src/Gateway/Proxy/GatewayTransforms.cs) and find where the
   client's `X-User-Id` is removed.
4. Design exercise: write the SQL for "seller views one order of their shop" so a seller can't see another shop's
   order.

# Part 2 — Reference and interview

## Variants and when to use each

| Approach | Use when | Watch out for |
| :-- | :-- | :-- |
| **"me" endpoints** (`/me/...`, user from token) | Resources that belong to exactly one user: profile, password, own cart | Admin views need separate endpoints with their own checks |
| **Ownership in the query** (`WHERE id = @id AND owner = @sub`) | Collections a user owns many of: orders, addresses | Every query path must include it; a shared repository method helps |
| **Policy / resource-based authorization** (ASP.NET `IAuthorizationService` with the loaded resource) | Rules beyond "owner", e.g. shop staff, admins, shared documents | Easy to forget to call; centralise |
| **Row-level security in the database** (Postgres RLS) | A safety net when many queries touch the same tables | Needs the user id passed into the DB session; harder to debug |
| **Unguessable ids** (UUID v4/v7) | Always, as defence in depth | Not a substitute for checks |

## Security and pitfalls

| Pitfall | Effect | Defence |
| :-- | :-- | :-- |
| Ownership checked on read but not on update/delete | Attacker edits or deletes others' records | Test every verb on every object endpoint |
| Trusting ids in headers or body (`X-User-Id`, `"userId"` in JSON) | Impersonation | Identity only from the validated token |
| Nested resources (`/shops/5/products/9`) checking only the parent | Product 9 of shop 6 reachable through shop 5's URL | Check the child belongs to the parent and the parent to the user |
| Different errors for "missing" vs "not yours" | Id enumeration | Same `404` for both |
| Bulk endpoints (`?ids=1,2,3`) | One check for the first id only | Filter every id by owner |
| Gateway-only enforcement | A direct call or a new route bypasses it | Services validate tokens themselves (HiveSpace architecture §8.1) |

## Compared with neighbours

| | Authentication | Function-level authorization (BFLA, OWASP API5) | Object-level authorization (BOLA, API1) | Property-level (API3) |
| :-- | :-- | :-- | :-- | :-- |
| Question | Who are you? | May you call this endpoint? | May you touch **this** record? | May you read/write **this field**? |
| HiveSpace example | Token validation | `SellerPolicy` requires `role=Seller` | Profile = `sub`; shop = the seller's own | `email` is read-only ([mass-assignment](mass-assignment.md)) |

## Applied in HiveSpace

**FEAT-002 — profile and language.**
- Every `/v1/me/*` handler takes the user from `user.GetUserId()`, the validated token's `sub`; there is no id in the
  path ([MeEndpoints.cs:17-52](../../../services/identity/src/Identity.Api/Endpoints/MeEndpoints.cs)). The design
  calls this decision D-5: trusting `X-User-Id` from the gateway was explicitly rejected.
- The `me` policy accepts only the bearer-token scheme, never the `hs.idp` cookie, so a browser that is signed in to
  Identity can't call the API with its cookie alone (CSRF-style abuse)
  ([Program.cs:38-42](../../../services/identity/src/Identity.Api/Program.cs)).
- The gateway removes client-sent `X-User-Id`, `X-User-Roles` and `Authorization` before proxying, then sets its own
  ([GatewayTransforms.cs:14-19](../../../gateway/src/Gateway/Proxy/GatewayTransforms.cs)).
- Tests: `ProfileApiTests.Ac9` sends no token, a tampered token, a wrong-audience token and a spoofed `X-User-Id`
  ([ProfileApiTests.cs](../../../services/identity/tests/Identity.IntegrationTests/ProfileApiTests.cs)).
- Later features use the same rule: shop endpoints also take the seller from the token
  ([ShopEndpoints.cs](../../../services/identity/src/Identity.Api/Endpoints/ShopEndpoints.cs)), plus a role check.

## Interview questions

1. **What is BOLA/IDOR and why is it #1 in the OWASP API Top 10?**
   <details><summary>Answer</summary>

   The API accepts an object id from the client and returns or changes that object without checking the caller may
   access it. It's #1 because it's everywhere (every endpoint with an id), easy to exploit (change a number) and
   invisible to authentication-only testing: the requests are fully authenticated. Frameworks can check "signed in"
   and "has role", but only your code knows who owns record 1002.
   </details>

2. **How do you design an API so IDOR is impossible for user-owned data?**
   <details><summary>Answer</summary>

   Don't let the client name the owner. Use `/me/...` endpoints where the user comes from the validated token's `sub`,
   and for collections add the owner to every query (`WHERE id = @id AND owner_id = @sub`), ideally in a shared
   repository method so it can't be forgotten. Return 404 for records that aren't yours. HiveSpace's profile endpoints
   have no user id in the URL at all.
   </details>

3. **Your gateway already authenticates users and sets `X-User-Id`. Why not just trust that in the services?**
   <details><summary>Answer</summary>

   It makes the gateway a single point of trust: any other path into the service (a misrouted endpoint, an internal
   caller, a future gateway bug, a missing header strip) turns a client-chosen header into full impersonation. A signed
   token can be verified by each service locally at almost no cost, so services can't be fooled by headers. HiveSpace
   strips the headers at the gateway **and** has Identity validate the token (defence in depth).
   </details>

4. **403 or 404 when a user asks for someone else's order?**
   <details><summary>Answer</summary>

   Usually **404**: it gives the same answer as for a non-existent id, so attackers can't learn which ids exist. 403 is
   fine when the existence isn't secret (a public product the user just can't edit) or the UI needs to say "you don't
   have access". Be consistent within an API.
   </details>

5. **Are UUIDs enough to stop enumeration?**
   <details><summary>Answer</summary>

   They stop **guessing**, which is useful defence in depth (sequential ids also leak business volume). But ids leak
   through URLs, emails, logs, referrers and other endpoints, so a UUID without an ownership check is still BOLA. Note
   that UUID v7 (which HiveSpace uses) is time-ordered: the first part is a timestamp, so it is more predictable than
   v4, but still has 74 random bits.
   </details>

## References

Start here:
- [OWASP API Security Top 10 2023 — API1 Broken Object Level Authorization](https://owasp.org/API-Security/editions/2023/en/0xa1-broken-object-level-authorization/) — examples and prevention.
- [OWASP Insecure Direct Object Reference Prevention Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Insecure_Direct_Object_Reference_Prevention_Cheat_Sheet.html).

More:
- [OWASP API Security Top 10 2023 — API3 Broken Object Property Level Authorization](https://owasp.org/API-Security/editions/2023/en/0xa3-broken-object-property-level-authorization/) — the field-level neighbour.
- [OWASP API Security Top 10 2023 — API5 Broken Function Level Authorization](https://owasp.org/API-Security/editions/2023/en/0xa5-broken-function-level-authorization/).
- [ASP.NET Core resource-based authorization](https://learn.microsoft.com/aspnet/core/security/authorization/resourcebased) — checking against the loaded object.
- [RFC 9562 — UUIDs (v7)](https://www.rfc-editor.org/rfc/rfc9562) — the layout of time-ordered ids.
