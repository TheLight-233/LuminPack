package luminpack

import (
	"bytes"
	"encoding/json"
	"strings"
	"testing"
	"unicode/utf8"
)

func TestJSONSyntax(t *testing.T) {
	for _, input := range []string{
		`[]`, `{}`, `true`, `false`, `null`, `0`, `-0`, `0.01`, `1.1e+2`, `-1E-3`, `"a"`,
		`[null,true,false,1,"☺",{"a":"\uD83D\uDE00","b":"\u003f","c":"\b\t\f\r\n\/\\\""}]`,
		`[` + strings.Repeat(`"with non-ascii é中 🎁 and a \\ slash",`, 20) + `"end"]`,
		``, `[`, `{`, `{"a":}`, `{"a":1,}`, `[true,]`, `[1 2]`, `0 1`, `00`, `-01`, `+`, `-`,
		`1.`, `1e`, `1e+`, `1e--1`, `"`, `"\u12"`, `"\u12x4"`, `"\z"`,
	} {
		err := syntaxError([]byte(input))
		if (err == nil) != (skipError([]byte(input)) == nil) {
			t.Errorf("skip and read disagree for %q", input)
		}
		if (err == nil) != json.Valid([]byte(input)) {
			t.Errorf("unexpected parsing result for %q: %v", input, err)
		}
	}
	for _, invalid := range []string{`"\ud800"`, `"\udfff"`, "\"\xff\""} {
		if syntaxError([]byte(invalid)) == nil || skipError([]byte(invalid)) == nil {
			t.Errorf("accepted malformed text %q", invalid)
		}
	}
}

func skipError(data []byte) (err error) {
	defer recoverFormat(&err)
	r := jsonScanner{data: data}
	r.skip(32)
	r.end()
	return
}

func syntaxError(data []byte) (err error) {
	defer recoverFormat(&err)
	r := jsonScanner{data: data}
	r.value(32)
	r.space()
	if r.pos != len(r.data) {
		fail(r.pos, "trailing JSON")
	}
	return
}

func TestBoundedJSONTextWrites(t *testing.T) {
	quote := func(out []byte, text string) (data []byte, err error) {
		defer recoverFormat(&err)
		return appendJSONString(out, text), nil
	}
	check := func(text string) {
		// No room for the first quote forces the regular growing writer.
		want, wantErr := quote([]byte{'!'}, text)
		if (wantErr == nil) != utf8.ValidString(text) {
			t.Fatalf("unexpected UTF-8 result for %q: %v", text, wantErr)
		}
		var storage [96]byte
		for _, limit := range []int{len(text) + 3, len(storage) - 1} {
			storage[0], storage[limit] = '!', 0xfe
			got, err := quote(storage[:1:limit], text)
			if storage[0] != '!' || storage[limit] != 0xfe || (err != nil) != (wantErr != nil) ||
				(err == nil && !bytes.Equal(got, want)) {
				t.Fatalf("text %q, capacity %d: got %q (%v), want %q (%v)", text, limit, got, err, want, wantErr)
			}
		}
	}
	for n := 0; n <= 18; n++ {
		data := bytes.Repeat([]byte{' '}, n)
		check(string(data))
		for i := range data {
			for j := 0; j <= 255; j++ {
				data[i] = byte(j)
				check(string(data))
			}
			data[i] = ' '
		}
	}
	for _, text := range []string{"a一b", "é/six", "ab🙂xyz", "a\\b\"c\t\r\n", "ab\ne\u0000fg\\\u001f"} {
		check(text)
	}
}
