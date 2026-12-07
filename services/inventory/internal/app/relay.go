package app

import (
	"context"
	"log/slog"
	"time"

	"hivespace.dev/libs/go/eventbus"
)

// RelayBatch is how many events one pass claims; a full pass is followed at once by the next.
const RelayBatch = 500

// Outbox is the port to the events staged with each write (ADR-0002).
type Outbox interface {
	// ClaimUnsent locks up to n unsent events, oldest first, skipping those another relay holds.
	ClaimUnsent(ctx context.Context, n int) (Claim, error)
}

// Claim is a locked set of unsent events.
type Claim interface {
	Events() []eventbus.Envelope
	// MarkSent records them as sent and releases the lock.
	MarkSent(ctx context.Context) error
	// Release unlocks them as they were; it does nothing after MarkSent.
	Release(ctx context.Context)
}

// Publisher is the port to the broker.
type Publisher interface {
	Publish(ctx context.Context, events []eventbus.Envelope) error
}

// RunOutboxRelay publishes staged events until ctx is cancelled. A failed pass is retried at the next tick, so delivery
// is at-least-once.
func RunOutboxRelay(ctx context.Context, outbox Outbox, publisher Publisher) {
	ticker := time.NewTicker(500 * time.Millisecond)
	defer ticker.Stop()
	for {
		select {
		case <-ctx.Done():
			return
		case <-ticker.C:
		}
		for {
			sent, err := PublishPending(ctx, outbox, publisher)
			if err != nil {
				if ctx.Err() == nil {
					slog.WarnContext(ctx, "outbox relay pass failed; will retry", "error", err)
				}
				break
			}
			if sent < RelayBatch {
				break
			}
		}
	}
}

// PublishPending is one pass: claim, publish in order, mark sent. It returns how many were sent.
func PublishPending(ctx context.Context, outbox Outbox, publisher Publisher) (int, error) {
	claim, err := outbox.ClaimUnsent(ctx, RelayBatch)
	if err != nil {
		return 0, err
	}
	defer claim.Release(ctx)
	events := claim.Events()
	if len(events) == 0 {
		return 0, nil
	}
	if err := publisher.Publish(ctx, events); err != nil {
		return 0, err
	}
	if err := claim.MarkSent(ctx); err != nil {
		return 0, err
	}
	return len(events), nil
}
