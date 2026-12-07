"""Replaces the category tree with Catalog's and moves every product onto it (FEAT-014 D-6)."""

from __future__ import annotations

from sqlalchemy import delete, insert, text, update
from sqlalchemy.ext.asyncio import AsyncConnection

from search_ai.db.schema import categories, products
from search_ai.features.indexing.products import TREE_LOCK
from search_ai.providers.catalog import CategoryTreeSource


async def reload(conn: AsyncConnection, source: CategoryTreeSource) -> int:
    """Reads the whole tree, then writes it in the caller's transaction. Returns its size."""
    nodes = await source.list_category_tree()
    paths: dict[int, list[int]] = {}
    for node in nodes:  # parents come first
        parent = paths[node.parent_id] if node.parent_id is not None else []
        paths[node.id] = [*parent, node.id]

    await conn.execute(text("SELECT pg_advisory_xact_lock(:key)"), {"key": TREE_LOCK})
    await conn.execute(delete(categories))
    if nodes:
        await conn.execute(
            insert(categories),
            [
                {
                    "id": n.id,
                    "parent_id": n.parent_id,
                    "name_vi": n.name_vi,
                    "name_en": n.name_en,
                    "position": n.position,
                    "image_url": n.image_url,
                    "path": paths[n.id],
                }
                for n in nodes
            ],
        )
    await conn.execute(
        update(products)
        .values(category_path=categories.c.path)
        .where(
            categories.c.id == products.c.category_id,
            products.c.category_path != categories.c.path,
        )
    )
    return len(nodes)
