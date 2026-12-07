"""The error body every REST rejection uses, with codes and vi/en messages from contracts/errors (dev-standards §5, FR-LOC-004)."""

from __future__ import annotations

import os
from dataclasses import dataclass, field
from functools import lru_cache
from pathlib import Path
from typing import Any

import yaml

DEFAULT_LANGUAGE = "vi"
_LANGUAGES = ("vi", "en")


@dataclass(frozen=True)
class FieldError:
    """A field-level problem. `args` fills `{name}` placeholders in the localized message and is not serialized."""

    field: str
    code: str
    args: dict[str, int] = field(default_factory=dict)


class ApiError(Exception):
    """An expected failure: a registered code, answered with its HTTP status."""

    def __init__(self, code: str, details: list[FieldError] | None = None) -> None:
        super().__init__(code)
        self.code = code
        self.details = details or []

    @classmethod
    def validation(cls, details: list[FieldError]) -> ApiError:
        return cls("common.validation_failed", details)


def language_of(accept_language: str | None) -> str:
    """`vi` (default) or `en`, the first of the two the header names."""
    for part in (accept_language or "").split(","):
        primary = part.split(";")[0].strip().split("-")[0].lower()
        if primary in _LANGUAGES:
            return primary
    return DEFAULT_LANGUAGE


def _catalog_dir() -> Path:
    # A container sets ERROR_CATALOG_DIR; from the repository the contracts are five folders above this file.
    configured = os.environ.get("ERROR_CATALOG_DIR")
    return Path(configured) if configured else Path(__file__).resolve().parents[5] / "contracts" / "errors"


@lru_cache(maxsize=1)
def _catalog() -> tuple[dict[str, int], dict[str, dict[str, str]]]:
    root = _catalog_dir()

    def load(name: str) -> Any:
        return yaml.safe_load((root / name).read_text(encoding="utf-8"))

    statuses = {code: entry["http"] for code, entry in load("error-codes.yaml")["codes"].items()}
    return statuses, {language: load(f"messages.{language}.yaml") for language in _LANGUAGES}


def message_of(code: str, language: str, args: dict[str, int] | None = None) -> str:
    messages = _catalog()[1]
    text = messages.get(language, {}).get(code) or messages[DEFAULT_LANGUAGE].get(code, code)
    for name, value in (args or {}).items():
        grouped = f"{value:,}" if language == "en" else f"{value:,}".replace(",", ".")
        text = text.replace("{" + name + "}", grouped)
    return text


def response_of(error: ApiError, language: str) -> tuple[int, dict[str, Any]]:
    """The HTTP status and the `{code, message, details}` body."""
    body: dict[str, Any] = {"code": error.code, "message": message_of(error.code, language)}
    if error.details:
        body["details"] = [
            {"field": d.field, "code": d.code, "message": message_of(d.code, language, d.args)}
            for d in error.details
        ]
    return _catalog()[0].get(error.code, 500), body
