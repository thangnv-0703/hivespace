"""
Loads the category tree from Catalog on every start, retrying while Catalog is down, so a lost
`CategoryTreeChanged` is repaired. Events keep flowing meanwhile.
"""

from __future__ import annotations

import asyncio
import logging
from collections.abc import Awaitable, Callable

from sqlalchemy.ext.asyncio import AsyncEngine

from search_ai.features.indexing import category_tree
from search_ai.providers.catalog import CategoryTreeSource

log = logging.getLogger(__name__)

MAX_BACKOFF_SECONDS = 60.0

Sleep = Callable[[float], Awaitable[None]]


async def run(engine: AsyncEngine, source: CategoryTreeSource, *, sleep: Sleep = asyncio.sleep) -> int:
    """Returns the number of categories loaded."""
    delay = 1.0
    while True:
        try:
            async with engine.begin() as conn:
                categories = await category_tree.reload(conn, source)
            log.info("sync done: %d categories", categories)
            return categories
        except Exception:
            log.warning("sync: the category tree failed; retrying in %.0f s", delay, exc_info=True)
            await sleep(delay)
            delay = min(delay * 2, MAX_BACKOFF_SECONDS)
