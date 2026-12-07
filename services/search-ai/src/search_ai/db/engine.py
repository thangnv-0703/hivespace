"""Database engine and migrations (Alembic, applied on start locally; a deploy step in the cloud)."""

from __future__ import annotations

from pathlib import Path

from alembic import command
from alembic.config import Config
from sqlalchemy.ext.asyncio import AsyncEngine, create_async_engine


def _service_root() -> Path:
    # From the repository, three folders up; in the container the working directory holds alembic.ini.
    root = Path(__file__).resolve().parents[3]
    return root if (root / "alembic.ini").exists() else Path.cwd()


def create_engine(url: str) -> AsyncEngine:
    # A database that does not answer fails a request quickly instead of holding it (D-9).
    return create_async_engine(url, pool_pre_ping=True, pool_timeout=2, connect_args={"connect_timeout": 3})


def alembic_config(url: str) -> Config:
    root = _service_root()
    config = Config(str(root / "alembic.ini"))
    config.set_main_option("script_location", str(root / "migrations"))
    # Alembic's config is a ConfigParser: escape "%" so URL-encoded passwords (%21) survive interpolation.
    config.set_main_option("sqlalchemy.url", url.replace("%", "%%"))
    return config


def migrate(url: str) -> None:
    command.upgrade(alembic_config(url), "head")
