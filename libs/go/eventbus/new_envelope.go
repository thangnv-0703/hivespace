package eventbus

import (
	"context"
	"encoding/json"
	"fmt"
	"time"

	"github.com/google/uuid"
	"go.opentelemetry.io/otel"
	"go.opentelemetry.io/otel/propagation"
)

// NewEnvelope wraps data as a new event with a UUID v7 id, carrying ctx's trace to the consumer (NFR-OBS-001).
func NewEnvelope(ctx context.Context, producer, eventType string, version int, correlationID string, data any) (Envelope, error) {
	id, err := uuid.NewV7()
	if err != nil {
		return Envelope{}, fmt.Errorf("event id: %w", err)
	}
	body, err := json.Marshal(data)
	if err != nil {
		return Envelope{}, fmt.Errorf("%s data: %w", eventType, err)
	}
	carrier := propagation.MapCarrier{}
	otel.GetTextMapPropagator().Inject(ctx, carrier)
	return Envelope{
		EventID:       id.String(),
		EventType:     eventType,
		EventVersion:  version,
		OccurredAt:    time.Now().UTC(),
		Producer:      producer,
		CorrelationID: correlationID,
		Traceparent:   carrier["traceparent"],
		Data:          body,
	}, nil
}
