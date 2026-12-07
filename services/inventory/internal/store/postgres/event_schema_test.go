package postgres

import (
	"bytes"
	"encoding/json"
	"fmt"
	"os"
	"testing"
	"time"

	"github.com/google/uuid"
)

// The event contracts are flat objects, so a test checks them itself. Reading a schema refuses any keyword, type or
// format not handled here: a contract that grows one fails the test until the check covers it.

type eventSchema struct {
	Dialect              string                   `json:"$schema"`
	ID                   string                   `json:"$id"`
	Title                string                   `json:"title"`
	Type                 string                   `json:"type"`
	Required             []string                 `json:"required"`
	Properties           map[string]fieldContract `json:"properties"`
	AdditionalProperties *bool                    `json:"additionalProperties"`
}

type fieldContract struct {
	Type        string `json:"type"`
	Format      string `json:"format"`
	Minimum     *int64 `json:"minimum"`
	Description string `json:"description"`
}

// checkSchema reports the first way body breaks contracts/events/<name>.
func checkSchema(name string, body []byte) error {
	raw, err := os.ReadFile("../../../../../contracts/events/" + name)
	if err != nil {
		return err
	}
	var schema eventSchema
	strict := json.NewDecoder(bytes.NewReader(raw))
	strict.DisallowUnknownFields()
	if err := strict.Decode(&schema); err != nil {
		return fmt.Errorf("unsupported schema %s: %w", name, err)
	}
	if schema.Type != "object" {
		return fmt.Errorf("unsupported schema type %q", schema.Type)
	}

	var value map[string]any
	numbers := json.NewDecoder(bytes.NewReader(body))
	numbers.UseNumber()
	if err := numbers.Decode(&value); err != nil {
		return err
	}
	for _, field := range schema.Required {
		if _, ok := value[field]; !ok {
			return fmt.Errorf("%s is missing", field)
		}
	}
	for field, got := range value {
		contract, known := schema.Properties[field]
		if !known {
			if schema.AdditionalProperties != nil && !*schema.AdditionalProperties {
				return fmt.Errorf("%s is not in the contract", field)
			}
			continue
		}
		if err := contract.check(got); err != nil {
			return fmt.Errorf("%s: %w", field, err)
		}
	}
	return nil
}

func (c fieldContract) check(value any) error {
	switch c.Type {
	case "object":
		if _, ok := value.(map[string]any); ok {
			return nil
		}
	case "integer":
		number, ok := value.(json.Number)
		if !ok {
			break
		}
		n, err := number.Int64()
		if err != nil {
			return err
		}
		if c.Minimum != nil && n < *c.Minimum {
			return fmt.Errorf("%d is below %d", n, *c.Minimum)
		}
		return nil
	case "string":
		text, ok := value.(string)
		if !ok {
			break
		}
		switch c.Format {
		case "":
			return nil
		case "uuid":
			return uuid.Validate(text)
		case "date-time":
			_, err := time.Parse(time.RFC3339Nano, text)
			return err
		}
		return fmt.Errorf("unsupported format %q", c.Format)
	default:
		return fmt.Errorf("unsupported type %q", c.Type)
	}
	return fmt.Errorf("%v is not of type %s", value, c.Type)
}

func TestTac0182TheSchemaCheckRefusesBrokenEvents(t *testing.T) {
	const schema = "StockChanged/v1.schema.json"
	valid := `{"variantId":"0190a000-0000-7000-8000-000000000001","available":0,"version":1,"changedAt":"2026-12-07T10:00:00Z"}`
	if err := checkSchema(schema, []byte(valid)); err != nil {
		t.Fatalf("a valid event was refused: %v", err)
	}
	for name, change := range map[string]func(map[string]any){
		"a missing field":     func(e map[string]any) { delete(e, "version") },
		"an extra field":      func(e map[string]any) { e["onHand"] = 1 },
		"below the minimum":   func(e map[string]any) { e["available"] = -1 },
		"a fraction":          func(e map[string]any) { e["available"] = 1.5 },
		"the wrong type":      func(e map[string]any) { e["version"] = "1" },
		"not a UUID":          func(e map[string]any) { e["variantId"] = "v1" },
		"not a date and time": func(e map[string]any) { e["changedAt"] = "yesterday" },
	} {
		var event map[string]any
		if err := json.Unmarshal([]byte(valid), &event); err != nil {
			t.Fatal(err)
		}
		change(event)
		body, err := json.Marshal(event)
		if err != nil {
			t.Fatal(err)
		}
		if checkSchema(schema, body) == nil {
			t.Errorf("%s was accepted: %s", name, body)
		}
	}
}
