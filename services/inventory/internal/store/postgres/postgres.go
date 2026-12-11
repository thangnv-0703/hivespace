// Package postgres is the only package that imports a database driver (depguard).
package postgres

import (
	"context"
	"errors"
	"fmt"

	"github.com/golang-migrate/migrate/v4"
	pgxmigrate "github.com/golang-migrate/migrate/v4/database/pgx/v5"
	"github.com/golang-migrate/migrate/v4/source/iofs"
	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgxpool"
	"github.com/jackc/pgx/v5/stdlib"

	"hivespace.dev/services/inventory/internal/domain"
	"hivespace.dev/services/inventory/migrations"
)

// Open connects and applies migrations (local and test; the cloud runs them in a deploy step).
func Open(ctx context.Context, url string) (*pgxpool.Pool, error) {
	pool, err := pgxpool.New(ctx, url)
	if err != nil {
		return nil, fmt.Errorf("connect: %w", err)
	}
	if err := migrateUp(pool); err != nil {
		pool.Close()
		return nil, err
	}
	return pool, nil
}

func migrateUp(pool *pgxpool.Pool) error {
	m, closeMigrator, err := newMigrator(pool)
	if err != nil {
		return err
	}
	defer closeMigrator()
	if err := m.Up(); err != nil && !errors.Is(err, migrate.ErrNoChange) {
		return fmt.Errorf("migrate: %w", err)
	}
	return nil
}

// newMigrator builds golang-migrate over the embedded files; the returned func releases its connection.
func newMigrator(pool *pgxpool.Pool) (*migrate.Migrate, func(), error) {
	source, err := iofs.New(migrations.FS, ".")
	if err != nil {
		return nil, nil, err
	}
	db := stdlib.OpenDBFromPool(pool)
	driver, err := pgxmigrate.WithInstance(db, &pgxmigrate.Config{})
	if err != nil {
		_ = db.Close()
		return nil, nil, err
	}
	m, err := migrate.NewWithInstance("iofs", source, "pgx5", driver)
	if err != nil {
		_ = db.Close()
		return nil, nil, err
	}
	// Close releases the connection the driver holds; without it pool.Close blocks forever.
	return m, func() { _, _ = m.Close(); _ = db.Close() }, nil
}

// Store implements app.Store. Every write is one transaction; an event's includes the inbox row (NFR-REL-005).
type Store struct{ Pool *pgxpool.Pool }

const insertInbox = `INSERT INTO inbox (event_id, consumer, processed_at) VALUES ($1, $2, now()) ON CONFLICT DO NOTHING`

// RecordEvent inserts the inbox row; zero rows affected means the event was already processed.
func (s Store) RecordEvent(ctx context.Context, eventID, consumer string) (bool, error) {
	tag, err := s.Pool.Exec(ctx, insertInbox, eventID, consumer)
	if err != nil {
		return false, err
	}
	return tag.RowsAffected() == 1, nil
}

// CreateStock inserts the inbox row and, only when it is new, the stock row. ON CONFLICT on the variant keeps the first
// on-hand if the same variant arrives again under a new event id (D-9).
func (s Store) CreateStock(ctx context.Context, eventID, consumer string, stock domain.Stock) (bool, error) {
	tx, err := s.Pool.Begin(ctx)
	if err != nil {
		return false, err
	}
	defer func() { _ = tx.Rollback(ctx) }()

	tag, err := tx.Exec(ctx, insertInbox, eventID, consumer)
	if err != nil {
		return false, err
	}
	if tag.RowsAffected() == 0 {
		return false, nil
	}
	tag, err = tx.Exec(ctx,
		`INSERT INTO stock (variant_id, on_hand, reserved, created_at, updated_at) VALUES ($1, $2, $3, now(), now())
		 ON CONFLICT (variant_id) DO NOTHING`,
		stock.VariantID, stock.OnHand, stock.Reserved)
	if err != nil {
		return false, err
	}
	if tag.RowsAffected() == 1 {
		if err := recordNewStock(ctx, tx, eventID, stock); err != nil {
			return false, err
		}
	}
	return true, tx.Commit(ctx)
}

// recordNewStock writes what a new row brings with it: its first movement (D-11) and its StockChanged.
func recordNewStock(ctx context.Context, tx pgx.Tx, eventID string, stock domain.Stock) error {
	if stock.OnHand != 0 {
		first := domain.Update{VariantID: stock.VariantID, OnHand: stock.OnHand, Reserved: stock.Reserved, Delta: stock.OnHand}
		if err := insertMovement(ctx, tx, first.Movement("variant-created:"+eventID)); err != nil {
			return err
		}
	}
	stock.Version = 1 // the column default
	return stageStockChanged(ctx, tx, []domain.Stock{stock})
}

// GetStock reads one variant's stock; false when the variant has none (for tests now, FEAT-015 later).
func (s Store) GetStock(ctx context.Context, variantID string) (domain.Stock, bool, error) {
	items, err := s.GetStocks(ctx, []string{variantID})
	if err != nil || len(items) == 0 {
		return domain.Stock{}, false, err
	}
	return items[0], true, nil
}
