from google.protobuf import descriptor as _descriptor
from google.protobuf import message as _message
from typing import ClassVar as _ClassVar, Optional as _Optional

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
