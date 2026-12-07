"""Applies each delivered event once, in one transaction with its inbox row (NFR-REL-005)."""

from __future__ import annotations

import logging
from collections.abc import Awaitable, Callable
from typing import Any

from sqlalchemy.ext.asyncio import AsyncConnection, AsyncEngine

from hivespace_common import inbox
from hivespace_common.eventbus import Envelope
from search_ai.features.indexing import category_tree, products, shops, stock
from search_ai.features.indexing.events import (
    ProductChanged,
    ShopChanged,
    ShopRegistered,
    StockChanged,
)
from search_ai.providers.catalog import CategoryTreeSource

log = logging.getLogger(__name__)

CONSUMER = "search-ai"


async def _apply(
    conn: AsyncConnection, tree: CategoryTreeSource, event_type: str, data: dict[str, Any]
) -> None:
    # The subscription gets every event on the topic; the rest only get their inbox row.
    match event_type:
        case "ProductChanged":
            await products.apply(conn, ProductChanged.model_validate(data).snapshot())
        case "ShopRegistered":
            registered = ShopRegistered.model_validate(data)
            await shops.register(conn, registered.shop_id, registered.name)
        case "ShopChanged":
            changed = ShopChanged.model_validate(data)
            await shops.apply(conn, changed.shop_id, changed.name, changed.version)
        case "StockChanged":
            level = StockChanged.model_validate(data)
            await stock.apply(conn, level.variant_id, level.available, level.version)
        case "CategoryTreeChanged":
            # A failed read raises and rolls the inbox row back: the broker delivers it again.
            await category_tree.reload(conn, tree)


def make_handler(engine: AsyncEngine, tree: CategoryTreeSource) -> Callable[[Envelope], Awaitable[None]]:
    async def handle(envelope: Envelope) -> None:
        async with engine.begin() as conn:
            if not await inbox.record(conn, envelope.event_id, CONSUMER):
                log.info("duplicate event ignored", extra={"eventId": envelope.event_id})
                return
            await _apply(conn, tree, envelope.event_type, envelope.data)
        log.info("event processed: %s %s", envelope.event_type, envelope.event_id)

    return handle
