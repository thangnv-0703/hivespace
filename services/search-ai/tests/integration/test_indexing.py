"""FEAT-018 T7: events into the read model, against a real Postgres."""

from __future__ import annotations

import uuid
from collections.abc import Awaitable, Callable

import pytest
from factories import TREE, FakeCatalog, envelope, product, rows
from sqlalchemy.ext.asyncio import AsyncEngine

from hivespace_common.eventbus import Envelope
from search_ai.features.indexing.consumer import make_handler
from search_ai.providers.catalog import CategoryNode

pytestmark = pytest.mark.integration

Handle = Callable[[Envelope], Awaitable[None]]

TREE_CHANGED = {"changedAt": "2026-12-07T08:00:00Z"}
TITLES = "SELECT title FROM products ORDER BY title"
MATCH = "SELECT title FROM products WHERE document @@ websearch_to_tsquery('simple', search_fold(:q))"
PATHS = "SELECT title, category_path FROM products ORDER BY title"
TOP = """
SELECT c.id, count(p.product_id)
FROM categories c LEFT JOIN products p ON p.category_path[1] = c.id
WHERE c.parent_id IS NULL
GROUP BY c.id ORDER BY count(p.product_id) DESC, c.position
"""


@pytest.fixture
def catalog() -> FakeCatalog:
    return FakeCatalog()


@pytest.fixture
async def handle(engine: AsyncEngine, catalog: FakeCatalog) -> Handle:
    handler = make_handler(engine, catalog)
    await handler(envelope("CategoryTreeChanged", TREE_CHANGED))
    return handler


async def test_ac_018_2_4_a_deactivated_product_leaves_the_model(engine: AsyncEngine, handle: Handle) -> None:
    jacket = product()
    await handle(envelope("ProductChanged", jacket))
    assert await rows(engine, MATCH, q="ao khoac") == [("Áo khoác gió nam",)]

    await handle(envelope("ProductChanged", {**jacket, "status": "inactive", "version": 2}))

    assert await rows(engine, MATCH, q="ao khoac") == []
    assert await rows(engine, "SELECT count(*) FROM product_variants") == [(0,)]


async def test_ac_018_8_7_create_deactivate_and_reactivate_reorder_the_top_categories(
    engine: AsyncEngine, handle: Handle
) -> None:
    assert await rows(engine, TOP) == [(1, 0), (2, 0), (3, 0)]
    book = product("Sách nấu ăn", category_id=3)

    await handle(envelope("ProductChanged", book))
    assert await rows(engine, TOP) == [(3, 1), (1, 0), (2, 0)]
    await handle(envelope("ProductChanged", {**book, "status": "inactive", "version": 2}))
    assert await rows(engine, TOP) == [(1, 0), (2, 0), (3, 0)]
    await handle(envelope("ProductChanged", {**book, "status": "active", "version": 3}))
    assert await rows(engine, TOP) == [(3, 1), (1, 0), (2, 0)]


async def test_tac_018_3_a_duplicate_delivery_changes_nothing(engine: AsyncEngine, handle: Handle) -> None:
    jacket = product()
    first = envelope("ProductChanged", jacket)
    await handle(first)

    redelivered = {**jacket, "title": "Khác", "version": 9}
    await handle(envelope("ProductChanged", redelivered, event_id=first.event_id))

    assert await rows(engine, TITLES) == [("Áo khoác gió nam",)]


async def test_tac_018_3_a_stale_version_is_ignored_even_active_after_inactive(
    engine: AsyncEngine, handle: Handle
) -> None:
    jacket = product()
    await handle(envelope("ProductChanged", {**jacket, "title": "Bản 3", "version": 3}))
    await handle(envelope("ProductChanged", {**jacket, "title": "Bản 2", "version": 2}))
    assert await rows(engine, TITLES) == [("Bản 3",)]

    await handle(envelope("ProductChanged", {**jacket, "status": "inactive", "version": 5}))
    await handle(envelope("ProductChanged", {**jacket, "status": "active", "version": 4}))

    assert await rows(engine, TITLES) == []


async def test_tac_018_3_shop_and_stock_versions(engine: AsyncEngine, handle: Handle) -> None:
    shop, variant = str(uuid.uuid4()), str(uuid.uuid4())
    changed = {"shopId": shop, "name": "Tên mới", "version": 3}
    await handle(envelope("ShopRegistered", {"shopId": shop, "name": "Tên đầu"}))
    await handle(envelope("ShopChanged", changed))
    await handle(envelope("ShopChanged", {**changed, "name": "Cũ", "version": 2}))
    await handle(envelope("ShopRegistered", {"shopId": shop, "name": "Tên đầu"}))
    assert await rows(engine, "SELECT name, version FROM shops") == [("Tên mới", 3)]

    level = {"variantId": variant, "available": 0, "version": 2}
    await handle(envelope("StockChanged", level))
    await handle(envelope("StockChanged", {**level, "available": 5, "version": 1}))
    assert await rows(engine, "SELECT available, version FROM variant_stock") == [(0, 2)]


async def test_an_edit_replaces_the_prices_and_variants(engine: AsyncEngine, handle: Handle) -> None:
    jacket = product(prices=(150_000, 350_000))
    await handle(envelope("ProductChanged", jacket))
    assert await rows(engine, "SELECT prices, min_price, max_price, currency FROM products") == [
        ([150_000, 350_000], 150_000, 350_000, "VND")
    ]

    edited = product(prices=(200_000,), version=2, product_id=jacket["productId"])
    await handle(envelope("ProductChanged", edited))

    assert await rows(engine, "SELECT prices, min_price, max_price FROM products") == [
        ([200_000], 200_000, 200_000)
    ]
    assert await rows(engine, "SELECT variant_id::text FROM product_variants") == [
        (edited["variants"][0]["variantId"],)
    ]


async def test_a_tree_change_rewrites_every_category_path(
    engine: AsyncEngine, catalog: FakeCatalog, handle: Handle
) -> None:
    await handle(envelope("ProductChanged", product()))
    assert await rows(engine, PATHS) == [("Áo khoác gió nam", [1, 11, 111])]

    # The jackets move under Quần.
    moved = CategoryNode(111, 12, "Áo khoác", "Jackets", 0, None)
    catalog.tree = [*(n for n in TREE if n.id != 111), moved]
    await handle(envelope("CategoryTreeChanged", TREE_CHANGED))

    assert await rows(engine, PATHS) == [("Áo khoác gió nam", [1, 12, 111])]


async def test_a_product_indexed_before_the_tree_gets_its_path_with_it(
    engine: AsyncEngine,
) -> None:
    handler = make_handler(engine, FakeCatalog())
    await handler(envelope("ProductChanged", product()))
    assert await rows(engine, PATHS) == [("Áo khoác gió nam", [])]

    await handler(envelope("CategoryTreeChanged", TREE_CHANGED))

    assert await rows(engine, PATHS) == [("Áo khoác gió nam", [1, 11, 111])]


async def test_a_failed_tree_read_leaves_the_event_to_be_delivered_again(
    engine: AsyncEngine, catalog: FakeCatalog, handle: Handle
) -> None:
    again = envelope("CategoryTreeChanged", TREE_CHANGED)
    catalog.down = True
    with pytest.raises(ConnectionRefusedError):
        await handle(again)
    assert await rows(engine, "SELECT count(*) FROM categories") == [(6,)]

    catalog.down = False
    catalog.tree = TREE[:3]
    await handle(again)

    assert await rows(engine, "SELECT count(*) FROM categories") == [(3,)]


async def test_an_unrelated_event_only_records_itself(engine: AsyncEngine, handle: Handle) -> None:
    await handle(envelope("UserRegistered", {"userId": str(uuid.uuid4())}))

    assert await rows(engine, "SELECT count(*) FROM products") == [(0,)]
    assert await rows(engine, "SELECT count(*) FROM inbox") == [(2,)]
