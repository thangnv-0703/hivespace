# ADR-0029: CI per component, with one entry workflow and one gate

**Status:** Accepted
**Date:** 2026-12-12
**Requirements addressed:** NFR-MNT-001, NFR-MNT-005, NFR-SEC-007, NFR-SEC-012

## Context
CI had one path-filtered workflow per stack. A change to one .NET service tested all of them, browser tests ran only after a merge, and no check was required, because a path-filtered workflow that does not start would block a pull request forever. The filters also missed files that tests read outside their own folder (event schemas, error messages, seed data, the fake IdP), so some changes merged without the tests that cover them. Most code here is written by agents, so CI has to catch what a reader would otherwise have to.

## Decision
- **One entry point.** `ci.yml` is the only workflow with triggers. Its `changes` job matches the change against `.github/ci-filters.yml` with `dorny/paths-filter` (pinned to a commit), and `tools/scripts/ci_components.py` turns the result into job matrices.
- **One reusable workflow per stack**, called once per affected component. Services of a stack run the same steps, so a file per service would be copies.
- **Filters list what a component reads**, not only its folder. A change to the workflows or the filters runs everything, and a service without an entry fails CI.
- **Full-stack tests before merge.** The system and browser tests run on pull requests, in parallel, each with its own AppHost.
- **One gate.** `gate` waits for every job and is the only check to require. A job that was not needed counts as passed.
- **Rules about tests are checks, not prose.** `test-integrity` fails on skipped or focused tests, a .NET project that finds no tests fails, and so does a contract tag that selects no scenario.
- **Evidence is kept.** Each browser run uploads its report, so a reviewer can look at the screens instead of only a green tick.

## Options considered
- **One entry workflow and a reusable workflow per stack (chosen)**: one place decides what runs, and `needs` can cover every job.
- **One workflow file per service**: isolated and easy to read alone, but near-identical copies, and no job can wait for jobs in another workflow run, so a single gate needs extra tooling.
- **A build graph tool (Nx, Bazel, Pants) across stacks**: works out affected projects from real dependencies, so no list to maintain, but too much to run for one person and four stacks.

## Consequences
Easier: a red check names the component, and adding a service is one filter entry. Harder: `ci-filters.yml` is kept by hand, so a missing path skips a test without an error; the run summary, the full-stack tests and the run-everything rule limit that. A change to a shared .NET library uses more runner minutes, because each component restores on its own.

**What it teaches:** affected-only CI in a monorepo, reusable workflows with dynamic matrices, and why a required check must always run.
