"""Shared fixtures: a migrated Postgres container and an engine on an empty read model."""

from __future__ import annotations

import asyncio
import os
import sys
from collections.abc import AsyncIterator, Iterator

import pytest
from sqlalchemy import text
from sqlalchemy.ext.asyncio import AsyncEngine
from testcontainers.community.postgres import PostgresContainer

from search_ai.db.engine import create_engine, migrate

# Testcontainers' Ryuk reaper container does not come up on Docker Desktop for Windows (no port mapping). The
# fixtures use context managers, so containers are removed without it.
os.environ.setdefault("TESTCONTAINERS_RYUK_DISABLED", "true")


@pytest.fixture(scope="session")
def event_loop_policy() -> asyncio.AbstractEventLoopPolicy:
    # psycopg's async mode cannot use Windows' default ProactorEventLoop.
    if sys.platform == "win32":
        return asyncio.WindowsSelectorEventLoopPolicy()
    return asyncio.DefaultEventLoopPolicy()


@pytest.fixture(scope="session")
def database_url() -> Iterator[str]:
    with PostgresContainer("pgvector/pgvector:pg17", driver="psycopg") as pg:
        url = pg.get_connection_url().replace("localhost", "127.0.0.1")
        migrate(url)
        yield url


@pytest.fixture
async def engine(database_url: str) -> AsyncIterator[AsyncEngine]:
    engine = create_engine(database_url)
    async with engine.begin() as conn:
        tables = "inbox, categories, shops, products, product_versions, product_variants, variant_stock"
        await conn.execute(text(f"TRUNCATE {tables}"))
    yield engine
    await engine.dispose()
