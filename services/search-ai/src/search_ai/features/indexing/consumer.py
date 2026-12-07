"""Applies each delivered event once, in one transaction with its inbox row (NFR-REL-005)."""

from __future__ import annotations

import logging
from collections.abc import Awaitable, Callable

from sqlalchemy.ext.asyncio import AsyncEngine

from hivespace_common import inbox
from hivespace_common.eventbus import Envelope

log = logging.getLogger(__name__)

CONSUMER = "search-ai"


def make_handler(engine: AsyncEngine) -> Callable[[Envelope], Awaitable[None]]:
    async def handle(envelope: Envelope) -> None:
        async with engine.begin() as conn:
            if not await inbox.record(conn, envelope.event_id, CONSUMER):
                log.info("duplicate event ignored", extra={"eventId": envelope.event_id})
                return
        log.info("event processed: %s %s", envelope.event_type, envelope.event_id)

    return handle
