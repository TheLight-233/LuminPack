// Run against the linked Wasm32 module and symbol list from the Burst command-line compiler.
import { readFileSync } from "node:fs";
import assert from "node:assert/strict";

const [modulePath, symbolPath] = process.argv.slice(2);
const symbols = readFileSync(symbolPath, "utf8").split(/\r?\n/);
const memory = new WebAssembly.Memory({ initial: 256 });
const { instance } = await WebAssembly.instantiate(readFileSync(modulePath), { env: { memory } });
instance.exports.__wasm_call_ctors?.();
function kernel(name) {
    const line = symbols.find(s => s.includes("::" + name + "("));
    const fn = instance.exports[line?.split("--").at(-1)];
    assert.equal(typeof fn, "function", name);
    return fn;
}

const capabilities = kernel("Capabilities")();
assert.equal(capabilities, 16, "This contract requires native Burst without SIMD");
const literal8 = kernel("JsonLiteralUtf8"), literal16 = kernel("JsonLiteralUtf16");
const document8 = kernel("JsonDocumentUtf8"), match16 = kernel("JsonMatchUtf16");
const equal = kernel("Equal"), copy = kernel("CopyBooleans"), valid = kernel("ValidateBooleans");
const zero = kernel("IsZeroMagnitude"), invert = kernel("ComplementMagnitude");
const bytes = new Uint8Array(memory.buffer), view = new DataView(memory.buffer);
const end = bytes.length;
const flag = end - 8192;
let checks = 0;
function check(actual, expected) {
    assert.equal(actual, expected);
    checks++;
}

// Pinned match tails end at the last byte of Wasm memory. Invalid back references must not start a copy.
const countMatch = kernel("CountMatch"), expand = kernel("CopyMatch");
bytes.fill(0xa5, end - 512);
expand(end - 512, 256, 0);
expand(end - 512, 0xffffffff, 16);
check(bytes.subarray(end - 512).every(value => value === 0xa5), true);
check(countMatch(0xfffffffc, end - 128, 16), 0);
for (let n = 0; n <= 259; n++) {
    const input = end - n;
    bytes.fill(91, input);
    bytes.fill(91, flag, flag + n);
    check(countMatch(input, flag, n), n);
    if (n > 0) {
        bytes[end - 1] ^= 1;
        check(countMatch(input, flag, n), n - 1);
    }
    for (const period of [1, 3, 8, 17, 33, 64]) {
        for (let j = 0; j < period; j++) bytes[input - period + j] = 1 + j;
        expand(input, n, period);
        for (let j = 0; j < n; j++) check(bytes[input + j], 1 + j % period);
    }
}

// End each new byte or UTF-16 range exactly at the linear-memory limit.
const record = kernel("Utf16Record"), equal16 = kernel("Utf16Equal");
const masked = kernel("MaskedEqual"), writeBody = kernel("JsonWriteUtf8");
const shortString = kernel("JsonShortString"), unescape = kernel("JsonUnescape");
const escaped = kernel("JsonEscaped"), mixed = kernel("JsonMixedUtf8");
// Rejected transfers must not touch a partial, overlapping or overflowing address range.
const transfer = kernel("TransferCollection"), copyRows = kernel("CopyRows");
const grouped = kernel("GroupedLayout");
bytes.fill(0xa5, end - 4096);
for (const op of [0, 1, 2, 3, -1, -2, -4, -8, -16]) {
    check(transfer(end - 2048, end - 2047, 32, op), 0);
    check(transfer(end - 2047, end - 2048, 32, op), 0);
    check(transfer(end - 4096, end - 2048, 0x7fffffff, op), 0);
    check(transfer(0xfffffff8, end - 2048, 32, op), 0);
}
check(copyRows(end - 1024, end - 1023, 32, 2), 0);
check(record(0xfffffff8, 16, end - 2048), 0);
check(grouped(end - 4096, end - 2048, 0x7fffffff, 8, 4, flag, flag, 1), 0);
check(masked(0, 0, 0, 0), 1);
check(bytes.subarray(end - 4096).every(value => value === 0xa5), true);

for (let n = 1; n <= 257; n++) {
    const text = end - 2 * n, out = end - 3 * n - 2049, mask = end - 6145;
    for (let i = 0; i < n; i++) view.setUint16(text + 2 * i, 65 + i % 26, true);
    check(record(text, n, out), 2 * n + 1);
    for (let i = 0; i < n; i++) check(bytes[out + i], 65 + i % 26);
    if (n >= 16 && n <= 128) check(writeBody(text, n, out, 6 * n), n);
    view.setUint16(end - 2, 0x4e00, true);
    check(record(text, n, out), 2 * n);
    check(equal16(out, text, n), 1);
    bytes[out + n] ^= 1;
    check(equal16(out, text, n), 0);
    bytes.fill(255, mask, mask + 2 * n);
    check(masked(text, out, mask, 2 * n), 0);
    bytes[mask + n] &= 254;
    bytes[out + n] &= 254;
    check(masked(text, out, mask, 2 * n), 1);
    check(shortString(text, 2 * n, 0), 0);
    check(unescape(text, 2 * n, out, flag), 0);
    check(escaped(text, 2 * n, 2, flag), 0);
    check(mixed(text, 2 * n, out, n, flag), 0);
}

// End every range at the memory boundary so a speculative full-word tail traps.
for (let n = 0; n <= 288; n++) {
    const p = end - n, q = p - 4097;
    bytes.fill(97, p);
    bytes.fill(97, q, q + n);
    check(literal8(p, n), n);
    check(document8(p, n, flag), -1);
    check(view.getInt32(flag, true), 0);
    check(equal(p, q, n), 1);
    for (let i = 0; i < n; i++) {
        bytes[p + i] = [34, 92, i & 31][i % 3];
        check(literal8(p, n), i);
        check(document8(p, n, flag), i);
        check(equal(p, q, n), 0);
        bytes[p + i] = 0xff;
        check(document8(p, n, flag), -1);
        check(view.getInt32(flag, true), 1);
        bytes[p + i] = 97;
    }
    bytes.fill(0, p);
    if (n >= 16) {
        bytes.fill(0xcc, q - 1, q + n + 1);
        check(valid(p, n), 1);
        check(copy(p, q, n), 1);
        check(equal(p, q, n), 1);
        if ((n & 3) === 0) {
            if (n >= 32) check(zero(p, n), 1);
            check(invert(p, q, n), 1);
            check(bytes.subarray(q, q + n).every(x => x === 255), true);
        }
        bytes[end - 1] = 2;
        check(valid(p, n), 0);
        check(copy(p, q, n), 0);
        check(copy(p, p, n), 0);
        check(bytes[q - 1], 0xcc);
        check(bytes[q + n], 0xcc);
    }

    const a = end - n * 2, b = a - 4097;
    for (let i = 0; i < n; i++) {
        view.setUint16(a + i * 2, 0x015c, true);
        view.setUint16(b + i * 2, 0x015c, true);
    }
    check(literal16(a, n), n);
    check(match16(a, b, n), n);
    for (let i = 0; i < n; i++) {
        view.setUint16(a + i * 2, 92, true);
        check(literal16(a, n), i);
        check(match16(a, b, n), i);
        view.setUint16(a + i * 2, 0x0122, true);
        check(match16(a, b, n), -1);
        view.setUint16(a + i * 2, 0x015c, true);
    }
}
const ascii = kernel("AsciiEncode");
for (let n = 4; n <= 32; n++) {
    const p = end - 2 * n, q = p - 4097;
    for (let i = 0; i < n; i++) view.setUint16(p + 2 * i, 65 + i % 25, true);
    check(ascii(p, n, q, 1), 1);
    for (let i = 0; i < n; i++) check(bytes[q + i], 65 + i % 25);
    for (let i = 0; i < n; i++) {
        bytes.fill(0xcc, q - 1, q + n + 1);
        for (const invalid of [0, 31, 34, 92, 128, 0x0122, 0xd800, 0xffff]) {
            view.setUint16(p + 2 * i, invalid, true);
            check(ascii(p, n, q, 1), 0);
            check(bytes.subarray(q - 1, q + n + 1).every(x => x === 0xcc), true);
        }
        view.setUint16(p + 2 * i, 65, true);
    }
}
// Exercise eight-byte transfers with a real 32-bit pointer width and every misalignment.
const digits = kernel("JsonDigits"), hash = kernel("XxHash3Accumulate");
const input = end - 2048, secret = input - 193, lanes = input - 512;
for (let i = secret; i < end; i++) bytes[i] = (i * 109 + 71) & 255;
for (const n of [241, 1024, 1025, 2048]) {
    bytes.fill(0x39, lanes, lanes + 64);
    check(hash(end - n, n, secret, lanes), 1);
    for (let offset = 1; offset <= 8; offset++) {
        const target = lanes + 80 + offset;
        bytes.fill(0xcc, target - 1, target + 65);
        bytes.fill(0x39, target, target + 64);
        check(hash(end - n, n, secret, target), 1);
        check(bytes[target - 1], 0xcc);
        check(bytes[target + 64], 0xcc);
        for (let i = 0; i < 64; i++) check(bytes[target + i], bytes[lanes + i]);
    }
}
bytes.set(new TextEncoder().encode("9182736450918273"), end - 16);
for (let offset = 1; offset <= 8; offset++) {
    const target = flag + offset;
    bytes.fill(0xcc, target - 1, target + 9);
    check(digits(end - 16, 16, -1, target), 1);
    check(view.getBigUint64(target, true), 9182736450918273n);
    check(bytes[target - 1], 0xcc);
    check(bytes[target + 8], 0xcc);
}
// Put the last complete padded record or field at the end of the Wasm memory.
const padded = kernel("PaddedPairs"), interleave = kernel("InterleavedPairs");
for (const stride of [4, 8, 16]) {
    const key = stride / 2, value = key - 1, width = key + value;
    for (let count = 1; count <= 129; count++) {
        const storage = end - stride * count, wire = storage - width * count - 3;
        const restored = wire - stride * count - 3;
        for (let i = storage; i < end; i++) bytes[i] = (i * 17 + 59) & 255;
        bytes.fill(0xcc, restored - 1, storage);
        check(padded(storage, wire, count, stride, 0, key, key + 1, value, 0), 1);
        check(padded(wire, restored, count, stride, 0, key, key + 1, value, 1), 1);
        for (let i = 0; i < count * width; i++) {
            const field = i + Math.floor(i / width) + (i % width >= key ? 1 : 0);
            check(bytes[wire + i], bytes[storage + field]);
            check(bytes[restored + field], bytes[storage + field]);
        }
        for (const guard of [restored - 1, restored + stride * count, wire - 1, wire + width * count])
            check(bytes[guard], 0xcc);
    }
}
for (const width of [1, 2, 4, 8]) {
    for (let count = 1; count <= 129; count++) {
        const n = width * count, wire = end - n * 2, keys = wire - n - 1, values = keys - n - 1;
        for (let i = wire; i < end; i++) bytes[i] = (i * 117 + 59) & 255;
        const reference = bytes.slice(wire);
        bytes.fill(0xcc, values - 1, wire);
        const done = interleave(wire, keys, values, count, width, 1);
        check(done, Math.floor(n / 4) * 4 / width);
        for (let i = 0; i < n; i++) {
            const p = i + Math.floor(i / width) * width;
            check(bytes[keys + i], i < done * width ? reference[p] : 0xcc);
            check(bytes[values + i], i < done * width ? reference[p + width] : 0xcc);
        }
        for (const guard of [values - 1, keys - 1, wire - 1]) check(bytes[guard], 0xcc);
        bytes.fill(0xcc, wire);
        check(interleave(wire, keys, values, count, width, 0), done);
        for (let i = 0; i < 2 * n; i++) check(bytes[wire + i], i < 2 * done * width ? reference[i] : 0xcc);
    }
}
console.log("Passed", checks, "native Burst Wasm32 checks with capability mask", capabilities);
