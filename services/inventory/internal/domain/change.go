package domain

import "fmt"

// A seller's stock change sets on-hand totals and retires removed variants, all or nothing (FR-INV-010, BR-013-5,
// BR-013-6).

// Target is a new on-hand total for one variant.
type Target struct {
	VariantID string
	OnHand    int64
}

// ConflictKind says why a change cannot be applied. The values are the gRPC violation types (design §3.7).
type ConflictKind string

const (
	// BelowReserved is a target lower than the variant's reserved quantity.
	BelowReserved ConflictKind = "BELOW_RESERVED"
	// HasReservations is a variant to retire that still has reserved stock.
	HasReservations ConflictKind = "HAS_RESERVATIONS"
	// Retired is a target on a variant that was retired before.
	Retired ConflictKind = "RETIRED"
)

// Conflict is one variant that stops the whole change.
type Conflict struct {
	Kind      ConflictKind
	VariantID string
	Reserved  int64
}

// Update is one variant whose on-hand total changes.
type Update struct {
	VariantID string
	OnHand    int64
	Reserved  int64
	Delta     int64
}

// Changes is what applying a change writes, in the order the change named the variants.
type Changes struct {
	Updates []Update
	Retire  []string
}

// ReasonAdjust marks a movement made by the seller or by a variant's initial stock. FEAT-017 adds the others.
const ReasonAdjust = "adjust"

// Movement is one recorded stock change (FR-INV-011). A change of 0 is not a movement (D-11).
type Movement struct {
	VariantID     string
	Change        int64
	Reason        string
	Reference     string
	OnHandAfter   int64
	ReservedAfter int64
}

// Movement is the record of this update.
func (u Update) Movement(reference string) Movement {
	return Movement{
		VariantID: u.VariantID, Change: u.Delta, Reason: ReasonAdjust, Reference: reference,
		OnHandAfter: u.OnHand, ReservedAfter: u.Reserved,
	}
}

// PlanChanges decides what a change writes against the current stock. A variant without current stock counts as 0 on
// hand with nothing reserved. Any conflict means nothing may be written; every conflict is reported.
func PlanChanges(current map[string]Stock, targets []Target, retire []string) (Changes, []Conflict, error) {
	retiring, err := checkChange(targets, retire)
	if err != nil {
		return Changes{}, nil, err
	}

	var (
		changes   Changes
		conflicts []Conflict
	)
	for _, t := range targets {
		s := current[t.VariantID]
		switch {
		case s.Retired:
			conflicts = append(conflicts, Conflict{Kind: Retired, VariantID: t.VariantID, Reserved: s.Reserved})
		case t.OnHand < s.Reserved:
			conflicts = append(conflicts, Conflict{Kind: BelowReserved, VariantID: t.VariantID, Reserved: s.Reserved})
		case t.OnHand != s.OnHand:
			changes.Updates = append(changes.Updates,
				Update{VariantID: t.VariantID, OnHand: t.OnHand, Reserved: s.Reserved, Delta: t.OnHand - s.OnHand})
		}
	}
	for _, id := range retiring {
		s := current[id]
		switch {
		case s.Reserved > 0:
			conflicts = append(conflicts, Conflict{Kind: HasReservations, VariantID: id, Reserved: s.Reserved})
		case !s.Retired:
			changes.Retire = append(changes.Retire, id)
		}
	}
	if len(conflicts) > 0 {
		return Changes{}, conflicts, nil
	}
	return changes, nil, nil
}

// checkChange refuses a change that is wrong whatever the stock is, and returns the retirements without repeats.
func checkChange(targets []Target, retire []string) ([]string, error) {
	targeted := make(map[string]bool, len(targets))
	for _, t := range targets {
		if t.VariantID == "" {
			return nil, fmt.Errorf("%w: variant id is empty", ErrInvalidStock)
		}
		if err := checkOnHand(t.OnHand); err != nil {
			return nil, err
		}
		if targeted[t.VariantID] {
			return nil, fmt.Errorf("%w: variant %s has two targets", ErrInvalidStock, t.VariantID)
		}
		targeted[t.VariantID] = true
	}

	seen := make(map[string]bool, len(retire))
	var retiring []string
	for _, id := range retire {
		if id == "" {
			return nil, fmt.Errorf("%w: variant id is empty", ErrInvalidStock)
		}
		if targeted[id] {
			return nil, fmt.Errorf("%w: variant %s is both set and retired", ErrInvalidStock, id)
		}
		if !seen[id] {
			seen[id] = true
			retiring = append(retiring, id)
		}
	}
	return retiring, nil
}
