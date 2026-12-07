"""
Resets the read model's products and fills it through the event consumers, for tests/contract.
Reads a JSON list of products from stdin; the category tree stays as the service loaded it.
"""

from __future__ import annotations

import asyncio
import json
import sys
import uuid
from typing import Any

from factories import FakeCatalog, envelope, product
from sqlalchemy import text

from search_ai.db.engine import create_engine
from search_ai.features.indexing.consumer import make_handler
from search_ai.settings import Settings


async def seed(items: list[dict[str, Any]]) -> None:
    engine = create_engine(Settings().async_database_url)
    async with engine.begin() as conn:
        tables = "inbox, shops, products, product_versions, product_variants, variant_stock"
        await conn.execute(text(f"TRUNCATE {tables}"))
    handle = make_handler(engine, FakeCatalog())
    for item in items:
        shop_id = str(uuid.uuid5(uuid.NAMESPACE_DNS, item["shop"]))
        await handle(envelope("ShopRegistered", {"shopId": shop_id, "name": item["shop"]}))
        payload = product(
            item["title"],
            description=item["description"],
            category_id=item["category"],
            prices=tuple(item["prices"]),
            created_minutes=item["minutes"],
            shop_id=shop_id,
        )
        await handle(envelope("ProductChanged", payload))
    await engine.dispose()


if __name__ == "__main__":
    sys.stdin.reconfigure(encoding="utf-8")  # type: ignore[union-attr]
    asyncio.run(seed(json.load(sys.stdin)), loop_factory=asyncio.SelectorEventLoop)
