import { WireError, encodeUtf8 } from "./binary.ts";
import { scalarCollectionView } from "./scalar.ts";
import { formatJsonNumber, jsonNumberCapacity, writeFloat32Bytes } from "./json-number.ts";

// A negative BigInt literal applies unary minus. Compute it once per module.
const minInt32 = -2147483648n;

// Words are written little-endian on every host. Padded groups always have
// four digits, while the leading group omits zero padding.
const digitHeads = new Uint32Array(10000);
const digitWidths = new Uint8Array(10000);
const quadWords = new Uint32Array(10000);
for (let i = 0; i < 10000; i++) {
    let n = i, word = 0;
    for (let shift = 24; shift >= 0; shift -= 8) {
        word |= (48 + n % 10) << shift;
        n = Math.trunc(n / 10);
    }
    const length = i < 10 ? 1 : i < 100 ? 2 : i < 1000 ? 3 : 4;
    digitHeads[i] = word >>> ((4 - length) * 8);
    digitWidths[i] = length;
    quadWords[i] = word;
}

/** Operation-local UTF-8 cursor. The returned document owns its bytes. */
export class JsonByteOutput {
    private bytes = new Uint8Array(1024);
    private words = new DataView(this.bytes.buffer);
    private position = 0;

    constructor(private readonly maxDepth: number, private readonly maxCollection: number,
        readonly zero: (type: string, ordinal: number) => unknown) {}

    invalid(): never { throw new WireError("Invalid value for the generated LuminPack contract."); }
    depth(d: number): void { if (d > this.maxDepth) throw new WireError("LuminPack JSON nesting exceeds its limit."); }
    object(x: unknown): Record<string, unknown> {
        if (x === null || typeof x !== "object" || Array.isArray(x) || x instanceof Map) return this.invalid();
        return x as Record<string, unknown>;
    }
    items(x: unknown, scalar: string): ArrayLike<unknown> {
        const values = Array.isArray(x) ? x : scalarCollectionView(x, scalar, 8);
        if (!values || values.length > this.maxCollection) return this.invalid();
        return values;
    }
    entries(x: unknown): Map<unknown, unknown> {
        if (!(x instanceof Map) || x.size > this.maxCollection) return this.invalid();
        return x;
    }
    text(x: unknown): void {
        if (x === null) { this.ascii("null"); return; }
        if (typeof x !== "string") return this.invalid();
        this.room(x.length + 2);
        const start = this.position;
        this.bytes[this.position++] = 34;
        for (let i = 0; i < x.length; i++) {
            const code = x.charCodeAt(i);
            if (code < 32 || code === 34 || code === 92 || code >= 128) {
                this.position = start;
                this.push(JSON.stringify(x));
                return;
            }
            this.bytes[this.position++] = code;
        }
        this.bytes[this.position++] = 34;
    }
    bool(x: unknown): void {
        if (typeof x !== "boolean") return this.invalid();
        this.ascii(x ? "true" : "false");
    }
    byte(x: unknown): void {
        if (typeof x !== "number" || x < 0 || x > 255) return this.invalid();
        this.int(x);
    }
    long(x: unknown): void {
        if (typeof x !== "bigint" || BigInt.asIntN(64, x) !== x) return this.invalid();
        if (x >= minInt32 && x <= 2147483647n) this.int(Number(x));
        else this.ascii(String(x));
    }

    private room(n: number): void {
        if (n <= this.bytes.length - this.position) return;
        const grown = new Uint8Array(Math.max(this.bytes.length * 2, this.position + n));
        grown.set(this.bytes.subarray(0, this.position));
        this.bytes = grown;
        this.words = new DataView(grown.buffer);
    }

    // Short property heads are packed into two compile-time constants by Codegen.
    head(first: number, last: number, length: number): void {
        this.room(length);
        const p = this.position;
        this.words.setUint32(p, first, true);
        if (length !== 4) this.words.setUint32(p + length - 4, last, true);
        this.position += length;
    }

    // Three or four overlapping words cover nine to sixteen literal bytes.
    longHead(first: number, second: number, third: number, last: number, length: number): void {
        this.room(length);
        const p = this.position;
        this.words.setUint32(p, first, true);
        this.words.setUint32(p + 4, second, true);
        if (length > 12) this.words.setUint32(p + 8, third, true);
        this.words.setUint32(p + length - 4, last, true);
        this.position = p + length;
    }

    // Small integral Single values are exact after conversion to binary32.
    // Signed zero and fractional values stay on the usual formatting path.
    floatField(first: number, last: number, length: number, value: unknown): void {
        if (typeof value === "number" && (value | 0) === value && value >= 0 && value < 10000 && !Object.is(value, -0)) {
            this.room(length + 4);
            const p = this.position;
            this.words.setUint32(p, first, true);
            this.words.setUint32(p + length - 4, last, true);
            this.words.setUint32(p + length, digitHeads[value], true);
            this.position = p + length + digitWidths[value];
            return;
        }
        this.head(first, last, length);
        this.float(value, true);
    }

    literal(bytes: Uint8Array): void {
        this.room(bytes.length);
        this.bytes.set(bytes, this.position);
        this.position += bytes.length;
    }

    ascii(text: string): void {
        this.room(text.length);
        for (let i = 0; i < text.length; i++) this.bytes[this.position++] = text.charCodeAt(i);
    }

    token(value: number): void {
        this.room(1);
        this.bytes[this.position++] = value;
    }

    // Writers may pass quoted Unicode text and custom JSON through the same sink.
    push(...texts: string[]): void {
        for (const text of texts) {
            this.room(text.length);
            const start = this.position;
            let i = 0;
            for (; i < text.length; i++) {
                const ch = text.charCodeAt(i);
                if (ch >= 128) break;
                this.bytes[this.position++] = ch;
            }
            if (i !== text.length) {
                const tail = encodeUtf8(text.slice(i));
                this.room(tail.length);
                this.bytes.set(tail, start + i);
                this.position += tail.length;
            }
        }
    }

    int(value: unknown): void {
        if (typeof value !== "number" || (value | 0) !== value) throw new WireError("Expected a LuminPack Int32.");
        this.room(11);
        let x = value;
        if (x < 0) { this.bytes[this.position++] = 45; x = -x; }
        this.magnitude(x);
    }

    // The caller reserves the entire number including space for a four-byte
    // head. Unused high bytes are overwritten or excluded by finish().
    private magnitude(x: number): void {
        const p = this.position;
        if (x < 10000) {
            this.words.setUint32(p, digitHeads[x], true);
            this.position = p + digitWidths[x];
            return;
        }
        const high = Math.trunc(x / 10000);
        const low = quadWords[x - high * 10000];
        if (high < 10000) {
            const q = p + digitWidths[high];
            this.words.setUint32(p, digitHeads[high], true);
            this.words.setUint32(q, low, true);
            this.position = q + 4;
        } else {
            const top = Math.trunc(high / 10000);
            const q = p + digitWidths[top];
            this.words.setUint32(p, digitHeads[top], true);
            this.words.setUint32(q, quadWords[high - top * 10000], true);
            this.words.setUint32(q + 4, low, true);
            this.position = q + 8;
        }
    }

    float(value: unknown, single: boolean): void {
        if (typeof value !== "number") throw new WireError("Expected a LuminPack floating-point value.");
        const x = single ? Math.fround(value) : value;
        if ((x | 0) === x && Math.abs(x) < 16777216 && !Object.is(x, -0)) {
            this.room(9);
            if (x < 0) this.bytes[this.position++] = 45;
            this.magnitude(Math.abs(x));
            return;
        }
        this.writeDecimal(x, single);
    }

    private writeDecimal(x: number, single: boolean): void {
        const magnitude = Math.abs(x);
        if (single && magnitude >= 0.0001 && magnitude < 1000000) {
            // Use the same exact round-trip and significant-digit limits as shortDecimal.
            for (let decimals = 2; decimals <= 4; decimals += 2) {
                let scaled = Math.trunc(magnitude * (decimals === 2 ? 100 : 10000) + 0.5);
                if (scaled === 0 || Math.fround(scaled * (decimals === 2 ? 0.01 : 0.0001)) !== magnitude) continue;
                let places = decimals;
                while (scaled % 10 === 0) { scaled /= 10; places--; }
                if (scaled >= 1000000 || places < 0) break;
                this.room(16);
                if (x < 0) this.bytes[this.position++] = 45;
                const divisor = [1,10,100,1000,10000][places];
                // The six-digit bound keeps the quotient within Int32.
                this.magnitude((scaled / divisor) | 0);
                if (places) {
                    this.bytes[this.position++] = 46;
                    const tail = quadWords[scaled % divisor] >>> (8 * (4 - places));
                    this.words.setUint32(this.position, tail, true);
                    this.position += places;
                }
                return;
            }
        }
        if (single) {
            this.room(jsonNumberCapacity);
            this.position += writeFloat32Bytes(x, this.bytes, this.position);
        } else this.ascii(formatJsonNumber(x, false));
    }

    finish(): Uint8Array { return this.bytes.slice(0, this.position); }
    reset(): boolean { this.position = 0; return this.bytes.length <= 1048576; }
}
