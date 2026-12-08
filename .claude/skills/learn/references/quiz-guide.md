# Quiz guide

Purpose: active recall. The user answers in their own words before seeing any
answer.

## Picking questions

- Default 5 questions, mixed: 2 fundamentals, 2 applied, 1 deep-dive. The user
  can ask for a concept, a level or a count.
- Prefer questions whose concept status in `README.md` is `new` or `read`, and
  questions the user missed before (noted in README).
- Rephrase bank questions a little so the user cannot pattern-match the
  wording.

## Running it

1. Ask one question in chat (plain text, not AskUserQuestion — the user must
   write a free answer). Do not hint.
2. Wait for the answer. "I don't know" is fine: give the answer and count it
   as missed.
3. Grade: **Strong** (correct and complete, would satisfy an interviewer),
   **Partial** (right idea, missing a key point or term), **Missed**.
   Then: what was good, what was missing (bullet the exact gaps), and a model
   answer of 3–6 lines. For applied questions, point to the file in this repo.
4. Offer one natural follow-up an interviewer would ask, if the answer was
   Strong.
5. Next question.

## Recording

After the round, update `docs/learning/README.md`:
- Per concept status: `new` → `read` (note written and user went through it)
  → `quizzed` (at least one round) → `confident` (two rounds in a row with
  all Strong on that concept).
- Last quizzed date and the questions missed (short form), so the next quiz
  returns to them.

Be honest in grading; a generous grade defeats the purpose.
