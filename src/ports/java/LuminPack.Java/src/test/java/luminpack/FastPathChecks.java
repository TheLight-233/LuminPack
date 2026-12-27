package luminpack;

import java.nio.charset.StandardCharsets;
import java.util.AbstractMap;
import java.util.Arrays;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.SplittableRandom;

/** Exercises the default SWAR kernels and the optional Vector API provider. */
public final class FastPathChecks {
    private FastPathChecks() {}

    public static void main(String[] args) {
        StringKernels provider = StringKernels.load();
        checkCompression();
        boolean vector = args.length == 1 && args[0].equals("vector");
        require((provider != null) == vector, "Unexpected vector provider state");
        if (provider != null) checkScans(provider);
        checkPositionalRecord();
        checkStrings();
        checkScalarBlock();
        checkScalarRoot();
        checkOrderedJson();
        checkAsciiJson();
        checkIntegerKeys();
        checkNamedJson();
        checkFloatingJson();
        checkFloatRows();
    }

    private static void checkPositionalRecord() {
        var fields = new PositionalRecord.Fields(new String[]{"value", "next"});
        var slots = new Object[]{42, null};
        var record = new PositionalRecord(fields, slots);
        require(record.containsKey("next") && !record.containsKey("old"), "Positional record key presence");
        require(PositionalRecord.slots(record, fields) == slots, "Schema-local field slots");
        var view = record.entrySet();
        var first = view.iterator().next();
        require(first.getKey().equals("value") && first.setValue(3).equals(42), "Mutable ordered entry");
        record.put("extra", true);
        record.remove("next");
        require(view.size() == 2 && record.get("value").equals(3), "Live record view after mutation");
        require(PositionalRecord.slots(record, fields) == null, "Updated records use current entries");
    }

    private static void checkScans(StringKernels provider) {
        byte[] data = new byte[165];
        int from = 3;
        for (int to = from; to < data.length; to++) {
            Arrays.fill(data, (byte) 1);
            data[from - 1] = 0;
            data[to] = -1;
            require(provider.firstNonAscii(data, from, to) == to, "ASCII scan crossed its boundary");
            data[to] = 0;
            require(provider.firstZeroByte(data, from, to) == to, "Byte scan crossed its boundary");
            require(provider.firstZeroUtf16(data, from, to) == to, "UTF-16 scan crossed its boundary");
            for (int at = from; at < to; at++) {
                data[at] = -1;
                require(provider.firstNonAscii(data, from, to) == at, "ASCII scan lane");
                data[at] = 0;
                require(provider.firstZeroByte(data, from, to) == at, "NUL byte scan lane");
                require(provider.firstZeroUtf16(data, from, to) == to, "One zero byte is not a NUL code unit");
                if (((at - from) & 1) == 0 && at + 1 < to) {
                    data[at + 1] = 0;
                    require(provider.firstZeroUtf16(data, from, to) == at, "NUL code unit scan lane");
                    data[at + 1] = 1;
                }
                data[at] = 1;
            }
        }
    }

    private static void checkStrings() {
        List<String> text = List.of("a", "caf\u00e9", "\u03bb", "\u4e2d", "\ud83d\ude80", "a\u00e9\u4e2d\ud83d\ude80");
        for (int profile = 0; profile < 6; profile++) {
            for (String part : text) {
                for (int length = 0; length <= 130; length++) {
                    String value = part.repeat(length);
                    var writer = new BinaryCursor.Writer(0);
                    writer.writeU8(0xab);
                    writer.writeString(value, profile);
                    writer.writeU8(0x9a);
                    byte[] bytes = writer.toByteArray();
                    var reader = new BinaryCursor.Reader(bytes);
                    reader.skip(1);
                    require(value.equals(reader.readString(profile)), "Unaligned string round trip");
                    require(reader.readU8() == 0x9a, "Reader cursor after string");
                    reader.requireEnd();

                    reader = new BinaryCursor.Reader(bytes);
                    reader.skip(1);
                    reader.skipString(profile);
                    require(reader.readU8() == 0x9a, "Reader cursor after skipping string");
                }
            }
        }
    }

    private static void checkScalarBlock() {
        var writer = new BinaryCursor.Writer();
        writer.writeI32(20);
        writer.writeI32(-3);
        byte[] input = writer.toByteArray();
        var block = new ScalarBlock("int", Integer.BYTES, input);
        require(block.equals(List.of(20, -3)), "Scalar block elements");
        require(block.raw("int", Integer.BYTES) == input, "Scalar block passthrough");
        require(block.raw("float", Integer.BYTES) == null, "Block cannot copy into a different representation");
        block.set(1, 60);
        block.add(0, 23);
        block.remove(1);
        require(block.equals(List.of(23, 60)), "Scalar block remains writable");
        require(block.raw("int", Integer.BYTES) == null, "Modified block must be encoded from its values");
        var random = new SplittableRandom(531);
        for (int count : new int[]{0, 1, 2, 41, 42, 43, 100, 1025}) {
            var binary = new BinaryCursor.Writer();
            var expected = new StringBuilder();
            for (int i = 0; i < count; i++) {
                int value = i == 0 ? Integer.MIN_VALUE : i == 1 ? Integer.MAX_VALUE : random.nextInt();
                binary.writeI32(value);
                if (i > 0) expected.append(',');
                expected.append(value);
            }
            var values = new ScalarBlock("int", Integer.BYTES, binary.toByteArray());
            var output = new JsonUtf8Writer();
            for (int repeat = 0; repeat < 2; repeat++) {
                output.token('[');
                require(values.writeJsonInt32(output), "Write an unmodified Int32 block");
                output.token(']');
            }
            String row = "[" + expected + "]";
            require(Arrays.equals(output.finish(), (row + row).getBytes(StandardCharsets.US_ASCII)),
                "Int32 blocks preserve signs and delimiter positions across growth");
        }
    }

    private static void checkScalarRoot() {
        var codec = LuminPack.fromManifest("""
            {"version":1,"root":"int[]","requireCompleteBinaryInput":true,
             "rootWire":{"kind":"sequence","element":{"kind":"scalar","type":"int"}}}
            """);
        byte[] wire = {2, 0, 0, 0, 1, 0, 0, 0, -1, -1, -1, -1};
        Object decoded = codec.readBinary(wire);
        require(decoded.equals(List.of(1, -1)), "Root scalar sequence framing");
        require(Arrays.equals(codec.writeBinary(decoded), wire), "Root scalar block passthrough");
        byte[] json = codec.writeJson(decoded, LuminPack.UTF8);
        require(codec.readJson(json, LuminPack.UTF8).equals(decoded), "Root sequence JSON");
    }

    private static void checkOrderedJson() {
        var codec = LuminPack.fromManifest("""
            {"version":1,"root":"Shape","contracts":[{"id":"Shape","type":"Shape","kind":"Record",
             "profile":{"jsonDepth":2,"maxCollection":3},"members":[
              {"name":"Id","profile":{},"wire":{"kind":"scalar","type":"int"}},
              {"name":"Name","oldNames":["Previous"],"profile":{},"wire":{"kind":"string"}},
              {"name":"Values","profile":{},"wire":{"kind":"sequence","element":{"kind":"scalar","type":"int"}}}]}]}
            """);
        String canonical = "{\"Id\":7,\"Name\":\"\u00e9\\n\",\"Values\":[-2147483648,0,2147483647]}";
        byte[] expected = canonical.getBytes(StandardCharsets.UTF_8);
        Object model = codec.readJson(expected, LuminPack.UTF8);
        require(Arrays.equals(expected, codec.writeJson(model, LuminPack.UTF8)), "Ordered UTF-8 JSON bytes");
        require(((Map<?, ?>) model).get("Values") instanceof ScalarBlock, "Contiguous JSON Int32 sequence");
        String alias = "{\"Previous\":\"\u00e9\\n\",\"Values\":[-2147483648,-0,2147483647],\"I\\u0064\":7}";
        require(codec.readJson(alias.getBytes(StandardCharsets.UTF_8), LuminPack.UTF8).equals(model), "Escaped and previous names");
        String duplicate = canonical.replace("\"Id\":7", "\"Id\":\"unused\",\"Id\":7");
        require(codec.readJson(duplicate.getBytes(StandardCharsets.UTF_8), LuminPack.UTF8).equals(model), "Duplicate key fallback");
        String replacement = canonical.replace("\u00e9", "\ufffd");
        byte[] replacementBytes = replacement.getBytes(StandardCharsets.UTF_8);
        require(Arrays.equals(replacementBytes, codec.writeJson(codec.readJson(replacementBytes, LuminPack.UTF8), LuminPack.UTF8)),
            "Valid replacement character retains its UTF-8 bytes");
        byte[] malformed = expected.clone();
        for (int i = 0; i < malformed.length; i++) {
            if (malformed[i] != (byte) 0xc3) continue;
            malformed[i + 1] = 'x';
            break;
        }
        try {
            codec.readJson(malformed, LuminPack.UTF8);
            throw new AssertionError("Accepted malformed UTF-8");
        } catch (IllegalArgumentException expectedFailure) {
            // Replacement must never silently repair a malformed JSON document.
        }
        for (String invalid : List.of(canonical.replace("\"Id\":7", "\"Id\":07"), canonical + "true",
                canonical.replace("2147483647]", "2147483648]"), canonical.replace("2147483647]", "2147483647,0]"),
                canonical.substring(0, canonical.length() - 1) + ",\"Unknown\":[[0]]}")) {
            try {
                codec.readJson(invalid.getBytes(StandardCharsets.UTF_8), LuminPack.UTF8);
                throw new AssertionError("Accepted invalid ordered JSON");
            } catch (IllegalArgumentException | ArithmeticException expectedFailure) {
                // The ordered path and its fallback must enforce the same syntax, width and shape limits.
            }
        }
    }

    private static void checkAsciiJson() {
        for (int n = 0; n <= 24; n++) {
            var field = new Schema.Field(Map.of("name", "x".repeat(n), "profile", Map.of()));
            for (boolean first : new boolean[]{true, false}) {
                byte[] head = first ? field.firstJsonHead : field.nextJsonHead;
                var writer = new JsonUtf8Writer();
                writer.raw(head);
                require(Arrays.equals(writer.finish(), head), "JSON property head length");
                var reader = new Json.Reader(head, 2);
                require(reader.matchField(field, first) && reader.atEnd(), "Complete property head");
                for (int i = 0; i < head.length; i++) {
                    reader = new Json.Reader(Arrays.copyOf(head, i), 2);
                    require(!reader.matchField(field, first) && reader.position() == 0, "Truncated property head");
                    byte[] changed = head.clone();
                    changed[i] ^= 1;
                    reader = new Json.Reader(changed, 2);
                    require(!reader.matchField(field, first) && reader.position() == 0, "Property mismatch");
                }
            }
            String prefix = "s".repeat(n);
            String escaped = "\"" + prefix + "\\\"ab\\\\c\\u00e9\\tmore\"";
            var text = new Json.Reader(escaped.getBytes(StandardCharsets.US_ASCII), 2);
            require(text.string().equals(prefix + "\"ab\\c\u00e9\tmore") && text.atEnd(), "Escaped ASCII string");
            for (int c = 0; c < 32; c++) {
                String invalid = "\"" + prefix + (char) c + "abcdefgh\"";
                try {
                    new Json.Reader(invalid.getBytes(StandardCharsets.US_ASCII), 2).string();
                    throw new AssertionError("Unescaped JSON control");
                } catch (IllegalArgumentException expected) {
                    // All lanes and short tails must reach the control character check.
                }
            }
        }
        for (String token : List.of("0", "-0", "123456789", "-9876543210", "999999999999999999",
                "-9223372036854775808", "9223372036854775807")) {
            var reader = new Json.Reader(token.getBytes(StandardCharsets.US_ASCII), 2);
            require(reader.signedInteger() == Long.parseLong(token) && reader.atEnd(), "Integer width");
        }
        for (int i = 1; i <= 8; i++) {
            byte[] digits = "1234567890".getBytes(StandardCharsets.US_ASCII);
            for (int c = 0; c <= 127; c++) {
                digits[i] = (byte) c;
                var reader = new Json.Reader(digits, 2);
                if (c == '.' || c == 'e' || c == 'E') continue;
                int end = c >= '0' && c <= '9' ? digits.length : i;
                long want = Long.parseLong(new String(digits, 0, end, StandardCharsets.US_ASCII));
                require(reader.signedInteger() == want && reader.position() == end, "Packed integer lane");
            }
        }
    }

    private static void checkNamedJson() {
        var codec = LuminPack.fromManifest("""
            {"version":1,"root":"Shape","rootWire":{"kind":"tuple","elements":[
             {"kind":"pair","elements":[{"kind":"scalar","type":"int"},{"kind":"string"}]},
             {"kind":"rectangular","rank":2,"element":{"kind":"scalar","type":"int"}}]}}
            """);
        String canonical = "{\"Item1\":{\"Key\":1,\"Value\":null},\"Item2\":[[1,2],[3,4]]}";
        String shuffled = "{\"Item2\":[[1,2],[3,4]],\"Extra\":[1],\"Item1\":{\"Value\":null,\"K\\u0065y\":1}}";
        for (int encoding : new int[]{LuminPack.UTF8, LuminPack.UTF16}) {
            var charset = encoding == LuminPack.UTF8 ? StandardCharsets.UTF_8 : StandardCharsets.UTF_16LE;
            Object decoded = codec.readJson(shuffled.getBytes(charset), encoding);
            require(Arrays.equals(canonical.getBytes(charset), codec.writeJson(decoded, encoding)), "Named JSON components");
            for (String rows : List.of("[[],[]]", "{\"Lengths\":[0,2],\"LowerBounds\":[0,0],\"Values\":[]}")) {
                byte[] empty = canonical.replace("[[1,2],[3,4]]", rows).getBytes(charset);
                require(Arrays.equals(empty, codec.writeJson(codec.readJson(empty, encoding), encoding)), "Empty JSON rows");
            }
        }
        for (String invalid : List.of(canonical.replace(",\"Value\":null", ""),
                canonical.replace("[3,4]", "[3]"), canonical.replace("[3,4]", "null"),
                canonical.replace("[[1,2],[3,4]]", "{\"Lengths\":[2,1],\"LowerBounds\":[2147483647,0],\"Values\":[1,2]}"))) {
            try {
                codec.readJson(invalid.getBytes(StandardCharsets.UTF_8), LuminPack.UTF8);
                throw new AssertionError("Accepted malformed named JSON: " + invalid);
            } catch (IllegalArgumentException expectedFailure) {
                // Required fields, equal row lengths and valid bounds are part of the wire contract.
            }
        }
    }

    private static void checkIntegerKeys() {
        var codec = LuminPack.fromManifest("""
            {"version":1,"root":"Shape","contracts":[{"id":"Shape","type":"Shape","kind":"Record",
             "profile":{},"members":[{"name":"Map","profile":{},"wire":{"kind":"dictionary","key":{"kind":"scalar","type":"int"},
             "value":{"kind":"scalar","type":"bool"}}}]}]}
            """);
        var entries = new LinkedHashMap<Integer, Boolean>();
        for (int key : new int[]{0, 63, 64, 127, 128, 191, 192, 255, 256, -1, Integer.MAX_VALUE, Integer.MIN_VALUE})
            entries.put(key, true);
        byte[] binary = codec.writeBinary(Map.of("Map", entries));
        require(codec.readBinary(binary).equals(Map.of("Map", entries)), "Binary integer key boundaries");
        System.arraycopy(binary, binary.length - 10, binary, binary.length - 5, 4);
        try {
            codec.readBinary(binary);
            throw new AssertionError("Accepted duplicate binary key");
        } catch (IllegalArgumentException expected) {
            // Even when values are null, membership is checked before reading the value.
        }
        for (int second : new int[]{64, -1}) {
            var duplicate = new AbstractMap<Integer, Boolean>() {
                @Override public Set<Entry<Integer, Boolean>> entrySet() {
                    return new LinkedHashSet<>(List.of(Map.entry(63, true), Map.entry(second, true), Map.entry(63, false)));
                }
            };
            try {
                codec.writeBinary(Map.of("Map", duplicate));
                throw new AssertionError("Accepted duplicate output key");
            } catch (IllegalArgumentException expected) {
                // Both the bitmap and the promoted set must include all earlier keys.
            }
        }
        for (int encoding : new int[]{LuminPack.UTF8, LuminPack.UTF16}) {
            var charset = encoding == LuminPack.UTF8 ? StandardCharsets.UTF_8 : StandardCharsets.UTF_16LE;
            byte[] document = "{\"Map\":{\"5\":true,\"-7\":false}}".getBytes(charset);
            Object model = codec.readJson(document, encoding);
            require(model.equals(Map.of("Map", Map.of(5, true, -7, false))), "Typed integer keys");
            require(Arrays.equals(document, codec.writeJson(model, encoding)), "Integer properties");
            for (String key : List.of("+1", "01", "-0", "2147483648")) {
                try {
                    codec.readJson(("{\"Map\":{\"" + key + "\":true}}").getBytes(charset), encoding);
                    throw new AssertionError("Accepted invalid integer key");
                } catch (IllegalArgumentException | ArithmeticException expected) {
                    // Both readers enforce the declared integer width and spelling.
                }
            }
        }
    }

    private static void checkFloatRows() {
        for (String key : List.of("y", "abcd", "a\"b", "\u00e9", "\u96ea", "longer")) {
            var schema = new Schema("""
                {"version":1,"root":"Point","contracts":[{"id":"Point","type":"Point","kind":"Struct",
                 "profile":{},"members":[
                  {"name":"x","profile":{},"wire":{"kind":"scalar","type":"float"}},
                  {"name":%s,"profile":{},"wire":{"kind":"scalar","type":"float"}}]}]}
                """.formatted(Json.write(key, 1)));
            var direct = new JsonDirect(schema, new LuminPack.Bindings(Map.of(), Map.of()));
            for (Object y : new Object[]{0f, 9f, 10f, 999f, 9999f, 10000f, -0f, -2f, 3.125f, Float.MIN_VALUE, 8, null}) {
                var point = new PositionalRecord(schema.root.positions, new Object[]{42f, y});
                byte[] expected = direct.write(new LinkedHashMap<>(point));
                require(Arrays.equals(expected, direct.write(point)), "A row miss restarts before the opening brace");
            }
            for (float y : new float[]{Float.NaN, Float.POSITIVE_INFINITY, Float.NEGATIVE_INFINITY}) {
                try {
                    direct.write(new PositionalRecord(schema.root.positions, new Object[]{42f, y}));
                    throw new AssertionError("Accepted non-finite Single after an integral field");
                } catch (IllegalArgumentException expected) {
                    // The ordinary writer still validates every field after a miss.
                }
            }
        }
    }

    private static void checkFloatingJson() {
        for (String token : List.of("-0", "-0.00", "0.000001", "9999999", "-321.125", "9.999999", "12.123456",
            "1.000000059604644775390625", "1e-38")) {
            for (var reader : List.of(new Json.Reader(token, 4),
                    new Json.Reader(token.getBytes(StandardCharsets.US_ASCII), 4))) {
                double shortcut = reader.shortDecimal();
                Number value = Double.isNaN(shortcut) ? (Number) reader.value(0) : Double.valueOf(shortcut);
                require(reader.atEnd() && Double.doubleToRawLongBits(value.doubleValue()) ==
                    Double.doubleToRawLongBits(Double.parseDouble(token)), "Double decimal parsing");
                require(Float.floatToRawIntBits(value.floatValue()) == Float.floatToRawIntBits(Float.parseFloat(token)),
                    "Float decimal parsing");
            }
        }
        var random = new SplittableRandom(881627);
        for (int index = 0; index < 4096; index++) {
            float single = Float.intBitsToFloat(random.nextInt());
            double wide = Double.longBitsToDouble(random.nextLong());
            if (Float.isFinite(single)) {
                var writer = new JsonUtf8Writer();
                writer.floating(single);
                require(new String(writer.finish(), StandardCharsets.UTF_8).equals(Json.write(single, 1)), "Float JSON digits");
            }
            if (Double.isFinite(wide)) {
                var writer = new JsonUtf8Writer();
                writer.floating(wide);
                require(new String(writer.finish(), StandardCharsets.UTF_8).equals(Json.write(wide, 1)), "Double JSON digits");
            }
        }
    }

    private static void checkCompression() {
        byte[] split = java.util.HexFormat.of().parseHex("4c554d33400000000127413132333435f1010003000000");
        byte[] raw = ("A".repeat(59) + "12345").getBytes(StandardCharsets.US_ASCII);
        require(Arrays.equals(raw, Compression.decompress(split, 64)), "Read managed split commands");
        require(Arrays.equals(raw, Compression.decompress(Compression.compressLum2(raw), 64)), "Read LUM2");
        split[17] = 2;
        try {
            Compression.decompress(split, 64);
            throw new AssertionError("Accepted invalid LUM3 history");
        } catch (IllegalArgumentException expected) {
            // The only available history is a single literal.
        }
        raw = new byte[131113];
        for (int i = 0; i < raw.length; i++) raw[i] = (byte)(i * 17 + (i >> 7));
        byte[] frame = Compression.compress(raw);
        require(frame[3] == '3' && frame[8] == 6, "Write Turbo blocks by default");
        require(Arrays.equals(raw, Compression.decompress(frame, raw.length)), "Round trip Turbo blocks");
    }

    private static void require(boolean condition, String description) {
        if (!condition) throw new AssertionError(description);
    }
}
