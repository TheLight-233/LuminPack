package luminpack;

import static luminpack.Schema.Wire.*;

import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.IdentityHashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** Direct UTF-8 operations for contracts without callbacks or reference identities. */
final class JsonDirect {
    private static final long UINT32_MAX = 0xffff_ffffL;
    private static final byte[] TYPE_HEAD = "{\"$type\":".getBytes(StandardCharsets.UTF_8);
    private static final byte[] VALUE_HEAD = ",\"$value\":".getBytes(StandardCharsets.UTF_8);

    private final Schema schema;
    private final JsonDocument general;
    private final int maximumDepth;

    JsonDirect(Schema schema, LuminPack.Bindings bindings) {
        this.schema = schema;
        general = new JsonDocument(schema, bindings, LuminPack.UTF8);
        maximumDepth = schema.rootProfile.jsonDepth();
    }

    Object read(Json.Reader reader) {
        try {
            Object value = schema.rootWire == null ? readContract(reader, schema.root, 0) : readWire(reader, schema.rootWire, 0);
            reader.space();
            if (reader.atEnd()) return value;
        } catch (IllegalArgumentException | ArithmeticException invalidTypedValue) {
            // A later duplicate key can replace an invalid earlier value in the ordinary reader.
        }
        return general.read(reader.document());
    }

    byte[] write(Object value) {
        var output = JsonUtf8Writer.acquire();
        try {
            if (schema.rootWire == null) writeContract(output, schema.root, value, 0);
            else writeWire(output, schema.rootWire, value, 0);
            return output.finish();
        } finally {
            output.release();
        }
    }

    private Object readContract(Json.Reader reader, Schema.Contract type, int depth) {
        if (type.sequenceWire != null) return readWire(reader, type.sequenceWire, depth);
        if (reader.consumeNull()) {
            if (type.kind.equals("Struct")) throw Schema.fail("Missing LuminPack JSON struct");
            return null;
        }
        int start = reader.position();
        reader.checkDepth(depth);
        reader.expect('{');
        if (type.kind.equals("Union")) {
            reader.space();
            if (reader.match("\"$type\":")) {
                long hash = checked(reader.signedInteger(), 0, UINT32_MAX);
                Schema.UnionCase active = type.cases.get(hash);
                reader.space();
                if (active != null && reader.match(",\"$value\":")) {
                    Object value = readContract(reader, active.contract(), depth + 1);
                    reader.space();
                    if (reader.consume('}')) return value == null ? null : new LuminPack.UnionValue(hash, value);
                }
            }
        } else {
            Schema.Field[] fields = type.jsonFields;
            Object[] result = new Object[fields.length];
            int index = 0;
            for (; index < fields.length; index++) {
                Schema.Field field = fields[index];
                if (!reader.matchField(field, index == 0)) {
                    reader.space();
                    if (index != 0 && !reader.consume(',')) break;
                    reader.space();
                    if (!reader.matchField(field, true)) break;
                }
                result[index] = type.floatRow ? readFloat(reader, depth + 1) : readWire(reader, field.wire, depth + 1);
            }
            reader.space();
            if (index == fields.length && reader.consume('}')) return new PositionalRecord(type.positions, result);
        }
        // The general reader handles sparse, reordered, escaped, former, unknown and duplicate names.
        reader.position(start);
        return general.readContract(type, reader.value(depth));
    }

    private Object readWire(Json.Reader reader, Schema.Wire wire, int depth) {
        return switch (wire.kind) {
            case SCALAR -> readScalar(reader, wire, depth);
            case STRING -> readString(reader, depth);
            case CONTRACT -> readContract(reader, wire.contract, depth);
            case SEQUENCE -> readSequence(reader, wire, depth);
            case DICTIONARY -> readDictionary(reader, wire, depth);
            case PAIR, TUPLE -> readTuple(reader, wire, depth);
            case NULLABLE -> reader.consumeNull() ? null : readWire(reader, wire.element, depth);
            case RECTANGULAR -> general.readWire(wire, reader.value(depth));
            default -> throw Schema.fail("Unsupported LuminPack JSON wire descriptor");
        };
    }

    private String readString(Json.Reader reader, int depth) {
        if (reader.next('"')) return general.string(reader.string());
        if (reader.consumeNull()) return null;
        return general.string(reader.value(depth));
    }

    private Float readFloat(Json.Reader reader, int depth) {
        double value = reader.shortDecimal();
        return Double.isNaN(value) ? (Float) general.scalar("float", reader.value(depth)) : (float) value;
    }

    private Object readScalar(Json.Reader reader, Schema.Wire wire, int depth) {
        return switch (wire.scalar) {
            case FLOAT -> readFloat(reader, depth);
            case DOUBLE -> {
                double value = reader.shortDecimal();
                yield Double.isNaN(value) ? general.scalar(wire.type, reader.value(depth)) : value;
            }
            case INT -> Math.toIntExact(reader.signedInteger());
            case LONG -> reader.signedInteger();
            case UINT -> checked(reader.signedInteger(), 0, UINT32_MAX);
            case SHORT -> (int) checked(reader.signedInteger(), Short.MIN_VALUE, Short.MAX_VALUE);
            case USHORT -> (int) checked(reader.signedInteger(), 0, 65535);
            case SBYTE -> (int) checked(reader.signedInteger(), Byte.MIN_VALUE, Byte.MAX_VALUE);
            case BYTE -> (int) checked(reader.signedInteger(), 0, 255);
            case NINT -> {
                long value = reader.signedInteger();
                yield schema.nativeBytes == 8 ? value : (int) value;
            }
            default -> general.scalar(wire.type, reader.value(depth));
        };
    }

    private Object readSequence(Json.Reader reader, Schema.Wire wire, int depth) {
        if (reader.consumeNull()) return wire.nullSequenceIsEmpty() ? List.of() : null;
        reader.checkDepth(depth);
        reader.expect('[');
        reader.space();
        if (reader.consume(']')) return new ArrayList<>();
        if (isInt32(wire.element)) return readInt32Elements(reader);
        var values = new ArrayList<Object>();
        do {
            general.checkCollection(values.size() + 1);
            values.add(readWire(reader, wire.element, depth + 1));
            reader.space();
        } while (reader.consume(','));
        reader.expect(']');
        return values;
    }

    private ScalarBlock readInt32Elements(Json.Reader reader) {
        var data = new BinaryCursor.Writer(32);
        int count = 0;
        do {
            general.checkCollection(++count);
            data.writeI32(Math.toIntExact(reader.signedInteger()));
            reader.space();
        } while (reader.consume(','));
        reader.expect(']');
        return new ScalarBlock("int", Integer.BYTES, data.toByteArray());
    }

    private Object readDictionary(Json.Reader reader, Schema.Wire wire, int depth) {
        if (reader.consumeNull()) return null;
        reader.checkDepth(depth);
        var values = new LinkedHashMap<Object, Object>();
        if (wire.key.propertyKey() && reader.next('{')) {
            reader.expect('{');
            reader.space();
            if (!reader.consume('}')) {
                do {
                    reader.space();
                    long number = wire.key.kind == STRING ? Long.MIN_VALUE : reader.integerKey();
                    Object key = number == Long.MIN_VALUE ? general.readPropertyKey(wire.key, reader.string())
                        : general.scalar(wire.key.type, number);
                    reader.expect(':');
                    values.put(key, readWire(reader, wire.value, depth + 1));
                    general.checkCollection(values.size());
                    reader.space();
                } while (reader.consume(','));
                reader.expect('}');
            }
        } else {
            reader.expect('[');
            reader.space();
            if (!reader.consume(']')) {
                int count = 0;
                do {
                    general.checkCollection(++count);
                    reader.checkDepth(depth + 1);
                    reader.expect('{');
                    expectMember(reader, "Key");
                    Object key = readWire(reader, wire.key, depth + 2);
                    if (key == null) throw Schema.fail("Null LuminPack JSON dictionary key");
                    reader.expect(',');
                    expectMember(reader, "Value");
                    Object value = readWire(reader, wire.value, depth + 2);
                    reader.expect('}');
                    values.put(BinaryDocument.normalizeKey(key), value);
                    reader.space();
                } while (reader.consume(','));
                reader.expect(']');
            }
        }
        return values;
    }

    private static void expectMember(Json.Reader reader, String name) {
        reader.space();
        // Noncanonical order and extra properties use the ordinary object reader.
        if (!name.equals(reader.string())) throw Schema.fail("Unexpected LuminPack JSON member");
        reader.expect(':');
    }

    private List<Object> readTuple(Json.Reader reader, Schema.Wire wire, int depth) {
        reader.checkDepth(depth);
        reader.expect('{');
        var values = new ArrayList<Object>(wire.elements.size());
        for (Schema.Wire element : wire.elements) {
            if (!values.isEmpty()) reader.expect(',');
            expectMember(reader, JsonDocument.componentName(wire, values.size()));
            values.add(readWire(reader, element, depth + 1));
        }
        reader.expect('}');
        return values;
    }

    private void writeContract(JsonUtf8Writer output, Schema.Contract type, Object value, int depth) {
        if (type.sequenceWire != null) { writeWire(output, type.sequenceWire, value, depth); return; }
        if (value == null) {
            if (type.kind.equals("Struct")) throw Schema.fail("Missing LuminPack JSON struct");
            output.nullValue();
            return;
        }
        if (type.kind.equals("Union")) {
            writeUnion(output, type, value, depth);
            return;
        }
        checkDepth(depth);
        Map<?, ?> record = Schema.object(value);
        Schema.Field[] fields = type.jsonFields;
        Object[] slots = PositionalRecord.slots(record, type.positions);
        if (type.shortFloatHeads != null && slots != null &&
            output.tryFloatRow(type.shortFloatHeads, fields, slots)) return;
        output.token('{');
        if (type.floatRow && slots != null) {
            for (int i = 0; i < fields.length; i++) {
                Schema.Field field = fields[i];
                output.raw(i == 0 ? field.firstJsonHead : field.nextJsonHead);
                if (slots[i] instanceof Float f) output.floating(f);
                else writeScalar(output, field.wire, slots[i]);
            }
        } else {
            for (int i = 0; i < fields.length; i++) {
                Schema.Field field = fields[i];
                output.raw(i == 0 ? field.firstJsonHead : field.nextJsonHead);
                writeWire(output, field.wire, slots == null ? record.get(field.name) : slots[i], depth + 1);
            }
        }
        output.token('}');
    }

    private void writeUnion(JsonUtf8Writer output, Schema.Contract type, Object value, int depth) {
        if (!(value instanceof LuminPack.UnionValue union)) {
            writeGeneral(output, general.writeUnion(type, value), depth);
            return;
        }
        Schema.UnionCase active = type.cases.get(union.hash());
        if (active == null) throw Schema.fail("Unknown LuminPack JSON Union case");
        if (union.value() == null && active.contract().versioned) { output.nullValue(); return; }
        checkDepth(depth);
        output.raw(TYPE_HEAD);
        output.integer(union.hash());
        output.raw(VALUE_HEAD);
        writeContract(output, active.contract(), union.value(), depth + 1);
        output.token('}');
    }

    private void writeWire(JsonUtf8Writer output, Schema.Wire wire, Object value, int depth) {
        switch (wire.kind) {
            case SCALAR -> writeScalar(output, wire, value);
            case STRING -> output.string(general.string(value));
            case CONTRACT -> writeContract(output, wire.contract, value, depth);
            case SEQUENCE -> writeSequence(output, wire, value, depth);
            case DICTIONARY -> writeDictionary(output, wire, value, depth);
            case PAIR, TUPLE -> writeTuple(output, wire, value, depth);
            case NULLABLE -> {
                if (value == null) output.nullValue();
                else writeWire(output, wire.element, value, depth);
            }
            case RECTANGULAR -> writeGeneral(output, general.writeWire(wire, value), depth);
            default -> throw Schema.fail("Unsupported LuminPack JSON wire descriptor");
        }
    }

    private void writeScalar(JsonUtf8Writer output, Schema.Wire wire, Object value) {
        if (wire.scalar == Schema.Scalar.INT && value instanceof Integer number) { output.integer32(number); return; }
        if (wire.scalar == Schema.Scalar.LONG && value instanceof Long number) { output.integer(number); return; }
        if (wire.scalar == Schema.Scalar.FLOAT && value instanceof Float number) { output.floating(number); return; }
        if (wire.scalar == Schema.Scalar.DOUBLE && value instanceof Double number) { output.floating(number); return; }
        if (wire.scalar == Schema.Scalar.BOOL && value instanceof Boolean flag) { output.booleanValue(flag); return; }
        String type = wire.type;
        Object scalar = value == null ? BinaryDocument.defaultScalar(type) : general.scalar(type, value);
        if (scalar instanceof Boolean flag) output.booleanValue(flag);
        else if (scalar instanceof Character character) output.string(character.toString());
        else if (scalar instanceof Float number) output.floating(number);
        else if (scalar instanceof Double number) output.floating(number);
        else if (scalar instanceof java.math.BigInteger number) output.unsignedInteger(number.longValue());
        else if (scalar instanceof Integer number) output.integer32(number);
        else if (type.equals("uint")) output.unsignedInteger32(((Number) scalar).longValue());
        else output.integer(((Number) scalar).longValue());
    }

    private void writeSequence(JsonUtf8Writer output, Schema.Wire wire, Object value, int depth) {
        if (value == null && !wire.nullSequenceIsEmpty()) { output.nullValue(); return; }
        checkDepth(depth);
        List<?> items = value == null ? List.of() : Schema.array(value);
        general.checkCollection(items.size());
        output.token('[');
        if (!(isInt32(wire.element) && items instanceof ScalarBlock block && block.writeJsonInt32(output))) {
            boolean subsequent = false;
            for (Object item : items) {
                if (subsequent) output.token(',');
                subsequent = true;
                writeWire(output, wire.element, item, depth + 1);
            }
        }
        output.token(']');
    }

    private static boolean isInt32(Schema.Wire wire) {
        return wire.kind == SCALAR && wire.type.equals("int");
    }

    private void writeDictionary(JsonUtf8Writer output, Schema.Wire wire, Object value, int depth) {
        if (value == null) { output.nullValue(); return; }
        checkDepth(depth);
        Map<?, ?> dictionary = Schema.object(value);
        general.checkCollection(dictionary.size());
        boolean properties = wire.key.propertyKey();
        if (properties && dictionary instanceof IdentityHashMap<?, ?>) {
            writeGeneral(output, general.writeWire(wire, value), depth);
            return;
        }
        output.token(properties ? '{' : '[');
        boolean subsequent = false;
        for (var entry : dictionary.entrySet()) {
            if (subsequent) output.token(',');
            subsequent = true;
            Object key = entry.getKey();
            if (key == null) throw Schema.fail("Null LuminPack JSON dictionary key");
            if (properties) {
                if (wire.key.kind == STRING) output.string(general.string(key));
                else {
                    output.token('"');
                    writeScalar(output, wire.key, key);
                    output.token('"');
                }
                output.token(':');
                writeWire(output, wire.value, entry.getValue(), depth + 1);
            } else {
                checkDepth(depth + 1);
                output.token('{');
                output.string("Key");
                output.token(':');
                writeWire(output, wire.key, key, depth + 2);
                output.token(',');
                output.string("Value");
                output.token(':');
                writeWire(output, wire.value, entry.getValue(), depth + 2);
                output.token('}');
            }
        }
        output.token(properties ? '}' : ']');
    }

    private void writeTuple(JsonUtf8Writer output, Schema.Wire wire, Object value, int depth) {
        checkDepth(depth);
        List<?> tuple = Schema.array(value);
        if (tuple.size() != wire.elements.size()) throw Schema.fail("Invalid LuminPack JSON tuple width");
        output.token('{');
        for (int i = 0; i < tuple.size(); i++) {
            if (i > 0) output.token(',');
            output.string(JsonDocument.componentName(wire, i));
            output.token(':');
            writeWire(output, wire.elements.get(i), tuple.get(i), depth + 1);
        }
        output.token('}');
    }

    private void writeGeneral(JsonUtf8Writer output, Object value, int depth) {
        var text = new StringBuilder();
        Json.write(text, value, depth, maximumDepth);
        output.raw(text.toString().getBytes(StandardCharsets.UTF_8));
    }

    private void checkDepth(int depth) {
        if (depth >= maximumDepth) throw Schema.fail("LuminPack JSON depth limit exceeded");
    }

    private static long checked(long value, long min, long max) {
        if (value < min || value > max) throw Schema.fail("LuminPack integer exceeds its width");
        return value;
    }
}
