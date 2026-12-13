# Value objects and validation

> Related: [mass-assignment](mass-assignment.md) · [time-zones](time-zones.md) · [contract-first-api](contract-first-api.md)
> Applied in: [FEAT-002](../features/FEAT-002-profile-and-language.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

A value object is a small type, such as `PhoneNumber` or `Money`, that **cannot exist with a wrong value**, so the rest of
the code never has to check it again.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Primitive** | A basic type: `string`, `int`. |
| **Entity** | A thing with an identity that stays the same while its data changes: user `an-123`. |
| **Value object** | A thing that *is* its value. Two with equal values are the same. |
| **Immutable** | Cannot change after it is created. |
| **Invariant** | A rule that is always true. |
| **Normalise** | Turn different ways of writing the same thing into one form. |
| **Parse** | Turn raw input into a stronger type, or say why it is not possible. |

## The story: life without it

In Nam's shop a phone number is a `string`. The profile page checks it with a regular expression. The checkout checks it
with a slightly different one. The import script forgets.

1. The database now holds `0912345678`, `+84912345678`, `0912 345 678` and `n/a`.
2. "Is this number already used?" says no, because the strings differ.
3. `Ship(string name, string phone, string address)` is called with name and phone swapped. It compiles.

What we want instead: one place that decides what a phone number is, one form in storage, and a compiler that notices a
mix-up.

## The idea in plain words

At the airport, security checks you **once**. After that you are in the "cleared" area and the shops do not search you
again.

| Airport | Code |
| :-- | :-- |
| The street | Raw input: `string?` |
| The security check | `PhoneNumber.Create(raw)` |
| The cleared area | Any method that takes a `PhoneNumber` |
| No side door | A private constructor |
| Sent back with a reason | A `Violation` with a field and a code |

## Step by step, with real messages

### 1. Raw input arrives

```http
PUT /v1/me/profile HTTP/1.1
Content-Type: application/json
X-HS-CSRF: 1

{"displayName":"","phone":"12345","gender":"x","dateOfBirth":"2030-01-01"}
```

### 2. Each field is turned into a type, or a reason

```csharp
public static (PhoneNumber? Phone, Violation? Violation) Create(string? raw, string field = "phone")
{
    var compact = Separators().Replace(raw ?? string.Empty, string.Empty);   // remove spaces, dots, dashes
    var match = Shape().Match(compact);                                      // 0… or +84…, 9 national digits
    return match.Success
        ? (new PhoneNumber("+84" + match.Groups["national"].Value), null)    // one stored form
        : (null, new Violation(field, "identity.phone_invalid"));
}
```

| Part | Why |
| :-- | :-- |
| `private` constructor | `Create` is the only way in for new values |
| Returns a reason instead of throwing | Wrong input is normal, not exceptional |
| Stores `+84…` | Equal numbers are equal strings |

### 3. All problems come back together

```http
HTTP/1.1 400 Bad Request

{"code":"common.validation_failed","message":"...","details":[
  {"field":"displayName","code":"identity.display_name_required","message":"..."},
  {"field":"phone","code":"identity.phone_invalid","message":"..."},
  {"field":"gender","code":"identity.gender_invalid","message":"..."},
  {"field":"dateOfBirth","code":"identity.date_of_birth_in_future","message":"..."}]}
```

The handler calls all four `Create` methods, collects every violation, and only then touches the database.

### 4. The entity accepts only cleared values

`User.UpdateProfile` takes a `DisplayName` and a `PhoneNumber?`, not strings. Passing raw input does not compile.

## Worked example

`PhoneNumber.Create`, traced by hand through the two expressions `[ .\-]` and `^(?:0|\+84)([235789]\d{8})$`:

| Input | After removing separators | Match | Result |
| :-- | :-- | :-- | :-- |
| `0912345678` | `0912345678` | national `912345678` | `+84912345678` |
| `+84 912-345.678` | `+84912345678` | national `912345678` | `+84912345678`, **equal to the first** |
| `84912345678` | same | no `0` or `+84` | `identity.phone_invalid` |
| `0412345678` | same | 4 is not an allowed first digit | `identity.phone_invalid` |
| `091234567` | same | one digit short | `identity.phone_invalid` |

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| Every string needs a value object | Only those with rules, a format, or a risk of mix-ups. |
| It is the same as a DTO | A DTO carries anything. A value object refuses. |
| Frontend validation makes it unnecessary | Anyone can call the API directly. |
| Equality means the same instance | It means the same value. C# `record` does this for you. |
| Validation errors should be exceptions | Expected outcomes are results; exceptions are for what should not happen. |

## Try it yourself

1. Predict the result of `PhoneNumber.Create("(091) 234 5678")`, then check with a test in
   [ProfileDomainTests.cs](../../../services/identity/tests/Identity.UnitTests/ProfileDomainTests.cs).
2. Why does `DateOfBirth.Create` get `today` as a parameter instead of asking the clock?
3. Find `Email.Normalize`. Where is it used besides creating an `Email`?

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| `Create` returning value or violation (HiveSpace) | User input, many errors at once | |
| Constructor that throws | A wrong value is a programming error | Form input: one error at a time |
| `Result<T>` with chaining | Many steps that can fail | A simple form |
| Attributes or a validation library on the DTO | Thin CRUD endpoints | Rules that the domain must always keep |
| Strongly typed ids (`UserId`) | Many ids passed around | Small services: more mapping code |

## Security and pitfalls

- **Two ways in.** Values read back from the database skip `Create` (`FromStored`). Never feed user input into it.
- **Changing a rule later.** Stored values may break the new rule. Reading them must still work.
- **Normalising too much.** `Email` keeps what the user typed and has a separate normalised form for look-ups.
- **Slow regular expressions** can be a denial-of-service hole. Keep them simple and anchored, and limit the length.
- **Rules only in code.** Repeat the important ones in the database (checks, unique indexes).

## Compared with neighbours

| | Value object | Entity | DTO |
| :-- | :-- | :-- | :-- |
| Identity | None: it is its value | An id | None |
| Can change | No | Yes | Usually yes |
| Holds rules | Yes | Yes | No |
| Example | `PhoneNumber` | `User` | `ChangePasswordRequest` |

| Layer | Checks |
| :-- | :-- |
| API edge | Shape: is it JSON, are the keys known and present |
| Value object | Format and range of one value |
| Entity or handler | Rules across values and state |
| Database | The last guard: unique, not null, checks |

## Applied in HiveSpace

**FEAT-002.** [PhoneNumber.cs](../../../services/identity/src/Identity.Domain/Users/PhoneNumber.cs) (E.164 form, D-3),
[DateOfBirth.cs](../../../services/identity/src/Identity.Domain/Users/DateOfBirth.cs) (ISO date, not in the future, at
most 120 years), `DisplayName`, `Gender`, `Language` and `Email` all share one shape: a sealed record with a static
`Create` that returns the value **or** a `Violation(field, code)`.

[UpdateMyProfileHandler.cs:22-84](../../../services/identity/src/Identity.Application/Features/Profile/UpdateMyProfileHandler.cs#L22)
collects all violations before loading the user. Codes are stable and translated at the edge ([i18n](i18n.md)).

**Where it differs from the textbook.** `User` receives value objects but stores **primitives** (`string? Phone`). That
keeps the EF Core mapping trivial, and the rule holds because the only way to set them is through typed methods.

**Elsewhere.** `Money` follows the same idea in every service: an amount without a currency does not exist (dev-standards
§5). Later features reuse the shape: `ShopName` and `PickupAddress`.

## Interview questions

1. **What is a value object, and how does it differ from an entity?**
   <details><summary>Answer</summary>

   A value object is defined by its **value**: immutable, compared by value, always valid. An entity is defined by its
   **identity** and changes over time. Two `Money(10, VND)` are the same; two users named An are not.
   </details>

2. **What is "primitive obsession"?**
   <details><summary>Answer</summary>

   Using `string` and `int` for concepts with rules. Checks are repeated or forgotten, formats differ, and arguments can be
   swapped without a compiler error. A small type puts the rule in one place and makes the signature tell the truth.
   </details>

3. **Why return violations instead of throwing?**
   <details><summary>Answer</summary>

   Wrong input is expected, and the user wants **all** mistakes at once, while an exception stops at the first. It also
   keeps the domain free of HTTP. HiveSpace throws one `ApiException` at the edge, where the result becomes a response.
   </details>

4. **"Parse, don't validate": what does it mean here?**
   <details><summary>Answer</summary>

   Validation says yes or no and leaves you with the same `string`. Parsing gives back a **stronger type** that carries the
   proof. After `Create`, a method that takes `PhoneNumber` needs no check, and the compiler makes sure nobody skipped it.
   </details>

5. **Where do you put "this email is already in use"?**
   <details><summary>Answer</summary>

   Not in the value object: it needs other data. The handler can check first for a friendly answer, but the real guarantee
   is the **unique index**, because two requests can pass the check together. See [concurrency-control](concurrency-control.md).
   </details>

## References

- [Martin Fowler: ValueObject](https://martinfowler.com/bliki/ValueObject.html) — the short definition.
- [Microsoft: implementing value objects](https://learn.microsoft.com/dotnet/architecture/microservices/microservice-ddd-cqrs-patterns/implement-value-objects) — C# and EF Core.
- [Alexis King: Parse, don't validate](https://lexi-lambda.github.io/blog/2019/11/05/parse-don-t-validate/) — the idea behind `Create`.
- [OWASP Input Validation Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Input_Validation_Cheat_Sheet.html) — server-side rules.
