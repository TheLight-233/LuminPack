# Compression

[Chinese](compression.cn.md)

`LuminPack.Utility.LuminCompressor` compresses byte spans. `[LuminPackCompress]` uses the same codec for unmanaged array members. Compression is independent of the binary and JSON serializers. Writers default to LUM3 Turbo. Readers identify LUM2 and LUM3 automatically.

```csharp
byte[] compressed = LuminCompressor.Compress(input);
byte[] restored = LuminCompressor.Decompress(compressed);

byte[] storage = new byte[LuminCompressor.GetMaxCompressedSize(input.Length)];
int written = LuminCompressor.Compress(input, storage);
int originalLength = LuminCompressor.GetDecompressedSize(storage.AsSpan(0, written));
byte[] output = new byte[originalLength];
LuminCompressor.Decompress(storage.AsSpan(0, written), output);
```

The span overloads use caller-owned, non-overlapping input and output. Compression requires the full advertised maximum capacity, even when the result is smaller. Decompression requires the declared output capacity and returns the exact number of bytes written. The `LuminBufferWriter` overloads support using the same writer for input and output by staging the result before replacing its contents.

LUM3 requires `length + 9` bytes of destination capacity, including a nine-byte header for empty input. The maximum input length is 2,147,483,638 bytes. To select a standalone writer, pass the same profile for sizing and compression.

```csharp
var profile = LuminCompression.Lum2;
byte[] buffer = new byte[LuminCompressor.GetMaxCompressedSize(input.Length, profile)];
int count = LuminCompressor.Compress(input, buffer, profile);
byte[] decoded = LuminCompressor.Decompress(buffer.AsSpan(0, count));
```

`Turbo` uses seven-byte hashing and packed length planes for large inputs. `Fast` skips block entropy coding. `Balanced` also prefix-codes profitable command planes. `Compact` probes more positions and lowers the savings threshold. These four profiles share one LUM3 decoder. `Lum2` selects a separate LUM2 writer with an eight-byte empty frame, a nonempty bound of `8 + length + (length >> 7) + 16` and an input limit of 2,130,836,464 bytes.

C++ exposes the same frames through `<luminpack/compression.h>` and `luminpack::compression`. Use `max_compressed_size(input.size())` to allocate a destination, then use the byte count returned by `compress(input, destination)` to select the written frame. `decompressed_size(frame)` gives the destination size for `decompress(frame, destination)`. Both operations use non-overlapping caller-owned spans. A malformed frame can leave a decoded prefix in the destination. Pair `max_compressed_size_lum2` with `compress_lum2` for explicit LUM2 output.

## LUM3 frame format

Fixed-width integers are little-endian. The header contains ASCII `LUM3`, a nonnegative original byte count (Int32) and a one-byte mode. Mode 0 stores exactly the original bytes. Every other body must be nonempty and shorter than the original. Mode 1 requires at least 32 original bytes. The other compressed modes require at least 64.

| Mode | Body |
| --- | --- |
| 1, 11 | Literals and extensions, reversed commands and an Int32 command byte count. Mode 1 uses three-byte commands. Mode 11 uses two-byte commands for inputs of 4,096 through 65,535 bytes. |
| 2 | A repeating period of at most 512 bytes and at most half the original length. |
| 3, 7 | A 32-bit initial value and wrapping increment. Mode 7 restores a four-byte element count first. |
| 4, 8 | A bit width from 1 through 30, a four-byte base and packed column deltas. Full packets have 32 rows of 16 lanes. Remaining rows use four lanes with a raw tail shorter than 16 bytes. Mode 8 restores the count first. |
| 5 | Row stride and shared prefix length as UInt16 values, then the shared prefix and each row suffix. |
| 6 | Independent blocks of up to 1 MiB. The header contains the data and command byte counts. The high data bit selects even and odd byte differences. The four command planes store low and high distance bytes, literal lengths and match lengths. |
| 9 | Repeated text template, decimal or boolean field values and a raw suffix. |

Mode 10 and values above 11 are reserved and rejected. Commands run backwards while extensions and literals run forwards. A length extension below 255 takes one byte. Larger extensions use `FF` followed by the complete four-byte extension. At least five literal bytes must follow the last match. Each block stream starts with a signed Int32. Zero selects raw bytes, a positive value gives the prefix-coded byte count and a negative value gives the negated packed length plane size. Prefix codes use up to 11 bits and 13 independent lanes. The decoder validates the tree, lane sizes, padding and exact decoded length.

## LUM2 frame format

All multibyte fixed integers are little-endian. A frame starts with ASCII `LUM2` and a nonnegative `Int32` original length. Empty input consists of this eight-byte header alone.

Each nonempty frame contains sequences:

| Field | Encoding |
| --- | --- |
| Token | High nibble: literal length, saturated at 15. Low nibble: match length minus 4, saturated at 15. |
| Literal extension | Present when the high nibble is 15; added to 15. |
| Literals | Exactly the decoded literal length in bytes. |
| Match distance | Nonzero `UInt16`, at most the number of output bytes already produced. |
| Match extension | Present when the low nibble is 15; added to 19. |

An extension below 255 occupies one byte. Otherwise, the byte `FF` is followed by the extension minus 255 as a canonical unsigned base-128 integer: seven payload bits per byte, least significant group first, with bit 7 indicating another byte. A saturated nibble always has an extension, including zero. Values must fit in a nonnegative `Int32`; redundant final zero groups, unterminated values and overflow are rejected. For example, extensions 128, 254, 255 and 383 are `80`, `FE`, `FF 00` and `FF 80 01`.

The final sequence has a zero match nibble and contains only literals and their optional extension. No match distance follows it. The decoder requires the final sequence and an exact match between produced bytes and the declared length.

## LUM2 Matching and execution

The .NET encoder uses a 64 KiB window, an uncleared per-thread table of low 16-bit positions, skip acceleration, backward extension and one-step lazy matching. The table retains at most 32,768 entries (64 KiB) per thread. Warm span operations need no managed allocation.

The primary hash uses five bytes so that two equal four-byte prefixes with different next bytes can retain separate candidates. For tables with at least 4,096 active entries, a miss during the first 32 consecutive probes also checks a four-byte hash in the same table. Once the scan starts skipping bytes, it uses only the primary hash until the next match. Every candidate must pass the modular distance check before the encoder reads and compares its first four bytes. Different match choices can produce different valid frames for the same input.

Lazy matching checks the candidate one byte ahead. After validating the distance and available input, the encoder compares the first four bytes and a four-byte window ending one byte beyond the length to beat. That window includes the current match's first mismatch, so it also rejects a candidate at the same distance. If the current match reached the input limit, no longer match is possible.

On modern 64-bit .NET, the encoder probes three complete eight-byte words when available, using XOR and the trailing zero count to locate a mismatch. Longer matches continue from the first unchecked byte. SIMD extension compares four complete 128-, 256- or 512-bit vectors per group. On little-endian ARM64, a narrowing shift packs 16 comparison bytes into 16 nibbles. Counting trailing zero bits in the inverted mask and dividing by four gives the first mismatch position. Hardware guards select the available operations. Scalar and portable paths retain bounded tails and the 32-bit block-copy contract.

For a sequence with a match, the encoder copies up to 16 literals with a fixed eight- or sixteen-byte store. On little-endian systems, sequences with up to eight literals and a match of 4–273 bytes use one 32-bit store for the distance and optional single extension byte. The match guard covers the input. The distance, final token and last five literals cover the extra output bytes, which the encoder overwrites as it finishes the frame.

The decoder validates a sequence before writing its literals and match. For up to eight literals with sufficient input, two four-byte copies can cover the literals and part of the validated match. The match overwrites those extra bytes before reading them. On modern 64-bit .NET, disjoint matches through 32 bytes use bounded head and tail copies.

For distances of 2–7 bytes and match lengths of 8–63 bytes, two ordered two-byte copies initialize four bytes. The decoder then copies four or eight bytes at a time using a distance that is a multiple of the original period. Each transfer reads only initialized bytes and ends within the match.

On little-endian 64-bit .NET with 128-bit SIMD, the decoder expands a short period in registers and repeats the vector at the largest whole-period stride that fits in 16 bytes. This applies to distances of 2–7 bytes for matches of 64–1,024 bytes and distances of 8–16 bytes for matches of 256–1,024 bytes. The final vector ends exactly at the match boundary. Other long overlapping matches use non-overlapping copies of increasing size. Native Burst match hooks remain available on `netstandard2.1`.

## Validation

The decoder checks literal input and output ranges, match distances, canonical extensions, output lengths and final framing before each access. `GetDecompressedSize` validates the header and checks the entire sequence structure when the declared output exceeds 255 times the frame body length. `Decompress` performs full sequence validation for ordinary frames. A failed span decode can leave a valid decoded prefix in the destination.

For frames above that expansion ratio, allocating decompression, `LuminBufferWriter` decompression and compressed collection readers limit each frame's output to 64 MiB. The C++, Go, Java and TypeScript collection readers apply the same limit before allocating decoded storage. The Python and Rust bindings use the C++ reader. A declared collection length limit independently bounds the element count. For a larger standalone frame, check the size against the application's resource budget and use a caller-owned destination with either the .NET span overload or C++ `decompress`.
