"""Turn the filters a change matched into the CI jobs to run (ADR-0029).

Reads .github/ci-filters.yml and the JSON list of matched filter keys, and prints GitHub step outputs:
  dotnet=["identity"]      one JSON list per stack, for that stack's job matrix
  run=["web", "e2e"]       the single jobs to run

Fails when a folder under services/ has no component, because its tests would never run.

Usage: python -I tools/scripts/ci_components.py <repo-root> <matched-keys-json|all> [summary-file]
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import yaml

STACKS = ("dotnet", "go", "python", "contract")
SERVICE_STACKS = ("dotnet", "go", "python")


def group(keys: list[str]) -> dict[str, list[str]]:
    """Split filter keys into one list per stack, plus the single jobs under "run"."""
    groups: dict[str, list[str]] = {name: [] for name in (*STACKS, "run")}
    for key in keys:
        if key.startswith("_"):
            continue
        stack, dot, component = key.partition(".")
        if not dot:
            groups["run"].append(key)
        elif stack in STACKS:
            groups[stack].append(component)
        else:
            raise ValueError(f"unknown stack in filter key: {key}")
    return groups


def select(known: list[str], matched: list[str]) -> list[str]:
    if "_all" in matched:
        return known
    return [key for key in known if key in matched]


def uncovered_services(root: Path, known: list[str]) -> list[str]:
    covered = {c for stack, components in group(known).items() if stack in SERVICE_STACKS for c in components}
    return sorted(d.name for d in (root / "services").iterdir() if d.is_dir() and d.name not in covered)


def summary(known: list[str], selected: list[str]) -> str:
    chosen, every = group(selected), group(known)
    lines = ["## CI components", "", "| Group | Runs | Not affected by this change |", "| :-- | :-- | :-- |"]
    for name, components in every.items():
        skipped = [c for c in components if c not in chosen[name]]
        label = "single jobs" if name == "run" else name
        lines.append(f"| {label} | {', '.join(chosen[name]) or '-'} | {', '.join(skipped) or '-'} |")
    return "\n".join(lines) + "\n"


def main(root: Path, matched: str, summary_file: str | None = None) -> int:
    known = list(yaml.safe_load((root / ".github" / "ci-filters.yml").read_text(encoding="utf-8")))
    missing = uncovered_services(root, known)
    if missing:
        print(f"No component in .github/ci-filters.yml for: {', '.join(missing)}", file=sys.stderr)
        return 1
    selected = select(known, ["_all"] if matched == "all" else json.loads(matched))
    for name, components in group(selected).items():
        print(f"{name}={json.dumps(components)}")
    if summary_file:
        with open(summary_file, "a", encoding="utf-8") as f:
            f.write(summary(known, selected))
    return 0


if __name__ == "__main__":
    sys.exit(main(Path(sys.argv[1]), *sys.argv[2:4]))
