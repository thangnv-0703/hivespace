package postgres

import (
	"context"
	"encoding/json"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"

	"hivespace.dev/libs/go/eventbus"
	"hivespace.dev/services/inventory/internal/app"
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

// ClaimUnsent locks up to n unsent events, oldest first, in a transaction the claim holds open.
func (s Store) ClaimUnsent(ctx context.Context, n int) (app.Claim, error) {
	tx, err := s.Pool.Begin(ctx)
	if err != nil {
		return nil, err
	}
	c := &claim{tx: tx}
	rows, err := tx.Query(ctx,
		`SELECT id::text, envelope::text FROM outbox WHERE sent_at IS NULL
		 ORDER BY occurred_at, id LIMIT $1 FOR UPDATE SKIP LOCKED`, n)
	if err != nil {
		c.Release(ctx)
		return nil, err
	}
	var id, body string
	_, err = pgx.ForEachRow(rows, []any{&id, &body}, func() error {
		e, err := eventbus.Decode([]byte(body))
		if err != nil {
			return fmt.Errorf("outbox row %s: %w", id, err)
		}
		c.ids = append(c.ids, id)
		c.events = append(c.events, e)
		return nil
	})
	if err != nil {
		c.Release(ctx)
		return nil, err
	}
	return c, nil
}

type claim struct {
	tx     pgx.Tx
	ids    []string
	events []eventbus.Envelope
}

func (c *claim) Events() []eventbus.Envelope { return c.events }

func (c *claim) MarkSent(ctx context.Context) error {
	if _, err := c.tx.Exec(ctx, `UPDATE outbox SET sent_at = now() WHERE id = ANY($1::uuid[])`, c.ids); err != nil {
		return err
	}
	return c.tx.Commit(ctx)
}

func (c *claim) Release(ctx context.Context) { _ = c.tx.Rollback(ctx) }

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
