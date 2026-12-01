"""Tests for check_seed_sample.py and the dataset generator (FEAT-039 T1; AC-039-5.1..5.3)."""

from __future__ import annotations

import importlib.util
import json
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[3]


def load(name: str, path: Path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    sys.modules[name] = module
    spec.loader.exec_module(module)
    return module


checker = load("check_seed_sample", ROOT / "tools" / "scripts" / "check_seed_sample.py")
datagen = load("catalog_seed", ROOT / "tools" / "datagen" / "catalog_seed.py")

SOURCE = "Tiki crawl. BR-039-9 accepted. BR-039-10 BR-039-11 BR-039-12 BR-039-13 BR-039-14\n"


def make_repo(tmp_path: Path, shops: int = 3, products: int = 200) -> Path:
    base = tmp_path / "data" / "catalog-seed"
    (base / "sample").mkdir(parents=True)
    (base / "SOURCE.md").write_text(SOURCE, encoding="utf-8")
    datagen.generate(base / "sample", shops, products)
    return tmp_path


def rewrite_product(root: Path, line: int, **changes) -> None:
    f = root / "data" / "catalog-seed" / "sample" / "products.jsonl"
    rows = f.read_text(encoding="utf-8").splitlines()
    entry = json.loads(rows[line - 1])
    entry.update(changes)
    rows[line - 1] = json.dumps(entry, ensure_ascii=False)
    f.write_text("\n".join(rows) + "\n", encoding="utf-8")


def test_generator_output_passes_the_script(tmp_path):
    assert checker.check(make_repo(tmp_path)) == []


def test_image_urls_are_not_scanned(tmp_path):
    root = make_repo(tmp_path)
    rewrite_product(root, 1, imageUrls=["https://www.tiki.vn/a.jpg"])
    assert checker.check(root) == []


@pytest.mark.parametrize(
    "text, expected",
    [
        ("Gọi 0912 345 678 ngay", "phone number"),
        ("Liên hệ +84 912345678", "phone number"),
        ("hotro@example.com để hỏi", "email address"),
        ("Xem tại https://shop.example/abc", "link"),
        ("Xem www.abc.net", "link"),
        ("Vào cuahang.vn mua", "link"),
        ("Hàng từ Tiki chính hãng", '"Tiki"'),
        ("Hàng từ tikì chính hãng", '"Tiki"'),
        ("Hàng từ TIKI chính hãng", '"Tiki"'),
    ],
)
def test_each_planted_pattern_is_caught_in_a_product_title(tmp_path, text, expected):
    root = make_repo(tmp_path)
    rewrite_product(root, 7, title=text)
    problems = checker.check(root)
    assert any(f"line 7 title: holds a {expected}" in p for p in problems), problems


def test_option_attribute_text_shop_and_description_fields_are_scanned(tmp_path):
    root = make_repo(tmp_path)
    rewrite_product(
        root,
        2,
        description="email a@b.com",
        options=[{"name": "Màu Tiki", "values": ["0912345678"]}],
        attributes=[{"attributeId": 1, "valueIds": [], "texts": ["www.x.com"]}],
    )
    shops = root / "data" / "catalog-seed" / "sample" / "shops.json"
    data = json.loads(shops.read_text(encoding="utf-8"))
    data["shops"][0]["name"] = "Tiki Shop"
    shops.write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")
    text = "\n".join(checker.check(root))
    for where in ("line 2 description", "options[0].name", "options[0].values[0]", "attributes[1].texts[0]", "shop 1 name"):
        assert where in text


def test_too_few_or_too_many_products_and_shops_fail(tmp_path):
    assert any("199 products" in p for p in checker.check(make_repo(tmp_path / "a", products=199)))
    assert any("2 shops" in p for p in checker.check(make_repo(tmp_path / "b", shops=2)))
    assert any("2001 products" in p for p in checker.check(make_repo(tmp_path / "c", products=2001)))


def test_another_dataset_directory_fails(tmp_path):
    root = make_repo(tmp_path)
    (root / "data" / "catalog-seed" / "full").mkdir()
    assert any("data/catalog-seed/full" in p for p in checker.check(root))


def test_source_md_must_exist_and_name_the_rules(tmp_path):
    root = make_repo(tmp_path)
    source = root / "data" / "catalog-seed" / "SOURCE.md"
    source.write_text("Tiki only\n", encoding="utf-8")
    assert any("BR-039-9" in p for p in checker.check(root))
    source.unlink()
    assert any("SOURCE.md: missing" in p for p in checker.check(root))


def test_missing_sample_is_allowed_only_with_the_flag(tmp_path):
    base = tmp_path / "data" / "catalog-seed"
    (base / "sample").mkdir(parents=True)
    (base / "SOURCE.md").write_text(SOURCE, encoding="utf-8")
    assert checker.check(tmp_path, allow_missing_sample=True) == []
    assert any("shops.json: missing" in p for p in checker.check(tmp_path))


def test_the_committed_repo_passes():
    has_sample = (ROOT / "data" / "catalog-seed" / "sample" / "shops.json").exists()
    assert checker.check(ROOT, allow_missing_sample=not has_sample) == []


def test_generator_shape_and_planted_entries(tmp_path):
    planted = datagen.generate(tmp_path, 4, 60, bad_products=10, bad_shops=2)
    shops = json.loads((tmp_path / "shops.json").read_text(encoding="utf-8"))
    assert shops["formatVersion"] == 1 and len(shops["shops"]) == 4
    for s in shops["shops"]:
        assert s["id"][14] == "7" and s["id"][19] in "89ab"
    rows = [json.loads(line) for line in (tmp_path / "products.jsonl").read_text(encoding="utf-8").splitlines()]
    assert len(rows) == 60 and len({r["key"] for r in rows}) == 60
    assert len(planted.products) == 10 and set(planted.products) <= {r["key"] for r in rows}
    assert len(planted.shops) == 2
    for r in (r for r in rows if r["key"] not in planted.products):
        grid = 1
        for o in r["options"]:
            grid *= len(o["values"])
        assert len(r["variants"]) == grid and len(r["title"]) >= 10
