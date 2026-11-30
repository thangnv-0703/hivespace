package app

import (
	"context"
	"errors"
	"testing"

	"hivespace.dev/services/inventory/internal/domain"
)

// memStore keeps inbox rows and stock in maps, with the same rules as the Postgres store.
type memStore struct {
	inbox map[string]bool
	stock map[string]domain.Stock
}

func newMemStore() *memStore {
	return &memStore{inbox: map[string]bool{}, stock: map[string]domain.Stock{}}
}

func (m *memStore) RecordEvent(_ context.Context, eventID, consumer string) (bool, error) {
	key := consumer + "/" + eventID
	if m.inbox[key] {
		return false, nil
	}
	m.inbox[key] = true
	return true, nil
}

func (m *memStore) CreateStock(ctx context.Context, eventID, consumer string, s domain.Stock) (bool, error) {
	isNew, _ := m.RecordEvent(ctx, eventID, consumer)
	if isNew {
		if _, exists := m.stock[s.VariantID]; !exists {
			m.stock[s.VariantID] = s
		}
	}
	return isNew, nil
}

func TestHandleEventIsIdempotent(t *testing.T) {
	svc := New(newMemStore())
	ctx := context.Background()

	tests := []struct {
		name string
		want bool
	}{
		{"first delivery is processed", true},
		{"second delivery is ignored", false},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			got, err := svc.HandleEvent(ctx, Event{ID: "0193-event", Type: "Ping"})
			if err != nil {
				t.Fatal(err)
			}
			if got != tt.want {
				t.Fatalf("got %v, want %v", got, tt.want)
			}
		})
	}
}

func TestVariantCreatedCreatesStock(t *testing.T) {
	store := newMemStore()
	svc := New(store)
	data := []byte(`{"variantId":"0193-v1","productId":"0193-p","shopId":"0193-s","onHand":25,"createdAt":"2026-11-29T00:00:00Z"}`)

	isNew, err := svc.HandleEvent(context.Background(), Event{ID: "0193-e1", Type: VariantCreatedEvent, Data: data})
	if err != nil || !isNew {
		t.Fatalf("got %v %v, want a processed event", isNew, err)
	}
	s := store.stock["0193-v1"]
	if s.OnHand != 25 || s.Reserved != 0 || s.Available() != 25 {
		t.Fatalf("AC-012-2.5: got %+v", s)
	}
}

func TestVariantCreatedWithInvalidPayloadFails(t *testing.T) {
	tests := []struct {
		name string
		data string
	}{
		{"not json", `{`},
		{"negative on hand", `{"variantId":"v","onHand":-1}`},
		{"no variant id", `{"onHand":3}`},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			store := newMemStore()
			_, err := New(store).HandleEvent(context.Background(), Event{ID: "e", Type: VariantCreatedEvent, Data: []byte(tt.data)})
			if err == nil {
				t.Fatal("want an error, so the broker retries and then dead-letters")
			}
			if len(store.inbox) != 0 || len(store.stock) != 0 {
				t.Fatal("a failed event must leave no inbox row and no stock")
			}
			if tt.name != "not json" && !errors.Is(err, domain.ErrInvalidStock) {
				t.Fatalf("got %v, want ErrInvalidStock", err)
			}
		})
	}
}

func TestGetAvailabilityReturnsProbe(t *testing.T) {
	items, probe := New(newMemStore()).GetAvailability(context.Background(), []string{"v1"})
	if probe == "" || len(items) != 1 {
		t.Fatalf("unexpected result: %v %q", items, probe)
	}
}
