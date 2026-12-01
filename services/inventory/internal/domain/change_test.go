package domain

import (
	"errors"
	"reflect"
	"testing"
)

func current(onHand, reserved int64) map[string]Stock {
	return map[string]Stock{"v": {VariantID: "v", OnHand: onHand, Reserved: reserved}}
}

func TestPlanChanges(t *testing.T) {
	retired := map[string]Stock{"v": {VariantID: "v", OnHand: 5, Retired: true}}
	tests := []struct {
		name      string
		current   map[string]Stock
		targets   []Target
		retire    []string
		changes   Changes
		conflicts []Conflict
	}{
		{
			name: "AC-013-3.1 10/0 set to 40 is one update of +30", current: current(10, 0), targets: []Target{{"v", 40}},
			changes: Changes{Updates: []Update{{VariantID: "v", OnHand: 40, Delta: 30}}},
		},
		{
			name: "AC-013-3.3 10/4 set to 3 is below the 4 reserved", current: current(10, 4), targets: []Target{{"v", 3}},
			conflicts: []Conflict{{Kind: BelowReserved, VariantID: "v", Reserved: 4}},
		},
		{
			name: "AC-013-3.4 10/4 may be set to the reserved quantity", current: current(10, 4), targets: []Target{{"v", 4}},
			changes: Changes{Updates: []Update{{VariantID: "v", OnHand: 4, Reserved: 4, Delta: -6}}},
		},
		{
			name: "AC-013-2.6 a variant with 3 reserved cannot be retired", current: current(5, 3), retire: []string{"v"},
			conflicts: []Conflict{{Kind: HasReservations, VariantID: "v", Reserved: 3}},
		},
		{
			name: "a variant without reservations is retired once", current: current(5, 0), retire: []string{"v", "v"},
			changes: Changes{Retire: []string{"v"}},
		},
		{name: "retiring a retired variant writes nothing", current: retired, retire: []string{"v"}},
		{
			name: "a target on a retired variant is refused", current: retired, targets: []Target{{"v", 7}},
			conflicts: []Conflict{{Kind: Retired, VariantID: "v"}},
		},
		{name: "AC-013-3.7 an unchanged target has no movement", current: current(40, 0), targets: []Target{{"v", 40}}},
		{
			name: "a variant without stock starts at 0", current: map[string]Stock{}, targets: []Target{{"v", 7}},
			changes: Changes{Updates: []Update{{VariantID: "v", OnHand: 7, Delta: 7}}},
		},
		{
			name: "AC-013-2.8 one conflict means nothing is planned",
			current: map[string]Stock{
				"a": {VariantID: "a", OnHand: 9}, "b": {VariantID: "b", OnHand: 5, Reserved: 2},
			},
			targets: []Target{{"a", 1}}, retire: []string{"b"},
			conflicts: []Conflict{{Kind: HasReservations, VariantID: "b", Reserved: 2}},
		},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			changes, conflicts, err := PlanChanges(tt.current, tt.targets, tt.retire)
			if err != nil {
				t.Fatal(err)
			}
			if !reflect.DeepEqual(changes, tt.changes) {
				t.Fatalf("changes: got %+v, want %+v", changes, tt.changes)
			}
			if !reflect.DeepEqual(conflicts, tt.conflicts) {
				t.Fatalf("conflicts: got %+v, want %+v", conflicts, tt.conflicts)
			}
		})
	}
}

func TestPlanChangesRefusesAnInvalidChange(t *testing.T) {
	tests := []struct {
		name    string
		targets []Target
		retire  []string
	}{
		{name: "negative", targets: []Target{{"v", -1}}},
		{name: "over the maximum", targets: []Target{{"v", MaxOnHand + 1}}},
		{name: "both set and retired", targets: []Target{{"v", 1}}, retire: []string{"v"}},
		{name: "two targets for one variant", targets: []Target{{"v", 1}, {"v", 2}}},
		{name: "a target without a variant", targets: []Target{{"", 1}}},
		{name: "a retirement without a variant", retire: []string{""}},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			if _, _, err := PlanChanges(current(10, 0), tt.targets, tt.retire); !errors.Is(err, ErrInvalidStock) {
				t.Fatalf("got %v, want ErrInvalidStock", err)
			}
		})
	}
}

func TestRetiredStockHasNothingAvailable(t *testing.T) {
	s := Stock{VariantID: "v", OnHand: 10, Retired: true}
	if got := s.Available(); got != 0 {
		t.Fatalf("got %d, want 0", got)
	}
}
