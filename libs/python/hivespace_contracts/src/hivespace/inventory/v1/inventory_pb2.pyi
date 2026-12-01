from google.protobuf.internal import containers as _containers
from google.protobuf import descriptor as _descriptor
from google.protobuf import message as _message
from collections.abc import Iterable as _Iterable, Mapping as _Mapping
from typing import ClassVar as _ClassVar, Optional as _Optional, Union as _Union

DESCRIPTOR: _descriptor.FileDescriptor

class GetAvailabilityRequest(_message.Message):
    __slots__ = ("variant_ids",)
    VARIANT_IDS_FIELD_NUMBER: _ClassVar[int]
    variant_ids: _containers.RepeatedScalarFieldContainer[str]
    def __init__(self, variant_ids: _Optional[_Iterable[str]] = ...) -> None: ...

class GetAvailabilityResponse(_message.Message):
    __slots__ = ("items", "probe")
    ITEMS_FIELD_NUMBER: _ClassVar[int]
    PROBE_FIELD_NUMBER: _ClassVar[int]
    items: _containers.RepeatedCompositeFieldContainer[VariantAvailability]
    probe: str
    def __init__(self, items: _Optional[_Iterable[_Union[VariantAvailability, _Mapping]]] = ..., probe: _Optional[str] = ...) -> None: ...

class VariantAvailability(_message.Message):
    __slots__ = ("variant_id", "available")
    VARIANT_ID_FIELD_NUMBER: _ClassVar[int]
    AVAILABLE_FIELD_NUMBER: _ClassVar[int]
    variant_id: str
    available: int
    def __init__(self, variant_id: _Optional[str] = ..., available: _Optional[int] = ...) -> None: ...

class GetStockRequest(_message.Message):
    __slots__ = ("variant_ids",)
    VARIANT_IDS_FIELD_NUMBER: _ClassVar[int]
    variant_ids: _containers.RepeatedScalarFieldContainer[str]
    def __init__(self, variant_ids: _Optional[_Iterable[str]] = ...) -> None: ...

class GetStockResponse(_message.Message):
    __slots__ = ("items",)
    ITEMS_FIELD_NUMBER: _ClassVar[int]
    items: _containers.RepeatedCompositeFieldContainer[VariantStock]
    def __init__(self, items: _Optional[_Iterable[_Union[VariantStock, _Mapping]]] = ...) -> None: ...

class VariantStock(_message.Message):
    __slots__ = ("variant_id", "on_hand", "reserved", "available", "retired")
    VARIANT_ID_FIELD_NUMBER: _ClassVar[int]
    ON_HAND_FIELD_NUMBER: _ClassVar[int]
    RESERVED_FIELD_NUMBER: _ClassVar[int]
    AVAILABLE_FIELD_NUMBER: _ClassVar[int]
    RETIRED_FIELD_NUMBER: _ClassVar[int]
    variant_id: str
    on_hand: int
    reserved: int
    available: int
    retired: bool
    def __init__(self, variant_id: _Optional[str] = ..., on_hand: _Optional[int] = ..., reserved: _Optional[int] = ..., available: _Optional[int] = ..., retired: _Optional[bool] = ...) -> None: ...

class ApplyStockChangesRequest(_message.Message):
    __slots__ = ("change_id", "targets", "retire_variant_ids", "reference")
    CHANGE_ID_FIELD_NUMBER: _ClassVar[int]
    TARGETS_FIELD_NUMBER: _ClassVar[int]
    RETIRE_VARIANT_IDS_FIELD_NUMBER: _ClassVar[int]
    REFERENCE_FIELD_NUMBER: _ClassVar[int]
    change_id: str
    targets: _containers.RepeatedCompositeFieldContainer[StockTarget]
    retire_variant_ids: _containers.RepeatedScalarFieldContainer[str]
    reference: str
    def __init__(self, change_id: _Optional[str] = ..., targets: _Optional[_Iterable[_Union[StockTarget, _Mapping]]] = ..., retire_variant_ids: _Optional[_Iterable[str]] = ..., reference: _Optional[str] = ...) -> None: ...

class StockTarget(_message.Message):
    __slots__ = ("variant_id", "on_hand")
    VARIANT_ID_FIELD_NUMBER: _ClassVar[int]
    ON_HAND_FIELD_NUMBER: _ClassVar[int]
    variant_id: str
    on_hand: int
    def __init__(self, variant_id: _Optional[str] = ..., on_hand: _Optional[int] = ...) -> None: ...

class ApplyStockChangesResponse(_message.Message):
    __slots__ = ("items",)
    ITEMS_FIELD_NUMBER: _ClassVar[int]
    items: _containers.RepeatedCompositeFieldContainer[VariantStock]
    def __init__(self, items: _Optional[_Iterable[_Union[VariantStock, _Mapping]]] = ...) -> None: ...
