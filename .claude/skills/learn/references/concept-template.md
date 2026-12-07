# Concept note template

Path: `docs/learning/concepts/<concept-slug>.md`. One note per concept, shared
by every feature that uses it.

**Audience: someone who has never heard of the concept.** A developer who
knows how to build a web page or an API, but not this topic. Part 1 must be
readable alone, in 20–30 minutes, with no other source open. Part 2 is the
reference and interview material.

Writing rules for Part 1:

- **Define before use.** Every term (acronym, header, parameter, "front
  channel", "bearer") is explained in plain words the first time it appears,
  or listed in "Words you need first". No unexplained acronym.
- **Concrete before abstract.** Tell the story with named characters and real
  values first, then name the general rule.
- **Show the real messages.** Every protocol step shows the actual HTTP
  request or response (URL, headers, body) with realistic fake values, then a
  table explaining each parameter and **why it is there**.
- **Compute worked examples, never invent them.** Hashes, base64url strings
  and decoded tokens are produced with a real command and checked.
- **Short paragraphs, one idea each.** Prefer a numbered list or a table to a
  long paragraph.
- Sample secrets and tokens are obviously fake. Never copy real ones from
  config.

Headings are **not numbered**, so anchors stay stable when a section is added
(`#interview-questions`, `#applied-in-hivespace`).

````markdown
# <Concept name>

> Related: [oauth2](oauth2.md) · [jwt](jwt.md)
> Applied in: [FEAT-001](../features/FEAT-001-....md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Plain words, no jargon. If a term is unavoidable, explain it in brackets.

## Words you need first

Every prerequisite term the note uses, 1–2 plain sentences each, with an
everyday example. Link to another concept note when the term has one.

| Word | What it means |
| :-- | :-- |

## The story: life without it

A concrete scenario, step by step: who the characters are (give them names),
what they want, and exactly what goes wrong. End with "what we want instead"
as a short list of goals.

## The idea in plain words

The analogy, then a table mapping each part of the analogy to the real part.

## Step by step, with real messages

A Mermaid diagram of the whole flow first. Then one subsection per step:
- what happens and why, in 2–4 sentences;
- the actual HTTP request or response as a code block, with fake values;
- a table: parameter → what it is → why it is there.

## Worked example

One small end-to-end trace with concrete values (decoded token claim by
claim, verifier → hash → challenge, a timeline minute by minute).

## Common misconceptions

4–6 rows of Myth → Reality.

## Try it yourself

Hands-on steps that change no code: online decoders, browser DevTools on the
running AppHost, a `curl` against the discovery document.

# Part 2 — Reference and interview

## Variants and when to use each

Table: variant → use when → avoid when.

## Security and pitfalls

The common mistakes and attacks, each with the defence.

## Compared with neighbours

X vs Y tables that interviewers love (OAuth vs OIDC, session vs JWT,
OIDC vs SAML).

## Applied in HiveSpace

Per feature: one paragraph and the key file links. Where HiveSpace departs
from the standard, say why.

## Interview questions

Same `<details>` format as the feature file; the ones also listed in
`question-bank.md`.

## References

Beginner-friendly first (oauth.net, OWASP cheat sheets, MDN), then the
primary specs, each with what to read it for.
````
