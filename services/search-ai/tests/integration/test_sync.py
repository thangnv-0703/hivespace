"""FEAT-018 T7: the start-up sync over real gRPC from a fake CatalogService (TAC-018-5, -8)."""

from __future__ import annotations

import asyncio
import socket
import uuid
from collections.abc import AsyncIterator
from typing import Any

import grpc
import pytest
from factories import NOW, TREE, envelope, product, rows
from google.protobuf.timestamp_pb2 import Timestamp
from sqlalchemy.ext.asyncio import AsyncEngine

from hivespace.catalog.v1 import catalog_pb2, catalog_pb2_grpc
from hivespace.common.v1 import money_pb2
from search_ai.features.indexing import sync
from search_ai.features.indexing.consumer import make_handler
from search_ai.providers.catalog.grpc_source import GrpcCatalogSource

pytestmark = pytest.mark.integration

SHOP = str(uuid.uuid4())
TITLES = "SELECT title FROM products ORDER BY title"


def snapshot(
    title: str, product_id: str, status: str = "active", version: int = 1
) -> catalog_pb2.ProductSnapshot:
    created = Timestamp()
    created.FromDatetime(NOW)
    price = money_pb2.Money(amount=150_000, currency="VND")
    return catalog_pb2.ProductSnapshot(
        product_id=product_id,
        shop_id=SHOP,
        category_id=111,
        title=title,
        description="Mô tả.",
        status=status,
        variants=[catalog_pb2.VariantPrice(variant_id=str(uuid.uuid4()), price=price)],
        version=version,
        created_at=created,
        shop=catalog_pb2.ShopRef(shop_id=SHOP, name="Tiệm Áo", version=2),
    )


class FakeCatalogService(catalog_pb2_grpc.CatalogServiceServicer):
    def __init__(self, products: list[catalog_pb2.ProductSnapshot]) -> None:
        self.products = sorted(products, key=lambda p: p.product_id)
        self.cursors: list[str] = []
        self.fail_at: set[int] = set()

    async def ListCategoryTree(self, request: Any, context: Any) -> AsyncIterator[Any]:
        for n in TREE:
            node = catalog_pb2.ListCategoryTreeResponse(
                id=n.id, name_vi=n.name_vi, name_en=n.name_en, position=n.position
            )
            if n.parent_id is not None:
                node.parent_id = n.parent_id
            if n.image_url is not None:
                node.image_url = n.image_url
            yield node

    async def ListProducts(self, request: Any, context: Any) -> Any:
        self.cursors.append(request.after_product_id)
        if len(self.cursors) in self.fail_at:
            await context.abort(grpc.StatusCode.UNAVAILABLE, "restarting")
        after = [p for p in self.products if p.product_id > request.after_product_id]
        page = after[: request.page_size]
        more = page[-1].product_id if len(page) == request.page_size else ""
        return catalog_pb2.ListProductsResponse(products=page, next_after_product_id=more)


async def serve(service: FakeCatalogService, port: int = 0) -> tuple[grpc.aio.Server, int]:
    server = grpc.aio.server()
    catalog_pb2_grpc.add_CatalogServiceServicer_to_server(service, server)
    bound = server.add_insecure_port(f"127.0.0.1:{port}")
    await server.start()
    return server, bound


def free_port() -> int:
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return int(s.getsockname()[1])


async def short_wait(_: float) -> None:
    await asyncio.sleep(0.05)


def ids(n: int) -> list[str]:
    return sorted(str(uuid.uuid4()) for _ in range(n))


async def test_tac_018_8_the_sync_fills_an_empty_model_and_keeps_a_newer_applied_version(
    engine: AsyncEngine,
) -> None:
    first, second, gone, off = ids(4)
    service = FakeCatalogService(
        [
            snapshot("A", first),
            snapshot("B", second),
            snapshot("Đã tắt sau đó", gone),  # older than the event already applied
            snapshot("Ngừng bán", off, status="inactive", version=2),
        ]
    )
    server, port = await serve(service)
    source = GrpcCatalogSource(f"127.0.0.1:{port}")
    deactivated = product("x", product_id=gone, status="inactive", version=7)
    await make_handler(engine, source)(envelope("ProductChanged", deactivated))

    result = await sync.run(engine, source, page_size=3, sleep=short_wait)

    assert (result.categories, result.products, result.applied) == (6, 4, 3)
    assert await rows(
        engine,
        "SELECT p.title, s.name, p.created_at, p.category_path "
        "FROM products p JOIN shops s USING (shop_id) ORDER BY p.title",
    ) == [("A", "Tiệm Áo", NOW, [1, 11, 111]), ("B", "Tiệm Áo", NOW, [1, 11, 111])]
    versions = "SELECT version FROM product_versions WHERE product_id = :id"
    assert await rows(engine, versions, id=gone) == [(7,)]

    # A second start skips every version it already has.
    again = await sync.run(engine, source, page_size=3, sleep=short_wait)
    assert (again.products, again.applied) == (4, 0)
    await source.close()
    await server.stop(None)


async def test_tac_018_8_a_failed_page_is_retried_from_the_last_committed_cursor(
    engine: AsyncEngine,
) -> None:
    all_ids = ids(5)
    service = FakeCatalogService([snapshot(f"P{i}", pid) for i, pid in enumerate(all_ids)])
    service.fail_at = {2, 3}
    server, port = await serve(service)
    source = GrpcCatalogSource(f"127.0.0.1:{port}")

    result = await sync.run(engine, source, page_size=2, sleep=short_wait)

    assert result.applied == 5
    assert service.cursors == ["", all_ids[1], all_ids[1], all_ids[1], all_ids[3]]
    assert await rows(engine, TITLES) == [("P0",), ("P1",), ("P2",), ("P3",), ("P4",)]
    await source.close()
    await server.stop(None)


async def test_tac_018_5_the_sync_waits_for_catalog_while_the_model_keeps_serving(
    engine: AsyncEngine,
) -> None:
    port = free_port()
    source = GrpcCatalogSource(f"127.0.0.1:{port}")
    task = asyncio.create_task(sync.run(engine, source, sleep=short_wait))
    # Catalog is down: events still index, and the model still answers.
    await asyncio.sleep(0.5)
    await make_handler(engine, source)(envelope("ProductChanged", product("Từ sự kiện")))
    assert not task.done()
    assert await rows(engine, TITLES) == [("Từ sự kiện",)]

    service = FakeCatalogService([snapshot("Từ đồng bộ", str(uuid.uuid4()))])
    server, _ = await serve(service, port)
    result = await asyncio.wait_for(task, timeout=60)

    assert (result.categories, result.applied) == (6, 1)
    assert set(await rows(engine, TITLES)) == {("Từ sự kiện",), ("Từ đồng bộ",)}
    assert await rows(engine, "SELECT DISTINCT category_path FROM products") == [([1, 11, 111],)]
    await source.close()
    await server.stop(None)
