"""`CatalogService` over gRPC (contracts/proto/hivespace/catalog/v1)."""

from __future__ import annotations

import grpc

from hivespace.catalog.v1 import catalog_pb2, catalog_pb2_grpc
from search_ai.providers.catalog import CategoryNode

DEADLINE_SECONDS = 10


class GrpcCatalogSource:
    def __init__(self, address: str) -> None:
        # Internal ingress without TLS (h2c). The default reconnect backoff reaches 2 minutes,
        # which would delay the sync long after Catalog is back.
        self._channel = grpc.aio.insecure_channel(
            address, options=[("grpc.max_reconnect_backoff_ms", 10_000)]
        )
        self._stub = catalog_pb2_grpc.CatalogServiceStub(self._channel)

    async def close(self) -> None:
        await self._channel.close()

    async def list_category_tree(self) -> list[CategoryNode]:
        # Read to the end before anything is written, so a broken stream changes nothing.
        stream = self._stub.ListCategoryTree(catalog_pb2.ListCategoryTreeRequest(), timeout=DEADLINE_SECONDS)
        return [
            CategoryNode(
                id=n.id,
                parent_id=n.parent_id if n.HasField("parent_id") else None,
                name_vi=n.name_vi,
                name_en=n.name_en,
                position=n.position,
                image_url=n.image_url if n.HasField("image_url") else None,
            )
            async for n in stream
        ]
