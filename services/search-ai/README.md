# search-ai (Python, lean)

Generated from `templates/python-service`. Its responsibilities are in [architecture §5.2](../../docs/architecture.md); It keeps a product read model in its own Postgres database, built from events, with the category tree read from Catalog, and serves `GET /v1/search` and `GET /v1/search/categories/top` (FEAT-018).

System-wide setup, the local stack and conventions are in the [root README](../../README.md). Config names: [`.env.example`](.env.example).

```bash
uv run pytest
```

```bash
uv run ruff check src tests && uv run mypy && uv run lint-imports
```

Update from the template:

```bash
uvx copier@9.19.1 update -a services/search-ai/.copier-answers.yml
```
