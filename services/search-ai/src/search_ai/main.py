"""FastAPI app factory: routes, migration, event subscription, category tree load and the error body."""

from __future__ import annotations

import asyncio
import contextlib
from collections.abc import AsyncIterator

from fastapi import FastAPI, Request, Response
from fastapi.responses import JSONResponse
from opentelemetry.instrumentation.fastapi import FastAPIInstrumentor
from sqlalchemy import text

from hivespace_common import eventbus, otel
from hivespace_common.errors import ApiError, language_of, response_of
from search_ai.db.engine import create_engine, migrate
from search_ai.features.indexing import sync
from search_ai.features.indexing.consumer import make_handler
from search_ai.features.keyword_search.router import make_router
from search_ai.providers.catalog.grpc_source import GrpcCatalogSource
from search_ai.settings import Settings


def create_app(settings: Settings | None = None) -> FastAPI:
    otel.setup("search-ai")
    cfg = settings or Settings()  # values come from the environment
    engine = create_engine(cfg.async_database_url)

    @contextlib.asynccontextmanager
    async def lifespan(_: FastAPI) -> AsyncIterator[None]:
        await asyncio.to_thread(migrate, cfg.async_database_url)
        catalog = GrpcCatalogSource(cfg.catalog_grpc) if cfg.catalog_grpc else None
        tasks: list[asyncio.Task[object]] = []
        if catalog is not None:
            # In the background: search answers from the current model meanwhile (TAC-018-5).
            tasks.append(asyncio.create_task(sync.run(engine, catalog)))
            if cfg.messaging_connection:
                tasks.append(
                    asyncio.create_task(
                        eventbus.run_subscription(
                            cfg.messaging_connection,
                            cfg.events_topic,
                            cfg.events_subscription,
                            make_handler(engine, catalog),
                        )
                    )
                )
        yield
        for task in tasks:
            task.cancel()
            with contextlib.suppress(asyncio.CancelledError):
                await task
        if catalog is not None:
            await catalog.close()
        await engine.dispose()

    app = FastAPI(title="HiveSpace Search-AI", lifespan=lifespan)
    app.include_router(make_router(engine, currency=cfg.currency, timeout_seconds=cfg.query_timeout_seconds))

    def error_response(request: Request, error: ApiError) -> JSONResponse:
        status, body = response_of(error, language_of(request.headers.get("accept-language")))
        return JSONResponse(body, status_code=status)

    @app.exception_handler(ApiError)
    async def api_error(request: Request, error: ApiError) -> JSONResponse:
        return error_response(request, error)

    @app.exception_handler(Exception)
    async def unhandled(request: Request, _: Exception) -> JSONResponse:
        # Starlette logs the exception; the caller sees only the code.
        return error_response(request, ApiError("common.internal"))

    @app.get("/health")
    async def health() -> Response:
        return Response("Healthy", media_type="text/plain")

    @app.get("/ready")
    async def ready() -> Response:
        try:
            async with engine.connect() as conn:
                await conn.execute(text("SELECT 1"))
        except Exception:  # noqa: BLE001 - readiness reports any dependency failure
            return Response("Unhealthy", status_code=503, media_type="text/plain")
        return Response("Healthy", media_type="text/plain")

    FastAPIInstrumentor.instrument_app(app, excluded_urls="health,ready")
    return app


def __getattr__(name: str) -> FastAPI:
    # uvicorn imports "search_ai.main:app"; build it lazily so importing the module has no side effects.
    if name == "app":
        return create_app()
    raise AttributeError(name)
