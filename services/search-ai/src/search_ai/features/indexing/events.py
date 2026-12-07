"""The parts of the consumed event payloads Search-AI uses (contracts/events)."""

from __future__ import annotations

from datetime import datetime
from typing import Literal
from uuid import UUID

from pydantic import BaseModel, ConfigDict
from pydantic.alias_generators import to_camel

from search_ai.providers.catalog import ProductSnapshot, VariantPrice


class _Payload(BaseModel):
    model_config = ConfigDict(alias_generator=to_camel, frozen=True)


class _Money(_Payload):
    amount: int
    currency: str


class _Variant(_Payload):
    variant_id: UUID
    price: _Money


class ProductChanged(_Payload):
    product_id: UUID
    shop_id: UUID
    category_id: int
    title: str
    description: str
    status: Literal["active", "inactive"]
    variants: list[_Variant]
    version: int
    created_at: datetime

    def snapshot(self) -> ProductSnapshot:
        return ProductSnapshot(
            product_id=self.product_id,
            shop_id=self.shop_id,
            category_id=self.category_id,
            title=self.title,
            description=self.description,
            active=self.status == "active",
            variants=tuple(
                VariantPrice(v.variant_id, v.price.amount, v.price.currency) for v in self.variants
            ),
            version=self.version,
            created_at=self.created_at,
        )


class ShopRegistered(_Payload):
    shop_id: UUID
    name: str


class ShopChanged(_Payload):
    shop_id: UUID
    name: str
    version: int


class StockChanged(_Payload):
    variant_id: UUID
    available: int
    version: int
