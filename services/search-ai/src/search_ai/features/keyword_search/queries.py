"""The read queries (design §5.1). Only fixed fragments are joined into SQL; values are bound."""

from __future__ import annotations

from dataclasses import dataclass
from typing import Any, Literal

from sqlalchemy import Row, text
from sqlalchemy.ext.asyncio import AsyncConnection

from search_ai.features.keyword_search.models import (
    BrowsedCategory,
    CategoryLink,
    ChildCategory,
    LocalizedText,
    Money,
    PageMeta,
    PriceRange,
    SearchItem,
    SearchResults,
    Shop,
    TopCategory,
    TopCategoryList,
)

PAGE_SIZE = 20

Sort = Literal["relevance", "newest", "price_asc", "price_desc"]


@dataclass(frozen=True)
class Search:
    """A validated request: `q` and `category_id` are never both set, relevance needs `q`.

    `shop_id` is set alone, with no other filter (FEAT-011).
    """

    q: str | None
    category_id: int | None
    shop_id: str | None
    min_price: int | None
    max_price: int | None
    sort: Sort
    page: int


_QUERY = "websearch_to_tsquery('simple', search_fold(:q))"

# Every order ends with the id, so pages never overlap (AC-018-4.7).
_ORDER: dict[Sort, str] = {
    "relevance": "rank DESC, created_at DESC, product_id",
    "newest": "created_at DESC, product_id",
    "price_asc": "min_price ASC, product_id",
    "price_desc": "max_price DESC, product_id",
}

# Shop names and the sold-out mark are read for the page's rows only. A variant without a stock row
# counts as available (FEAT-015 D-3), and neither changes the order (BR-018-10).
_PAGE = """
SELECT p.product_id, p.title, p.shop_id, p.min_price, p.max_price, p.currency, s.name AS shop_name,
       EXISTS (SELECT 1 FROM product_variants v WHERE v.product_id = p.product_id)
       AND NOT EXISTS (SELECT 1 FROM product_variants v
                       LEFT JOIN variant_stock st USING (variant_id)
                       WHERE v.product_id = p.product_id
                         AND (st.variant_id IS NULL OR st.available > 0)) AS sold_out
FROM (SELECT product_id, title, shop_id, min_price, max_price, currency, created_at, {rank} AS rank
      FROM products p {where}
      ORDER BY {order}
      LIMIT :limit OFFSET :offset) p
LEFT JOIN shops s ON s.shop_id = p.shop_id
ORDER BY {order}
"""


def _where(search: Search) -> tuple[str, dict[str, Any]]:
    conditions: list[str] = []
    params: dict[str, Any] = {}
    if search.q is not None:
        conditions.append(f"p.document @@ {_QUERY}")
        params["q"] = search.q
    if search.category_id is not None:
        # The category and everything below it (BR-018-4).
        conditions.append("p.category_path @> ARRAY[CAST(:category_id AS integer)]")
        params["category_id"] = search.category_id
    if search.shop_id is not None:
        conditions.append("p.shop_id = CAST(:shop_id AS uuid)")
        params["shop_id"] = search.shop_id
    bounds: list[str] = []
    if search.min_price is not None:
        bounds.append("x >= :min_price")
        params["min_price"] = search.min_price
    if search.max_price is not None:
        bounds.append("x <= :max_price")
        params["max_price"] = search.max_price
    if bounds:
        # One variant inside the whole range, not just overlapping ends (BR-018-8).
        in_range = " AND ".join(bounds)
        conditions.append(f"EXISTS (SELECT 1 FROM unnest(p.prices) x WHERE {in_range})")  # noqa: S608
    return (f"WHERE {' AND '.join(conditions)}" if conditions else ""), params


def _name(row: Row[Any]) -> LocalizedText:
    return LocalizedText(vi=row.name_vi, en=row.name_en)


async def browsed_category(conn: AsyncConnection, category_id: int) -> BrowsedCategory | None:
    found = (
        await conn.execute(
            text("SELECT id, name_vi, name_en, path FROM categories WHERE id = :id"),
            {"id": category_id},
        )
    ).one_or_none()
    if found is None:
        return None

    parents = await conn.execute(
        text(
            "SELECT id, name_vi, name_en FROM categories "
            "WHERE id = ANY(CAST(:ids AS integer[])) "
            "ORDER BY array_position(CAST(:ids AS integer[]), id)"
        ),
        {"ids": found.path[:-1]},
    )
    path = [CategoryLink(id=row.id, name=_name(row)) for row in parents]
    children = await conn.execute(
        text(
            "SELECT c.id, c.name_vi, c.name_en, "
            "NOT EXISTS (SELECT 1 FROM categories g WHERE g.parent_id = c.id) AS is_leaf "
            "FROM categories c WHERE c.parent_id = :id ORDER BY c.position, c.id"
        ),
        {"id": category_id},
    )
    return BrowsedCategory(
        id=found.id,
        name=_name(found),
        path=path,
        children=[ChildCategory(id=row.id, name=_name(row), is_leaf=row.is_leaf) for row in children],
    )


async def search_products(conn: AsyncConnection, search: Search) -> SearchResults:
    where, params = _where(search)
    count = text(f"SELECT count(*) FROM products p {where}")  # noqa: S608 - fixed fragments
    total: int = (await conn.execute(count, params)).scalar_one()
    rank = f"ts_rank_cd(p.document, {_QUERY})" if search.sort == "relevance" else "0"
    statement = _PAGE.format(rank=rank, where=where, order=_ORDER[search.sort])
    offset = (search.page - 1) * PAGE_SIZE
    rows = await conn.execute(text(statement), {**params, "limit": PAGE_SIZE, "offset": offset})
    items = [
        SearchItem(
            product_id=row.product_id,
            title=row.title,
            shop=Shop(id=row.shop_id, name=row.shop_name),
            price=PriceRange(
                min=Money(amount=row.min_price, currency=row.currency),
                max=Money(amount=row.max_price, currency=row.currency),
            ),
            sold_out=row.sold_out,
        )
        for row in rows
    ]
    page = PageMeta(page=search.page, page_size=PAGE_SIZE, total=total)
    return SearchResults(items=items, page=page)


async def top_categories(conn: AsyncConnection) -> TopCategoryList:
    """Empty only while the tree has not been loaded."""
    rows = await conn.execute(
        text(
            "SELECT c.id, c.name_vi, c.name_en, c.image_url "
            "FROM categories c LEFT JOIN products p ON p.category_path[1] = c.id "
            "WHERE c.parent_id IS NULL "
            "GROUP BY c.id ORDER BY count(p.product_id) DESC, c.position, c.id"
        )
    )
    return TopCategoryList(items=[TopCategory(id=r.id, name=_name(r), image_url=r.image_url) for r in rows])
