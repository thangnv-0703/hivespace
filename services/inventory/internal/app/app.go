// Package app holds Inventory's use cases and the ports they need.
package app

import (
	"context"
	"encoding/json"
	"fmt"
	"log/slog"

	"hivespace.dev/services/inventory/internal/domain"
)

// Store is the persistence port. Each write is one transaction. An event's write also records the inbox row, so its
// effect and its "processed" mark commit together (NFR-REL-005, ADR-0002); false means the event id was already
// processed.
type Store interface {
	// RecordEvent records an event that has no effect here (inbox row only).
	RecordEvent(ctx context.Context, eventID, consumer string) (bool, error)
	// CreateStock records the event and, only if it was new, inserts the variant's stock unless a row already exists.
	// A new row with stock also records its first movement (D-11).
	CreateStock(ctx context.Context, eventID, consumer string, stock domain.Stock) (bool, error)
	// GetStocks reads the stock of the given variants; variants without stock are left out.
	GetStocks(ctx context.Context, variantIDs []string) ([]domain.Stock, error)
	// ApplyStockChanges runs plan against the locked stock of every variant the change names and writes its result
	// with its movements. With conflicts nothing is kept. A change id applied before writes nothing. It returns the
	// current stock of the named variants.
	ApplyStockChanges(ctx context.Context, change Change, plan Planner) ([]domain.Stock, []domain.Conflict, error)
}

// Consumer is this service's inbox consumer name.
const Consumer = "inventory"

// VariantCreatedEvent is Catalog's event for a new variant with its initial stock (contracts/events/VariantCreated/v1).
const VariantCreatedEvent = "VariantCreated"

// Event is one delivered envelope as the app layer needs it.
type Event struct {
	ID   string
	Type string
	Data []byte
}

// variantCreated is the part of VariantCreated/v1 Inventory uses.
type variantCreated struct {
	VariantID string `json:"variantId"`
	OnHand    int64  `json:"onHand"`
}

// Service is the application layer.
type Service struct {
	store Store
}

// New builds the application layer.
func New(store Store) *Service { return &Service{store: store} }

// GetAvailability returns what can still be sold per variant, for buyers (FR-CAT-014). Same ids as GetStock;
// variants without stock are left out.
func (s *Service) GetAvailability(ctx context.Context, variantIDs []string) ([]domain.VariantAvailability, error) {
	stocks, err := s.GetStock(ctx, variantIDs)
	if err != nil {
		return nil, err
	}
	items := make([]domain.VariantAvailability, 0, len(stocks))
	for _, st := range stocks {
		items = append(items, domain.VariantAvailability{VariantID: st.VariantID, Available: st.Available()})
	}
	return items, nil
}

// HandleEvent processes one event once. It returns true if the event was new.
func (s *Service) HandleEvent(ctx context.Context, e Event) (bool, error) {
	var (
		isNew bool
		err   error
	)
	switch e.Type {
	case VariantCreatedEvent:
		isNew, err = s.createStock(ctx, e)
	default:
		isNew, err = s.store.RecordEvent(ctx, e.ID, Consumer)
	}
	if err != nil || !isNew {
		return false, err
	}
	slog.InfoContext(ctx, "event processed", "eventId", e.ID, "eventType", e.Type)
	return true, nil
}

// createStock gives a new variant its stock row (FR-INV-001, BR-012-10, D-9).
func (s *Service) createStock(ctx context.Context, e Event) (bool, error) {
	var payload variantCreated
	if err := json.Unmarshal(e.Data, &payload); err != nil {
		return false, fmt.Errorf("decode %s %s: %w", e.Type, e.ID, err)
	}
	stock, err := domain.NewStock(payload.VariantID, payload.OnHand)
	if err != nil {
		return false, fmt.Errorf("%s %s: %w", e.Type, e.ID, err)
	}
	return s.store.CreateStock(ctx, e.ID, Consumer, stock)
}
