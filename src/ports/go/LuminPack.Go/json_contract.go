package luminpack

import "encoding/json"

// MarshalJSONContract projects a model onto a public DTO and writes it with encoding/json.
func MarshalJSONContract[Model, Contract any](model Model, toContract func(Model) (Contract, error)) ([]byte, error) {
	contract, err := toContract(model)
	if err != nil {
		return nil, err
	}
	return json.Marshal(contract)
}

// UnmarshalJSONContract reads a public DTO with encoding/json, then maps it to a model.
func UnmarshalJSONContract[Model, Contract any](data []byte, fromContract func(Contract) (Model, error)) (Model, error) {
	var contract Contract
	if err := json.Unmarshal(data, &contract); err != nil {
		var model Model
		return model, err
	}
	return fromContract(contract)
}
