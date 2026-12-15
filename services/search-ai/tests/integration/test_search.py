"""FEAT-018 T8: the two routes over a real Postgres, the read model filled by the consumers."""

from __future__ import annotations

import uuid
from collections.abc import AsyncIterator, Awaitable, Callable
from typing import Any

import httpx
import pytest
from factories import FakeCatalog, envelope, product
from sqlalchemy import text
from sqlalchemy.ext.asyncio import AsyncEngine

from search_ai.features.indexing.consumer import make_handler
from search_ai.main import create_app
from search_ai.settings import Settings

pytestmark = pytest.mark.integration

Send = Callable[[str, dict[str, Any]], Awaitable[None]]
Index = Callable[..., Awaitable[str]]


def client_for(url: str, **settings: Any) -> httpx.AsyncClient:
    app = create_app(Settings(DATABASE_URL=url, **settings))
    return httpx.AsyncClient(transport=httpx.ASGITransport(app=app), base_url="http://test")


@pytest.fixture
async def client(engine: AsyncEngine, database_url: str) -> AsyncIterator[httpx.AsyncClient]:
    async with client_for(database_url) as client:
        yield client


@pytest.fixture
async def send(engine: AsyncEngine, client: httpx.AsyncClient) -> Send:
    handle = make_handler(engine, FakeCatalog())

    async def _send(event_type: str, data: dict[str, Any]) -> None:
        await handle(envelope(event_type, data))

    return _send


@pytest.fixture
async def index(send: Send) -> Index:
    await send("CategoryTreeChanged", {})

    async def _index(title: str = "Áo khoác gió nam", **fields: Any) -> str:
        payload = product(title, **fields)
        await send("ProductChanged", payload)
        return str(payload["productId"])

    return _index


async def search(client: httpx.AsyncClient, **params: Any) -> dict[str, Any]:
    response = await client.get("/v1/search", params=params)
    assert response.status_code == 200, response.text
    return dict(response.json())


async def titles(client: httpx.AsyncClient, **params: Any) -> list[str]:
    return [i["title"] for i in (await search(client, **params))["items"]]


async def test_ac_018_1_4_and_2_6_pages_of_twenty_with_the_full_count(
    client: httpx.AsyncClient, index: Index
) -> None:
    for i in range(45):
        await index(f"Áo khoác {i:02}", created_minutes=i)

    first = await search(client)
    assert first["page"] == {"page": 1, "pageSize": 20, "total": 45}
    assert [i["title"] for i in first["items"]][:2] == ["Áo khoác 44", "Áo khoác 43"]
    assert "category" not in first
    assert len(await titles(client, page=2)) == 20
    assert len(await titles(client, page=3, q="áo khoác")) == 5
    past = await search(client, page=4)
    assert (past["items"], past["page"]["total"]) == ([], 45)


async def test_ac_018_2_1_to_2_3_title_and_description_ignoring_diacritics(
    client: httpx.AsyncClient, index: Index
) -> None:
    await index("Áo khoác gió nam", description="Vải nhẹ.")
    await index("Đồng hồ", description="Mặt kính sapphire.")

    assert await titles(client, q="áo khoác") == ["Áo khoác gió nam"]
    assert await titles(client, q="ao khoac") == ["Áo khoác gió nam"]
    assert await titles(client, q="dong ho") == ["Đồng hồ"]
    assert await titles(client, q="SAPPHIRE") == ["Đồng hồ"]
    assert await titles(client, q="!!!") == []
    assert len(await titles(client, q="   ")) == 2


async def test_ac_018_2_4_an_inactive_product_is_not_returned(client: httpx.AsyncClient, send: Send) -> None:
    jacket = product()
    await send("ProductChanged", jacket)
    assert await titles(client, q="áo khoác") == ["Áo khoác gió nam"]

    await send("ProductChanged", {**jacket, "status": "inactive", "version": 2})

    assert await titles(client, q="áo khoác") == []
    assert await titles(client) == []


async def test_ac_018_2_5_a_title_match_ranks_first_by_default(
    client: httpx.AsyncClient, index: Index
) -> None:
    await index("Túi vải", description="Đựng vừa áo mưa.", created_minutes=5)
    await index("Áo mưa", description="Nhựa dẻo.", created_minutes=0)

    assert await titles(client, q="áo mưa") == ["Áo mưa", "Túi vải"]
    assert await titles(client, q="áo mưa", sort="newest") == ["Túi vải", "Áo mưa"]


async def test_ac_018_3_1_and_3_2_browse_includes_everything_below_newest_first(
    client: httpx.AsyncClient, index: Index
) -> None:
    await index("Trong Thời trang", category_id=1, created_minutes=0)
    await index("Trong Áo khoác", category_id=111, created_minutes=1)
    await index("Trong Điện tử", category_id=2, created_minutes=2)

    body = await search(client, categoryId=1)

    assert [i["title"] for i in body["items"]] == ["Trong Áo khoác", "Trong Thời trang"]
    assert body["category"] == {
        "id": 1,
        "name": {"vi": "Thời trang", "en": "Fashion"},
        "path": [],
        "children": [
            {"id": 11, "name": {"vi": "Áo", "en": "Tops"}, "isLeaf": False},
            {"id": 12, "name": {"vi": "Quần", "en": "Bottoms"}, "isLeaf": True},
        ],
    }
    leaf = (await search(client, categoryId=111))["category"]
    assert [p["id"] for p in leaf["path"]] == [1, 11]
    assert leaf["children"] == []


async def test_ac_018_4_4_and_4_5_one_variant_must_be_inside_the_range(
    client: httpx.AsyncClient, index: Index
) -> None:
    await index("Hai giá", prices=(150_000, 350_000))
    await index("Hai đầu", prices=(100_000, 500_000))
    await index("Đắt", prices=(250_000,))

    assert set(await titles(client, maxPrice=200_000)) == {"Hai giá", "Hai đầu"}
    assert await titles(client, minPrice=200_000, maxPrice=300_000) == ["Đắt"]
    assert set(await titles(client, minPrice=350_000)) == {"Hai giá", "Hai đầu"}


async def test_ac_018_4_7_each_sort_order(client: httpx.AsyncClient, index: Index) -> None:
    await index("A", prices=(300_000,), created_minutes=0)
    await index("B", prices=(100_000, 900_000), created_minutes=1)
    await index("C", prices=(200_000,), created_minutes=2)

    assert await titles(client, sort="price_asc") == ["B", "C", "A"]
    assert await titles(client, sort="price_desc") == ["B", "A", "C"]
    assert await titles(client, sort="newest") == ["C", "B", "A"]


async def test_ac_018_4_7_ties_are_broken_by_product_id(client: httpx.AsyncClient, index: Index) -> None:
    ids = sorted(str(uuid.uuid4()) for _ in range(3))
    for product_id in reversed(ids):
        await index("Giống nhau", product_id=product_id)

    for params in ({"sort": "price_asc"}, {"sort": "price_desc"}, {}, {"q": "giong"}):
        body = await search(client, **params)
        assert [i["productId"] for i in body["items"]] == ids


async def test_ac_018_4_8_every_condition_applies_together(client: httpx.AsyncClient, index: Index) -> None:
    await index("Áo rẻ", prices=(100_000,), category_id=11)
    await index("Áo vừa", prices=(200_000,), category_id=111)
    await index("Áo đắt", prices=(900_000,), category_id=11)
    await index("Quần vừa", prices=(200_000,), category_id=12)

    both = {"minPrice": 100_000, "maxPrice": 300_000, "sort": "price_desc"}
    assert await titles(client, q="áo", **both) == ["Áo vừa", "Áo rẻ"]
    assert await titles(client, categoryId=11, **both) == ["Áo vừa", "Áo rẻ"]


async def test_ac_018_5_3_sold_out_is_marked_and_keeps_its_place(
    client: httpx.AsyncClient, index: Index, send: Send
) -> None:
    variants = (str(uuid.uuid4()), str(uuid.uuid4()))
    await index("Cũ hơn", created_minutes=0)
    await index("Mới hơn", prices=(1, 2), variant_ids=variants, created_minutes=1)

    async def marks() -> list[tuple[str, bool]]:
        return [(i["title"], i["soldOut"]) for i in (await search(client))["items"]]

    # Without stock data every variant counts as available.
    assert await marks() == [("Mới hơn", False), ("Cũ hơn", False)]
    await send("StockChanged", {"variantId": variants[0], "available": 0, "version": 1})
    assert await marks() == [("Mới hơn", False), ("Cũ hơn", False)]
    await send("StockChanged", {"variantId": variants[1], "available": 0, "version": 1})
    assert await marks() == [("Mới hơn", True), ("Cũ hơn", False)]


async def test_an_item_carries_the_shop_name_once_it_is_known(
    client: httpx.AsyncClient, index: Index, send: Send
) -> None:
    shop = str(uuid.uuid4())
    product_id = await index(shop_id=shop, prices=(150_000, 350_000))
    assert (await search(client))["items"][0]["shop"] == {"id": shop, "name": None}

    await send("ShopRegistered", {"shopId": shop, "name": "Tiệm Áo"})

    assert (await search(client))["items"] == [
        {
            "productId": product_id,
            "title": "Áo khoác gió nam",
            "shop": {"id": shop, "name": "Tiệm Áo"},
            "price": {
                "min": {"amount": 150_000, "currency": "VND"},
                "max": {"amount": 350_000, "currency": "VND"},
            },
            "soldOut": False,
        }
    ]


async def top(client: httpx.AsyncClient) -> list[int]:
    response = await client.get("/v1/search/categories/top")
    assert response.status_code == 200, response.text
    return [c["id"] for c in response.json()["items"]]


async def test_ac_018_8_4_to_8_6_top_categories_by_active_products(
    client: httpx.AsyncClient, index: Index
) -> None:
    assert await top(client) == [1, 2, 3]  # all empty: file order

    # Sách 3, Điện tử 2, Thời trang 0.
    for category in (3, 3, 3, 2, 2):
        await index(category_id=category)
    assert await top(client) == [3, 2, 1]

    # Products below a root count for it; equal counts keep file order.
    for category in (111, 12):
        await index(category_id=category)
    assert await top(client) == [3, 1, 2]

    items = (await client.get("/v1/search/categories/top")).json()["items"]
    assert {c["id"]: c["imageUrl"] for c in items} == {
        1: "https://img.test/1.png",
        2: None,
        3: None,
    }


async def test_ac_018_8_7_create_deactivate_and_reactivate_reorder_the_top_categories(
    client: httpx.AsyncClient, send: Send
) -> None:
    # Through the route, not a copy of its query (acceptance correction).
    await send("CategoryTreeChanged", {})
    assert await top(client) == [1, 2, 3]
    book = product("Sách nấu ăn", category_id=3)

    await send("ProductChanged", book)
    assert await top(client) == [3, 1, 2]
    await send("ProductChanged", {**book, "status": "inactive", "version": 2})
    assert await top(client) == [1, 2, 3]
    await send("ProductChanged", {**book, "status": "active", "version": 3})
    assert await top(client) == [3, 1, 2]


@pytest.mark.parametrize(
    ("params", "field", "code"),
    [
        ({"q": "áo", "categoryId": "1"}, "categoryId", "search.category_with_query"),
        ({"sort": "relevance"}, "sort", "search.sort_invalid"),
        ({"categoryId": "1", "sort": "relevance"}, "sort", "search.sort_invalid"),
        ({"sort": "popular"}, "sort", "search.sort_invalid"),
        ({"minPrice": "-1"}, "minPrice", "search.price_invalid"),
        ({"maxPrice": "1.5"}, "maxPrice", "search.price_invalid"),
        ({"maxPrice": "9223372036854775808"}, "maxPrice", "search.price_invalid"),
        ({"currency": "USD"}, "currency", "search.currency_invalid"),
        ({"page": "0"}, "page", "search.page_invalid"),
        ({"page": "two"}, "page", "search.page_invalid"),
        ({"q": "a" * 201}, "q", "search.query_too_long"),
    ],
)
async def test_tac_018_7_each_invalid_parameter_has_its_detail_code(
    client: httpx.AsyncClient, params: dict[str, str], field: str, code: str
) -> None:
    response = await client.get("/v1/search", params=params, headers={"Accept-Language": "en"})

    assert response.status_code == 400
    body = response.json()
    assert body["code"] == "common.validation_failed"
    assert [(d["field"], d["code"]) for d in body["details"]] == [(field, code)]
    assert body["details"][0]["message"] not in ("", code)


async def test_tac_018_7_every_invalid_field_is_reported(client: httpx.AsyncClient) -> None:
    params = {"page": "0", "minPrice": "x", "currency": "USD", "sort": "no"}

    response = await client.get("/v1/search", params=params)

    fields = sorted(d["field"] for d in response.json()["details"])
    assert fields == ["currency", "minPrice", "page", "sort"]


async def test_tac_018_7_vnd_is_assumed_and_may_be_named(client: httpx.AsyncClient, index: Index) -> None:
    await index()

    assert await titles(client, minPrice=1) == ["Áo khoác gió nam"]
    assert await titles(client, minPrice=1, currency="VND") == ["Áo khoác gió nam"]
    assert await titles(client, q="a" * 200) == []


async def test_a_minimum_above_the_maximum_is_refused(client: httpx.AsyncClient) -> None:
    response = await client.get("/v1/search", params={"minPrice": 300_000, "maxPrice": 200_000})

    assert response.status_code == 400
    assert response.json() == {
        "code": "search.price_range_invalid",
        "message": "Giá tối thiểu phải nhỏ hơn hoặc bằng giá tối đa.",
    }


@pytest.mark.parametrize("category", ["999", "abc", "99999999999"])
async def test_an_unknown_category_is_not_found(client: httpx.AsyncClient, category: str) -> None:
    response = await client.get("/v1/search", params={"categoryId": category})

    assert response.status_code == 404
    assert response.json()["code"] == "common.not_found"


async def test_top_categories_are_unavailable_until_the_tree_is_loaded(
    client: httpx.AsyncClient,
) -> None:
    response = await client.get("/v1/search/categories/top")

    assert response.status_code == 503
    assert response.json()["code"] == "common.dependency_unavailable"


async def test_a_query_over_the_timeout_answers_503(engine: AsyncEngine, database_url: str) -> None:
    async with client_for(database_url, QUERY_TIMEOUT_SECONDS=0.2) as client:
        async with engine.connect() as blocker:
            await blocker.execute(text("LOCK TABLE products IN ACCESS EXCLUSIVE MODE"))
            response = await client.get("/v1/search")

    assert response.status_code == 503
    assert response.json()["code"] == "common.dependency_unavailable"


async def test_an_unreachable_database_answers_503(engine: AsyncEngine) -> None:
    async with client_for("postgresql+psycopg://x:x@127.0.0.1:1/none") as client:
        response = await client.get("/v1/search")

    assert response.status_code == 503
    assert response.json()["code"] == "common.dependency_unavailable"


# ---- FEAT-011: a shop's own products ----


async def test_ac_011_2_1_a_shop_lists_only_its_active_products_newest_first(
    client: httpx.AsyncClient, index: Index, send: Send
) -> None:
    mine, other = str(uuid.uuid4()), str(uuid.uuid4())
    await index("Của tôi cũ", shop_id=mine, created_minutes=0)
    await index("Của tôi mới", shop_id=mine, created_minutes=2)
    await index("Của người khác", shop_id=other, created_minutes=3)
    hidden = product("Đã ẩn", shop_id=mine, created_minutes=4)
    await send("ProductChanged", hidden)
    await send("ProductChanged", {**hidden, "status": "inactive", "version": 2})

    result = await search(client, shopId=mine)

    assert [i["title"] for i in result["items"]] == ["Của tôi mới", "Của tôi cũ"]
    assert {i["shop"]["id"] for i in result["items"]} == {mine}
    assert result["page"]["total"] == 2


async def test_ac_011_2_2_a_shop_with_25_products_has_pages_of_20_then_5(
    client: httpx.AsyncClient, index: Index
) -> None:
    shop = str(uuid.uuid4())
    for i in range(25):
        await index(f"Hàng {i:02}", shop_id=shop, created_minutes=i)

    first = await search(client, shopId=shop)
    second = await search(client, shopId=shop, page=2)

    assert (len(first["items"]), first["page"]) == (20, {"page": 1, "pageSize": 20, "total": 25})
    assert (len(second["items"]), second["page"]["total"]) == (5, 25)
    assert not {i["productId"] for i in first["items"]} & {i["productId"] for i in second["items"]}


async def test_ac_011_2_3_a_shop_sorts_by_lowest_or_highest_variant_price(
    client: httpx.AsyncClient, index: Index
) -> None:
    shop = str(uuid.uuid4())
    await index("Giữa", shop_id=shop, prices=(200_000, 250_000))
    await index("Rẻ", shop_id=shop, prices=(100_000, 900_000))
    await index("Đắt", shop_id=shop, prices=(300_000, 1_000_000))

    assert await titles(client, shopId=shop, sort="price_asc") == ["Rẻ", "Giữa", "Đắt"]
    assert await titles(client, shopId=shop, sort="price_desc") == ["Đắt", "Rẻ", "Giữa"]


async def test_ac_011_2_5_a_sold_out_product_keeps_its_place_in_the_shop(
    client: httpx.AsyncClient, index: Index, send: Send
) -> None:
    shop = str(uuid.uuid4())
    variant = str(uuid.uuid4())
    await index("Cũ hơn", shop_id=shop, created_minutes=0)
    await index("Mới hơn", shop_id=shop, variant_ids=(variant,), created_minutes=1)
    await send("StockChanged", {"variantId": variant, "available": 0, "version": 1})

    items = (await search(client, shopId=shop))["items"]

    assert [(i["title"], i["soldOut"]) for i in items] == [("Mới hơn", True), ("Cũ hơn", False)]


async def test_ac_011_5_2_the_shop_list_and_total_follow_the_product_through_its_life(
    client: httpx.AsyncClient, send: Send, index: Index
) -> None:
    await send("CategoryTreeChanged", {})
    shop = str(uuid.uuid4())

    async def state() -> tuple[list[str], int]:
        result = await search(client, shopId=shop)
        return [i["title"] for i in result["items"]], result["page"]["total"]

    assert await state() == ([], 0)
    item = product("Bánh", shop_id=shop)
    await send("ProductChanged", item)
    assert await state() == (["Bánh"], 1)
    await send("ProductChanged", {**item, "title": "Bánh mì", "version": 2})
    assert await state() == (["Bánh mì"], 1)
    await send("ProductChanged", {**item, "title": "Bánh mì", "status": "inactive", "version": 3})
    assert await state() == ([], 0)
    await send("ProductChanged", {**item, "title": "Bánh mì", "status": "active", "version": 4})
    assert await state() == (["Bánh mì"], 1)


async def test_a_shop_search_does_not_know_gives_no_items(client: httpx.AsyncClient) -> None:
    result = await search(client, shopId=str(uuid.uuid4()))

    assert result["items"] == []
    assert result["page"]["total"] == 0


@pytest.mark.parametrize(
    "extra",
    [
        {"q": "áo"},
        {"categoryId": "1"},
        {"minPrice": "1"},
        {"maxPrice": "9"},
        {"q": "áo", "minPrice": "1"},
        {"q": "áo", "categoryId": "1"},
        {"minPrice": "abc"},
        {"minPrice": "9", "maxPrice": "1"},
        {"q": "a" * 201},
        {"minPrice": "1", "currency": "USD"},
        {"categoryId": "1", "sort": "relevance"},
    ],
)
async def test_tac_011_3_a_shop_with_a_filter_is_one_search_shop_with_filter_detail(
    client: httpx.AsyncClient, extra: dict[str, str]
) -> None:
    response = await client.get("/v1/search", params={"shopId": str(uuid.uuid4()), **extra})

    assert response.status_code == 400
    body = response.json()
    assert body["code"] == "common.validation_failed"
    assert [(d["field"], d["code"]) for d in body["details"]] == [("shopId", "search.shop_with_filter")]


@pytest.mark.parametrize("shop", ["abc", "123", "00000000-0000-0000-0000", "{" + "0" * 32 + "}"])
async def test_tac_011_3_a_malformed_shop_id_is_not_found(client: httpx.AsyncClient, shop: str) -> None:
    response = await client.get("/v1/search", params={"shopId": shop})

    assert response.status_code == 404
    assert response.json()["code"] == "common.not_found"
