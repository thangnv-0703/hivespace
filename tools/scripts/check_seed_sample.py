"""Check the committed catalog-seed sample (FEAT-039 AC-039-5.1..5.3, NFR-LEG-002).

Fails when:
  - data/catalog-seed/SOURCE.md is missing its required parts (origin, owner acceptance, preparation rules);
  - the sample holds fewer than 200 or more than 2,000 products, or fewer than 3 shops;
  - another dataset directory is committed under data/catalog-seed/;
  - a scanned text field holds a phone number, an email address, a link or "Tiki".

Scanned: shop name and description; product title, description, option names and values, attribute texts.
Not scanned: imageUrls (BR-039-14).

Usage: python -I tools/scripts/check_seed_sample.py <repo-root> [--allow-missing-sample]
"""

from __future__ import annotations

import json
import re
import sys
import unicodedata
from collections.abc import Iterator
from pathlib import Path

MIN_PRODUCTS, MAX_PRODUCTS, MIN_SHOPS = 200, 2000, 3

PATTERNS: dict[str, re.Pattern[str]] = {
    "phone number": re.compile(r"(\+84|0)[\s.\-]?\d([\s.\-]?\d){8,9}"),
    "email address": re.compile(r"[\w.+\-]+@[\w\-]+(\.[\w\-]+)+"),
    "link": re.compile(
        r"https?://|www\.|\b[\w\-]+\.(com|vn|net|org|io|info|biz|co|edu|gov|shop|store)\b", re.IGNORECASE
    ),
}

SOURCE_MARKERS = ("Tiki", "BR-039-9", "BR-039-10", "BR-039-11", "BR-039-12", "BR-039-13", "BR-039-14")


def fold(text: str) -> str:
    """Lower-case and remove Vietnamese marks, so "Tikì" and "TIKI" both read "tiki"."""
    decomposed = unicodedata.normalize("NFD", text.replace("đ", "d").replace("Đ", "D"))
    return "".join(c for c in decomposed if not unicodedata.combining(c)).lower()


def scan_text(text: str) -> list[str]:
    found = [label for label, pattern in PATTERNS.items() if pattern.search(text)]
    if "tiki" in fold(text):
        found.append('"Tiki"')
    return found


def shop_fields(shop: dict) -> Iterator[tuple[str, str]]:
    for field in ("name", "description"):
        if isinstance(shop.get(field), str):
            yield field, shop[field]


def product_fields(product: dict) -> Iterator[tuple[str, str]]:
    for field in ("title", "description"):
        if isinstance(product.get(field), str):
            yield field, product[field]
    for i, option in enumerate(product.get("options") or []):
        if isinstance(option.get("name"), str):
            yield f"options[{i}].name", option["name"]
        for j, value in enumerate(option.get("values") or []):
            if isinstance(value, str):
                yield f"options[{i}].values[{j}]", value
    for attribute in product.get("attributes") or []:
        for j, text in enumerate(attribute.get("texts") or []):
            if isinstance(text, str):
                yield f"attributes[{attribute.get('attributeId')}].texts[{j}]", text


def check(root: Path, allow_missing_sample: bool = False) -> list[str]:
    problems: list[str] = []
    base = root / "data" / "catalog-seed"

    source = base / "SOURCE.md"
    if not source.is_file():
        problems.append("data/catalog-seed/SOURCE.md: missing (AC-039-5.1)")
    else:
        text = source.read_text(encoding="utf-8")
        problems += [
            f"data/catalog-seed/SOURCE.md: does not mention {m} (AC-039-5.1)" for m in SOURCE_MARKERS if m not in text
        ]

    if base.is_dir():
        problems += [
            f"data/catalog-seed/{d.name}: another dataset directory is committed (AC-039-5.2)"
            for d in sorted(base.iterdir())
            if d.is_dir() and d.name != "sample"
        ]

    sample = base / "sample"
    shops_file, products_file = sample / "shops.json", sample / "products.jsonl"
    if allow_missing_sample and not shops_file.exists() and not products_file.exists():
        return problems
    for f in (shops_file, products_file):
        if not f.is_file():
            problems.append(f"{f.relative_to(root).as_posix()}: missing")
    if problems and (not shops_file.is_file() or not products_file.is_file()):
        return problems

    shops = json.loads(shops_file.read_text(encoding="utf-8")).get("shops") or []
    if len(shops) < MIN_SHOPS:
        problems.append(f"sample has {len(shops)} shops, needs at least {MIN_SHOPS} (AC-039-5.2)")
    for i, shop in enumerate(shops, start=1):
        for field, text in shop_fields(shop):
            problems += [
                f"shops.json shop {i} {field}: holds a {hit} (AC-039-5.3)" for hit in scan_text(text)
            ]

    count = 0
    with products_file.open(encoding="utf-8") as lines:
        for number, line in enumerate(lines, start=1):
            if not line.strip():
                continue
            count += 1
            product = json.loads(line)
            for field, text in product_fields(product):
                problems += [
                    f"products.jsonl line {number} {field}: holds a {hit} (AC-039-5.3)" for hit in scan_text(text)
                ]
    if count < MIN_PRODUCTS or count > MAX_PRODUCTS:
        problems.append(f"sample has {count} products, needs {MIN_PRODUCTS} to {MAX_PRODUCTS} (AC-039-5.2)")
    return problems


def main(argv: list[str]) -> int:
    args = [a for a in argv if not a.startswith("--")]
    problems = check(Path(args[0] if args else "."), "--allow-missing-sample" in argv)
    for p in problems:
        print(p)
    print("seed sample check: " + ("FAILED" if problems else "ok"))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
