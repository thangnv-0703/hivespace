"""The response bodies of contracts/openapi/search-ai.yaml."""

from __future__ import annotations

from uuid import UUID

from pydantic import BaseModel, ConfigDict
from pydantic.alias_generators import to_camel


class _Body(BaseModel):
    model_config = ConfigDict(alias_generator=to_camel, validate_by_name=True)


class LocalizedText(_Body):
    vi: str
    en: str


class Money(_Body):
    amount: int
    currency: str


class PriceRange(_Body):
    min: Money
    max: Money


class Shop(_Body):
    id: UUID
    name: str | None


class SearchItem(_Body):
    product_id: UUID
    title: str
    shop: Shop
    price: PriceRange
    sold_out: bool


class PageMeta(_Body):
    page: int
    page_size: int
    total: int


class CategoryLink(_Body):
    id: int
    name: LocalizedText


class ChildCategory(_Body):
    id: int
    name: LocalizedText
    is_leaf: bool


class BrowsedCategory(_Body):
    id: int
    name: LocalizedText
    path: list[CategoryLink]
    children: list[ChildCategory]


class SearchResults(_Body):
    items: list[SearchItem]
    page: PageMeta
    # Left unset, and so left out, unless a category is browsed.
    category: BrowsedCategory | None = None


class TopCategory(_Body):
    id: int
    name: LocalizedText
    image_url: str | None


class TopCategoryList(_Body):
    items: list[TopCategory]
