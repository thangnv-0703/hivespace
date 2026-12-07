"""The shop names result cards show, from Identity's events and the sync's shop references."""

from __future__ import annotations

from uuid import UUID

from sqlalchemy.dialects.postgresql import insert
from sqlalchemy.ext.asyncio import AsyncConnection

from search_ai.db.schema import shops


async def register(conn: AsyncConnection, shop_id: UUID, name: str) -> None:
    """`ShopRegistered` is version 1: it never replaces anything."""
    row = insert(shops).values(shop_id=shop_id, name=name, version=1)
    await conn.execute(row.on_conflict_do_nothing())


async def apply(conn: AsyncConnection, shop_id: UUID, name: str, version: int) -> None:
    """Keeps the highest version seen (TAC-018-3)."""
    row = insert(shops).values(shop_id=shop_id, name=name, version=version)
    await conn.execute(
        row.on_conflict_do_update(
            index_elements=[shops.c.shop_id],
            set_={"name": row.excluded.name, "version": row.excluded.version},
            where=shops.c.version < row.excluded.version,
        )
    )
