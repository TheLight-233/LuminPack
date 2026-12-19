import assert from "node:assert/strict";
import test from "node:test";
import { createCodec, WireError } from "../dist/index.js";

const profile = { binary: 2, declared: false, jsonEncoding: 1 };
const int = { kind: "scalar", type: "int" };
const string = { kind: "string" };
const utf8 = text => Buffer.from(text, "utf8");

function codec(members, options) {
    return createCodec({
        version: 1, root: "Record",
        contracts: [{ id: "Record", kind: "Record", profile, members }],
    }, options);
}

test("counts dictionary entries independently of their fixed pair width", () => {
    const dictionary = { kind: "dictionary", key: int, value: int };
    const model = codec([{ name: "Map", wire: dictionary }], { limits: { maxCollection: 1 } });
    const value = { Map: new Map([[7, 9]]) };
    assert.equal(Buffer.from(model.writeJson(value, "utf8")).toString(), '{"Map":{"7":9}}');
    for (const key of ["01", "-0", "1e3", "2147483648", "+1"])
        assert.throws(() => model.readJson(utf8(`{"Map":{"${key}":9}}`), "utf8"), WireError);
    assert.deepEqual(model.readJson(model.writeJson(value, "utf8"), "utf8"), value);
    assert.deepEqual(model.readJson(utf8(' { "Map": [ [7, 9] ] }'), "utf8"), value);
    for (const input of ['{"Map":[[7,9],[8,9]]}', '{"Map":[[7,9,8]]}', '{"Map":[[7,9]],"Unknown":[[1,2]]}'])
        assert.throws(() => model.readJson(utf8(input), "utf8"), WireError);
    const nested = codec([{ name: "Map", wire: { ...dictionary, value: { kind: "sequence", element: int } } }],
        { limits: { maxCollection: 1 } });
    assert.throws(() => nested.readJson(utf8(' { "Map": [[7,[1,2]]] }'), "utf8"), WireError);
});

test("uses named components for tuples, pairs and dictionaries with structured keys", () => {
    const pair = { kind: "pair", elements: [int, string] };
    const key = { kind: "tuple", elements: [int, int] };
    const model = codec([{ name: "Items", wire: { kind: "dictionary", key, value: pair } }],
        { limits: { maxCollection: 1 } });
    const value = { Items: new Map([[[1, 2], [3, null]]]) };
    const canonical = '{"Items":[{"Key":{"Item1":1,"Item2":2},"Value":{"Key":3,"Value":null}}]}';
    const shuffled = '{"Items":[{"Value":{"Value":null,"K\\u0065y":3},"Extra":[1],"Key":{"Item2":2,"Item1":1}}]}';
    for (const [encoding, bufferEncoding] of [["utf8", "utf8"], ["utf16", "utf16le"]]) {
        const expected = Buffer.from(canonical, bufferEncoding);
        assert.deepEqual(Buffer.from(model.writeJson(value, encoding)), expected);
        assert.deepEqual(model.readJson(expected, encoding), value);
        assert.deepEqual(model.readJson(Buffer.from(shuffled, bufferEncoding), encoding), value);
    }
    for (const invalid of [canonical.replace(',"Item2":2', ""), canonical.replace(',"Value":null', ""),
        canonical.replace('{"Key":3,"Value":null}', "null"), '{"Items":[{}]}'])
        assert.throws(() => model.readJson(utf8(invalid), "utf8"), WireError);
});

test("preserves nested rectangular rows, hidden dimensions and size limits", () => {
    const wire = { kind: "rectangular", element: int, rank: 2 };
    const model = codec([{ name: "Grid", wire }], { limits: { maxCollection: 4 } });
    for (const [rows, lengths, values] of [
        ["[[1,2],[3,4]]", [2, 2], [1, 2, 3, 4]],
        ["[[],[]]", [2, 0], []],
        ['{"Lengths":[0,2],"LowerBounds":[0,0],"Values":[]}', [0, 2], []],
    ]) {
        const value = { Grid: { lengths, lowerBounds: [0, 0], values } };
        const expected = utf8('{"Grid":' + rows + '}');
        assert.deepEqual(Buffer.from(model.writeJson(value, "utf8")), expected);
        assert.deepEqual(model.readJson(expected, "utf8"), value);
    }
    for (const rows of ["[[1],[2,3]]", "[[],[1]]", "[[1],null]", "[[1,2,3],[4,5,6]]"])
        assert.throws(() => model.readJson(utf8('{"Grid":' + rows + '}'), "utf8"), WireError);
    const large = codec([{ name: "Grid", wire: { ...wire, rank: 3 } }]);
    const value = { Grid: { lengths: [50000, 50000, 0], lowerBounds: [0, 0, 0], values: [] } };
    const text = '{"Grid":{"Lengths":[50000,50000,0],"LowerBounds":[0,0,0],"Values":[]}}';
    assert.deepEqual(Buffer.from(large.writeJson(value, "utf8")), utf8(text));
    assert.deepEqual(large.readJson(utf8(text), "utf8"), value);
});

test("keeps unsigned 64-bit property names exact", () => {
    const wire = { kind: "dictionary", key: { kind: "scalar", type: "ulong" }, value: int };
    const model = codec([{ name: "Map", wire }]);
    const input = utf8('{"Map":{"18446744073709551615":1}}');
    const decoded = model.readJson(input, "utf8");
    assert.equal(decoded.Map.get(18446744073709551615n), 1);
    assert.deepEqual(Buffer.from(model.writeJson(decoded, "utf8")), input);
});

test("uses the same complete heads for ordered UTF-8 and UTF-16 records", () => {
    const model = codec([
        { name: "First", wire: int },
        { name: "Second", wire: int },
        { name: "Third", wire: int },
        { name: "Title", wire: string },
    ]);
    const value = { First: -2147483648, Second: 2147483647, Third: 0, Title: "文字😀" };
    const canonical = '{"First":-2147483648,"Second":2147483647,"Third":0,"Title":"文字😀"}';
    for (const [encoding, bufferEncoding] of [["utf8", "utf8"], ["utf16", "utf16le"]]) {
        const input = Buffer.from(canonical, bufferEncoding);
        assert.deepEqual(model.readJson(input, encoding), value);
        assert.deepEqual(Buffer.from(model.writeJson(value, encoding)), input);
    }
});

test("falls back for aliases, escaping, whitespace and shadowed fields", () => {
    const model = codec([
        { name: "Id", wire: int, oldNames: ["OldId"] },
        { name: "Name", wire: string },
    ]);
    const input = utf8(' { "N\\u0061me": "\\u6587", "OldId": 17, "Unknown": [1] } ');
    assert.deepEqual(model.readJson(input, "utf8"), { Id: 17, Name: "文" });
    assert.deepEqual(model.readJson(utf8('{"Id":"shadowed","Name":"x","Id":-0}'), "utf8"), { Id: -0, Name: "x" });
});

test("keeps the general JSON number grammar and checked array quotas", () => {
    const model = codec([
        { name: "Count", wire: int },
        { name: "Items", wire: { kind: "sequence", element: int } },
    ], { limits: { maxCollection: 2 } });
    assert.deepEqual(model.readJson(utf8('{"Count":1,"Items":[-7,0]}'), "utf8"), { Count: 1, Items: [-7, 0] });
    for (const input of [
        '{"Count":2147483648,"Items":[]}', '{"Count":-2147483649,"Items":[]}',
        '{"Count":1e0,"Items":[]}', '{"Count":01,"Items":[]}', '{"Count":-,"Items":[]}',
        '{"Count":1 "Items":[]}', '{"Count":1,"Items":[0,1,2]}', '{"Count":1,"Items":[0,]}',
        '{"Count":1,"Items":[]}{ }',
    ]) assert.throws(() => model.readJson(utf8(input), "utf8"), WireError);
});

test("keeps BigInt dictionaries, numeric key ordering and own prototype keys", () => {
    const model = codec([{ name: "Items", wire: { kind: "dictionary", key: string, value: { kind: "scalar", type: "ulong" } } }]);
    const value = { Items: new Map([["10", 18446744073709551615n], ["__proto__", 9007199254740993n], ["2", 1n]]) };
    const canonical = '{"Items":{"2":1,"10":18446744073709551615,"__proto__":9007199254740993}}';
    assert.deepEqual(model.readJson(utf8(canonical), "utf8"), value);
    assert.equal(Buffer.from(model.writeJson(value, "utf8")).toString("utf8"), canonical);
});

test("writes exact scalar typed views with the same JSON as arrays", () => {
    const model = codec([
        { name: "Ints", wire: { kind: "sequence", element: int } },
        { name: "Longs", wire: { kind: "sequence", element: { kind: "scalar", type: "long" } } },
        { name: "Floats", wire: { kind: "sequence", element: { kind: "scalar", type: "float" } } },
    ]);
    const values = {
        Ints: Int32Array.of(-2147483648, 2147483647),
        Longs: BigInt64Array.of(-9223372036854775808n, 9223372036854775807n),
        Floats: Float32Array.of(-0, 0.1),
    };
    const expected = { Ints: Array.from(values.Ints), Longs: Array.from(values.Longs), Floats: Array.from(values.Floats) };
    for (const encoding of ["utf8", "utf16"]) {
        const bytes = model.writeJson(values, encoding);
        assert.deepEqual(bytes, model.writeJson(expected, encoding));
        assert.deepEqual(model.readJson(bytes, encoding), expected);
    }
    assert.throws(() => model.writeJson({ ...values, Ints: Uint32Array.of(1) }, "utf8"), WireError);
});

test("uses Custom JSON callbacks once when the contract has no reflected members", () => {
    let reads = 0;
    const model = createCodec({
        version: 1, root: "Opaque",
        contracts: [{ id: "Opaque", kind: "Custom", profile, customJson: true }],
    }, { custom: { Opaque: {
        readBinary: input => input.u8(),
        writeBinary: (output, value) => output.u8(value),
        readJson: value => { reads++; return value; },
        writeJson: value => value,
    } } });
    assert.deepEqual(model.readJson(Buffer.from(' "\\u6587" ', "utf16le"), "utf16"), "文");
    assert.equal(reads, 1);
    assert.equal(Buffer.from(model.writeJson("文", "utf16")).toString("utf16le"), '"文"');
});

test("preserves shared references across numeric-looking object keys in wire order", () => {
    const model = createCodec({ version: 1, root: "Map", contracts: [
        { id: "Node", kind: "Record", profile: { ...profile, trackReferences: true }, members: [] },
    ], rootWire: { kind: "dictionary", key: string, value: { kind: "contract", type: "Node" } } });
    const node = {};
    const value = new Map([["10", node], ["2", node], ["__proto__", node]]);
    for (const encoding of ["utf8", "utf16"]) {
        const bytes = model.writeJson(value, encoding);
        assert.equal(Buffer.from(bytes).toString(encoding === "utf8" ? "utf8" : "utf16le"),
            '{"10":{"$id":0},"2":{"$ref":0},"__proto__":{"$ref":0}}');
        const decoded = model.readJson(bytes, encoding);
        assert.deepEqual([...decoded.keys()], [...value.keys()]);
        assert.equal(decoded.get("10"), decoded.get("2"));
        assert.equal(decoded.get("10"), decoded.get("__proto__"));
    }
});

test("writes scalar struct fields with their declared types and own-property defaults", () => {
    const model = createCodec({ version: 1, root: "Vector", contracts: [
        { id: "Vector", kind: "Struct", profile, members: [
            { name: "X", wire: { kind: "scalar", type: "float" } },
            { name: "Magnitude", wire: { kind: "scalar", type: "ulong" } },
            { name: "Tail", wire: int },
        ] },
    ] });
    const vector = Object.assign(Object.create({ Tail: 99 }), { X: -0, Magnitude: 0xffff_ffff_ffff_ffffn });
    for (const encoding of ["utf8", "utf16"]) {
        const bytes = model.writeJson(vector, encoding);
        assert.equal(Buffer.from(bytes).toString(encoding === "utf8" ? "utf8" : "utf16le"),
            '{"X":-0,"Magnitude":18446744073709551615,"Tail":0}');
    }
    assert.throws(() => model.writeJson({ ...vector, X: Infinity }, "utf8"), WireError);
});

test("rounds ordered decimal scalars like the general JSON reader", () => {
    for (const type of ["float", "double"]) {
        const model = codec([{ name: "Value", wire: { kind: "scalar", type } }]);
        for (const token of ["-0", "-0.00", "0.000000001", "781.08", "-2630.77", "999999999999999",
            "9999999999999999", "1.000000059604644775390625", "-1e-45", "1e+20", "3.40282347e38"]) {
            const expected = type === "float" ? Math.fround(Number(token)) : Number(token);
            for (const [encoding, bufferEncoding] of [["utf8", "utf8"], ["utf16", "utf16le"]]) {
                const bytes = Buffer.from('{"Value":' + token + '}', bufferEncoding);
                assert.ok(Object.is(model.readJson(bytes, encoding).Value, expected), token);
            }
        }
        for (const invalid of ["01", "1.", "1e", "1e999", ".1", "--0", "123456789012345."])
            assert.throws(() => model.readJson(utf8('{"Value":' + invalid + '}'), "utf8"), WireError);
    }
});
