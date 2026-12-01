package postgres

import (
	"context"
	"errors"
	"fmt"
	"sync"
	"testing"
	"time"

	"github.com/google/uuid"
	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgxpool"

	"hivespace.dev/services/inventory/internal/app"
	"hivespace.dev/services/inventory/internal/domain"
)

// FEAT-013 T3: the stock change transaction against real Postgres.

type fixture struct {
	t     *testing.T
	pool  *pgxpool.Pool
	store Store
	svc   *app.Service
}

func newFixture(t *testing.T) fixture {
	t.Helper()
	pool := startPostgres(t)
	store := Store{Pool: pool}
	return fixture{t: t, pool: pool, store: store, svc: app.New(store)}
}

// variant inserts a stock row and returns its id.
func (f fixture) variant(onHand, reserved int) string {
	f.t.Helper()
	id := uuid.NewString()
	if _, err := f.pool.Exec(context.Background(),
		`INSERT INTO stock (variant_id, on_hand, reserved, created_at, updated_at) VALUES ($1, $2, $3, now(), now())`,
		id, onHand, reserved); err != nil {
		f.t.Fatal(err)
	}
	return id
}

func (f fixture) stock(id string) (domain.Stock, bool) {
	f.t.Helper()
	s, found, err := f.store.GetStock(context.Background(), id)
	if err != nil {
		f.t.Fatal(err)
	}
	return s, found
}

func (f fixture) movements(id string) []domain.Movement {
	f.t.Helper()
	rows, err := f.pool.Query(context.Background(),
		`SELECT variant_id::text, change, reason, reference, on_hand_after, reserved_after
		 FROM stock_movements WHERE variant_id = $1 AND created_at IS NOT NULL ORDER BY created_at`, id)
	if err != nil {
		f.t.Fatal(err)
	}
	movements, err := pgx.CollectRows(rows, pgx.RowToStructByPos[domain.Movement])
	if err != nil {
		f.t.Fatal(err)
	}
	return movements
}

func (f fixture) changeRecorded(changeID string) bool {
	f.t.Helper()
	var found bool
	if err := f.pool.QueryRow(context.Background(),
		`SELECT EXISTS (SELECT 1 FROM stock_changes WHERE change_id = $1)`, changeID).Scan(&found); err != nil {
		f.t.Fatal(err)
	}
	return found
}

func (f fixture) apply(change app.Change) ([]domain.Stock, error) {
	if change.ID == "" {
		change.ID = uuid.NewString()
	}
	return f.svc.ApplyStockChanges(context.Background(), change)
}

func set(id string, onHand int64) domain.Target { return domain.Target{VariantID: id, OnHand: onHand} }

func TestAc01331SettingStockRecordsOneAdjustment(t *testing.T) {
	f := newFixture(t)
	v := f.variant(10, 0)

	items, err := f.apply(app.Change{Targets: []domain.Target{set(v, 40)}, Reference: "product:p1"})
	if err != nil {
		t.Fatal(err)
	}
	if len(items) != 1 || items[0].OnHand != 40 || items[0].Available() != 40 {
		t.Fatalf("got %+v", items)
	}
	want := domain.Movement{VariantID: v, Change: 30, Reason: "adjust", Reference: "product:p1", OnHandAfter: 40}
	if got := f.movements(v); len(got) != 1 || got[0] != want {
		t.Fatalf("AC-013-3.7: got %+v, want %+v", got, want)
	}

	// AC-013-3.7: 40 to 40 is not a movement.
	if _, err := f.apply(app.Change{Targets: []domain.Target{set(v, 40)}, Reference: "product:p1"}); err != nil {
		t.Fatal(err)
	}
	if got := f.movements(v); len(got) != 1 {
		t.Fatalf("an unchanged total added a movement: %+v", got)
	}
}

func TestAc01334SettingStockToTheReservedQuantitySellsOut(t *testing.T) {
	f := newFixture(t)
	v := f.variant(10, 4)

	items, err := f.apply(app.Change{Targets: []domain.Target{set(v, 4)}})
	if err != nil {
		t.Fatal(err)
	}
	if items[0].OnHand != 4 || items[0].Reserved != 4 || items[0].Available() != 0 {
		t.Fatalf("got %+v", items[0])
	}
}

func TestAc01328OneConflictLeavesEverythingUntouched(t *testing.T) {
	tests := []struct {
		name string
		kind domain.ConflictKind
		// change builds a change over a free variant and one with 4 reserved.
		change func(free, held, missing string) app.Change
	}{
		{"AC-013-3.3 a total below the reserved quantity", domain.BelowReserved, func(free, held, missing string) app.Change {
			return app.Change{Targets: []domain.Target{set(free, 99), set(missing, 5), set(held, 3)}}
		}},
		{"AC-013-2.8 retiring a variant with reservations", domain.HasReservations, func(free, held, missing string) app.Change {
			return app.Change{Targets: []domain.Target{set(missing, 5)}, Retire: []string{free, held}}
		}},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			f := newFixture(t)
			free, held, missing := f.variant(10, 0), f.variant(10, 4), uuid.NewString()
			change := tt.change(free, held, missing)
			change.ID = uuid.NewString()

			_, err := f.apply(change)

			var conflict *app.ConflictError
			if !errors.As(err, &conflict) {
				t.Fatalf("got %v, want a ConflictError", err)
			}
			want := domain.Conflict{Kind: tt.kind, VariantID: held, Reserved: 4}
			if len(conflict.Conflicts) != 1 || conflict.Conflicts[0] != want {
				t.Fatalf("got %+v, want %+v", conflict.Conflicts, want)
			}
			for _, id := range []string{free, held} {
				if s, _ := f.stock(id); s.OnHand != 10 || s.Retired || len(f.movements(id)) != 0 {
					t.Fatalf("%s changed: %+v, movements %+v", id, s, f.movements(id))
				}
			}
			// TAC-013-9: neither the change id nor the row created for the change remains.
			if _, found := f.stock(missing); found || f.changeRecorded(change.ID) {
				t.Fatalf("a refused change left something: row %v, change id %v", found, f.changeRecorded(change.ID))
			}
		})
	}
}

func TestTac0139AReplayedChangeReappliesNothing(t *testing.T) {
	f := newFixture(t)
	v := f.variant(10, 0)
	change := app.Change{ID: uuid.NewString(), Targets: []domain.Target{set(v, 40)}}
	if _, err := f.apply(change); err != nil {
		t.Fatal(err)
	}
	if _, err := f.apply(app.Change{Targets: []domain.Target{set(v, 15)}}); err != nil {
		t.Fatal(err)
	}

	items, err := f.apply(change)
	if err != nil {
		t.Fatal(err)
	}
	if len(items) != 1 || items[0].OnHand != 15 {
		t.Fatalf("a replay returns the current stock: got %+v", items)
	}
	if s, _ := f.stock(v); s.OnHand != 15 || len(f.movements(v)) != 2 {
		t.Fatalf("the replay reapplied: %+v, movements %+v", s, f.movements(v))
	}
}

func TestAMissingRowIsCreatedByATargetOrARetirement(t *testing.T) {
	f := newFixture(t)
	targeted, retired := uuid.NewString(), uuid.NewString()

	items, err := f.apply(app.Change{Targets: []domain.Target{set(targeted, 7)}, Retire: []string{retired}})
	if err != nil {
		t.Fatal(err)
	}
	if len(items) != 2 {
		t.Fatalf("every named variant is returned: got %+v", items)
	}
	if s, found := f.stock(targeted); !found || s.OnHand != 7 || len(f.movements(targeted)) != 1 {
		t.Fatalf("target: %+v found %v", s, found)
	}
	if s, found := f.stock(retired); !found || !s.Retired || s.Available() != 0 || len(f.movements(retired)) != 0 {
		t.Fatalf("retirement: %+v found %v", s, found)
	}

	_, err = f.apply(app.Change{Targets: []domain.Target{set(retired, 3)}})
	var conflict *app.ConflictError
	if !errors.As(err, &conflict) || conflict.Conflicts[0].Kind != domain.Retired {
		t.Fatalf("a retired variant accepted a total: %v", err)
	}
}

func TestGetStockOmitsVariantsWithoutARow(t *testing.T) {
	f := newFixture(t)
	v := f.variant(10, 4)

	items, err := f.svc.GetStock(context.Background(), []string{v, uuid.NewString()})
	if err != nil {
		t.Fatal(err)
	}
	if len(items) != 1 || items[0].VariantID != v || items[0].Available() != 6 {
		t.Fatalf("got %+v", items)
	}
}

func TestTac01310VariantCreatedRecordsOneMovement(t *testing.T) {
	f := newFixture(t)
	variant, eventID := uuid.NewString(), uuid.NewString()

	for range 2 {
		if _, err := f.svc.HandleEvent(context.Background(), variantCreated(eventID, variant, 25)); err != nil {
			t.Fatal(err)
		}
	}

	want := domain.Movement{VariantID: variant, Change: 25, Reason: "adjust", Reference: "variant-created:" + eventID, OnHandAfter: 25}
	if got := f.movements(variant); len(got) != 1 || got[0] != want {
		t.Fatalf("got %+v, want %+v", got, want)
	}
}

// TAC-013-2: a seller setting 10 to 5 races a reservation of 6. Only one can fit, so exactly one wins, and reserved
// never passes on hand. The reservation is FEAT-017's conditional update on the same row.
func TestTac0132StockChangeRacingAReservation(t *testing.T) {
	f := newFixture(t)
	ctx := context.Background()
	const reserve = `UPDATE stock SET reserved = reserved + $2
		WHERE variant_id = $1 AND reserved + $2 <= on_hand AND retired_at IS NULL`

	wins := map[string]int{}
	for i := range 200 {
		v := f.variant(10, 0)
		var (
			wg                 sync.WaitGroup
			applyErr, resErr   error
			reservedRowChanged int64
		)
		start := make(chan struct{})
		wg.Add(2)
		go func() {
			defer wg.Done()
			<-start
			_, applyErr = f.apply(app.Change{Targets: []domain.Target{set(v, 5)}})
		}()
		// The reservation is one statement and the change a whole transaction, so a growing head start for the change
		// makes sure both orders happen.
		delay := time.Duration(i%20) * 500 * time.Microsecond
		go func() {
			defer wg.Done()
			<-start
			time.Sleep(delay)
			tag, err := f.pool.Exec(ctx, reserve, v, 6)
			reservedRowChanged, resErr = tag.RowsAffected(), err
		}()
		close(start)
		wg.Wait()

		var conflict *app.ConflictError
		if applyErr != nil && !errors.As(applyErr, &conflict) {
			t.Fatal(applyErr)
		}
		if resErr != nil {
			t.Fatal(resErr)
		}
		s, _ := f.stock(v)
		applied, reserved := applyErr == nil, reservedRowChanged == 1
		if s.Reserved > s.OnHand || applied == reserved {
			t.Fatalf("iteration %d: applied %v, reserved %v, stock %+v", i, applied, reserved, s)
		}
		wins[fmt.Sprintf("applied=%v", applied)]++
	}
	t.Logf("race outcomes: %v", wins)
	if len(wins) != 2 {
		t.Fatalf("only one order was exercised: %v", wins)
	}
}
