# code-review.md template

Written to `docs/features/FEAT-NNN-<slug>/code-review.md`. The orchestrator
reads `Status:` to compute the **reviewed** stage, so keep the header line
exact.

```markdown
# FEAT-NNN Code Review

Status: Open            <!-- Open | Closed -->

## Rounds

| Round | Date | Range (base..head) | Mode | Findings | Fix commits |
| :-- | :-- | :-- | :-- | :-- | :-- |
| R1 | 2026-12-11 | a1b2c3d..e4f5a6b | full | CR-1..CR-6 | 7a8b9c0, 1d2e3f4 |
| R2 | 2026-12-11 | e4f5a6b..1d2e3f4 | delta | none | — |

## Findings

| ID | Axis | Sev | Location | Summary | Verdict | Reason / commit |
| :-- | :-- | :-- | :-- | :-- | :-- | :-- |
| CR-1 | correctness | high | services/x/Foo.cs:42 | Total ignores currency on mixed carts | Fix | 7a8b9c0 |
| CR-2 | rules | medium | services/x/Api/Bar.cs:17 | PATCH endpoint; dev-standards §6.7 requires PUT | Escalate | contract change → detailed-design |
| CR-3 | design | low | web/apps/x/Card.tsx:8 | Raw #333 instead of a token | Fix | 1d2e3f4 |
| CR-4 | correctness | medium | services/x/Baz.cs:90 | Null deref when list empty | Reject | Guarded at Baz.cs:71; test FooTests.EmptyList passes |

## Notes

<!-- WIP notes for blocked fixes, escalation details, pre-existing issues seen but out of scope. -->
```

**Closed** means: every finding has a verdict, every Fix has a commit, no
Escalate is pending (an escalation whose amendment landed is updated to
Fix or Reject once handled), and no WIP note remains.
