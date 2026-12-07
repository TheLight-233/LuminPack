package gojson

import (
	"encoding/json"
	"errors"
	"os"
	"reflect"
	"testing"
)

type publicMessage struct {
	Kind   string         `json:"kind"`
	Scores map[string]int `json:"scores"`
}

type publicEnvelope struct {
	Items []*publicMessage `json:"items"`
	Tail  int              `json:"tail"`
}

type envelope struct {
	scores []*int
	tail   int
}

var unknownCase = errors.New("unknown public case")

func toContract(model envelope) (publicEnvelope, error) {
	contract := publicEnvelope{Items: make([]*publicMessage, len(model.scores)), Tail: model.tail}
	for i, score := range model.scores {
		if score != nil {
			contract.Items[i] = &publicMessage{Kind: "score", Scores: map[string]int{"42": *score}}
		}
	}
	return contract, nil
}

func fromContract(contract publicEnvelope) (envelope, error) {
	model := envelope{scores: make([]*int, len(contract.Items)), tail: contract.Tail}
	for i, item := range contract.Items {
		if item == nil {
			continue
		}
		if item.Kind != "score" {
			return envelope{}, unknownCase
		}
		score := item.Scores["42"]
		model.scores[i] = &score
	}
	return model, nil
}

func TestJSONContract(t *testing.T) {
	fixture, err := os.ReadFile("../../../../../../tests/LuminPack.Tests.JsonAdapters/Fixtures/public-envelope.json")
	if err != nil {
		t.Fatal(err)
	}
	score := 7
	expected := envelope{scores: []*int{&score, nil}, tail: 9}
	model, err := UnmarshalJSONContract(fixture, fromContract)
	if err != nil || !reflect.DeepEqual(model, expected) {
		t.Fatalf("decoded %+v: %v", model, err)
	}
	encoded, err := MarshalJSONContract(model, toContract)
	if err != nil {
		t.Fatal(err)
	}
	var standard, expectedContract publicEnvelope
	if err := json.Unmarshal(fixture, &expectedContract); err != nil {
		t.Fatal(err)
	}
	if err := json.Unmarshal(encoded, &standard); err != nil || !reflect.DeepEqual(standard, expectedContract) {
		t.Fatalf("encoding/json decoded %s as %+v: %v", encoded, standard, err)
	}
	standardJSON, err := json.Marshal(standard)
	if err != nil {
		t.Fatal(err)
	}
	if decoded, err := UnmarshalJSONContract(standardJSON, fromContract); err != nil || !reflect.DeepEqual(decoded, expected) {
		t.Fatalf("goccy/go-json decoded %s as %+v: %v", standardJSON, decoded, err)
	}
	if _, err := UnmarshalJSONContract([]byte(`{"items":[{"kind":"unknown"}]}`), fromContract); !errors.Is(err, unknownCase) {
		t.Fatalf("unknown case returned %v", err)
	}
}

func TestJSONContractNullAndMalformedInput(t *testing.T) {
	identity := func(value *int) (*int, error) { return value, nil }
	if value, err := UnmarshalJSONContract([]byte("null"), identity); err != nil || value != nil {
		t.Fatalf("null decoded to %v: %v", value, err)
	}
	if text, err := MarshalJSONContract(nil, identity); err != nil || string(text) != "null" {
		t.Fatalf("null encoded as %s: %v", text, err)
	}
	for _, document := range []string{"", "{", "null {}", "null\x00{}"} {
		if _, err := UnmarshalJSONContract([]byte(document), identity); err == nil {
			t.Fatalf("accepted invalid document %q", document)
		}
	}
}
