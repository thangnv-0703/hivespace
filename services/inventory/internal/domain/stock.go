package domain

import (
	"errors"
	"fmt"
)

// MaxOnHand is the largest stock a seller may enter for a variant (BR-012-3).
const MaxOnHand = 999_999

// ErrInvalidStock is returned for a missing variant id, an on-hand quantity outside 0..MaxOnHand, or a change that
// contradicts itself.
var ErrInvalidStock = errors.New("invalid stock")

// Stock is one variant's quantities (FR-INV-001). Reserved grows with FEAT-017's reservations. A retired variant was
// removed from its product: it is never reservable or settable again (FEAT-013 D-2).
type Stock struct {
	VariantID string
	OnHand    int64
	Reserved  int64
	Retired   bool
	// Version grows with every write to the row; 0 for stock that is not stored yet.
	Version int64
}

// NewStock is a variant's first stock: what the seller entered, nothing reserved yet (BR-012-10).
func NewStock(variantID string, onHand int64) (Stock, error) {
	if variantID == "" {
		return Stock{}, fmt.Errorf("%w: variant id is empty", ErrInvalidStock)
	}
	if err := checkOnHand(onHand); err != nil {
		return Stock{}, err
	}
	return Stock{VariantID: variantID, OnHand: onHand}, nil
}

func checkOnHand(onHand int64) error {
	if onHand < 0 || onHand > MaxOnHand {
		return fmt.Errorf("%w: on hand %d is outside 0..%d", ErrInvalidStock, onHand, MaxOnHand)
	}
	return nil
}

// Available is what can still be sold: on hand minus reserved, never stored (FR-INV-001). A retired variant sells
// nothing.
func (s Stock) Available() int64 {
	if s.Retired {
		return 0
	}
	return s.OnHand - s.Reserved
}
