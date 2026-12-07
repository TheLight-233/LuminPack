// Package gojson maps LuminPack application models through public DTOs using goccy/go-json.
package gojson

import json "github.com/goccy/go-json"

// MarshalJSONContract projects a model onto a public DTO and writes it with goccy/go-json.
func MarshalJSONContract[Model, Contract any](model Model, toContract func(Model) (Contract, error)) ([]byte, error) {
	contract, err := toContract(model)
	if err != nil {
		return nil, err
	}
	return json.MarshalOf(contract)
}

// UnmarshalJSONContract reads a public DTO with goccy/go-json, then maps it to a model.
func UnmarshalJSONContract[Model, Contract any](data []byte, fromContract func(Contract) (Model, error)) (Model, error) {
	var contract Contract
	if err := json.UnmarshalOf(data, &contract); err != nil {
		var model Model
		return model, err
	}
	return fromContract(contract)
}
