package postgres

import (
	"context"
	"encoding/json"
	"time"

	"github.com/jackc/pgx/v5"

	"hivespace.dev/libs/go/eventbus"
	"hivespace.dev/services/inventory/internal/domain"
)

const stockChangedEvent = "StockChanged"

// stockChangedData is the payload of contracts/events/StockChanged/v1.
type stockChangedData struct {
	VariantID string    `json:"variantId"`
	Available int64     `json:"available"`
	Version   int64     `json:"version"`
	ChangedAt time.Time `json:"changedAt"`
}

// stageStockChanged adds one StockChanged per stock to the outbox, in the transaction that wrote it (ADR-0002).
func stageStockChanged(ctx context.Context, tx pgx.Tx, stocks []domain.Stock) error {
	now := time.Now().UTC()
	for _, s := range stocks {
		fact := s.Changed(now)
		e, err := eventbus.NewEnvelope(ctx, "inventory", stockChangedEvent, 1, fact.VariantID,
			stockChangedData{VariantID: fact.VariantID, Available: fact.Available, Version: fact.Version, ChangedAt: fact.ChangedAt})
		if err != nil {
			return err
		}
		body, err := json.Marshal(e)
		if err != nil {
			return err
		}
		if _, err := tx.Exec(ctx,
			`INSERT INTO outbox (id, event_type, envelope, occurred_at) VALUES ($1, $2, $3, $4)`,
			e.EventID, e.EventType, body, e.OccurredAt); err != nil {
			return err
		}
	}
	return nil
}
