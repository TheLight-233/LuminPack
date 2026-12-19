package luminpack;

import static luminpack.Schema.Wire.*;
import static luminpack.Schema.fail;
import static luminpack.Schema.object;

import java.math.BigInteger;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.IdentityHashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** Projects the same JSON shapes used by the managed and C++ codecs. */
final class JsonDocument {
    private static final Json.Name ID = Json.name("$id");
    private static final Json.Name REFERENCE = Json.name("$ref");
    private static final Json.Name TYPE = Json.name("$type");
    private static final Json.Name VALUE = Json.name("$value");

    private final Schema schema;
    private final LuminPack.Bindings bindings;
    private final int encoding;
    private final Map<Long, Reference> references = new HashMap<>();
    private final IdentityHashMap<Object, Reference> written = new IdentityHashMap<>();

    private record Reference(Schema.Contract type, Object value, long id) {}

    JsonDocument(Schema schema, LuminPack.Bindings bindings, int encoding) {
        this.schema = schema;
        this.bindings = bindings;
        this.encoding = encoding;
    }

    Object read(String input) {
        Object json = Json.parse(input, schema.rootProfile.jsonDepth());
        return schema.rootWire == null ? readContract(schema.root, json) : readWire(schema.rootWire, json);
    }

    String write(Object input) {
        Object json = schema.rootWire == null ? writeContract(schema.root, input) : writeWire(schema.rootWire, input);
        return Json.write(json, schema.rootProfile.jsonDepth());
    }

    Object readContract(Schema.Contract type, Object value) {
        if (type.sequenceWire != null) return readWire(type.sequenceWire, value);
        if (type.kind.equals("Custom")) return customJson(type).readJson(value);
        if (value == null) {
            if (type.kind.equals("Struct")) throw fail("Missing LuminPack JSON struct");
            return null;
        }
        Map<?, ?> map = object(value);
        if (type.kind.equals("Union")) return readUnion(type, map);
        var result = new LinkedHashMap<String, Object>(type.members.size());
        for (var entry : map.entrySet()) {
            String name = Schema.string(entry.getKey());
            if (type.profile.track() && name.equals("$id")) {
                long id = BinaryDocument.checkedInteger(entry.getValue(), 0, 0xffff_ffffL);
                if (references.putIfAbsent(id, new Reference(type, result, id)) != null) throw fail("Duplicate LuminPack JSON ID");
            } else if (type.profile.track() && name.equals("$ref")) {
                long id = BinaryDocument.checkedInteger(entry.getValue(), 0, 0xffff_ffffL);
                Reference known = references.get(id);
                if (known == null || known.type != type) throw fail("Invalid LuminPack JSON reference ID or type");
                return known.value;
            } else {
                Schema.Field field = type.names.get(name);
                if (field != null) {
                    Object item = entry.getValue();
                    if (item == null && type.profile.track() && field.wire.kind == SCALAR)
                        item = BinaryDocument.defaultScalar(field.wire.type);
                    result.put(field.name, readWire(field.wire, item));
                }
            }
        }
        BinaryDocument.defaults(type, result);
        return result;
    }

    private Object writeContract(Schema.Contract type, Object value) {
        if (type.sequenceWire != null) return writeWire(type.sequenceWire, value);
        if (type.kind.equals("Custom")) return new Json.Opaque(customJson(type).writeJson(value));
        if (value == null) {
            if (type.kind.equals("Struct")) throw fail("Missing LuminPack JSON struct");
            return null;
        }
        if (type.kind.equals("Union")) return writeUnion(type, value);
        Map<?, ?> map = object(value);
        var result = new LinkedHashMap<Json.Name, Object>(type.members.size() + 1);
        if (type.profile.track()) {
            Reference known = written.get(value);
            if (known != null) {
                if (known.type != type) throw fail("A LuminPack reference has more than one type");
                return Map.of(REFERENCE, known.id);
            }
            long id = written.size();
            written.put(value, new Reference(type, value, id));
            result.put(ID, id);
        }
        for (Schema.Field field : type.members) result.put(field.jsonName, writeWire(field.wire, map.get(field.name)));
        return result;
    }

    private LuminPack.CustomCodec customJson(Schema.Contract type) {
        if (!type.customJson || encoding != LuminPack.UTF16)
            throw fail("No LuminPack Custom JSON formatter for this encoding in " + type.id);
        return bindings.custom(type);
    }

    private Object readUnion(Schema.Contract union, Map<?, ?> envelope) {
        long hash = BinaryDocument.checkedInteger(envelope.get("$type"), 0, 0xffff_ffffL);
        if (!envelope.containsKey("$value")) throw fail("Missing LuminPack JSON Union payload");
        Schema.UnionCase item = union.cases.get(hash);
        Object value = envelope.get("$value");
        if (item == null) {
            if (!union.unionRegistration || hash > union.maximumRegisteredTag()) throw fail("Unknown LuminPack JSON Union case");
            return new LuminPack.RegisteredUnionValue((int) hash, bindings.registered(union, (int) hash).readJson(value));
        }
        Object payload = readContract(item.contract(), value);
        return payload == null ? null : new LuminPack.UnionValue(hash, payload);
    }

    Object writeUnion(Schema.Contract union, Object value) {
        var result = new LinkedHashMap<Json.Name, Object>(2);
        if (value instanceof LuminPack.RegisteredUnionValue registered) {
            if (!union.unionRegistration) throw fail("LuminPack Union registration is disabled");
            result.put(TYPE, registered.tag());
            result.put(VALUE, new Json.Opaque(bindings.registered(union, registered.tag()).writeJson(registered.value())));
            return result;
        }
        if (!(value instanceof LuminPack.UnionValue item)) throw fail("Expected a LuminPack JSON Union value");
        Schema.UnionCase active = union.cases.get(item.hash());
        if (active == null) throw fail("Unknown LuminPack JSON Union case");
        if (item.value() == null && active.contract().versioned) return null;
        result.put(TYPE, item.hash());
        result.put(VALUE, writeContract(active.contract(), item.value()));
        return result;
    }

    Object readWire(Schema.Wire wire, Object value) {
        return switch (wire.kind) {
            case SCALAR -> scalar(wire.type, value);
            case STRING -> string(value);
            case CONTRACT -> readContract(wire.contract, value);
            case SEQUENCE -> sequence(wire, value, false);
            case DICTIONARY -> readDictionary(wire, value);
            case NULLABLE -> value == null ? null : readWire(wire.element, value);
            case RECTANGULAR -> rectangle(wire, value, false);
            case PAIR, TUPLE -> tuple(wire, value, false);
            default -> throw fail("Unsupported LuminPack JSON wire descriptor");
        };
    }

    Object writeWire(Schema.Wire wire, Object value) {
        return switch (wire.kind) {
            case SCALAR -> {
                Object scalar = value == null ? BinaryDocument.defaultScalar(wire.type) : scalar(wire.type, value);
                yield scalar instanceof Character character ? character.toString() : scalar;
            }
            case STRING -> string(value);
            case CONTRACT -> writeContract(wire.contract, value);
            case SEQUENCE -> sequence(wire, value, true);
            case DICTIONARY -> writeDictionary(wire, value);
            case NULLABLE -> value == null ? null : writeWire(wire.element, value);
            case RECTANGULAR -> rectangle(wire, value, true);
            case PAIR, TUPLE -> tuple(wire, value, true);
            default -> throw fail("Unsupported LuminPack JSON wire descriptor");
        };
    }

    private Object sequence(Schema.Wire wire, Object value, boolean write) {
        if (value == null) return wire.nullSequenceIsEmpty() ? List.of() : null;
        return sequenceElements(wire.element, Schema.array(value), write);
    }

    private List<Object> sequenceElements(Schema.Wire element, List<?> values, boolean write) {
        checkCollection(values.size());
        var result = new ArrayList<Object>(values.size());
        for (Object item : values) result.add(write ? writeWire(element, item) : readWire(element, item));
        return result;
    }

    Object readPropertyKey(Schema.Wire wire, String name) {
        if (wire.kind == STRING) return string(name);
        int start = name.startsWith("-") ? 1 : 0;
        if (name.length() > 20 || name.length() == start || name.length() > 1 && name.charAt(start) == '0')
            throw fail("Invalid LuminPack JSON integer key");
        for (int i = start; i < name.length(); i++)
            if (name.charAt(i) < '0' || name.charAt(i) > '9') throw fail("Invalid LuminPack JSON integer key");
        return scalar(wire.type, new BigInteger(name));
    }

    String writePropertyKey(Schema.Wire wire, Object key) {
        if (key == null) throw fail("Null LuminPack JSON dictionary key");
        return wire.kind == STRING ? string(key) : scalar(wire.type, key).toString();
    }

    private Object readDictionary(Schema.Wire wire, Object value) {
        if (value == null) return null;
        var result = new LinkedHashMap<Object, Object>();
        if (wire.key.propertyKey() && value instanceof Map<?, ?> object) {
            checkCollection(object.size());
            for (var item : object.entrySet()) result.put(readPropertyKey(wire.key, (String) item.getKey()), readWire(wire.value, item.getValue()));
        } else {
            List<?> pairs = Schema.array(value);
            checkCollection(pairs.size());
            for (Object item : pairs) {
                Object rawKey, rawValue;
                if (item instanceof Map<?, ?> fields) {
                    rawKey = required(fields, "Key");
                    rawValue = required(fields, "Value");
                } else {
                    List<?> pair = Schema.array(item);
                    if (pair.size() != 2) throw fail("Invalid LuminPack JSON dictionary entry");
                    rawKey = pair.get(0);
                    rawValue = pair.get(1);
                }
                Object key = readWire(wire.key, rawKey);
                if (key == null) throw fail("Null LuminPack JSON dictionary key");
                result.put(BinaryDocument.normalizeKey(key), readWire(wire.value, rawValue));
            }
        }
        return result;
    }

    private Object writeDictionary(Schema.Wire wire, Object value) {
        if (value == null) return null;
        Map<?, ?> map = object(value);
        checkCollection(map.size());
        if (wire.key.propertyKey()) {
            var result = new LinkedHashMap<String, Object>(map.size());
            for (var entry : map.entrySet()) {
                String key = writePropertyKey(wire.key, entry.getKey());
                result.put(key, writeWire(wire.value, entry.getValue()));
            }
            return result;
        }
        var result = new ArrayList<Map<String, Object>>(map.size());
        for (var entry : map.entrySet()) {
            if (entry.getKey() == null) throw fail("Null LuminPack JSON dictionary key");
            var pair = new LinkedHashMap<String, Object>(2);
            pair.put("Key", writeWire(wire.key, entry.getKey()));
            pair.put("Value", writeWire(wire.value, entry.getValue()));
            result.add(pair);
        }
        return result;
    }

    static String componentName(Schema.Wire wire, int index) {
        if (wire.kind == PAIR) return index == 0 ? "Key" : "Value";
        return index == 7 ? "Rest" : "Item" + (index + 1);
    }

    private static Object required(Map<?, ?> fields, String name) {
        if (!fields.containsKey(name)) throw fail("Missing LuminPack JSON member " + name);
        return fields.get(name);
    }

    private Object tuple(Schema.Wire wire, Object value, boolean write) {
        int count = wire.elements.size();
        if (write) {
            List<?> items = Schema.array(value);
            if (items.size() != count) throw fail("Invalid LuminPack JSON tuple width");
            var fields = new LinkedHashMap<String, Object>(count);
            for (int i = 0; i < count; i++)
                fields.put(componentName(wire, i), writeWire(wire.elements.get(i), items.get(i)));
            return fields;
        }
        Map<?, ?> fields = object(value);
        var result = new ArrayList<Object>(count);
        for (int i = 0; i < count; i++)
            result.add(readWire(wire.elements.get(i), required(fields, componentName(wire, i))));
        return result;
    }

    private Object rectangle(Schema.Wire wire, Object value, boolean write) {
        if (value == null) return null;
        if (wire.rank < 2 || wire.rank > 32) throw fail("Invalid LuminPack JSON rectangular rank");
        if (!write && value instanceof List<?> rows) {
            var lengths = new ArrayList<>(Collections.nCopies(wire.rank, 0));
            var values = new ArrayList<>();
            readRows(wire, rows, lengths, values, 0, true);
            return BinaryDocument.rectangle(lengths, Collections.nCopies(wire.rank, 0), values);
        }
        Map<?, ?> object = object(value);
        List<?> lengths = Schema.array(object.get("Lengths"));
        List<?> bounds = Schema.array(object.get("LowerBounds"));
        List<?> values = Schema.array(object.get("Values"));
        if (lengths.size() != wire.rank || bounds.size() != wire.rank)
            throw fail("Invalid LuminPack JSON rectangular shape");
        boolean nested = true, empty = false;
        for (int axis = 0; axis < wire.rank; ++axis) {
            int lower = Math.toIntExact(Schema.longValue(bounds.get(axis)));
            int size = Math.toIntExact(Schema.longValue(lengths.get(axis)));
            if (size < 0 || (long) lower + size - 1 > Integer.MAX_VALUE)
                throw fail("Invalid LuminPack JSON rectangular dimension");
            nested &= lower == 0;
            empty |= size == 0;
        }
        if ((empty ? 0 : BinaryDocument.rectangularCount(lengths)) != values.size())
            throw fail("Invalid LuminPack JSON rectangular shape");
        if (write && nested && empty) {
            // A last-axis zero is unambiguous only if all parent axes fit in a UTF-16 document.
            long units = 2;
            for (int axis = wire.rank - 2; axis >= 0; --axis) {
                long size = Schema.longValue(lengths.get(axis));
                units = (units + 1) * size + 1;
                if (size == 0 || units > Integer.MAX_VALUE / 2) {
                    nested = false;
                    break;
                }
            }
        }
        List<Object> items = sequenceElements(wire.element, values, write);
        if (write && nested) return writeRows(lengths, items.iterator(), 0);
        return BinaryDocument.rectangle(lengths, bounds, items);
    }

    private void readRows(Schema.Wire wire, List<?> row, List<Integer> lengths, List<Object> values, int axis, boolean first) {
        if (!first && lengths.get(axis) != row.size()) throw fail("Inconsistent LuminPack JSON rectangular dimensions");
        lengths.set(axis, row.size());
        if (axis + 1 == wire.rank) {
            checkCollection(Math.addExact(values.size(), row.size()));
            for (Object item : row) values.add(readWire(wire.element, item));
        } else {
            for (Object child : row) {
                readRows(wire, Schema.array(child), lengths, values, axis + 1, first);
                first = false;
            }
        }
    }

    private static List<Object> writeRows(List<?> lengths, java.util.Iterator<Object> items, int axis) {
        int length = Math.toIntExact(Schema.longValue(lengths.get(axis)));
        var row = new ArrayList<>(length);
        for (int i = 0; i < length; i++)
            row.add(axis + 1 == lengths.size() ? items.next() : writeRows(lengths, items, axis + 1));
        return row;
    }

    Object scalar(String type, Object value) {
        return switch (type) {
            case "bool" -> BinaryDocument.checkedBoolean(value);
            case "char" -> {
                if (value instanceof Character item) yield item;
                String text = string(value);
                if (text == null || (encoding == LuminPack.UTF8 && text.length() > 2)) throw fail("Invalid LuminPack JSON character");
                yield text.isEmpty() ? '\0' : text.charAt(0);
            }
            case "byte" -> (int) BinaryDocument.checkedInteger(value, 0, 255);
            case "sbyte" -> (int) BinaryDocument.checkedInteger(value, Byte.MIN_VALUE, Byte.MAX_VALUE);
            case "short" -> (int) BinaryDocument.checkedInteger(value, Short.MIN_VALUE, Short.MAX_VALUE);
            case "ushort" -> (int) BinaryDocument.checkedInteger(value, 0, 65535);
            case "int" -> (int) BinaryDocument.checkedInteger(value, Integer.MIN_VALUE, Integer.MAX_VALUE);
            case "uint" -> BinaryDocument.checkedInteger(value, 0, 0xffff_ffffL);
            case "long" -> Schema.longValue(value);
            case "nint" -> schema.nativeBytes == 8 ? Schema.longValue(value) : (long) (int) Schema.longValue(value);
            case "nuint" -> {
                BinaryDocument.checkedUnsigned64(value);
                if (schema.nativeBytes == 4) yield BigInteger.valueOf(Integer.toUnsignedLong(Schema.bigInteger(value).intValue()));
                yield Schema.bigInteger(value);
            }
            case "ulong" -> { BinaryDocument.checkedUnsigned64(value); yield Schema.bigInteger(value); }
            case "float" -> {
                float number = BinaryDocument.number(value).floatValue();
                if (!Float.isFinite(number)) throw fail("Invalid LuminPack JSON float");
                yield number;
            }
            case "double" -> {
                double number = BinaryDocument.number(value).doubleValue();
                if (!Double.isFinite(number)) throw fail("Invalid LuminPack JSON double");
                yield number;
            }
            default -> throw fail("Unsupported LuminPack JSON scalar " + type);
        };
    }

    String string(Object value) {
        if (value == null) return null;
        String text = Schema.string(value);
        if (text.length() > schema.rootProfile.string()) throw fail("LuminPack JSON string limit exceeded");
        return text;
    }

    void checkCollection(int count) {
        if (count > schema.rootProfile.collection()) throw fail("LuminPack JSON collection limit exceeded");
    }
}
