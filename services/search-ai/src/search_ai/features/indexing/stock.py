"""What can still be sold per variant, from Inventory's `StockChanged`."""

from __future__ import annotations

from uuid import UUID

from sqlalchemy.dialects.postgresql import insert
from sqlalchemy.ext.asyncio import AsyncConnection

from search_ai.db.schema import variant_stock


async def apply(conn: AsyncConnection, variant_id: UUID, available: int, version: int) -> None:
    """Keeps the highest version seen. The product may not be indexed yet: no foreign key."""
    row = insert(variant_stock).values(variant_id=variant_id, available=available, version=version)
    await conn.execute(
        row.on_conflict_do_update(
            index_elements=[variant_stock.c.variant_id],
            set_={"available": row.excluded.available, "version": row.excluded.version},
            where=variant_stock.c.version < row.excluded.version,
        )
    )
