"""FEAT-018 T6: the migration and the folding function against a real Postgres."""

from __future__ import annotations

import asyncio
import sys

import pytest
from alembic import command
from sqlalchemy import text
from sqlalchemy.ext.asyncio import AsyncEngine
from testcontainers.community.postgres import PostgresContainer

from search_ai.db.engine import alembic_config, create_engine

pytestmark = pytest.mark.integration

TABLES = {"inbox", "categories", "shops", "products", "product_versions", "product_variants", "variant_stock"}


async def test_search_fold_drops_case_and_diacritics(engine: AsyncEngine) -> None:
    async with engine.connect() as conn:
        folded = await conn.scalar(text("SELECT search_fold('Áo Khoác Đồng')"))
    assert folded == "ao khoac dong"


async def _tables(url: str) -> set[str]:
    engine = create_engine(url)
    async with engine.connect() as conn:
        rows = await conn.execute(text("SELECT tablename FROM pg_tables WHERE schemaname = 'public'"))
        names = {row[0] for row in rows}
    await engine.dispose()
    return names


def _run(url: str) -> set[str]:
    return asyncio.run(
        _tables(url), loop_factory=asyncio.SelectorEventLoop if sys.platform == "win32" else None
    )


def _indexes(url: str) -> set[str]:
    async def read() -> set[str]:
        engine = create_engine(url)
        async with engine.connect() as conn:
            rows = await conn.execute(text("SELECT indexname FROM pg_indexes WHERE schemaname = 'public'"))
            names = {row[0] for row in rows}
        await engine.dispose()
        return names

    return asyncio.run(read(), loop_factory=asyncio.SelectorEventLoop if sys.platform == "win32" else None)


def test_the_migration_applies_down_and_up_again() -> None:
    # Not async: Alembic starts its own event loop.
    with PostgresContainer("pgvector/pgvector:pg17", driver="psycopg") as pg:
        url = pg.get_connection_url().replace("localhost", "127.0.0.1")
        command.upgrade(alembic_config(url), "head")
        assert TABLES <= _run(url)
        assert "ix_products_shop" in _indexes(url)
        command.downgrade(alembic_config(url), "0001")
        assert "ix_products_shop" not in _indexes(url)
        command.upgrade(alembic_config(url), "head")
        command.downgrade(alembic_config(url), "base")
        assert _run(url) == {"alembic_version"}
        command.upgrade(alembic_config(url), "head")
        assert TABLES <= _run(url)
