// Package domain holds Inventory's pure rules. It imports nothing from internal/ and no driver (depguard).

package domain

// VariantAvailability is the available quantity for one variant (FR-INV-001).
type VariantAvailability struct {
	VariantID string
	Available int64
}
