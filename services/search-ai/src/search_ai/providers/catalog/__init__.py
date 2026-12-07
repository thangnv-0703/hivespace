"""What Search-AI reads from Catalog (ADR-0019). grpc_source.py is the only module that imports gRPC."""

from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime
from typing import Protocol
from uuid import UUID


@dataclass(frozen=True)
class CategoryNode:
    id: int
    parent_id: int | None
    name_vi: str
    name_en: str
    position: int
    image_url: str | None


@dataclass(frozen=True)
class ShopRef:
    shop_id: UUID
    name: str
    version: int


@dataclass(frozen=True)
class VariantPrice:
    variant_id: UUID
    amount: int
    currency: str


@dataclass(frozen=True)
class ProductSnapshot:
    """A product as its latest `ProductChanged` describes it, with its live variants."""

    product_id: UUID
    shop_id: UUID
    category_id: int
    title: str
    description: str
    active: bool
    variants: tuple[VariantPrice, ...]
    version: int
    created_at: datetime
    shop: ShopRef | None = None


@dataclass(frozen=True)
class ProductPage:
    products: list[ProductSnapshot]
    next_after_product_id: str
    """Empty on the last page."""


class CategoryTreeSource(Protocol):
    async def list_category_tree(self) -> list[CategoryNode]:
        """Every category, parents before children."""
        ...


class ProductSnapshotSource(Protocol):
    async def list_products(self, after_product_id: str, page_size: int) -> ProductPage:
        """Products ordered by id, Active and Inactive; empty `after_product_id` starts over."""
        ...


class CatalogSource(CategoryTreeSource, ProductSnapshotSource, Protocol):
    pass
