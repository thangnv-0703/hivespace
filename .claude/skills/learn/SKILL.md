---
name: learn
description: >-
  Turns a finished feature into interview-ready learning material — an
  optional step after acceptance-verification, never a gate. Reads the
  feature's spec, technical design, ADRs, the code that was actually built and
  its git history, then writes docs/learning/features/FEAT-NNN-<slug>.md: a
  60-second pitch, the concepts used, how they are applied here (sequence
  diagram plus file:line walkthrough), decisions and trade-offs, what went
  wrong, and a three-level interview question bank with collapsed answers.
  Then runs an interactive loop: suggests deep-dive concepts ranked by
  interview value, writes or extends shared concept notes under
  docs/learning/concepts/ (OAuth 2.0, OIDC, SSO, outbox...) for the ones the
  user picks, asks what to explore next, and offers a quiz mode that grades
  the user's own answers and records progress in docs/learning/README.md.
  Trigger on "wrap up FEAT-N", "what did I learn from", "interview prep for",
  "explain the concepts in this feature", "quiz me on", or /learn.
---

# Learn (per feature, optional)

The project's main purpose is learning and interview preparation. This skill
runs after a feature is built (ideally accepted) and turns it into material
the user can study, explain and defend in an interview.

Principles:

1. **Grounded in this codebase.** Every concept section links to where
   HiveSpace uses it (`file:line`, ADR, contract). No generic tutorial text
   without a "how HiveSpace does it" tie. If the code does something
   differently from the textbook flow, say so — that difference is a good
   interview story.
2. **Built code, not planned design.** Read the code and git history, not only
   `technical-design.md`. When they disagree, the code wins and the
   difference is noted.
3. **Concepts are shared, features are not.** One concept note per concept,
   reused across features. Extend an existing note ("Applied in FEAT-NNN")
   instead of writing a second copy.
4. **Teach from zero.** Concept notes are for a reader who has never heard
   of the concept: define every term before using it, tell a concrete story
   before the general rule, and show the real HTTP messages with sample
   values. Part 1 of each note must be readable alone by a beginner
   (`references/concept-template.md`).
5. **Accurate and sourced.** Concept facts cite primary sources (RFCs, OpenID
   specs, official vendor docs, OWASP). When unsure of a detail, check the
   source (WebSearch / web-fetch) rather than guess. Never invent an RFC
   section number.
6. **Active recall over reading.** Answers go in collapsed `<details>` blocks
   so the user can test themselves; quiz mode asks before it tells.
7. **The user steers.** After the main file, ask what to explore; never write
   every concept note unasked.

## Inputs

For feature `FEAT-NNN` (user names it; default: the most recently accepted
feature without a learning file — announce the choice so the user can
redirect):

- `docs/features/FEAT-NNN-<slug>/` — `feature-spec.md`, `technical-design.md`,
  `ui-design.md`, `tasks.md`, `acceptance-report.md` (whichever exist).
- `docs/architecture.md` and the ADRs the design cites (`docs/adr/`).
- `contracts/` entries the feature added or changed.
- The code: find the feature's files from the design's component list and
  from `git log --grep "FEAT-NNN"` / the feature's commits and PR. Read the
  key files, not just their names.
- Git history of those commits: fix commits, reverts and rework show "what
  went wrong".
- Existing `docs/learning/` — `README.md`, `concepts/*.md`,
  `question-bank.md`, to reuse and extend rather than duplicate.

If the feature is not built yet (no code), say so and stop; offer to run it
later or on another feature.

## Outputs

```
docs/learning/
├── README.md               # knowledge map + progress (concept → features → status)
├── features/FEAT-NNN-<slug>.md
├── concepts/<concept-slug>.md
└── question-bank.md        # all questions, grouped by concept, linking back
```

Templates: `references/feature-template.md`, `references/concept-template.md`.
Quiz rules: `references/quiz-guide.md`. Concept slugs are kebab-case, generic
(`oauth2`, `oidc`, `pkce`, `jwt`, `outbox-pattern`, `grpc`), never
feature-specific.

## Workflow

### Phase 1 — Locate and ingest

Resolve the feature and announce it. Read the inputs above. Build, in memory:
the concepts the feature really uses (protocols, patterns, technologies,
security mechanisms, data structures), each with the files that show it; the
decisions (ADRs and design choices with their alternatives); the problems
(fix commits, escalations, acceptance rework).

### Phase 2 — Write the main file

Write `docs/learning/features/FEAT-NNN-<slug>.md` from
`references/feature-template.md`. Requirements:
- The sequence diagram is Mermaid and matches the real call path (services,
  gateway, IdP, broker) as the code does it.
- Walkthrough references are real paths that exist, as relative links.
- Interview questions: at least 5 fundamentals, 5 applied, 3 deep-dive, each
  with a model answer in `<details>`. Applied answers cite this codebase.
- Concepts link to `../concepts/<slug>.md` even when the note does not exist
  yet (they are offered in Phase 3).

Append the feature's questions to `docs/learning/question-bank.md` under each
concept heading (create headings as needed), linking back to the feature file.
Update `docs/learning/README.md`: add the feature row and any new concept rows
with status `new`.

Show the user a short summary: the pitch, the concept list, the number of
questions.

### Phase 3 — Explore (interactive loop)

1. Rank the candidate concepts by **interview value × how central they are to
   this feature**. Mark ones that already have a note as "extend".
2. Ask with AskUserQuestion, `multiSelect: true`, up to 4 options, most
   valuable first with "(Recommended)" on the top pick, each with a one-line
   reason ("asked in most backend interviews; your gateway validates these
   tokens"). Add a second question offering **Quiz me** / **Stop here** when
   useful.
3. For each picked concept: write `concepts/<slug>.md` from
   `references/concept-template.md`, or, if it exists, add this feature under
   "Applied in HiveSpace" and add only the sections this feature teaches
   something new about. Add its questions to `question-bank.md`.
4. After each round, propose the **next** layer: neighbours and follow-ups of
   what was just covered (OIDC → PKCE, refresh-token rotation, token
   revocation, session vs token, SAML comparison). Ask again. Tell the user in
   one line they can also name any topic or ask a question; answer questions
   grounded in the code and docs, and offer to save a good answer into the
   relevant note.
5. Stop when the user says stop or picks nothing.

### Phase 4 — Quiz (when the user asks or picks it)

Follow `references/quiz-guide.md`: ask one question at a time in chat, wait
for the user's own answer, grade it, show the gaps, then the next question.
Record the result in `README.md` (status per concept and date).

### Phase 5 — Verify and deliver

Self-check before finishing:
- Every `file:line` / path link resolves to a file that exists.
- Every concept link in the feature file resolves, or the concept is listed in
  README as `planned`.
- Every external reference is a primary or reputable source with a working
  URL; no invented spec sections.
- No secrets, tokens, connection strings or personal data copied from config
  into the notes.
- README rows match the files on disk.

Summarize what was written and what the user's progress table says now, and
offer `/sync-notion` to publish `docs/learning/` to Notion.

## Scope boundaries

Does **not**: change production code, tests, contracts, the SRS or designs;
gate any other stage; mark anything in the RTM; write notes about concepts the
feature does not use (unless the user explicitly asks for a neighbour topic
in Phase 3).

## What good looks like

- The user can give the 60-second pitch from memory and answer the applied
  questions with their own code as evidence.
- A concept note reads well on its own and also shows every place HiveSpace
  uses it.
- An interviewer's natural follow-up ("why not X?", "what if Y fails?") is
  already in the deep-dive questions.
