"""FEAT-018 T7: the start-up tree load over real gRPC from a fake CatalogService (TAC-018-5)."""

from __future__ import annotations

import asyncio
import socket
from collections.abc import AsyncIterator
from typing import Any

import grpc
import httpx
import pytest
from factories import TREE, FakeCatalog, envelope, product, rows
from sqlalchemy.ext.asyncio import AsyncEngine

from hivespace.catalog.v1 import catalog_pb2, catalog_pb2_grpc
from search_ai.features.indexing import sync
from search_ai.features.indexing.consumer import make_handler
from search_ai.main import create_app
from search_ai.providers.catalog.grpc_source import GrpcCatalogSource
from search_ai.settings import Settings

pytestmark = pytest.mark.integration

TITLES = "SELECT title FROM products ORDER BY title"


class FakeCatalogService(catalog_pb2_grpc.CatalogServiceServicer):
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

    server, _ = await serve(FakeCatalogService(), port)
    categories = await asyncio.wait_for(task, timeout=60)

    assert categories == 6
    assert await rows(engine, "SELECT DISTINCT category_path FROM products") == [([1, 11, 111],)]
    await source.close()
    await server.stop(None)


async def test_tac_018_5_the_service_starts_and_searches_while_catalog_is_down(
    engine: AsyncEngine, database_url: str
) -> None:
    # Acceptance correction: TAC-018-5 through the app itself (its lifespan and its routes), not the loader alone.
    port = free_port()
    app = create_app(Settings(DATABASE_URL=database_url, CATALOG_GRPC=f"127.0.0.1:{port}"))
    transport = httpx.ASGITransport(app=app)
    async with httpx.AsyncClient(transport=transport, base_url="http://test") as client:
        # Starting must not wait for Catalog.
        lifespan = app.router.lifespan_context(app)
        await asyncio.wait_for(lifespan.__aenter__(), timeout=10)
        try:
            await make_handler(engine, FakeCatalog())(envelope("ProductChanged", product("Từ sự kiện")))
            found = await client.get("/v1/search", params={"q": "tu su kien"})
            assert found.status_code == 200
            assert [i["title"] for i in found.json()["items"]] == ["Từ sự kiện"]
            assert (await client.get("/v1/search/categories/top")).status_code == 503

            server, _ = await serve(FakeCatalogService(), port)
            try:
                for _ in range(60):
                    response = await client.get("/v1/search/categories/top")
                    if response.status_code == 200:
                        break
                    await asyncio.sleep(0.5)
                assert response.status_code == 200
                assert [c["id"] for c in response.json()["items"]] == [1, 2, 3]
            finally:
                await server.stop(None)
        finally:
            await lifespan.__aexit__(None, None, None)
