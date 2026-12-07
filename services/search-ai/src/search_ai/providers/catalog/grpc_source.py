"""`CatalogService` over gRPC (contracts/proto/hivespace/catalog/v1)."""

from __future__ import annotations

from datetime import UTC
from uuid import UUID

import grpc

from hivespace.catalog.v1 import catalog_pb2, catalog_pb2_grpc
from search_ai.providers.catalog import (
    CategoryNode,
    ProductPage,
    ProductSnapshot,
    ShopRef,
    VariantPrice,
)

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

    async def list_products(self, after_product_id: str, page_size: int) -> ProductPage:
        response = await self._stub.ListProducts(
            catalog_pb2.ListProductsRequest(after_product_id=after_product_id, page_size=page_size),
            timeout=DEADLINE_SECONDS,
        )
        return ProductPage([_snapshot(p) for p in response.products], response.next_after_product_id)


def _snapshot(p: catalog_pb2.ProductSnapshot) -> ProductSnapshot:
    shop = None
    if p.HasField("shop"):
        shop = ShopRef(UUID(p.shop.shop_id), p.shop.name, p.shop.version)
    return ProductSnapshot(
        product_id=UUID(p.product_id),
        shop_id=UUID(p.shop_id),
        category_id=p.category_id,
        title=p.title,
        description=p.description,
        active=p.status == "active",
        variants=tuple(
            VariantPrice(UUID(v.variant_id), v.price.amount, v.price.currency) for v in p.variants
        ),
        version=p.version,
        created_at=p.created_at.ToDatetime(tzinfo=UTC),
        shop=shop,
    )
