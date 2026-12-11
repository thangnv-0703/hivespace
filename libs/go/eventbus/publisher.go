package eventbus

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"

	"github.com/Azure/azure-sdk-for-go/sdk/messaging/azservicebus"
)

// Publisher sends envelopes to one topic, in the wire format every producer shares (ADR-0002).
type Publisher struct {
	client *azservicebus.Client
	sender *azservicebus.Sender
}

// NewPublisher opens a sender for the topic.
func NewPublisher(connectionString, topic string) (*Publisher, error) {
	client, err := azservicebus.NewClientFromConnectionString(connectionString, nil)
	if err != nil {
		return nil, fmt.Errorf("service bus client: %w", err)
	}
	sender, err := client.NewSender(topic, nil)
	if err != nil {
		_ = client.Close(context.Background())
		return nil, fmt.Errorf("service bus sender: %w", err)
	}
	return &Publisher{client: client, sender: sender}, nil
}

// Close releases the sender and its connection.
func (p *Publisher) Close(ctx context.Context) error {
	return errors.Join(p.sender.Close(ctx), p.client.Close(ctx))
}

// Publish sends the envelopes in order, in as few broker calls as the batch size limit allows. An error may leave some
// of them sent; the caller sends all again and consumers drop the repeats (NFR-REL-005).
func (p *Publisher) Publish(ctx context.Context, events []Envelope) error {
	batch, err := p.sender.NewMessageBatch(ctx, nil)
	if err != nil {
		return err
	}
	for _, e := range events {
		m, err := message(e)
		if err != nil {
			return err
		}
		err = batch.AddMessage(m, nil)
		if errors.Is(err, azservicebus.ErrMessageTooLarge) && batch.NumMessages() > 0 {
			if err := p.sender.SendMessageBatch(ctx, batch, nil); err != nil {
				return err
			}
			if batch, err = p.sender.NewMessageBatch(ctx, nil); err != nil {
				return err
			}
			err = batch.AddMessage(m, nil)
		}
		if err != nil {
			return fmt.Errorf("event %s: %w", e.EventID, err)
		}
	}
	if batch.NumMessages() == 0 {
		return nil
	}
	return p.sender.SendMessageBatch(ctx, batch, nil)
}

// message is the envelope as the .NET outbox sends it: JSON body, the type as Subject and property, the trace.
func message(e Envelope) (*azservicebus.Message, error) {
	body, err := json.Marshal(e)
	if err != nil {
		return nil, fmt.Errorf("event %s: %w", e.EventID, err)
	}
	contentType := "application/json"
	m := &azservicebus.Message{
		Body:                  body,
		MessageID:             &e.EventID,
		ContentType:           &contentType,
		CorrelationID:         &e.CorrelationID,
		Subject:               &e.EventType,
		ApplicationProperties: map[string]any{"eventType": e.EventType},
	}
	if e.Traceparent != "" {
		m.ApplicationProperties["traceparent"] = e.Traceparent
	}
	return m, nil
}
