"""What Search-AI reads from Catalog (ADR-0019). grpc_source.py is the only module that imports gRPC."""

from __future__ import annotations

from dataclasses import dataclass
from typing import Protocol


@dataclass(frozen=True)
class CategoryNode:
    id: int
    parent_id: int | None
    name_vi: str
    name_en: str
    position: int
    image_url: str | None


class CategoryTreeSource(Protocol):
    async def list_category_tree(self) -> list[CategoryNode]:
        """Every category, parents before children."""
        ...
