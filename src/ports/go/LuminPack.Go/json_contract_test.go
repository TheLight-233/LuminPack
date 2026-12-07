package luminpack

import (
	"bytes"
	"encoding/json"
	"errors"
	"os"
	"testing"
)

type publicEnvelope struct {
	Items []*publicMessage `json:"items"`
	Tail  int              `json:"tail"`
}

type publicMessage struct {
	Kind   string         `json:"kind"`
	Scores map[string]int `json:"scores"`
}

type envelopeModel struct {
	Scores []*int
	Tail   int
}

func TestJSONContractAdapter(t *testing.T) {
	fixture, err := os.ReadFile("../../../../tests/LuminPack.Tests.JsonAdapters/Fixtures/public-envelope.json")
	if err != nil {
		t.Fatal(err)
	}
	unknownCase := errors.New("unknown public case")
	fromContract := func(contract publicEnvelope) (envelopeModel, error) {
		model := envelopeModel{Scores: make([]*int, len(contract.Items)), Tail: contract.Tail}
		for index, item := range contract.Items {
			if item == nil {
				continue
			}
			if item.Kind != "score" {
				return envelopeModel{}, unknownCase
			}
			score := item.Scores["42"]
			model.Scores[index] = &score
		}
		return model, nil
	}
	toContract := func(model envelopeModel) (publicEnvelope, error) {
		items := make([]*publicMessage, len(model.Scores))
		for index, score := range model.Scores {
			if score != nil {
				items[index] = &publicMessage{Kind: "score", Scores: map[string]int{"42": *score}}
			}
		}
		return publicEnvelope{Items: items, Tail: model.Tail}, nil
	}

	model, err := UnmarshalJSONContract(fixture, fromContract)
	if err != nil || model.Tail != 9 || len(model.Scores) != 2 || model.Scores[0] == nil || *model.Scores[0] != 7 || model.Scores[1] != nil {
		t.Fatalf("public fixture decoded to %+v: %v", model, err)
	}
	encoded, err := MarshalJSONContract(model, toContract)
	if err != nil || !bytes.Equal(encoded, bytes.TrimSpace(fixture)) {
		t.Fatalf("public fixture encoded as %s: %v", encoded, err)
	}
	if _, err := UnmarshalJSONContract([]byte(`{"items":[{"kind":"unknown"}]}`), fromContract); !errors.Is(err, unknownCase) {
		t.Fatalf("unknown case returned %v", err)
	}
	var syntaxError *json.SyntaxError
	if _, err := UnmarshalJSONContract(append(encoded, []byte(" {}")...), fromContract); !errors.As(err, &syntaxError) {
		t.Fatalf("trailing document returned %v", err)
	}
}
