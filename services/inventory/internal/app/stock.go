package app

import (
	"context"
	"errors"
	"fmt"
	"log/slog"

	"github.com/google/uuid"

	"hivespace.dev/services/inventory/internal/domain"
)

// The seller's stock use cases (FEAT-013 D-1): Catalog calls them synchronously, and it alone knows who owns a variant.

// MaxVariantsPerCall bounds one GetStock or ApplyStockChanges call (design §3.7).
const MaxVariantsPerCall = 1000

// maxReference is the width of stock_movements.reference.
const maxReference = 100

// ErrInvalidArgument is a request that is wrong whatever the stock is: a bad id, too many ids, or an empty change.
var ErrInvalidArgument = errors.New("invalid argument")

// ConflictError refuses a whole change: nothing was applied (FR-INV-010).
type ConflictError struct{ Conflicts []domain.Conflict }

func (e *ConflictError) Error() string {
	return fmt.Sprintf("stock conflict on %d variant(s)", len(e.Conflicts))
}

// Change is one all-or-nothing stock change. ID makes a repeat a no-op (D-3).
type Change struct {
	ID        string
	Targets   []domain.Target
	Retire    []string
	Reference string
}

// Planner decides what a change writes against the locked current stock.
type Planner func(current map[string]domain.Stock) (domain.Changes, []domain.Conflict, error)

// GetStock reads the stock of 1 to MaxVariantsPerCall variants; variants without stock are left out.
func (s *Service) GetStock(ctx context.Context, variantIDs []string) ([]domain.Stock, error) {
	if len(variantIDs) == 0 || len(variantIDs) > MaxVariantsPerCall {
		return nil, fmt.Errorf("%w: %d variant ids, want 1..%d", ErrInvalidArgument, len(variantIDs), MaxVariantsPerCall)
	}
	ids := make([]string, len(variantIDs))
	for i, raw := range variantIDs {
		id, err := canonicalID(raw)
		if err != nil {
			return nil, err
		}
		ids[i] = id
	}
	return s.store.GetStocks(ctx, ids)
}

// ApplyStockChanges sets on-hand totals and retires variants in one transaction, or refuses all of it with a
// ConflictError. It returns the current stock of every variant the change names.
func (s *Service) ApplyStockChanges(ctx context.Context, change Change) ([]domain.Stock, error) {
	change, err := checkArguments(change)
	if err != nil {
		return nil, err
	}
	// The rules that need no stock run first, so an invalid change never opens a transaction.
	if _, _, err := domain.PlanChanges(nil, change.Targets, change.Retire); err != nil {
		return nil, err
	}

	items, conflicts, err := s.store.ApplyStockChanges(ctx, change,
		func(current map[string]domain.Stock) (domain.Changes, []domain.Conflict, error) {
			return domain.PlanChanges(current, change.Targets, change.Retire)
		})
	if err != nil {
		return nil, err
	}
	if len(conflicts) > 0 {
		return nil, &ConflictError{Conflicts: conflicts}
	}
	slog.InfoContext(ctx, "stock change applied", "changeId", change.ID, "reference", change.Reference,
		"targets", len(change.Targets), "retired", len(change.Retire))
	return items, nil
}

// checkArguments validates the call and returns it with every id in canonical form, as the database prints it.
func checkArguments(c Change) (Change, error) {
	count := len(c.Targets) + len(c.Retire)
	if count == 0 || count > MaxVariantsPerCall {
		return Change{}, fmt.Errorf("%w: %d variants, want 1..%d", ErrInvalidArgument, count, MaxVariantsPerCall)
	}
	if len([]rune(c.Reference)) > maxReference {
		return Change{}, fmt.Errorf("%w: reference is longer than %d characters", ErrInvalidArgument, maxReference)
	}
	id, err := canonicalID(c.ID)
	if err != nil {
		return Change{}, err
	}
	out := Change{ID: id, Reference: c.Reference}
	for _, t := range c.Targets {
		variant, err := canonicalID(t.VariantID)
		if err != nil {
			return Change{}, err
		}
		out.Targets = append(out.Targets, domain.Target{VariantID: variant, OnHand: t.OnHand})
	}
	for _, raw := range c.Retire {
		variant, err := canonicalID(raw)
		if err != nil {
			return Change{}, err
		}
		out.Retire = append(out.Retire, variant)
	}
	return out, nil
}

func canonicalID(raw string) (string, error) {
	id, err := uuid.Parse(raw)
	if err != nil {
		return "", fmt.Errorf("%w: %q is not a UUID", ErrInvalidArgument, raw)
	}
	return id.String(), nil
}
