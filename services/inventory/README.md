# Inventory (Go, rich)

Stock, reservations and their expiry (architecture §5.2, ADR-0007). Since FEAT-012 it keeps one `stock` row per variant (on hand and reserved; available = on hand − reserved, computed, never stored), created from Catalog's `VariantCreated` event: the inbox row and the stock insert commit in one transaction, and a replay never changes an existing row. `GetAvailability` over gRPC is still a stub until FEAT-015 reads real stock; reservations arrive with FEAT-017.

System-wide setup, the local stack and conventions are in the [root README](../../README.md).

| | |
| :-- | :-- |
| Layout | `cmd/inventory` wiring · `internal/domain` pure rules · `internal/app` use cases and ports · `internal/transport/{grpc,events}` · `internal/store/postgres` · `internal/platform` |
| Config | [`.env.example`](.env.example) (set by the AppHost) |
| Migrations | `migrations/*.sql`, golang-migrate, applied on start |
| Boundaries | depguard rules in [`/.golangci.yml`](../../.golangci.yml) |

Commands (from this folder):

```bash
go test -short ./...
```

```bash
go test ./...
```

The second runs the Postgres integration tests (inbox dedupe, stock from `VariantCreated`, migrations up/down/up) and needs Docker. CI adds `-race`, which needs cgo. On Docker Desktop for Windows set `TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE=/var/run/docker.sock` (and `MSYS_NO_PATHCONV=1` in Git Bash), see `docs/scaffold-notes.md`.
