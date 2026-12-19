package luminpack

import (
	"encoding/json"
	"errors"
	"math"
	"reflect"
	"strconv"
	"testing"
)

const jsonDirectManifest = "{\"version\":1,\"root\":\"Root\",\"contracts\":[{\"id\":\"Root\",\"kind\":\"Record\",\"members\":[{\"name\":\"Count\",\"oldNames\":[\"Earlier\"],\"wire\":{\"kind\":\"scalar\",\"type\":\"int\"}},{\"name\":\"Values\",\"wire\":{\"kind\":\"sequence\",\"element\":{\"kind\":\"scalar\",\"type\":\"int\"}}},{\"name\":\"Scores\",\"wire\":{\"kind\":\"dictionary\",\"key\":{\"kind\":\"scalar\",\"type\":\"int\"},\"value\":{\"kind\":\"scalar\",\"type\":\"long\"}}},{\"name\":\"Choice\",\"wire\":{\"kind\":\"contract\",\"type\":\"IChoice\"}}]},{\"id\":\"IChoice\",\"kind\":\"Union\",\"cases\":[{\"id\":\"Node\",\"hash\":12}]},{\"id\":\"Node\",\"kind\":\"Record\",\"members\":[{\"name\":\"X\",\"wire\":{\"kind\":\"scalar\",\"type\":\"float\"}}]}]}"

func TestDirectJSONMatchesStagedReader(t *testing.T) {
	fast, err := LoadSchema([]byte(jsonDirectManifest))
	if err != nil {
		t.Fatal(err)
	}
	staged, err := LoadSchema([]byte(jsonDirectManifest))
	if err != nil {
		t.Fatal(err)
	}
	if !fast.get("").jsonDirect {
		t.Fatal("test model did not select the direct reader")
	}
	staged.get("").jsonDirect = false
	const ordered = "{\"Count\":-2147483648,\"Values\":[-2,0,2147483647],\"Scores\":{\"-9\":9223372036854775807},\"Choice\":{\"$type\":12,\"$value\":{\"X\":1.25}}}"
	inputs := []string{
		ordered,
		"{ \"Choice\" : {\"$value\" : {\"X\": 1.25}, \"$type\": 12}, \"Scores\": [[-9,9223372036854775807]], \"Values\": [-2, 0, 2147483647], \"Earl\\u0069er\" : -2147483648, \"Unknown\": [true]}",
		"{\"Count\":null,\"Values\":[],\"Scores\":null,\"Choice\":{\"$type\": 12,\"$value\":{\"X\":1.5},\"Extra\":1}}",
		"{\"Count\":-0,\"Count\":2,\"Choice\":{\"$type\":12,\"$type\":41,\"$value\":{\"X\":2.5}}}",
		"{}",
	}
	for _, encoding := range []JSONEncoding{UTF8, UTF16} {
		for _, text := range inputs {
			data := []byte(text)
			if encoding == UTF16 {
				data = appendUTF16Text(nil, text)
			}
			result, err := fast.DecodeJSONWithEncoding("", data, encoding)
			want, previous := staged.DecodeJSONWithEncoding("", data, encoding)
			if err != nil || previous != nil {
				t.Fatalf("decode of %s: direct error %v, staged error %v", text, err, previous)
			}
			if !reflect.DeepEqual(result, want) {
				t.Fatalf("direct and staged decode of %s differ", text)
			}
			if text == ordered {
				record := result.(Record)
				record["Values"] = []int32{-2, 0, 2147483647}
				output, err := fast.EncodeJSONWithEncoding("", record, encoding)
				if err != nil || !reflect.DeepEqual(output, data) {
					t.Fatalf("typed integer write changed canonical bytes: %v", err)
				}
			}
		}
	}
}

func TestDirectJSONRejectsInvalidHeadsAndNumbers(t *testing.T) {
	schema, err := LoadSchema([]byte(jsonDirectManifest))
	if err != nil {
		t.Fatal(err)
	}
	for _, malformed := range []string{
		`{"Scores":{"01":2}}`, `{"Scores":{"-0":2}}`, `{"Scores":{"2147483648":2}}`,
		"{\"Count\":01}", "{\"Count\":-2147483649}", "{\"Count\":1e2}", "{\"Count\":1.0}", "{\"Count\":2147483648}",
		"{\"Count\":", "{\"Count\":0,\"Values\":[1,]}", "{\"Count\":0 \"Values\":[1]}", "{\"Count\":0,\"Values\":[1],}",
		"{\"Choice\":{\"$type\":", "{\"Choice\":{\"$type\":12,\"$value\":{}}", "{\"Scores\":[[1,2,3]]}", "{}[]",
		"{\"Choice\":{\"$type\":12,\"$value\":{\"X\":\"NaN\"}}}", "{\"Choice\":{\"$type\":12,\"$value\":{\"X\":1E+999}}}",
	} {
		_, err := schema.DecodeJSONWithEncoding("", []byte(malformed), UTF8)
		var format *FormatError
		if !errors.As(err, &format) {
			t.Errorf("expected a format error for %s, got %v", malformed, err)
		}
	}

	var source schemaWire
	json.Unmarshal([]byte(jsonDirectManifest), &source)
	for _, c := range source.Contracts {
		if c.ID == source.Root {
			c.Profile.JSONDepth = 2
		}
	}
	data, err := json.Marshal(source)
	if err != nil {
		t.Fatal(err)
	}
	limited, err := LoadSchema(data)
	if err != nil {
		t.Fatal(err)
	}
	if _, err := limited.DecodeJSONWithEncoding("", []byte("{\"Scores\":[[1,2]]}"), UTF8); err == nil {
		t.Fatal("direct dictionary reader accepted a pair beyond the configured depth")
	}
}

func TestDirectJSONFloatIntegerTokens(t *testing.T) {
	for _, scalar := range []string{"float", "double"} {
		schema, err := LoadSchema([]byte(`{"version":1,"root":"number","rootWire":{"kind":"scalar","type":"` + scalar + `"},"contracts":[]}`))
		if err != nil {
			t.Fatal(err)
		}
		bits := 64
		if scalar == "float" {
			bits = 32
		}
		for _, token := range []string{"0", "-0", "16777217", "-2147483648", "2147483647", "2147483648", "0.125", "1e-2"} {
			got, err := schema.DecodeJSONWithEncoding("", []byte(token), UTF8)
			if err != nil {
				t.Fatal(err)
			}
			want, err := strconv.ParseFloat(token, bits)
			if err != nil {
				t.Fatal(err)
			}
			var actual float64
			if bits == 32 {
				actual = float64(got.(float32))
			} else {
				actual = got.(float64)
			}
			if math.Float64bits(actual) != math.Float64bits(want) {
				t.Errorf("%s token %q: got %v, want %v", scalar, token, actual, want)
			}
		}
	}
}

func TestNamedComponentsAndNestedRows(t *testing.T) {
	const integer = `{"kind":"scalar","type":"int"}`
	const pair = `{"kind":"pair","elements":[` + integer + `,{"kind":"string"}]}`
	const tuple = `{"kind":"tuple","elements":[` + integer + `,` + pair + `]}`
	const entries = `{"kind":"dictionary","key":{"kind":"scalar","type":"bool"},"value":` + integer + `}`
	const grid = `{"kind":"rectangular","rank":2,"element":` + integer + `}`
	for _, example := range []struct {
		wire, input, canonical string
		invalid                []string
	}{
		{tuple, `{"Item2":{"Value":null,"K\u0065y":2},"Extra":[1],"Item1":3}`,
			`{"Item1":3,"Item2":{"Key":2,"Value":null}}`,
			[]string{`null`, `{"Item1":3}`, `{"Item1":3,"Item2":{"Key":2}}`}},
		{entries, `[{"Value":7,"Extra":[1],"K\u0065y":true}]`, `[{"Key":true,"Value":7}]`,
			[]string{`[{"Key":true}]`, `[{"Value":7}]`}},
		{grid, `[[1,2],[3,4]]`, `[[1,2],[3,4]]`, []string{`[[1],[2,3]]`, `[[1],null]`, `[[],[1]]`,
			`{"Lengths":[2,1],"LowerBounds":[2147483647,0],"Values":[1,2]}`}},
		{grid, `[[],[]]`, `[[],[]]`, nil},
		{grid, `{"Lengths":[0,2],"LowerBounds":[0,0],"Values":[]}`,
			`{"Lengths":[0,2],"LowerBounds":[0,0],"Values":[]}`, nil},
	} {
		schema, err := LoadSchema([]byte(`{"version":1,"root":"value","rootWire":` + example.wire + `,"contracts":[]}`))
		if err != nil {
			t.Fatal(err)
		}
		for _, encoding := range []JSONEncoding{UTF8, UTF16} {
			encode := func(text string) []byte {
				if encoding == UTF16 {
					return appendUTF16Text(nil, text)
				}
				return []byte(text)
			}
			value, err := schema.DecodeJSONWithEncoding("", encode(example.input), encoding)
			if err != nil {
				t.Fatalf("read %s: %v", example.input, err)
			}
			output, err := schema.EncodeJSONWithEncoding("", value, encoding)
			if err != nil || !reflect.DeepEqual(output, encode(example.canonical)) {
				t.Fatalf("write %s: %q, %v", example.canonical, output, err)
			}
			for _, invalid := range example.invalid {
				if _, err := schema.DecodeJSONWithEncoding("", encode(invalid), encoding); err == nil {
					t.Errorf("accepted %s", invalid)
				}
			}
		}
	}
}
