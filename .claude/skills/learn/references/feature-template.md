# Feature learning file template

Path: `docs/learning/features/FEAT-NNN-<slug>.md`. Keep headings in this order.

````markdown
# FEAT-NNN — <Feature name>: what I learned

> Built: <date of last commit> · Status: <accepted / developer-done> ·
> Design: [technical-design](../../features/FEAT-NNN-<slug>/technical-design.md)

## 1. The 60-second pitch

How to describe this feature in an interview, first person, STAR-style:
- **Situation:** what the product needed and why.
- **Task:** what I had to build, the constraint that made it interesting.
- **Action:** the 2–3 key technical moves (name the concepts).
- **Result:** what works now, how it is tested, a number if there is one.

## 2. Concepts used

| Concept | Role in this feature | Note |
| :-- | :-- | :-- |
| OpenID Connect | Identity layer; ID token proves who signed in | [oidc](../concepts/oidc.md) |

## 3. How it works in HiveSpace

### 3.1 Flow

```mermaid
sequenceDiagram
    participant B as Browser
    participant G as Gateway
    ...
```

### 3.2 Walkthrough

Numbered steps matching the diagram. Each step: what happens, which concept
it is, and where in the code — [Program.cs:42](../../../services/identity/...).
Call out where the implementation differs from the textbook flow and why.

## 4. Decisions and trade-offs

| Decision | Alternatives considered | Why this one | Cost accepted | Source |
| :-- | :-- | :-- | :-- | :-- |

## 5. What went wrong / gotchas

Bugs, rework, surprises — from fix commits, acceptance rework or escalations.
Each: symptom → root cause → fix → lesson. Link the commit.

## 6. Interview questions

### Fundamentals
1. **<Question>**
   <details><summary>Answer</summary>

   <Model answer, 3–8 lines. Key terms in bold.>
   </details>

### Applied (about this project)
1. **How does HiveSpace …?**
   <details><summary>Answer</summary>

   <Answer citing the code / ADR.>
   </details>

### Deep-dive and follow-ups
Questions an interviewer asks next: failure modes, scale, security attacks,
"why not X", "how would you change it if Y".

## 7. Try it yourself

2–4 small exercises: trace a request in the running app, break something on
purpose and predict the error, read a specific spec section.

## 8. References

Primary sources only (RFCs, OpenID specs, official docs, OWASP), each with
one line on what to read it for.
````
