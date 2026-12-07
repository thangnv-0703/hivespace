package postgres

import (
	"context"
	"slices"

	"github.com/jackc/pgx/v5"

	"hivespace.dev/services/inventory/internal/app"
	"hivespace.dev/services/inventory/internal/domain"
)

// querier is what both the pool and a transaction can do.
type querier interface {
	Query(ctx context.Context, sql string, args ...any) (pgx.Rows, error)
}

const selectStock = `SELECT variant_id::text, on_hand, reserved, retired_at IS NOT NULL, version
FROM stock WHERE variant_id = ANY($1::uuid[]) ORDER BY variant_id`

func readStock(ctx context.Context, q querier, sql string, variantIDs []string) ([]domain.Stock, error) {
	rows, err := q.Query(ctx, sql, variantIDs)
	if err != nil {
		return nil, err
	}
	return pgx.CollectRows(rows, func(row pgx.CollectableRow) (domain.Stock, error) {
		var s domain.Stock
		err := row.Scan(&s.VariantID, &s.OnHand, &s.Reserved, &s.Retired, &s.Version)
		return s, err
	})
}

// GetStocks reads the stock of the given variants; variants without a row are left out.
func (s Store) GetStocks(ctx context.Context, variantIDs []string) ([]domain.Stock, error) {
	return readStock(ctx, s.Pool, selectStock, variantIDs)
}

// ApplyStockChanges is one transaction (design §5.6). The rows are locked in id order, so two changes never deadlock,
// and a reservation on a locked row waits for the commit (FR-INV-004). On a conflict the rollback also removes the
// change id and the rows created here, so the same id can be tried again.
func (s Store) ApplyStockChanges(ctx context.Context, change app.Change, plan app.Planner) ([]domain.Stock, []domain.Conflict, error) {
	ids := variantIDs(change)

	tx, err := s.Pool.Begin(ctx)
	if err != nil {
		return nil, nil, err
	}
	defer func() { _ = tx.Rollback(ctx) }()

	tag, err := tx.Exec(ctx,
		`INSERT INTO stock_changes (change_id, applied_at) VALUES ($1, now()) ON CONFLICT DO NOTHING`, change.ID)
	if err != nil {
		return nil, nil, err
	}
	if tag.RowsAffected() == 0 { // A replay: answer with what is there now.
		items, err := readStock(ctx, tx, selectStock, ids)
		if err != nil {
			return nil, nil, err
		}
		return items, nil, tx.Commit(ctx)
	}

	rows, err := tx.Query(ctx,
		`INSERT INTO stock (variant_id, on_hand, reserved, created_at, updated_at)
		 SELECT id, 0, 0, now(), now() FROM unnest($1::uuid[]) AS id ORDER BY id
		 ON CONFLICT (variant_id) DO NOTHING RETURNING variant_id::text`, ids)
	if err != nil {
		return nil, nil, err
	}
	created, err := pgx.CollectRows(rows, pgx.RowTo[string])
	if err != nil {
		return nil, nil, err
	}

	locked, err := readStock(ctx, tx, selectStock+" FOR UPDATE", ids)
	if err != nil {
		return nil, nil, err
	}
	current := make(map[string]domain.Stock, len(locked))
	for _, st := range locked {
		current[st.VariantID] = st
	}

	changes, conflicts, err := plan(current)
	if err != nil || len(conflicts) > 0 {
		return nil, conflicts, err
	}
	if err := writeChanges(ctx, tx, changes, change.Reference); err != nil {
		return nil, nil, err
	}

	items, err := readStock(ctx, tx, selectStock, ids)
	if err != nil {
		return nil, nil, err
	}
	if err := stageStockChanged(ctx, tx, changedStock(items, created, changes)); err != nil {
		return nil, nil, err
	}
	return items, nil, tx.Commit(ctx)
}

// changedStock is the stock of every variant this change created, set to a new total or retired.
func changedStock(items []domain.Stock, created []string, changes domain.Changes) []domain.Stock {
	changed := make(map[string]bool, len(items))
	for _, id := range append(slices.Clone(created), changes.Retire...) {
		changed[id] = true
	}
	for _, u := range changes.Updates {
		changed[u.VariantID] = true
	}
	return slices.DeleteFunc(slices.Clone(items), func(s domain.Stock) bool { return !changed[s.VariantID] })
}

func writeChanges(ctx context.Context, tx pgx.Tx, changes domain.Changes, reference string) error {
	for _, u := range changes.Updates {
		if _, err := tx.Exec(ctx, `UPDATE stock SET on_hand = $2, version = version + 1, updated_at = now() WHERE variant_id = $1`,
			u.VariantID, u.OnHand); err != nil {
			return err
		}
		if err := insertMovement(ctx, tx, u.Movement(reference)); err != nil {
			return err
		}
	}
	if len(changes.Retire) == 0 {
		return nil
	}
	_, err := tx.Exec(ctx,
		`UPDATE stock SET retired_at = now(), version = version + 1, updated_at = now() WHERE variant_id = ANY($1::uuid[])`, changes.Retire)
	return err
}

func insertMovement(ctx context.Context, tx pgx.Tx, m domain.Movement) error {
	_, err := tx.Exec(ctx,
		`INSERT INTO stock_movements (variant_id, change, reason, reference, on_hand_after, reserved_after, created_at)
		 VALUES ($1, $2, $3, $4, $5, $6, now())`,
		m.VariantID, m.Change, m.Reason, m.Reference, m.OnHandAfter, m.ReservedAfter)
	return err
}

// variantIDs is every variant the change names, sorted and without repeats.
func variantIDs(c app.Change) []string {
	ids := make([]string, 0, len(c.Targets)+len(c.Retire))
	for _, t := range c.Targets {
		ids = append(ids, t.VariantID)
	}
	ids = append(ids, c.Retire...)
	slices.Sort(ids)
	return slices.Compact(ids)
}
