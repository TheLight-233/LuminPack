package luminpack

import (
	"encoding/binary"
	"fmt"
	"math"
	"strconv"
	"strings"
	"testing"
)

func TestGeneratedIntegerField(t *testing.T) {
	for width := 4; width <= 16; width++ {
		head := ",\"" + strings.Repeat("k", width-4) + "\":"
		var words [16]byte
		copy(words[:], head)
		lo := binary.LittleEndian.Uint64(words[:8])
		hi := binary.LittleEndian.Uint64(words[8:])
		for _, value := range []int64{math.MinInt64, math.MinInt32, -1, 0, 1, 255, 9999, 10000, 99999999,
			100000000, math.MaxInt32, math.MaxUint32, math.MaxUint32 + 1, math.MaxInt64} {
			want := " " + head + strconv.FormatInt(value, 10) + "}"
			for _, capacity := range []int{1, width + 1, 16, 32} {
				w := DocumentJSONWriter{jsonWriter{data: make([]byte, 0, capacity)}}
				w.Raw(" ")
				w.IntegerField(lo, hi, width, value)
				w.Raw("}")
				if string(w.data) != want {
					t.Fatalf("capacity %d, value %d: got %q, want %q", capacity, value, w.data, want)
				}
			}
		}
	}
	for _, width := range []int{math.MinInt, -1, 0, 3, 17, math.MaxInt} {
		if _, err := WriteJSONDocument(width, 1, func(w *DocumentJSONWriter, n, _ int) {
			w.IntegerField(0, 0, n, 0)
		}); err == nil {
			t.Fatalf("accepted a property width of %d", width)
		}
	}
}

func TestGeneratedIntegerEntry(t *testing.T) {
	numbers := []int64{math.MinInt64, math.MinInt32, -1, 0, 9, 10, 99, 100, 999, 1000, 9999, 10000,
		math.MaxInt32, math.MaxUint32, math.MaxUint32 + 1, math.MaxInt64}
	for _, key := range numbers {
		for _, value := range numbers {
			want := "{\"" + strconv.FormatInt(key, 10) + "\":" + strconv.FormatInt(value, 10) + "}"
			for _, capacity := range []int{1, 11, 12, 64} {
				var guard [65]byte
				guard[capacity] = 0xfe
				w := DocumentJSONWriter{jsonWriter{data: guard[:0:capacity]}}
				w.Raw("{")
				w.IntegerEntry(key, value)
				w.Raw("}")
				if string(w.data) != want || guard[capacity] != 0xfe {
					t.Fatalf("capacity %d: got %q, want %q with untouched guard", capacity, w.data, want)
				}
			}
		}
	}
}

func TestGeneratedFloatField(t *testing.T) {
	for _, head := range []string{"{\"\":", ",\"x\":", "{\"ab\":", ",\"xyz\":", "{\"abcd\":"} {
		var word [8]byte
		copy(word[:], head)
		write := func(w *DocumentJSONWriter, v float32, _ int) {
			w.Raw(" ")
			w.FloatField(binary.LittleEndian.Uint64(word[:]), len(head), v)
			w.Raw("}")
		}
		for _, value := range []float32{0, math.Float32frombits(1 << 31), 9, 10, 9999, 10000,
			-4, 1.25, 0.01, math.SmallestNonzeroFloat32, math.MaxFloat32} {
			got, err := WriteJSONDocument(value, 1, write)
			want := appendJSONFloat32([]byte(" "+head), math.Float32bits(value))
			if err != nil || string(got) != string(append(want, '}')) {
				t.Fatalf("head %q, value %v: got %q (%v)", head, value, got, err)
			}
		}
		for _, value := range []float32{float32(math.Inf(-1)), float32(math.Inf(1)), float32(math.NaN())} {
			if _, err := WriteJSONDocument(value, 1, write); err == nil {
				t.Fatal("accepted a non-finite Single")
			}
		}
	}
	for _, width := range []int{-1, 0, 3, 9, math.MaxInt} {
		if _, err := WriteJSONDocument(width, 1, func(w *DocumentJSONWriter, n, _ int) {
			w.FloatField(0, n, 0)
		}); err == nil {
			t.Fatalf("accepted a property width of %d", width)
		}
	}
}

func TestGeneratedDocumentFloat(t *testing.T) {
	limits := GeneratedLimits{Input: 1024, JSONDepth: 32}
	read := func(r *DocumentJSONReader, _ int) float32 { return r.Float() }
	compare := func(token string) {
		t.Helper()
		got, err := ReadJSONDocument([]byte(token), limits, read)
		want, referenceError := strconv.ParseFloat(token, 32)
		if err != nil || referenceError != nil || math.Float32bits(got) != math.Float32bits(float32(want)) {
			t.Fatalf("%q: %v (%v), reference %v (%v)", token, got, err, want, referenceError)
		}
	}
	for _, token := range []string{"-0", "-0.00", "1e-45", "12.3000000001", "12345678.1", "16777217", "0.9999999", "1.17549435e-38", "3.4028234E38"} {
		compare(token)
	}
	for n := 0; n < 10000; n++ {
		compare(fmt.Sprintf("-%d.%03d", n, n%1000))
	}
	for _, token := range []string{"", ".", "-.5", "1.", "01", "1e", "3.5e38", "--1", "1..2", "[1]"} {
		if _, err := ReadJSONDocument([]byte(token), limits, read); err == nil {
			t.Fatalf("accepted %q", token)
		}
	}
}

func TestGeneratedDocumentOwnershipAndLimits(t *testing.T) {
	input := []byte{2, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0}
	read := func(r *DocumentReader, _ int) []int32 { return ReadDocumentScalars[int32](r) }
	write := func(w *DocumentWriter, v []int32, _ int) { WriteDocumentScalars(w, v) }
	limits := GeneratedLimits{Input: 100, Collection: 2, Complete: true}
	v, err := ReadDocument(input, limits, read)
	if err != nil {
		t.Fatal(err)
	}
	input[4] = 42
	if v[0] != 1 {
		t.Fatal("decoded values alias input")
	}
	first, err := WriteDocument(v, 1, write)
	if err != nil {
		t.Fatal(err)
	}
	v[0] = 99
	if _, err := WriteDocument(v, 1, write); err != nil || first[4] != 1 {
		t.Fatal("encoded data reused", err)
	}
	for _, b := range [][]byte{input[:11], append(input, 0), {3, 0, 0, 0}, {254, 255, 255, 255}} {
		if _, err := ReadDocument(b, limits, read); err == nil {
			t.Fatal("invalid collection accepted", b)
		}
	}
	readText := func(r *DocumentJSONReader, _ int) Text { return r.Text() }
	limits.String = 1
	if _, err := ReadJSONDocument([]byte("\"🦊\""), limits, readText); err == nil {
		t.Fatal("UTF-16 quota ignored")
	}
	limits.String = 2
	if v, err := ReadJSONDocument([]byte("\"🦊\""), limits, readText); err != nil || v.Value != "🦊" {
		t.Fatal(v, err)
	}
}

func TestDocumentIntegerKeys(t *testing.T) {
	check := func(w *DocumentWriter, keys []int64, _ int) {
		var seen DocumentIntegerKeys[int64]
		for _, key := range keys {
			seen.Check(key, len(keys))
		}
	}
	keys := []int64{-1, math.MinInt64, 0, 63, 64, 127, 128, 191, 192, 255, 256, math.MaxInt64, 1<<32 + 1, 1}
	if _, err := WriteDocument(keys, 0, check); err != nil {
		t.Fatal(err)
	}
	for _, dup := range keys {
		if _, err := WriteDocument(append(keys, dup), 0, check); err == nil {
			t.Fatalf("accepted duplicate key %d", dup)
		}
	}
	var small DocumentIntegerKeys[byte]
	for i := range 256 {
		small.Check(byte(i), 256)
	}
	if small.other != nil {
		t.Fatal("byte dictionary allocated a map")
	}
}

func TestGeneratedJSONIntegers(t *testing.T) {
	limits := GeneratedLimits{Input: 128, JSONDepth: 4}
	for _, tc := range []struct {
		read    func(*DocumentJSONReader, int) int64
		valid   map[string]int64
		invalid []string
	}{
		{func(r *DocumentJSONReader, _ int) int64 { return int64(r.Int()) },
			map[string]int64{"-0": 0, "12345678 ": 12345678, "-2147483648": math.MinInt32, "2147483647": math.MaxInt32},
			[]string{"2147483648", "-2147483649", "1e1", "+1"}},
		{func(r *DocumentJSONReader, _ int) int64 { return r.Long() },
			map[string]int64{"-123456789012345678": -123456789012345678, "-9223372036854775808": math.MinInt64, " 9223372036854775807": math.MaxInt64},
			[]string{"-9223372036854775809", "9223372036854775808", "1.0"}},
		{func(r *DocumentJSONReader, _ int) int64 { return int64(r.Tag()) },
			map[string]int64{"4294967295": math.MaxUint32, "\t42": 42},
			[]string{"4294967296", "-0", "-1"}},
		{func(r *DocumentJSONReader, _ int) int64 { return r.IntegerKey(8) },
			map[string]int64{"\"255\"": 255, "\"\\u0031\"": 1}, []string{"\"256\"", "\"-1\""}},
		{func(r *DocumentJSONReader, _ int) int64 { return r.IntegerKey(32) },
			map[string]int64{"\"2147483647\"": math.MaxInt32, "\"-2147483648\"": math.MinInt32},
			[]string{"\"2147483648\"", "\"-2147483649\""}},
		{func(r *DocumentJSONReader, _ int) int64 { return r.IntegerKey(64) },
			map[string]int64{"\"9223372036854775807\"": math.MaxInt64, "\"-9223372036854775808\"": math.MinInt64, "\"123456789012345678\"": 123456789012345678},
			[]string{"\"9223372036854775808\"", "\"-0\"", "\"01\"", "\"+1\"", "\"1.0\""}},
	} {
		for text, want := range tc.valid {
			got, err := ReadJSONDocument([]byte(text), limits, tc.read)
			if err != nil || got != want {
				t.Fatalf("%q: got %d (%v), want %d", text, got, err, want)
			}
		}
		for _, text := range append(tc.invalid, "", "-", "01", "12345678.", "123456789e", "12345678x") {
			if _, err := ReadJSONDocument([]byte(text), limits, tc.read); err == nil {
				t.Fatalf("accepted %q", text)
			}
		}
	}
	// Every lane of a packed group must reject every non-digit without
	// consuming a separator, an escape or an out-of-range UTF-8 byte.
	for pos := range 8 {
		data := []byte("12345678")
		for ch := range 256 {
			data[pos] = byte(ch)
			want := 0
			for want < len(data) && data[want]-'0' <= 9 && (want == 0 || data[0] != '0') {
				want++
			}
			value, end := decimalMagnitude(data, 0)
			ref, _ := strconv.ParseUint(string(data[:want]), 10, 64)
			if end != want || value != ref {
				t.Fatalf("%q: got %d at %d, want %d at %d", data, value, end, ref, want)
			}
		}
	}
}

func TestGeneratedTextProfiles(t *testing.T) {
	limits := GeneratedLimits{Input: 128, String: 16, Complete: true}
	for profile := range 6 {
		read := func(r *DocumentReader, _ int) Text { return r.Text(profile) }
		write := func(w *DocumentWriter, v Text, _ int) { w.Text(v, profile) }
		for _, s := range []string{"", "ABC", "café", "水🦊"} {
			want := Text{Present: true, Value: s}
			data, err := WriteDocument(want, 0, write)
			if err != nil {
				t.Fatal(err)
			}
			for i := range data {
				if _, err := ReadDocument(data[:i], limits, read); err == nil {
					t.Fatalf("profile %d accepted %q truncated at %d", profile, s, i)
				}
			}
			got, err := ReadDocument(data, limits, read)
			clear(data)
			if err != nil || got != want {
				t.Fatalf("profile %d: got %v (%v), want %v", profile, got, err, want)
			}
		}
		if profile == 1 || profile == 3 {
			continue // Null and empty share the terminator in token profiles.
		}
		data, err := WriteDocument(Text{}, 0, write)
		if err != nil {
			t.Fatal(err)
		}
		if got, err := ReadDocument(data, limits, read); err != nil || got.Present {
			t.Fatalf("profile %d lost null: %v (%v)", profile, got, err)
		}
	}
	raw := UTF16String{0xd800, 'a'}
	if (Text{Present: true, Units: &raw}).Identity() == "\ufffda" {
		t.Fatal("unpaired surrogate collided with replacement text")
	}
}

func TestGeneratedBlockAndHintBounds(t *testing.T) {
	limits := GeneratedLimits{Input: 128, Collection: 2, Complete: true}
	read := func(r *DocumentReader, _ int) [12]byte {
		var dst [12]byte
		r.CopyFixed(dst[:])
		return dst
	}
	src := [12]byte{1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12}
	data, err := WriteDocument(src[:], 1, func(w *DocumentWriter, v []byte, _ int) { w.AppendFixed(v) })
	if err != nil {
		t.Fatal(err)
	}
	src[0] = 42
	if _, err := ReadDocument(data[:11], limits, read); err == nil {
		t.Fatal("truncated block accepted")
	}
	got, err := ReadDocument(data, limits, read)
	clear(data)
	if err != nil || got[0] != 1 || got[11] != 12 {
		t.Fatalf("block ownership: %v (%v)", got, err)
	}

	r := DocumentJSONReader{jsonScanner{data: []byte("1,2,3,4]")}, limits}
	if n := r.CollectionHint(']', false); n != 2 || r.pos != 0 {
		t.Fatalf("hint %d at position %d", n, r.pos)
	}
	r.data = []byte("{\"ignored\":\"]},\"},{}]")
	if n := r.CollectionHint(']', true); n != 0 || r.pos != 0 {
		t.Fatalf("unexpected estimate %d at position %d", n, r.pos)
	}
}
