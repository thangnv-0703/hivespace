"""Applies a `ProductChanged` snapshot (design §5.1)."""

from __future__ import annotations

from sqlalchemy import Integer, delete, func, select, text
from sqlalchemy.dialects.postgresql import ARRAY, insert
from sqlalchemy.ext.asyncio import AsyncConnection
from sqlalchemy.sql import literal

from search_ai.db.schema import categories, product_variants, product_versions, products
from search_ai.features.indexing.events import ProductChanged

# Shared by every product write and exclusive for a tree replacement, so a product written while the
# tree changes never keeps the old category path.
TREE_LOCK = 18_001


async def apply(conn: AsyncConnection, product: ProductChanged) -> bool:
    """Returns False when a version at least as new is already applied (TAC-018-3)."""
    versions = insert(product_versions).values(product_id=product.product_id, version=product.version)
    # One statement checks and takes the version, so two deliveries cannot both apply.
    newer = await conn.execute(
        versions.on_conflict_do_update(
            index_elements=[product_versions.c.product_id],
            set_={"version": versions.excluded.version},
            where=product_versions.c.version < versions.excluded.version,
        ).returning(product_versions.c.version)
    )
    if newer.scalar_one_or_none() is None:
        return False

    await conn.execute(delete(product_variants).where(product_variants.c.product_id == product.product_id))
    if product.status == "inactive":
        await conn.execute(delete(products).where(products.c.product_id == product.product_id))
        return True

    await conn.execute(text("SELECT pg_advisory_xact_lock_shared(:key)"), {"key": TREE_LOCK})
    amounts = [v.price.amount for v in product.variants]
    path = select(categories.c.path).where(categories.c.id == product.category_id)
    row = insert(products).values(
        product_id=product.product_id,
        shop_id=product.shop_id,
        category_id=product.category_id,
        # Empty until the tree is known; the next tree load fills it (D-11).
        category_path=func.coalesce(path.scalar_subquery(), literal([], ARRAY(Integer))),
        title=product.title,
        description=product.description,
        prices=amounts,
        min_price=min(amounts),
        max_price=max(amounts),
        currency=product.variants[0].price.currency,
        created_at=product.created_at,
        version=product.version,
    )
    kept = ("product_id", "document")  # the key, and the generated column
    replaced = {c.name: row.excluded[c.name] for c in products.columns if c.name not in kept}
    await conn.execute(row.on_conflict_do_update(index_elements=[products.c.product_id], set_=replaced))
    await conn.execute(
        insert(product_variants).on_conflict_do_nothing(),
        [{"variant_id": v.variant_id, "product_id": product.product_id} for v in product.variants],
    )
    return True
