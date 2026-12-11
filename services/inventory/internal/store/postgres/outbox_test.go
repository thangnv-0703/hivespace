package postgres

import (
	"context"
	"encoding/json"
	"errors"
	"testing"

	"github.com/google/uuid"

	"hivespace.dev/libs/go/eventbus"
	"hivespace.dev/services/inventory/internal/app"
	"hivespace.dev/services/inventory/internal/domain"
)

// FEAT-018 T4: the outbox relay against real Postgres, with a stand-in broker.

type fakeBroker struct {
	err  error
	sent []eventbus.Envelope
}

func (b *fakeBroker) Publish(_ context.Context, events []eventbus.Envelope) error {
	if b.err != nil {
		return b.err
	}
	b.sent = append(b.sent, events...)
	return nil
}

func (f fixture) unsent() (n int) {
	f.t.Helper()
	if err := f.pool.QueryRow(context.Background(), `SELECT count(*) FROM outbox WHERE sent_at IS NULL`).Scan(&n); err != nil {
		f.t.Fatal(err)
	}
	return n
}

// staged empties the outbox and stages two changes of one variant, to 5 and then to 6.
func staged(t *testing.T) (fixture, string) {
	t.Helper()
	f := newFixture(t)
	if _, err := f.pool.Exec(context.Background(), `DELETE FROM outbox`); err != nil {
		t.Fatal(err)
	}
	v := uuid.NewString()
	for _, onHand := range []int64{5, 6} {
		if _, err := f.apply(app.Change{Targets: []domain.Target{set(v, onHand)}}); err != nil {
			t.Fatal(err)
		}
	}
	return f, v
}

func TestTac0182TheRelayPublishesInOrderAndMarksSent(t *testing.T) {
	f, v := staged(t)
	broker := &fakeBroker{}

	n, err := app.PublishPending(context.Background(), f.store, broker)

	if err != nil || n != 2 || len(broker.sent) != 2 || f.unsent() != 0 {
		t.Fatalf("sent %d (%d at the broker), unsent %d, err %v", n, len(broker.sent), f.unsent(), err)
	}
	want := []stockChangedData{}
	for i, got := range broker.sent {
		if got.EventType != "StockChanged" || got.CorrelationID != v {
			t.Fatalf("event %d: %+v", i, got)
		}
		validate(t, "StockChanged/v1.schema.json", got.Data)
		var data stockChangedData
		if err := json.Unmarshal(got.Data, &data); err != nil {
			t.Fatal(err)
		}
		want = append(want, data)
	}
	// Oldest first: the row set to 5 (version 2), then to 6 (version 3).
	if want[0].Available != 5 || want[0].Version != 2 || want[1].Available != 6 || want[1].Version != 3 {
		t.Fatalf("out of order: %+v", want)
	}
	// Nothing is sent twice.
	if n, err := app.PublishPending(context.Background(), f.store, broker); err != nil || n != 0 {
		t.Fatalf("second pass sent %d, err %v", n, err)
	}
}

func TestTac0182AFailedSendLeavesTheEventsForTheNextPass(t *testing.T) {
	f, _ := staged(t)
	broker := &fakeBroker{err: errors.New("broker down")}

	if _, err := app.PublishPending(context.Background(), f.store, broker); err == nil {
		t.Fatal("the failure was swallowed")
	}
	if f.unsent() != 2 {
		t.Fatalf("unsent %d, want 2", f.unsent())
	}

	broker.err = nil
	if n, err := app.PublishPending(context.Background(), f.store, broker); err != nil || n != 2 || f.unsent() != 0 {
		t.Fatalf("retry sent %d, unsent %d, err %v", n, f.unsent(), err)
	}
}

func TestAClaimedEventIsSkippedByAnotherRelay(t *testing.T) {
	f, _ := staged(t)
	ctx := context.Background()
	held, err := f.store.ClaimUnsent(ctx, 1)
	if err != nil {
		t.Fatal(err)
	}
	defer held.Release(ctx)

	other, err := f.store.ClaimUnsent(ctx, 10)
	if err != nil {
		t.Fatal(err)
	}
	defer other.Release(ctx)

	if len(held.Events()) != 1 || len(other.Events()) != 1 || held.Events()[0].EventID == other.Events()[0].EventID {
		t.Fatalf("held %d, other %d", len(held.Events()), len(other.Events()))
	}
}
