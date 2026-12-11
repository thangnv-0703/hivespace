package eventbus

import (
	"context"
	"testing"
)

// TAC-018-2: the wire format consumers of both stacks read.
func TestMessageCarriesTheTypeAsSubjectAndProperty(t *testing.T) {
	e, err := NewEnvelope(context.Background(), "inventory", "StockChanged", 1, "v1", map[string]int{"available": 1})
	if err != nil {
		t.Fatal(err)
	}
	e.Traceparent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01"

	m, err := message(e)
	if err != nil {
		t.Fatal(err)
	}

	if *m.Subject != "StockChanged" || m.ApplicationProperties["eventType"] != "StockChanged" {
		t.Fatalf("subject %q, properties %v", *m.Subject, m.ApplicationProperties)
	}
	if *m.ContentType != "application/json" || *m.MessageID != e.EventID || *m.CorrelationID != "v1" {
		t.Fatalf("content type %q, id %q, correlation %q", *m.ContentType, *m.MessageID, *m.CorrelationID)
	}
	if m.ApplicationProperties["traceparent"] != e.Traceparent {
		t.Fatalf("properties %v", m.ApplicationProperties)
	}
	decoded, err := Decode(m.Body)
	if err != nil || decoded.EventID != e.EventID || string(decoded.Data) != `{"available":1}` {
		t.Fatalf("body %s: %v", m.Body, err)
	}
}
