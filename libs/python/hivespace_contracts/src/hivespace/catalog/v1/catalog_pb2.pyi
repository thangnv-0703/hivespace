import datetime

from google.protobuf import timestamp_pb2 as _timestamp_pb2
from hivespace.common.v1 import money_pb2 as _money_pb2
from google.protobuf.internal import containers as _containers
from google.protobuf import descriptor as _descriptor
from google.protobuf import message as _message
from collections.abc import Iterable as _Iterable, Mapping as _Mapping
from typing import ClassVar as _ClassVar, Optional as _Optional, Union as _Union

DESCRIPTOR: _descriptor.FileDescriptor

class ListCategoryTreeRequest(_message.Message):
    __slots__ = ()
    def __init__(self) -> None: ...

class ListCategoryTreeResponse(_message.Message):
    __slots__ = ("id", "parent_id", "name_vi", "name_en", "position", "image_url")
    ID_FIELD_NUMBER: _ClassVar[int]
    PARENT_ID_FIELD_NUMBER: _ClassVar[int]
    NAME_VI_FIELD_NUMBER: _ClassVar[int]
    NAME_EN_FIELD_NUMBER: _ClassVar[int]
    POSITION_FIELD_NUMBER: _ClassVar[int]
    IMAGE_URL_FIELD_NUMBER: _ClassVar[int]
    id: int
    parent_id: int
    name_vi: str
    name_en: str
    position: int
    image_url: str
    def __init__(self, id: _Optional[int] = ..., parent_id: _Optional[int] = ..., name_vi: _Optional[str] = ..., name_en: _Optional[str] = ..., position: _Optional[int] = ..., image_url: _Optional[str] = ...) -> None: ...

class ListProductsRequest(_message.Message):
    __slots__ = ("after_product_id", "page_size")
    AFTER_PRODUCT_ID_FIELD_NUMBER: _ClassVar[int]
    PAGE_SIZE_FIELD_NUMBER: _ClassVar[int]
    after_product_id: str
    page_size: int
    def __init__(self, after_product_id: _Optional[str] = ..., page_size: _Optional[int] = ...) -> None: ...

class ListProductsResponse(_message.Message):
    __slots__ = ("products", "next_after_product_id")
    PRODUCTS_FIELD_NUMBER: _ClassVar[int]
    NEXT_AFTER_PRODUCT_ID_FIELD_NUMBER: _ClassVar[int]
    products: _containers.RepeatedCompositeFieldContainer[ProductSnapshot]
    next_after_product_id: str
    def __init__(self, products: _Optional[_Iterable[_Union[ProductSnapshot, _Mapping]]] = ..., next_after_product_id: _Optional[str] = ...) -> None: ...

class ProductSnapshot(_message.Message):
    __slots__ = ("product_id", "shop_id", "category_id", "title", "description", "status", "variants", "version", "created_at", "shop")
    PRODUCT_ID_FIELD_NUMBER: _ClassVar[int]
    SHOP_ID_FIELD_NUMBER: _ClassVar[int]
    CATEGORY_ID_FIELD_NUMBER: _ClassVar[int]
    TITLE_FIELD_NUMBER: _ClassVar[int]
    DESCRIPTION_FIELD_NUMBER: _ClassVar[int]
    STATUS_FIELD_NUMBER: _ClassVar[int]
    VARIANTS_FIELD_NUMBER: _ClassVar[int]
    VERSION_FIELD_NUMBER: _ClassVar[int]
    CREATED_AT_FIELD_NUMBER: _ClassVar[int]
    SHOP_FIELD_NUMBER: _ClassVar[int]
    product_id: str
    shop_id: str
    category_id: int
    title: str
    description: str
    status: str
    variants: _containers.RepeatedCompositeFieldContainer[VariantPrice]
    version: int
    created_at: _timestamp_pb2.Timestamp
    shop: ShopRef
    def __init__(self, product_id: _Optional[str] = ..., shop_id: _Optional[str] = ..., category_id: _Optional[int] = ..., title: _Optional[str] = ..., description: _Optional[str] = ..., status: _Optional[str] = ..., variants: _Optional[_Iterable[_Union[VariantPrice, _Mapping]]] = ..., version: _Optional[int] = ..., created_at: _Optional[_Union[datetime.datetime, _timestamp_pb2.Timestamp, _Mapping]] = ..., shop: _Optional[_Union[ShopRef, _Mapping]] = ...) -> None: ...

class VariantPrice(_message.Message):
    __slots__ = ("variant_id", "price")
    VARIANT_ID_FIELD_NUMBER: _ClassVar[int]
    PRICE_FIELD_NUMBER: _ClassVar[int]
    variant_id: str
    price: _money_pb2.Money
    def __init__(self, variant_id: _Optional[str] = ..., price: _Optional[_Union[_money_pb2.Money, _Mapping]] = ...) -> None: ...

class ShopRef(_message.Message):
    __slots__ = ("shop_id", "name", "version")
    SHOP_ID_FIELD_NUMBER: _ClassVar[int]
    NAME_FIELD_NUMBER: _ClassVar[int]
    VERSION_FIELD_NUMBER: _ClassVar[int]
    shop_id: str
    name: str
    version: int
    def __init__(self, shop_id: _Optional[str] = ..., name: _Optional[str] = ..., version: _Optional[int] = ...) -> None: ...
