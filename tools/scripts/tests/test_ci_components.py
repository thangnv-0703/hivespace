"""Tests for ci_components.py: which CI jobs a change selects (ADR-0029)."""

from __future__ import annotations

import importlib.util
import json
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[3]
spec = importlib.util.spec_from_file_location("ci_components", ROOT / "tools" / "scripts" / "ci_components.py")
ci = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ci)


def make_repo(tmp_path: Path, filters: str, *services: str) -> Path:
    (tmp_path / ".github").mkdir()
    (tmp_path / ".github" / "ci-filters.yml").write_text(filters, encoding="utf-8")
    for service in services:
        (tmp_path / "services" / service).mkdir(parents=True)
    return tmp_path


FILTERS = """
_all: [".github/workflows/**"]
_dotnet: ["libs/dotnet/**"]
dotnet.identity: ["services/identity/**"]
go.cart: ["services/cart/**"]
web: ["web/**"]
"""


@pytest.mark.parametrize(
    ("matched", "dotnet", "go", "run"),
    [
        ('["dotnet.identity"]', ["identity"], [], []),
        ('["_dotnet", "web"]', [], [], ["web"]),
        ("[]", [], [], []),
        ('["_all"]', ["identity"], ["cart"], ["web"]),
        ("all", ["identity"], ["cart"], ["web"]),
    ],
)
def test_selects_the_matched_components(tmp_path, capsys, matched, dotnet, go, run):
    assert ci.main(make_repo(tmp_path, FILTERS, "identity", "cart"), matched) == 0

    out = dict(line.split("=", 1) for line in capsys.readouterr().out.splitlines())
    assert json.loads(out["dotnet"]) == dotnet
    assert json.loads(out["go"]) == go
    assert json.loads(out["run"]) == run


def test_fails_when_a_service_has_no_component(tmp_path, capsys):
    assert ci.main(make_repo(tmp_path, FILTERS, "identity", "cart", "reviews"), "[]") == 1

    assert "reviews" in capsys.readouterr().err


def test_summary_names_what_runs_and_what_does_not(tmp_path):
    report = tmp_path / "summary.md"

    ci.main(make_repo(tmp_path, FILTERS, "identity", "cart"), '["dotnet.identity"]', str(report))

    text = report.read_text(encoding="utf-8")
    assert "| dotnet | identity | - |" in text
    assert "| go | - | cart |" in text


def test_the_committed_filters_cover_every_service(capsys):
    assert ci.main(ROOT, "all") == 0
