"""Generate a catalog-seed dataset for tests (FEAT-039 T1; format: data/catalog-seed/README.md).

Writes shops.json and products.jsonl for N shops and M products against a category tree (default
data/category-tree/test/). Products follow FEAT-012's rules, so every clean entry should be added by the seed.
Optional planted bad entries are returned (and written with --planted-out) so a test can compare reports.

Usage: python -I tools/datagen/catalog_seed.py <out-dir> [--shops N] [--products M] [--tree DIR]
                                               [--bad-products K] [--bad-shops K] [--seed S] [--planted-out FILE]
"""

from __future__ import annotations

import argparse
import json
import random
import sys
import time
import uuid
from dataclasses import dataclass, field
from pathlib import Path

NAMES = ["Mộc", "Đông Á", "Sao Mai", "Hoa Sen", "Việt Phát", "Thành Công", "An Khang", "Minh Long", "Bảo Châu", "Nam Việt"]
WORDS = ["Cao cấp", "Chính hãng", "Tiện dụng", "Bền đẹp", "Thời trang", "Gia đình", "Hàng mới", "Siêu nhẹ"]
OPTIONS = [("Màu", ["Đen", "Trắng", "Xanh", "Đỏ", "Vàng"]), ("Kích cỡ", ["S", "M", "L", "XL"])]
BAD_PRODUCT_KINDS = ["short_title", "bad_price", "unknown_key", "shop_unknown", "missing_required"]
DEFAULT_TREE = Path(__file__).resolve().parents[2] / "data" / "category-tree" / "test"


@dataclass
class Planted:
    """The bad entries written: shop keys and product keys, each with the reason kind."""

    shops: dict[str, str] = field(default_factory=dict)
    products: dict[str, str] = field(default_factory=dict)


def uuid7(rng: random.Random, millis: int) -> str:
    value = (millis & (2**48 - 1)) << 80 | 7 << 76 | rng.getrandbits(12) << 64 | 2 << 62 | rng.getrandbits(62)
    return str(uuid.UUID(int=value))


def load_tree(tree: Path) -> tuple[list[dict], dict[str, dict]]:
    """Leaf categories with their effective attributes (nearest ancestor's when a leaf has none: FR-CAT-023)."""
    categories = json.loads((tree / "categories.json").read_text(encoding="utf-8"))["categories"]
    attributes = {
        a["sourceAttributeId"]: a
        for a in json.loads((tree / "attributes.json").read_text(encoding="utf-8"))["attributes"]
    }
    links: dict[str, list[dict]] = {}
    for f in sorted((tree / "category-attributes").glob("*.json")):
        for entry in json.loads(f.read_text(encoding="utf-8"))["categories"]:
            links[entry["externalCategoryId"]] = entry["attributes"]
    parent = {c["externalCategoryId"]: c["externalParentCategoryId"] for c in categories}
    parents = {p for p in parent.values() if p}

    def effective(cid: str | None) -> list[dict]:
        while cid is not None:
            if cid in links:
                return links[cid]
            cid = parent.get(cid)
        return []

    leaves = [
        {"id": int(c["externalCategoryId"]), "attributes": effective(c["externalCategoryId"])}
        for c in categories
        if c["externalCategoryId"] not in parents
    ]
    return leaves, attributes


def attribute_entries(leaf: dict, attributes: dict[str, dict], rng: random.Random, omit_required: bool) -> list[dict]:
    entries = []
    dropped = False
    for link in leaf["attributes"]:
        if not link["isRequired"]:
            continue
        if omit_required and not dropped:
            dropped = True
            continue
        a = attributes[link["sourceAttributeId"]]
        entry: dict = {"attributeId": int(a["sourceAttributeId"]), "valueIds": [], "texts": []}
        if a.get("values"):
            entry["valueIds"] = [int(rng.choice(a["values"])["sourceValueId"])]
        else:
            entry["texts"] = [f"Giá trị {rng.randint(1, 999)}"]
        entries.append(entry)
    return entries


def product(rng: random.Random, n: int, shop_id: str, leaf: dict, attributes: dict[str, dict], kind: str | None) -> dict:
    option_count = rng.randint(0, 2)
    options = [{"name": name, "values": rng.sample(values, rng.randint(1, 3))} for name, values in OPTIONS[:option_count]]
    grids: list[list[str]] = [[]]
    for o in options:
        grids = [g + [v] for g in grids for v in o["values"]]
    price = rng.randint(1, 5000) * 1000
    variants = [
        {"optionValues": g, "price": {"amount": price + 1000 * i, "currency": "VND"}, "stock": rng.randint(0, 200)}
        for i, g in enumerate(grids)
    ]
    word = rng.choice(WORDS)
    entry = {
        "key": str(uuid.UUID(int=rng.getrandbits(128), version=4)),
        "shopId": shop_id,
        "categoryId": leaf["id"],
        "title": f"{word} sản phẩm mẫu số {n:05d}",
        "description": f"Mô tả sản phẩm mẫu số {n:05d}, {word.lower()}, dùng để thử nạp danh mục.",
        "attributes": attribute_entries(leaf, attributes, rng, kind == "missing_required"),
        "options": options,
        "variants": variants,
        "imageUrls": [f"https://example.com/images/{n:05d}.jpg"],
    }
    if kind == "short_title":
        entry["title"] = "Bút bi"
    elif kind == "bad_price":
        entry["variants"][0]["price"]["amount"] = 5
    elif kind == "unknown_key":
        entry["colour"] = "red"
    elif kind == "shop_unknown":
        entry["shopId"] = str(uuid.UUID(int=rng.getrandbits(128), version=4))
    return entry


def generate(
    out: Path,
    shops: int,
    products: int,
    tree: Path = DEFAULT_TREE,
    bad_products: int = 0,
    bad_shops: int = 0,
    seed: int = 1,
) -> Planted:
    rng = random.Random(seed)
    leaves, attributes = load_tree(tree)
    out.mkdir(parents=True, exist_ok=True)
    planted = Planted()
    base_millis = int(time.time() * 1000)

    shop_entries = []
    for i in range(1, shops + 1):
        shop_entries.append(
            {
                "id": uuid7(rng, base_millis + i),
                "key": f"s{i:03d}",
                "name": f"{rng.choice(NAMES)} {rng.choice(WORDS)} {i:04d}",
                "description": f"Cửa hàng mẫu số {i}",
                "sellerType": "business" if i % 2 else "individual",
            }
        )
    # Bad shops, from the end of the file: a too-short name, or a repeated name (the first wins).
    for j in range(min(bad_shops, shops - 1)):
        shop = shop_entries[-1 - j]
        if j % 2 == 0:
            shop["name"] = "A"
            planted.shops[shop["key"]] = "identity.shop_name_too_short"
        else:
            shop["name"] = shop_entries[0]["name"]
            planted.shops[shop["key"]] = "seed.duplicate_entry"
    (out / "shops.json").write_text(
        json.dumps({"formatVersion": 1, "shops": shop_entries}, ensure_ascii=False, indent=1), encoding="utf-8"
    )

    good_shops = [s for s in shop_entries if s["key"] not in planted.shops]
    bad_slots = set(rng.sample(range(products), min(bad_products, products))) if products else set()
    with (out / "products.jsonl").open("w", encoding="utf-8", newline="\n") as f:
        for n in range(products):
            kind = BAD_PRODUCT_KINDS[len(planted.products) % len(BAD_PRODUCT_KINDS)] if n in bad_slots else None
            leaf = rng.choice(leaves)
            if kind == "missing_required" and not any(a["isRequired"] for a in leaf["attributes"]):
                kind = "short_title"
            entry = product(rng, n + 1, rng.choice(good_shops)["id"], leaf, attributes, kind)
            if kind:
                planted.products[entry["key"]] = kind
            f.write(json.dumps(entry, ensure_ascii=False) + "\n")
    return planted


def main(argv: list[str]) -> int:
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("out")
    p.add_argument("--shops", type=int, default=5)
    p.add_argument("--products", type=int, default=250)
    p.add_argument("--tree", type=Path, default=DEFAULT_TREE)
    p.add_argument("--bad-products", type=int, default=0)
    p.add_argument("--bad-shops", type=int, default=0)
    p.add_argument("--seed", type=int, default=1)
    p.add_argument("--planted-out", type=Path)
    a = p.parse_args(argv)
    planted = generate(Path(a.out), a.shops, a.products, a.tree, a.bad_products, a.bad_shops, a.seed)
    if a.planted_out:
        a.planted_out.write_text(
            json.dumps({"shops": planted.shops, "products": planted.products}, indent=1), encoding="utf-8"
        )
    print(f"wrote {a.shops} shops and {a.products} products to {a.out} ({len(planted.shops)} + {len(planted.products)} planted)")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
