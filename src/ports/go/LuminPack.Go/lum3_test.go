package luminpack

import (
	"bytes"
	"encoding/hex"
	"testing"
)

func TestCompressionFrames(t *testing.T) {
	split, err := hex.DecodeString("4c554d33400000000127413132333435f1010003000000")
	if err != nil {
		t.Fatal(err)
	}
	raw := append(bytes.Repeat([]byte{'A'}, 59), "12345"...)
	legacy, err := compressLum2(raw)
	if err != nil {
		t.Fatal(err)
	}
	for _, frame := range [][]byte{split, legacy} {
		if out, err := decompressFrame(frame, len(raw)); err != nil || !bytes.Equal(out, raw) {
			t.Fatal("invalid frame round trip", err)
		}
	}
	split[17] = 2
	if _, err := decompressFrame(split, 64); err == nil {
		t.Fatal("accepted invalid LUM3 history")
	}
	block := make([]byte, 131113)
	for i := range block {
		block[i] = byte(i*17 + (i >> 7))
	}
	frame, err := compressLum3(block)
	if err != nil || frame[8] != 6 {
		t.Fatal("expected Turbo blocks", err)
	}
	if out, err := decompressFrame(frame, len(block)); err != nil || !bytes.Equal(out, block) {
		t.Fatal("invalid block round trip", err)
	}
}
