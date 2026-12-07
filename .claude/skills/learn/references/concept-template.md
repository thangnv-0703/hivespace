# Concept note template

Path: `docs/learning/concepts/<concept-slug>.md`. One note per concept, shared
by every feature that uses it. Aim for something readable in 10–15 minutes.

````markdown
# <Concept name>

> Related: [oauth2](oauth2.md) · [jwt](jwt.md)
> Applied in: [FEAT-001](../features/FEAT-001-....md), [FEAT-004](../features/FEAT-004-....md)

## 1. In one sentence

## 2. The problem it solves

What went wrong before it existed / without it. A concrete example.

## 3. Mental model

An analogy or picture that makes it stick, then the precise version.
Key terms defined in a small table.

## 4. How it works

The standard flow as a Mermaid diagram, then numbered steps. Name the
messages and parameters exactly as the spec does.

## 5. Variants and when to use each

Table: variant → use when → avoid when (for OAuth: auth code + PKCE,
client credentials, device code; deprecated implicit / password grants).

## 6. Security and pitfalls

The common mistakes and attacks, each with the defence.

## 7. Compared with neighbours

X vs Y tables that interviewers love (OAuth vs OIDC, session vs JWT,
OIDC vs SAML).

## 8. Applied in HiveSpace

Per feature: one paragraph and the key file links. Where HiveSpace departs
from the standard, say why.

## 9. Interview questions

Same `<details>` format as the feature file; the ones also listed in
`question-bank.md`.

## 10. References

Primary sources with what to read each for.
````
