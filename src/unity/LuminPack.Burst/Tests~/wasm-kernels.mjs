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
console.log("Passed", checks, "native Burst Wasm32 checks with capability mask", capabilities);
