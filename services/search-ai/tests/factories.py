"""Events and products as the other services send them."""

from __future__ import annotations

import uuid
from datetime import UTC, datetime, timedelta
from typing import Any

from sqlalchemy import text
from sqlalchemy.ext.asyncio import AsyncEngine

from hivespace_common.eventbus import Envelope
from search_ai.providers.catalog import CategoryNode, ProductPage

NOW = datetime(2026, 12, 7, 8, 0, tzinfo=UTC)

# 1 Thời trang > 11 Áo > 111 Áo khoác, 12 Quần; 2 Điện tử; 3 Sách.
TREE = [
    CategoryNode(1, None, "Thời trang", "Fashion", 0, "https://img.test/1.png"),
    CategoryNode(2, None, "Điện tử", "Electronics", 1, None),
    CategoryNode(3, None, "Sách", "Books", 2, None),
    CategoryNode(11, 1, "Áo", "Tops", 0, None),
    CategoryNode(12, 1, "Quần", "Bottoms", 1, None),
    CategoryNode(111, 11, "Áo khoác", "Jackets", 0, None),
]


class FakeCatalog:
    def __init__(self, tree: list[CategoryNode] | None = None) -> None:
        self.tree = TREE if tree is None else tree
        self.down = False

    async def list_category_tree(self) -> list[CategoryNode]:
        if self.down:
            raise ConnectionRefusedError("catalog down")
        return list(self.tree)

    async def list_products(self, after_product_id: str, page_size: int) -> ProductPage:
        return ProductPage([], "")


def envelope(event_type: str, data: dict[str, Any], event_id: str | None = None) -> Envelope:
    return Envelope.model_validate(
        {
            "eventId": event_id or str(uuid.uuid4()),
            "eventType": event_type,
            "eventVersion": 1,
            "occurredAt": NOW.isoformat(),
            "producer": "test",
            "correlationId": str(uuid.uuid4()),
            "data": data,
        }
    )


def product(
    title: str = "Áo khoác gió nam",
    *,
    description: str = "Chống nước nhẹ.",
    category_id: int = 111,
    prices: tuple[int, ...] = (150_000,),
    status: str = "active",
    version: int = 1,
    created_minutes: int = 0,
    product_id: str | None = None,
    shop_id: str | None = None,
    variant_ids: tuple[str, ...] | None = None,
) -> dict[str, Any]:
    """A `ProductChanged/v1` payload."""
    return {
        "productId": product_id or str(uuid.uuid4()),
        "shopId": shop_id or str(uuid.uuid4()),
        "categoryId": category_id,
        "title": title,
        "description": description,
        "status": status,
        "attributes": [],
        "options": [],
        "variants": [
            {
                "variantId": variant_ids[i] if variant_ids else str(uuid.uuid4()),
                "optionValues": [],
                "price": {"amount": amount, "currency": "VND"},
            }
            for i, amount in enumerate(prices)
        ],
        "version": version,
        "changedAt": NOW.isoformat(),
        "createdAt": (NOW + timedelta(minutes=created_minutes)).isoformat(),
    }


async def rows(engine: AsyncEngine, sql: str, **params: Any) -> list[tuple[Any, ...]]:
    async with engine.connect() as conn:
        return [tuple(r) for r in await conn.execute(text(sql), params)]
