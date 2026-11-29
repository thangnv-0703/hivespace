package domain

import (
	"errors"
	"testing"
)

func TestNewStock(t *testing.T) {
	tests := []struct {
		name      string
		variantID string
		onHand    int64
		wantErr   bool
	}{
		{"AC-012-2.5 a variant created with 25", "v1", 25, false},
		{"AC-012-2.6 zero is allowed (sold out)", "v1", 0, false},
		{"the maximum is allowed", "v1", MaxOnHand, false},
		{"negative is refused", "v1", -1, true},
		{"over the maximum is refused", "v1", MaxOnHand + 1, true},
		{"a variant id is required", "", 5, true},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			s, err := NewStock(tt.variantID, tt.onHand)
			if tt.wantErr {
				if !errors.Is(err, ErrInvalidStock) {
					t.Fatalf("got %v, want ErrInvalidStock", err)
				}
				return
			}
			if err != nil {
				t.Fatal(err)
			}
			if s.OnHand != tt.onHand || s.Reserved != 0 {
				t.Fatalf("got on hand %d reserved %d, want %d and 0", s.OnHand, s.Reserved, tt.onHand)
			}
		})
	}
}

func TestAvailable(t *testing.T) {
	tests := []struct {
		name     string
		stock    Stock
		expected int64
	}{
		{"AC-012-2.5 new stock is all available", Stock{VariantID: "v", OnHand: 25}, 25},
		{"AC-012-2.6 zero on hand is zero available", Stock{VariantID: "v", OnHand: 0}, 0},
		{"reserved units are not available", Stock{VariantID: "v", OnHand: 25, Reserved: 5}, 20},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			if got := tt.stock.Available(); got != tt.expected {
				t.Fatalf("got %d, want %d", got, tt.expected)
			}
		})
	}
}
