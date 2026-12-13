# Contract-first API

> Related: [put-vs-patch](put-vs-patch.md) · [event-carried-state-transfer](event-carried-state-transfer.md) · [test-doubles](test-doubles.md)
> Applied in: [FEAT-002](../features/FEAT-002-profile-and-language.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Write down the API in a file that machines can read **before** writing the code, and let clients, checks and tests all come
from that file.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Contract** | The agreement between caller and service: addresses, fields, errors. |
| **OpenAPI** | A standard format (YAML or JSON) to describe REST APIs. |
| **Code generation** | A tool writes code from the contract. |
| **Linting** | Automatic checks of the style rules. |
| **Breaking change** | A change after which existing callers stop working. |
| **Drift** | Contract and code slowly say different things. |

## The story: life without it

Nam builds the backend, Linh the frontend. They agree by chat: "the profile returns the birthday".

1. Nam returns `birth_date`. Linh reads `dateOfBirth`. The page is empty.
2. They fix it. A week later Nam renames a field and forgets to say so.
3. The wiki page that describes the API is two months old.
4. Linh cannot start until Nam has finished.

What we want instead: one file that both follow, that is checked automatically, and that lets both start on the same day.

## The idea in plain words

| Building a house | API |
| :-- | :-- |
| The architect's plan | The OpenAPI file |
| Plumber and electrician start from the same plan | Backend and frontend in parallel |
| Windows ordered from the plan | The generated client |
| The inspector compares house and plan | Contract tests |
| "We moved a wall, the plan stays as it was" | Drift |

## Step by step, with real messages

```mermaid
flowchart LR
    Y["contracts/openapi/identity.yaml"] --> L["Spectral: style rules"]
    Y --> C["Generated TypeScript client"]
    Y --> D["Service code, written by hand"]
    G["contracts/features/*.feature"] --> T["Contract tests against the running service"]
    D --> T
    C --> W["Web app"]
```

### 1. Write the contract

```yaml
/v1/me/profile/language:
  put:
    operationId: updateMyLanguage
    requestBody:
      required: true
      content:
        application/json:
          schema:
            type: object
            required: [language]
            properties:
              language: { type: string, enum: [vi, en] }
```

(Shortened. The real one is in [identity.yaml](../../../contracts/openapi/identity.yaml).)

| Part | Used for |
| :-- | :-- |
| `operationId` | The name of the generated function, and the link to tests |
| `required`, `enum` | Types in the client, rules for the server |

### 2. Generate the client

```ts
updateMyLanguage({ body: { language: value }, headers: headers() })
```

If someone renames the field in the contract, this line no longer **compiles**. The mistake moves from the user's screen to
the developer's editor.

### 3. Write the service and prove it

```gherkin
@operation:updateMyLanguage @FR-PROF-006
Scenario: An unsupported language is rejected
  Given a signed-in user with email "an@example.com" and name "An Nguyen"
  When the user saves the language "fr"
  Then the response status is 400
  And the details are exactly "identity.language_unsupported" at "language"
```

(From [profile.feature](../../../contracts/features/identity/profile.feature).) The tag names the `operationId`. The test runs
against the **real** service and checks status and codes. Message texts are left alone, except in one scenario that is about
the language of the message. The runner also checks **every** `/v1` response against the OpenAPI schema, without a step for it
([openapi.ts](../../../tests/contract/support/openapi.ts)).

## Worked example

Which changes break an existing client?

| Change | Breaks? | Why |
| :-- | :-- | :-- |
| Add an optional request field | no | Old clients do not send it |
| Add a **required** request field | **yes** | Old clients now get 400 |
| Add a field to a response | usually no | Clients should ignore unknown fields |
| Remove or rename a response field | **yes** | Someone reads it |
| Make a limit stricter (80 → 60 characters) | **yes** | Requests that worked now fail |
| Add a value to a response `enum` | **often yes** | A `switch` without a default fails |
| Add an endpoint | no | |
| Make a required response field optional | **yes** | It may now be missing |

And one from this project: HiveSpace's own profile endpoint treats a **missing** optional key as an error. With such a strict
rule even a new "optional" field breaks old clients. Strictness has a price.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| It means a lot of documents | It is one file that replaces documents, hand-written clients and some tests. |
| Generating OpenAPI from code is the same | That is **code-first**. The contract then follows the code, and nobody reviews it first. |
| With a contract you do not need tests | The contract is a promise. Tests show that it is kept. |
| The contract can never change | It can grow. Breaking it needs a new version. |

## Try it yourself

1. Change `language` to `lang` in `identity.yaml`, run `pnpm generate:api` in `web/`, then `pnpm turbo run typecheck`. Count
   the errors, then undo it.
2. Read [.spectral.yaml](../../../contracts/.spectral.yaml) and write one more rule in words.
3. Take an endpoint you know and write its contract before looking at the real one.

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| Contract-first (HiveSpace) | Several teams or languages, public APIs | A throw-away prototype |
| Code-first | One team, one language, quick start | Outsiders depend on you |
| Consumer-driven contracts (Pact) | Many internal consumers with different needs | Unknown public consumers |
| gRPC with proto files | Service to service; contract-first by nature | Direct browser calls |
| GraphQL schema | Clients need very different shapes | Simple resources |

## Security and pitfalls

- **Drift.** Without a test against the running service the file becomes a wish list.
- **Generated code edited by hand.** It is lost at the next generation. Check freshness in CI.
- **Contract that shows the database.** Design for the caller, not for the tables.
- **Response fields nobody meant to publish.** A linter can search for forbidden names.
- **A breaking-change check that is written down but not running.** See below.

## Compared with neighbours

| | OpenAPI | Protobuf (gRPC) | JSON Schema (events) |
| :-- | :-- | :-- | :-- |
| Describes | REST calls | Remote calls | Messages |
| HiveSpace uses it for | Public API | Internal calls | Broker events |
| Breaking check here | None yet | `buf breaking` | Producer and consumer tests |

## Applied in HiveSpace

**The rule.** Change `contracts/` first, then the code ([dev-standards §6](../../dev-standards.md)). Hand-written API calls in
`web/` are not allowed.

**FEAT-002.** The profile endpoints were added to `identity.yaml` first. The web app uses the generated functions, and only
`api.ts` of a feature may import them ([api.ts](../../../web/apps/storefront/src/features/profile/api.ts)).

**What CI really checks:**

| Check | Where |
| :-- | :-- |
| Style rules, no PATCH, no bank numbers in responses | Spectral in [contracts.yml](../../../.github/workflows/contracts.yml) |
| The bank-number rule itself works (a bad example must fail) | same file, last step |
| Proto: lint, breaking changes, fresh stubs | same file |
| The TypeScript client is fresh | [web.yml](../../../.github/workflows/web.yml) |
| Behaviour matches | Gherkin features run by cucumber-js (ADR-0025) |
| Status and body of every `/v1` response match the schema | [openapi.ts](../../../tests/contract/support/openapi.ts), in the same run |

**A gap.** The standards name `oasdiff` as the check for breaking REST changes, and list it as planned, not built yet. Today a
breaking change in an OpenAPI file is found only if a test or the web build notices.

## Interview questions

1. **What is contract-first, and what do you gain?**
   <details><summary>Answer</summary>

   The machine-readable contract is written and reviewed before the code. Gains: teams work in **parallel**, clients are
   generated and typed, style and breaking changes are checked by tools, and tests have a clear reference. The cost is
   discipline and tooling.
   </details>

2. **How do you make sure the service follows the contract?**
   <details><summary>Answer</summary>

   Test the running service: HiveSpace runs Gherkin scenarios against real services and asserts status and error code. The
   runner also validates every `/v1` response against the OpenAPI schema, so drift in a field fails even when no step looks at
   it. On the other side the generated client must be fresh, which CI checks by regenerating and looking for a diff.
   </details>

3. **Which API changes are breaking?**
   <details><summary>Answer</summary>

   Removing or renaming something, new required input, stricter validation, different types or status codes, and often new
   values in a response enum. Adding optional input or response fields is normally safe **if** clients ignore what they do not
   know. For a breaking change: a new version, both running side by side, then remove the old one.
   </details>

4. **Your standards say a breaking-change check runs in CI. Does it?**
   <details><summary>Answer</summary>

   For gRPC yes, with `buf breaking`. For REST not yet: `oasdiff` is planned but in no workflow. The risk is small while
   the only client is our own web app, because the generated client would stop compiling, but it should be added before there is
   an external client.
   </details>

## References

- [OpenAPI Specification](https://spec.openapis.org/oas/latest.html) — the format.
- [Spectral](https://docs.stoplight.io/docs/spectral/674b27b261c3c-overview) — linting with your own rules.
- [Buf: breaking change detection](https://buf.build/docs/breaking/) — the same idea for proto files.
- [Hey API: openapi-ts](https://heyapi.dev/) — the client generator used here.
- [oasdiff](https://www.oasdiff.com/) — comparing two OpenAPI files.
