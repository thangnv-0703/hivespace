package app

import (
	"context"
	"errors"
	"slices"
	"strings"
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

func (m *memStore) GetStocks(_ context.Context, ids []string) ([]domain.Stock, error) {
	var items []domain.Stock
	for _, id := range ids {
		if s, ok := m.stock[id]; ok {
			items = append(items, s)
		}
	}
	return items, nil
}

// ApplyStockChanges only runs the planner: the transaction rules are the Postgres store's, tested against Postgres.
func (m *memStore) ApplyStockChanges(ctx context.Context, c Change, plan Planner) ([]domain.Stock, []domain.Conflict, error) {
	_, conflicts, err := plan(m.stock)
	if err != nil || len(conflicts) > 0 {
		return nil, conflicts, err
	}
	var ids []string
	for _, t := range c.Targets {
		ids = append(ids, t.VariantID)
	}
	items, err := m.GetStocks(ctx, append(ids, c.Retire...))
	return items, nil, err
}

func TestStockArgumentsAreChecked(t *testing.T) {
	const id = "01930000-0000-7000-8000-000000000001"
	tooMany := make([]string, MaxVariantsPerCall+1)
	for i := range tooMany {
		tooMany[i] = id
	}
	changes := []struct {
		name   string
		change Change
	}{
		{"the change id is not a UUID", Change{ID: "x", Retire: []string{id}}},
		{"a target is not a UUID", Change{ID: id, Targets: []domain.Target{{VariantID: "v", OnHand: 1}}}},
		{"a retirement is not a UUID", Change{ID: id, Retire: []string{"v"}}},
		{"the change is empty", Change{ID: id}},
		{"more than 1000 variants", Change{ID: id, Retire: tooMany}},
		{"the reference is too long", Change{ID: id, Retire: []string{id}, Reference: strings.Repeat("r", 101)}},
	}
	svc := New(newMemStore())
	for _, tt := range changes {
		t.Run(tt.name, func(t *testing.T) {
			if _, err := svc.ApplyStockChanges(context.Background(), tt.change); !errors.Is(err, ErrInvalidArgument) {
				t.Fatalf("got %v, want ErrInvalidArgument", err)
			}
		})
	}
	for name, ids := range map[string][]string{"no ids": nil, "too many ids": tooMany, "a bad id": {"v"}} {
		t.Run("GetStock with "+name, func(t *testing.T) {
			if _, err := svc.GetStock(context.Background(), ids); !errors.Is(err, ErrInvalidArgument) {
				t.Fatalf("got %v, want ErrInvalidArgument", err)
			}
		})
	}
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

func TestGetAvailability(t *testing.T) {
	const (
		free    = "01930000-0000-7000-8000-000000000001"
		held    = "01930000-0000-7000-8000-000000000002"
		retired = "01930000-0000-7000-8000-000000000003"
		missing = "01930000-0000-7000-8000-000000000004"
	)
	store := newMemStore()
	store.stock[free] = domain.Stock{VariantID: free, OnHand: 12, Reserved: 1}
	store.stock[held] = domain.Stock{VariantID: held, OnHand: 5, Reserved: 5}
	store.stock[retired] = domain.Stock{VariantID: retired, OnHand: 9, Retired: true}
	svc := New(store)

	items, err := svc.GetAvailability(context.Background(), []string{free, held, retired, missing})
	if err != nil {
		t.Fatal(err)
	}
	want := []domain.VariantAvailability{{VariantID: free, Available: 11}, {VariantID: held}, {VariantID: retired}}
	if !slices.Equal(items, want) {
		t.Fatalf("got %+v, want %+v (the missing variant omitted)", items, want)
	}

	tooMany := make([]string, MaxVariantsPerCall+1)
	for i := range tooMany {
		tooMany[i] = free
	}
	for name, ids := range map[string][]string{"no ids": nil, "too many ids": tooMany, "a bad id": {"v"}} {
		t.Run(name, func(t *testing.T) {
			if _, err := svc.GetAvailability(context.Background(), ids); !errors.Is(err, ErrInvalidArgument) {
				t.Fatalf("got %v, want ErrInvalidArgument", err)
			}
		})
	}
}
