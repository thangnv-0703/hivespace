package domain

import "time"

// StockChanged is the fact that a variant's sellable quantity was written (FEAT-018, FR-CAT-018).
type StockChanged struct {
	VariantID string
	Available int64
	Version   int64
	ChangedAt time.Time
}

// Changed is the fact for this stock as it is after a write.
func (s Stock) Changed(at time.Time) StockChanged {
	return StockChanged{VariantID: s.VariantID, Available: s.Available(), Version: s.Version, ChangedAt: at}
}
