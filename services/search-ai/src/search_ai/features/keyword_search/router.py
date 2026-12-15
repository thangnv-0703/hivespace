"""The two public routes and their parameter rules (design §3.1, §3.2)."""

from __future__ import annotations

import contextlib
import logging
import re
from collections.abc import AsyncIterator
from typing import Annotated, cast, get_args

from fastapi import APIRouter, Query
from sqlalchemy import text
from sqlalchemy.exc import SQLAlchemyError
from sqlalchemy.ext.asyncio import AsyncConnection, AsyncEngine

from hivespace_common.errors import ApiError, FieldError
from search_ai.features.keyword_search import queries
from search_ai.features.keyword_search.models import SearchResults, TopCategoryList

log = logging.getLogger(__name__)

MAX_QUERY_LENGTH = 200
_DIGITS = re.compile(r"[0-9]{1,19}")
_MAX_AMOUNT = 2**63 - 1
_MAX_PAGE = 2**31 - 1
_MAX_CATEGORY_ID = 2**31 - 1
_UUID = re.compile(r"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")

# Parameters arrive as text, so every rejection carries a search.* code instead of FastAPI's 422.
Param = Annotated[str | None, Query()]


def _integer(value: str, minimum: int, maximum: int) -> int | None:
    if not _DIGITS.fullmatch(value):
        return None
    number = int(value)
    return number if minimum <= number <= maximum else None


def parse(
    *,
    q: str | None,
    category_id: str | None,
    shop_id: str | None = None,
    min_price: str | None,
    max_price: str | None,
    currency: str | None,
    sort: str | None,
    page: str | None,
    accepted_currency: str,
) -> queries.Search:
    errors: list[FieldError] = []
    # Postgres text cannot hold NUL.
    keyword = (q or "").replace("\x00", " ").strip() or None
    if keyword is not None and len(keyword) > MAX_QUERY_LENGTH:
        errors.append(FieldError("q", "search.query_too_long", {"max": MAX_QUERY_LENGTH}))
    # One detail whatever the filters are: a shop's list takes no other filter, so the filters' own checks are
    # skipped (FEAT-011 §3.5, TAC-011-3).
    shop_with_filter = shop_id is not None and (
        keyword is not None or category_id is not None or min_price is not None or max_price is not None
    )
    if shop_with_filter:
        errors.append(FieldError("shopId", "search.shop_with_filter"))
    elif keyword is not None and category_id is not None:
        errors.append(FieldError("categoryId", "search.category_with_query"))

    default: queries.Sort = "relevance" if keyword is not None else "newest"
    order = default if sort is None else sort
    if order not in get_args(queries.Sort) or (order == "relevance" and keyword is None):
        errors.append(FieldError("sort", "search.sort_invalid"))

    prices: dict[str, int] = {}
    for field, value in (("minPrice", min_price), ("maxPrice", max_price)):
        if value is None or shop_with_filter:
            continue
        amount = _integer(value, 0, _MAX_AMOUNT)
        if amount is None:
            errors.append(FieldError(field, "search.price_invalid"))
        else:
            prices[field] = amount
    if currency is not None and currency != accepted_currency:
        errors.append(FieldError("currency", "search.currency_invalid"))

    number = 1 if page is None else _integer(page, 1, _MAX_PAGE)
    if number is None:
        errors.append(FieldError("page", "search.page_invalid"))

    if errors:
        raise ApiError.validation(errors)
    low, high = prices.get("minPrice"), prices.get("maxPrice")
    if low is not None and high is not None and low > high:
        raise ApiError("search.price_range_invalid")

    category = None
    if category_id is not None:
        category = _integer(category_id, 0, _MAX_CATEGORY_ID)
        if category is None:
            raise ApiError("common.not_found")
    shop = None
    if shop_id is not None:
        if not _UUID.fullmatch(shop_id):
            raise ApiError("common.not_found")
        shop = shop_id.lower()
    return queries.Search(
        q=keyword,
        category_id=category,
        shop_id=shop,
        min_price=low,
        max_price=high,
        sort=cast(queries.Sort, order),
        page=cast(int, number),
    )


def make_router(engine: AsyncEngine, *, currency: str, timeout_seconds: float) -> APIRouter:
    router = APIRouter()
    accepted_currency = currency

    @contextlib.asynccontextmanager
    async def read() -> AsyncIterator[AsyncConnection]:
        """One transaction whose statements are cut off after the query timeout (D-9)."""
        try:
            async with engine.begin() as conn:
                # One snapshot for the count and the page, so an indexing commit between them
                # cannot make them disagree.
                await conn.execute(text("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY"))
                # Local to this transaction: indexing shares the engine and must not be cut off.
                await conn.execute(
                    text("SELECT set_config('statement_timeout', :ms, true)"),
                    {"ms": str(int(timeout_seconds * 1000))},
                )
                yield conn
        except (SQLAlchemyError, OSError, TimeoutError) as error:
            log.warning("search store unavailable", exc_info=True)
            raise ApiError("common.dependency_unavailable") from error

    @router.get("/v1/search", response_model_exclude_unset=True)
    async def search_products(
        q: Param = None,
        categoryId: Param = None,
        shopId: Param = None,
        minPrice: Param = None,
        maxPrice: Param = None,
        currency: Param = None,
        sort: Param = None,
        page: Param = None,
    ) -> SearchResults:
        search = parse(
            q=q,
            category_id=categoryId,
            shop_id=shopId,
            min_price=minPrice,
            max_price=maxPrice,
            currency=currency,
            sort=sort,
            page=page,
            accepted_currency=accepted_currency,
        )
        async with read() as conn:
            category = None
            if search.category_id is not None:
                category = await queries.browsed_category(conn, search.category_id)
                if category is None:
                    raise ApiError("common.not_found")
            results = await queries.search_products(conn, search)
        if category is not None:
            results.category = category
        return results

    @router.get("/v1/search/categories/top")
    async def list_top_categories() -> TopCategoryList:
        async with read() as conn:
            categories = await queries.top_categories(conn)
        if not categories.items:
            raise ApiError("common.dependency_unavailable")
        return categories

    return router
