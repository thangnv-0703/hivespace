package domain

import (
	"errors"
	"fmt"
)

// MaxOnHand is the largest stock a seller may enter for a variant (BR-012-3).
const MaxOnHand = 999_999

// ErrInvalidStock is returned for a missing variant id or an on-hand quantity outside 0..MaxOnHand.
var ErrInvalidStock = errors.New("invalid stock")

// Stock is one variant's quantities (FR-INV-001). Reserved grows with FEAT-017's reservations.
type Stock struct {
	VariantID string
	OnHand    int64
	Reserved  int64
}

// NewStock is a variant's first stock: what the seller entered, nothing reserved yet (BR-012-10).
func NewStock(variantID string, onHand int64) (Stock, error) {
	if variantID == "" {
		return Stock{}, fmt.Errorf("%w: variant id is empty", ErrInvalidStock)
	}
	if onHand < 0 || onHand > MaxOnHand {
		return Stock{}, fmt.Errorf("%w: on hand %d is outside 0..%d", ErrInvalidStock, onHand, MaxOnHand)
	}
	return Stock{VariantID: variantID, OnHand: onHand}, nil
}

// Available is what can still be sold: on hand minus reserved, never stored (FR-INV-001).
func (s Stock) Available() int64 { return s.OnHand - s.Reserved }
