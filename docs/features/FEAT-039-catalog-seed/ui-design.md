# UI Design: FEAT-039 — Catalog seed

> Feature from: docs/implementation-plan.md · Pairs with: technical-design.md · Business spec: feature-spec.md (Agreed 2026-12-01, amended 2026-12-17)
> Screens: none · Mode: per-feature · Status: Verified · Date: 2026-12-17

## No screens

FEAT-039 adds no storefront or seller-centre screen and changes none. Its operator interface is the **Seed catalog**
command on the `catalog` resource in the Aspire dashboard and the services' `seed-*` subcommands (technical-design §3.1,
§5.4, D-1). The report is plain text on stdout (technical-design §3.5).

- No `SCR-*` entry in `docs/ux-foundations.md` and no row in `docs/design-manifest.json`.
- No change to `docs/design.md` or `docs/tokens.json`.
- No design canvas, because there is nothing to show.

This file exists so the stage computation (`.claude/skills/sdlc-orchestrator/references/routing-guide.md`) can tell a
feature without screens from one whose screens are not designed yet.
