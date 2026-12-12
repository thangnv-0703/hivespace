"""Tests for check_test_skips.py."""

from __future__ import annotations

import importlib.util
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[3]
spec = importlib.util.spec_from_file_location("check_test_skips", ROOT / "tools" / "scripts" / "check_test_skips.py")
checker = importlib.util.module_from_spec(spec)
spec.loader.exec_module(checker)


def markers(tmp_path: Path, name: str, text: str):
    (tmp_path / name).write_text(text, encoding="utf-8")
    return checker.find_markers(tmp_path, [name])


@pytest.mark.parametrize(
    ("name", "line"),
    [
        ("A.cs", '[Fact(Skip = "flaky")]'),
        ("A.cs", "[Fact(SkipUnless = nameof(HasDocker))]"),
        ("A.cs", 'Assert.SkipWhen(true, "later");'),
        ("A.cs", "[Fact(Explicit = true)]"),
        ("a_test.go", 't.Skip("later")'),
        ("a_test.go", "t.SkipNow()"),
        ("test_a.py", "@pytest.mark.skip"),
        ("test_a.py", "@pytest.mark.xfail(strict=False)"),
        ("a.spec.ts", "test.only('x', () => {})"),
        ("a.spec.ts", "describe.skip('x', () => {})"),
        ("a.spec.ts", "test.describe.fixme('x', () => {})"),
        ("a.feature", "  @skip @FR-CAT-001"),
    ],
)
def test_finds_the_marker(tmp_path, name, line):
    assert markers(tmp_path, name, f"// first\n{line}\n") == {name: [(2, line.strip())]}


@pytest.mark.parametrize(
    ("name", "line"),
    [
        ("A.cs", "var page = items.Skip(10).Take(5);"),
        ("A.cs", "var skip = (page - 1) * size;"),
        ("a.ts", "const only = items.filter((i) => i.only)"),
        ("a.feature", "  Scenario: a skipped product is reported"),
        ("a.md", "test.skip"),
    ],
)
def test_ignores_ordinary_code(tmp_path, name, line):
    assert markers(tmp_path, name, line) == {}


def test_an_allowed_file_may_not_gain_another_skip():
    found = {"a.spec.ts": [(1, "test.skip()"), (9, "test.skip()")]}

    assert checker.problems(found, {"a.spec.ts": 2}) == []
    assert len(checker.problems(found, {"a.spec.ts": 1})) == 2


def test_an_entry_that_is_no_longer_needed_fails():
    assert "lower or remove" in checker.problems({}, {"a.spec.ts": 1})[0]


def test_the_repository_has_no_unagreed_skips():
    assert checker.main(ROOT) == 0
