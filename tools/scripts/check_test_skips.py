"""Fail when a test is skipped or focused (dev-standards §9.3: tests are never skipped to make a build pass).

Looks for the skip and only markers of each test framework in the files git knows about. ALLOWED holds the ones that
were agreed, with how many each file may have; an entry that is no longer needed fails too, so the list stays short.

Usage: python -I tools/scripts/check_test_skips.py <repo-root>
"""

from __future__ import annotations

import re
import subprocess
import sys
from pathlib import Path

ALLOWED = {
    # `go test -short` leaves out the tests that need Docker; CI runs without -short.
    "services/inventory/internal/store/postgres/postgres_test.go": 1,
    # A measurement that needs a generated full-size dataset (FEAT-039).
    "tests/system/HiveSpace.SystemTests/CatalogSeedFullSizeTests.cs": 1,
    # The link it checks is in the collapsed menu at 360 px; the desktop project runs it.
    "tests/e2e/specs/skeleton.spec.ts": 1,
}

# Their own examples would match.
IGNORED = {"tools/scripts/check_test_skips.py", "tools/scripts/tests/test_check_test_skips.py"}

TYPESCRIPT = re.compile(r"\b(?:test|it|describe|suite)(?:\.\w+)*\.(?:skip|skipIf|runIf|only|fixme|todo)\b|\bx(?:it|describe)\(")
MARKERS = {
    ".cs": re.compile(r"\bAssert\.Skip\w*\(|\bSkip(?:When|Unless)?\s*=\s*[\"n]|\bExplicit\s*=\s*true"),
    ".go": re.compile(r"\b(?:t|b|tb)\.Skip(?:f|Now)?\("),
    ".py": re.compile(r"\bpytest\.(?:skip|xfail|importorskip)\(|\bmark\.(?:skip|skipif|xfail)\b|\bunittest\.skip"),
    ".ts": TYPESCRIPT,
    ".js": TYPESCRIPT,
    ".feature": re.compile(r"(?:^|\s)@(?:skip|only|fixme|fail|wip|ignore)\b", re.IGNORECASE),
}


def tracked_files(root: Path) -> list[str]:
    command = ["git", "-C", str(root), "ls-files", "-z", "--cached", "--others", "--exclude-standard"]
    return sorted({f for f in subprocess.run(command, check=True, capture_output=True).stdout.decode().split("\0") if f})


def find_markers(root: Path, files: list[str]) -> dict[str, list[tuple[int, str]]]:
    found: dict[str, list[tuple[int, str]]] = {}
    for name in files:
        pattern = MARKERS.get(Path(name).suffix)
        path = root / name
        if pattern is None or name in IGNORED or not path.is_file():
            continue
        for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), start=1):
            if pattern.search(line):
                found.setdefault(name, []).append((number, line.strip()))
    return found


def problems(found: dict[str, list[tuple[int, str]]], allowed: dict[str, int]) -> list[str]:
    result = []
    for name in sorted(found.keys() | allowed.keys()):
        hits, limit = found.get(name, []), allowed.get(name, 0)
        if len(hits) > limit:
            result += [f"{name}:{number}: skipped or focused test: {line}" for number, line in hits]
        elif len(hits) < limit:
            result.append(f"{name}: has {len(hits)} marker(s) but ALLOWED says {limit}; lower or remove the entry")
    return result


def main(root: Path) -> int:
    found = problems(find_markers(root, tracked_files(root)), ALLOWED)
    for problem in found:
        print(problem, file=sys.stderr)
    if found:
        print(
            "\nFix what makes the test fail instead of skipping it. If the test is wrong, correct it toward the requirement. "
            "A skip the user agreed to goes in ALLOWED in tools/scripts/check_test_skips.py, with its reason.",
            file=sys.stderr,
        )
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main(Path(sys.argv[1])))
