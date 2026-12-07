package postgres

import (
	"context"
	"encoding/json"
	"os"
	"testing"

	"github.com/google/uuid"
	"github.com/santhosh-tekuri/jsonschema/v6"

	"hivespace.dev/libs/go/eventbus"
	"hivespace.dev/services/inventory/internal/app"
	"hivespace.dev/services/inventory/internal/domain"
)

// FEAT-018 T3: StockChanged in the outbox, in the writing transaction (TAC-018-2).

// stockEvents are the variant's staged events, oldest first, each checked against the contracts.
func (f fixture) stockEvents(variantID string) []stockChangedData {
	f.t.Helper()
	rows, err := f.pool.Query(context.Background(),
		`SELECT envelope::text FROM outbox WHERE event_type = 'StockChanged' AND envelope->'data'->>'variantId' = $1
		 ORDER BY occurred_at, id`, variantID)
	if err != nil {
		f.t.Fatal(err)
	}
	defer rows.Close()
	var events []stockChangedData
	for rows.Next() {
		var body string
		if err := rows.Scan(&body); err != nil {
			f.t.Fatal(err)
		}
		validate(f.t, "envelope.schema.json", []byte(body))
		e, err := eventbus.Decode([]byte(body))
		if err != nil {
			f.t.Fatal(err)
		}
		if e.Producer != "inventory" || e.EventType != "StockChanged" || e.EventVersion != 1 || e.CorrelationID != variantID {
			f.t.Fatalf("envelope: %+v", e)
		}
		if id, err := uuid.Parse(e.EventID); err != nil || id.Version() != 7 {
			f.t.Fatalf("event id %q is not a UUID v7", e.EventID)
		}
		validate(f.t, "StockChanged/v1.schema.json", e.Data)
		var data stockChangedData
		if err := json.Unmarshal(e.Data, &data); err != nil {
			f.t.Fatal(err)
		}
		events = append(events, data)
	}
	if err := rows.Err(); err != nil {
		f.t.Fatal(err)
	}
	return events
}

func validate(t *testing.T, schema string, body []byte) {
	t.Helper()
	compiled, err := jsonschema.NewCompiler().Compile("../../../../../contracts/events/" + schema)
	if err != nil {
		t.Fatal(err)
	}
	file := t.TempDir() + "/body.json"
	if err := os.WriteFile(file, body, 0o600); err != nil {
		t.Fatal(err)
	}
	reader, err := os.Open(file)
	if err != nil {
		t.Fatal(err)
	}
	defer func() { _ = reader.Close() }()
	value, err := jsonschema.UnmarshalJSON(reader)
	if err != nil {
		t.Fatal(err)
	}
	if err := compiled.Validate(value); err != nil {
		t.Fatalf("%s does not match %s: %v", body, schema, err)
	}
}

// want asserts the variant's events as (available, version) pairs.
func (f fixture) want(variantID string, pairs ...[2]int64) {
	f.t.Helper()
	events := f.stockEvents(variantID)
	if len(events) != len(pairs) {
		f.t.Fatalf("%s: got %d events %+v, want %v", variantID, len(events), events, pairs)
	}
	for i, e := range events {
		if e.Available != pairs[i][0] || e.Version != pairs[i][1] {
			f.t.Fatalf("%s event %d: got available %d version %d, want %v", variantID, i, e.Available, e.Version, pairs[i])
		}
	}
}

func TestTac0182ANewVariantStagesOneEvent(t *testing.T) {
	f := newFixture(t)
	variant, empty, eventID := uuid.NewString(), uuid.NewString(), uuid.NewString()

	for _, e := range []app.Event{
		variantCreated(eventID, variant, 25),
		variantCreated(eventID, variant, 25),          // a redelivery
		variantCreated(uuid.NewString(), variant, 99), // the row exists already
		variantCreated(uuid.NewString(), empty, 0),
	} {
		if _, err := f.svc.HandleEvent(context.Background(), e); err != nil {
			t.Fatal(err)
		}
	}

	f.want(variant, [2]int64{25, 1})
	f.want(empty, [2]int64{0, 1})
}

func TestTac0182AChangeStagesOneEventPerChangedVariant(t *testing.T) {
	f := newFixture(t)
	changed, unchanged, held, retired := f.variant(10, 0), f.variant(10, 0), f.variant(10, 4), f.variant(10, 0)
	change := app.Change{ID: uuid.NewString(), Targets: []domain.Target{set(changed, 40), set(unchanged, 10), set(held, 4)}, Retire: []string{retired}}

	for range 2 { // the second is a replay of the same change id
		if _, err := f.apply(change); err != nil {
			t.Fatal(err)
		}
	}
	f.want(changed, [2]int64{40, 2})
	f.want(unchanged)
	f.want(held, [2]int64{0, 2})
	f.want(retired, [2]int64{0, 2})

	if _, err := f.apply(app.Change{Targets: []domain.Target{set(changed, 0)}}); err != nil {
		t.Fatal(err)
	}
	f.want(changed, [2]int64{40, 2}, [2]int64{0, 3})
	// Retiring a retired variant changes nothing.
	if _, err := f.apply(app.Change{Retire: []string{retired}}); err != nil {
		t.Fatal(err)
	}
	f.want(retired, [2]int64{0, 2})
}

func TestTac0182ARowCreatedByAChangeStagesOneEvent(t *testing.T) {
	f := newFixture(t)
	targeted, zero, retired := uuid.NewString(), uuid.NewString(), uuid.NewString()

	if _, err := f.apply(app.Change{Targets: []domain.Target{set(targeted, 7), set(zero, 0)}, Retire: []string{retired}}); err != nil {
		t.Fatal(err)
	}

	f.want(targeted, [2]int64{7, 2})
	f.want(zero, [2]int64{0, 1})
	f.want(retired, [2]int64{0, 2})
}

func TestTac0182ARefusedChangeStagesNothing(t *testing.T) {
	f := newFixture(t)
	free, held := f.variant(10, 0), f.variant(10, 4)

	if _, err := f.apply(app.Change{Targets: []domain.Target{set(free, 99), set(held, 3)}}); err == nil {
		t.Fatal("the change was accepted")
	}

	f.want(free)
	f.want(held)
}

func TestStockVersionMigrationAppliesDownAndUp(t *testing.T) {
	pool := startPostgres(t)
	ctx := context.Background()
	m, closeMigrator, err := newMigrator(pool)
	if err != nil {
		t.Fatal(err)
	}
	defer closeMigrator()
	hasVersion := func() (found bool) {
		if err := pool.QueryRow(ctx, `SELECT EXISTS (SELECT 1 FROM information_schema.columns
			WHERE table_name = 'stock' AND column_name = 'version')`).Scan(&found); err != nil {
			t.Fatal(err)
		}
		return found
	}
	if err := m.Migrate(3); err != nil {
		t.Fatal(err)
	}
	if hasVersion() {
		t.Fatal("version still exists after down")
	}
	if err := m.Up(); err != nil {
		t.Fatal(err)
	}
	if !hasVersion() {
		t.Fatal("version is missing after up")
	}
}
