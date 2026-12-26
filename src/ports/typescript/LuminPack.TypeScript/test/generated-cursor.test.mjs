import assert from "node:assert/strict";
import test from "node:test";
import { BinaryReader, BinaryWriter, WireError, readString, writeString } from "../dist/binary.js";
import { OrderedJsonCursor, orderedJsonMiss } from "../dist/json.js";
import { JsonByteOutput } from "../dist/json-output.js";
import { formatJsonNumber } from "../dist/json-number.js";
import { readScalars, writeScalar, writeScalars } from "../dist/scalar.js";

const miss = error => error === orderedJsonMiss;
const output = () => new JsonByteOutput(16, 1024, () => null);
const cursor = (text, bytes) => new OrderedJsonCursor(text, 16, 1024, 1024, bytes);

test("checks every byte of generated property heads before advancing", () => {
    for (let n = 4; n <= 16; n++) {
        const token = ',"' + "x".repeat(n - 4) + '":';
        const head = Buffer.from(token);
        const first = head.readUInt32LE(), last = head.readUInt32LE(n - 4);
        const second = n > 8 ? head.readUInt32LE(4) : 0;
        const third = n > 12 ? head.readUInt32LE(8) : 0;
        const read = r => n <= 8 ? r.head(token, first, last) : r.longHead(token, first, second, third, last);
        const writer = output();
        writer.ascii("a".repeat(1023));
        if (n <= 8) writer.head(first, last, n);
        else writer.longHead(first, second, third, last, n);
        assert.deepEqual(Buffer.from(writer.finish().subarray(1023)), head);
        const bytes = Buffer.concat([Buffer.alloc(3), head, Buffer.alloc(4)]).subarray(3, 3 + n);
        for (const view of [bytes, undefined]) {
            const r = cursor(token, view);
            read(r);
            r.end();
        }
        for (let i = 0; i < n; i++) {
            const changed = Buffer.from(bytes);
            changed[i] ^= 1;
            for (const view of [changed, bytes.subarray(0, i)]) {
                const text = view.toString();
                const r = cursor(text, view);
                assert.throws(() => read(r), miss);
                r.expect(text);
                r.end();
            }
        }
        const shared = new Uint8Array(new SharedArrayBuffer(n));
        shared.set(bytes);
        const snapshot = cursor(token, shared);
        shared.fill(0);
        read(snapshot);
        snapshot.end();
    }
});

test("accepts only unsigned canonical Union heads on the ordered path", () => {
    for (const value of ["1", "2063204627", "4294967294"]) {
        const r = cursor('{"$type":' + value + ',"$value":');
        assert.equal(r.unionHash(), Number(value));
        r.end();
    }
    for (const value of ["", "-1", "0", "01", "+1", "1e3", "4294967296", "18446744073709551615"]) {
        assert.throws(() => cursor('{"$type":' + value + ',"$value":').unionHash(), miss);
    }
    assert.throws(() => cursor('{"$type":1,"other":').unionHash(), miss);
});

test("writes bounded decimal groups and preserves Single rounding and signed zero", () => {
    const writer = output(), head = Buffer.from('{"x":');
    const first = head.readUInt32LE(), last = head.readUInt32LE(1);
    for (const n of [-2147483648, -100000000, -10000, 0, 9999, 10000, 10001, 99999999, 100000000, 2147483647]) {
        writer.int(n);
        assert.equal(Buffer.from(writer.finish()).toString(), String(n));
        writer.reset();
    }
    for (const n of [-0, -0.01, 0.01, 0.2, -1.0001, 23.05, 0.0001, 9999.99, 10000, 16777215, -16777215,
        16777216, 1e-45, 3.4028234e38, ...Array.from({ length: 10000 }, (_, i) => i)]) {
        writer.floatField(first, last, head.length, n);
        assert.equal(Buffer.from(writer.finish()).toString(), '{"x":' + formatJsonNumber(Math.fround(n), true));
        writer.reset();
    }
    for (const n of [undefined, "0", null, NaN, Infinity, -Infinity])
        assert.throws(() => writer.floatField(first, last, 5, n), WireError);
});

test("checks aligned and unaligned integer blocks and short Latin-1 candidates", () => {
    for (const n of [NaN, 1.5, "1", 256, -1]) assert.throws(() => writeScalar(new BinaryWriter(), "byte", n, 8), WireError);
    for (let offset = 0; offset < 4; offset++) {
        const writer = new BinaryWriter(1);
        for (let i = 0; i < offset; i++) writer.u8(7);
        const values = [-2147483648, -1, 0, 2147483647];
        writeScalars(writer, values, "int", 8);
        const bytes = writer.finish().subarray(offset);
        assert.deepEqual(readScalars(new BinaryReader(bytes), values.length, "int", 8), values);
        assert.throws(() => readScalars(new BinaryReader(bytes.subarray(1)), values.length, "int", 8), WireError);
        for (const n of [-2147483649, 2147483648, NaN, 1.2, null, true]) {
            const out = new BinaryWriter();
            out.reserve(offset);
            assert.throws(() => writeScalars(out, [n], "int", 8), WireError);
            assert.throws(() => writeScalar(out, "int", n, 8), WireError);
        }
    }
    for (let length = 1; length <= 17; length++) {
        for (let i = 0; i < length; i++) {
            for (const unit of ["\u0000", "\u00ff", "\u0100", "\ud800"]) {
                const text = "X".repeat(i) + unit + "b".repeat(length - i - 1);
                const small = new BinaryWriter(1), large = new BinaryWriter();
                writeString(small, text, 2);
                writeString(large, text, 2);
                assert.deepEqual(large.finish(), small.finish());
                assert.equal(readString(new BinaryReader(large.finish()), 2), text);
            }
        }
    }
});
