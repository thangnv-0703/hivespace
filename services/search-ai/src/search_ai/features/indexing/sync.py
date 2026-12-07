"""
The start-up sync (D-13): the tree, then every product and shop from Catalog, through the same
version checks as the events, so what the broker lost, or sent before the subscription existed, is
repaired. Events keep flowing meanwhile.
"""

from __future__ import annotations

import asyncio
import logging
from collections.abc import Awaitable, Callable
from dataclasses import dataclass

from sqlalchemy.ext.asyncio import AsyncEngine

from search_ai.features.indexing import category_tree, products, shops
from search_ai.providers.catalog import CatalogSource

log = logging.getLogger(__name__)

PAGE_SIZE = 500
MAX_BACKOFF_SECONDS = 60.0

Sleep = Callable[[float], Awaitable[None]]


@dataclass(frozen=True)
class SyncResult:
    categories: int
    products: int
    applied: int


async def _retrying[T](step: Callable[[], Awaitable[T]], what: str, sleep: Sleep) -> T:
    delay = 1.0
    while True:
        try:
            return await step()
        except Exception:
            log.warning("sync: %s failed; retrying in %.0f s", what, delay, exc_info=True)
            await sleep(delay)
            delay = min(delay * 2, MAX_BACKOFF_SECONDS)


async def run(
    engine: AsyncEngine,
    source: CatalogSource,
    *,
    page_size: int = PAGE_SIZE,
    sleep: Sleep = asyncio.sleep,
) -> SyncResult:
    async def load_tree() -> int:
        async with engine.begin() as conn:
            return await category_tree.reload(conn, source)

    categories = await _retrying(load_tree, "the category tree", sleep)
    cursor, seen, applied = "", 0, 0

    async def load_page() -> tuple[str, int, int]:
        page = await source.list_products(cursor, page_size)
        changed = 0
        async with engine.begin() as conn:
            for product in page.products:
                if (shop := product.shop) is not None:
                    await shops.apply(conn, shop.shop_id, shop.name, shop.version)
                changed += await products.apply(conn, product)
        return page.next_after_product_id, len(page.products), changed

    while True:
        # A failed page is retried from the last committed cursor.
        cursor, count, changed = await _retrying(load_page, "a product page", sleep)
        seen += count
        applied += changed
        if not cursor:
            break

    log.info("sync done: %d categories, %d products read, %d applied", categories, seen, applied)
    return SyncResult(categories, seen, applied)
