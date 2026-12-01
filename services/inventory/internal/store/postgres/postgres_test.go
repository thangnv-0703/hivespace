package postgres

import (
	"context"
	"os"
	"strconv"
	"testing"
	"time"

	"github.com/jackc/pgx/v5/pgxpool"
	"github.com/testcontainers/testcontainers-go"
	tcpostgres "github.com/testcontainers/testcontainers-go/modules/postgres"
	"github.com/testcontainers/testcontainers-go/wait"

	"hivespace.dev/services/inventory/internal/app"
)

// Integration tests against a real Postgres container (dev-standards §8.2). Need Docker; skipped with -short.

// One container for the package: the tests use distinct ids and run one after another.
var shared struct {
	pool      *pgxpool.Pool
	container *tcpostgres.PostgresContainer
	err       error
	started   bool
}

func TestMain(m *testing.M) {
	code := m.Run()
	if shared.pool != nil {
		shared.pool.Close()
	}
	if shared.container != nil {
		_ = shared.container.Terminate(context.Background())
	}
	os.Exit(code)
}

func startPostgres(t *testing.T) *pgxpool.Pool {
	t.Helper()
	if testing.Short() {
		t.Skip("integration test")
	}
	if !shared.started {
		shared.started = true
		ctx := context.Background()
		shared.container, shared.err = tcpostgres.Run(ctx, "pgvector/pgvector:pg17",
			tcpostgres.WithDatabase("inventory"),
			testcontainers.WithWaitStrategy(wait.ForLog("database system is ready to accept connections").
				WithOccurrence(2).WithStartupTimeout(60*time.Second)))
		if shared.err == nil {
			var url string
			if url, shared.err = shared.container.ConnectionString(ctx, "sslmode=disable"); shared.err == nil {
				shared.pool, shared.err = Open(ctx, url)
			}
		}
	}
	if shared.err != nil {
		t.Fatal(shared.err)
	}
	return shared.pool
}

func TestInboxDedupesAgainstRealPostgres(t *testing.T) {
	store := Store{Pool: startPostgres(t)}
	for i, want := range []bool{true, false} {
		got, err := store.RecordEvent(context.Background(), "01930000-0000-7000-8000-000000000009", "inventory")
		if err != nil {
			t.Fatal(err)
		}
		if got != want {
			t.Fatalf("delivery %d: got %v, want %v", i+1, got, want)
		}
	}
}

func variantCreated(eventID, variantID string, onHand int) app.Event {
	return app.Event{
		ID:   eventID,
		Type: app.VariantCreatedEvent,
		Data: []byte(`{"variantId":"` + variantID + `","productId":"01930000-0000-7000-8000-0000000000aa","shopId":"01930000-0000-7000-8000-0000000000bb","onHand":` +
			strconv.Itoa(onHand) + `,"createdAt":"2026-11-29T00:00:00Z"}`),
	}
}

func TestVariantCreatedGivesStock(t *testing.T) {
	pool := startPostgres(t)
	store := Store{Pool: pool}
	svc := app.New(store)
	ctx := context.Background()

	tests := []struct {
		name      string
		eventID   string
		variantID string
		onHand    int
	}{
		{"AC-012-2.5 stock 25 is on hand 25, reserved 0, available 25", "01930000-0000-7000-8000-000000000101", "01930000-0000-7000-8000-000000000201", 25},
		{"AC-012-2.6 stock 0 is a sold-out variant", "01930000-0000-7000-8000-000000000102", "01930000-0000-7000-8000-000000000202", 0},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			if _, err := svc.HandleEvent(ctx, variantCreated(tt.eventID, tt.variantID, tt.onHand)); err != nil {
				t.Fatal(err)
			}
			s, found, err := store.GetStock(ctx, tt.variantID)
			if err != nil || !found {
				t.Fatalf("stock row: found %v, err %v", found, err)
			}
			if s.OnHand != int64(tt.onHand) || s.Reserved != 0 || s.Available() != int64(tt.onHand) {
				t.Fatalf("got %+v (available %d)", s, s.Available())
			}
		})
	}
}

func TestTac0124VariantCreatedTwiceGivesOneRow(t *testing.T) {
	pool := startPostgres(t)
	store := Store{Pool: pool}
	svc := app.New(store)
	ctx := context.Background()
	const variant = "01930000-0000-7000-8000-000000000301"
	first := variantCreated("01930000-0000-7000-8000-000000000401", variant, 25)

	for i, want := range []bool{true, false} {
		got, err := svc.HandleEvent(ctx, first)
		if err != nil {
			t.Fatal(err)
		}
		if got != want {
			t.Fatalf("delivery %d: got %v, want %v", i+1, got, want)
		}
	}
	// A second event id for the same variant (a replay under a new id) leaves the row as it was (D-9).
	if _, err := svc.HandleEvent(ctx, variantCreated("01930000-0000-7000-8000-000000000402", variant, 99)); err != nil {
		t.Fatal(err)
	}

	var stockRows, inboxRows int
	if err := pool.QueryRow(ctx, `SELECT count(*) FROM stock WHERE variant_id = $1`, variant).Scan(&stockRows); err != nil {
		t.Fatal(err)
	}
	if err := pool.QueryRow(ctx, `SELECT count(*) FROM inbox WHERE event_id = $1`, first.ID).Scan(&inboxRows); err != nil {
		t.Fatal(err)
	}
	s, _, err := store.GetStock(ctx, variant)
	if err != nil {
		t.Fatal(err)
	}
	if stockRows != 1 || inboxRows != 1 || s.OnHand != 25 {
		t.Fatalf("got %d stock rows, %d inbox rows, on hand %d; want 1, 1, 25", stockRows, inboxRows, s.OnHand)
	}
}

func TestStockChecksHold(t *testing.T) {
	pool := startPostgres(t)
	ctx := context.Background()
	for _, sql := range []string{
		`INSERT INTO stock VALUES ('01930000-0000-7000-8000-000000000501', -1, 0, now(), now())`,
		`INSERT INTO stock VALUES ('01930000-0000-7000-8000-000000000502', 1, 2, now(), now())`,
	} {
		if _, err := pool.Exec(ctx, sql); err == nil {
			t.Fatalf("the check accepted: %s", sql)
		}
	}
}

func TestTac0129MigrationsApplyDownAndUpAgain(t *testing.T) {
	pool := startPostgres(t)
	ctx := context.Background()
	m, closeMigrator, err := newMigrator(pool)
	if err != nil {
		t.Fatal(err)
	}
	defer closeMigrator()

	exists := func() bool {
		var name *string
		if err := pool.QueryRow(ctx, `SELECT to_regclass('public.stock')::text`).Scan(&name); err != nil {
			t.Fatal(err)
		}
		return name != nil
	}
	if !exists() {
		t.Fatal("stock is missing after up")
	}
	if err := m.Down(); err != nil {
		t.Fatal(err)
	}
	if exists() {
		t.Fatal("stock still exists after down")
	}
	if err := m.Up(); err != nil {
		t.Fatal(err)
	}
	if !exists() {
		t.Fatal("stock is missing after up again")
	}
}

// TAC-013-8: 0003_stock_changes applies down and up again on an empty database.
func TestTac0138StockChangesMigrationAppliesDownAndUp(t *testing.T) {
	pool := startPostgres(t)
	ctx := context.Background()
	m, closeMigrator, err := newMigrator(pool)
	if err != nil {
		t.Fatal(err)
	}
	defer closeMigrator()
	// An empty database: take everything down, then build it up again.
	if err := m.Down(); err != nil {
		t.Fatal(err)
	}
	if err := m.Up(); err != nil {
		t.Fatal(err)
	}

	schema := func() (tables int, retiredColumn bool) {
		if err := pool.QueryRow(ctx, `SELECT count(*) FROM information_schema.tables
			WHERE table_schema = 'public' AND table_name IN ('stock_movements', 'stock_changes')`).Scan(&tables); err != nil {
			t.Fatal(err)
		}
		if err := pool.QueryRow(ctx, `SELECT EXISTS (SELECT 1 FROM information_schema.columns
			WHERE table_name = 'stock' AND column_name = 'retired_at')`).Scan(&retiredColumn); err != nil {
			t.Fatal(err)
		}
		return tables, retiredColumn
	}
	if tables, column := schema(); tables != 2 || !column {
		t.Fatalf("after up: %d tables, retired_at %v", tables, column)
	}
	// 0003 is the newest migration: one step down removes exactly what it added.
	if err := m.Steps(-1); err != nil {
		t.Fatal(err)
	}
	if tables, column := schema(); tables != 0 || column {
		t.Fatalf("after down: %d tables, retired_at %v", tables, column)
	}
	if err := m.Up(); err != nil {
		t.Fatal(err)
	}
	if tables, column := schema(); tables != 2 || !column {
		t.Fatalf("after up again: %d tables, retired_at %v", tables, column)
	}
}
