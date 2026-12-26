import { WireError } from "./binary.ts";

export class JsonNumber {
    readonly text: string;

    constructor(text: string) { this.text = text; }
}

export type JsonValue = null | boolean | string | JsonNumber | JsonValue[] | JsonObject;
export interface JsonObject { [name: string]: JsonValue; }

export function put<T>(object: Record<string, T>, key: string, value: T): void {
    if (key === "__proto__")
        Object.defineProperty(object, key, { value, writable: true, enumerable: true, configurable: true });
    else object[key] = value;
}

export function jsonObject(value: JsonValue): JsonObject {
    if (value === null || typeof value !== "object" || Array.isArray(value) || value instanceof JsonNumber)
        throw new WireError("Expected a LuminPack JSON object.");
    return value;
}

export function jsonArray(value: JsonValue, max: number): JsonValue[] {
    if (!Array.isArray(value) || value.length > max) throw new WireError("Invalid LuminPack JSON array.");
    return value;
}

const decimalPowers = [1, 10, 100, 1000, 10000, 100000, 1000000, 10000000, 100000000, 1000000000];

export const orderedJsonMiss = Symbol("LuminPack ordered JSON fallback");


/** A bounded cursor for the canonical heads emitted by the contract. */
export class OrderedJsonCursor {
    private readonly numberPattern = /-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?/y;
    private position = 0;

    private readonly words?: DataView;

    constructor(private readonly text: string, private readonly maxDepth: number, private readonly maxString = 2147483647,
        private readonly maximumCount = 2147483647, utf8?: Uint8Array) {
        // Strict UTF-8 has one byte per UTF-16 unit only for ASCII. Shared
        // buffers must keep using the decoded snapshot.
        if (utf8 && utf8.byteLength === text.length && utf8.buffer instanceof ArrayBuffer)
            this.words = new DataView(utf8.buffer, utf8.byteOffset, utf8.byteLength);
    }

    head(token: string, first: number, last: number): void {
        const view = this.words;
        if (!view) return this.expect(token);
        const p = this.position, end = p + token.length;
        if (end > view.byteLength || view.getUint32(p, true) !== first ||
            view.getUint32(end - 4, true) !== last) throw orderedJsonMiss;
        this.position = end;
    }

    longHead(token: string, first: number, second: number, third: number, last: number): void {
        const view = this.words;
        if (!view) return this.expect(token);
        const p = this.position, end = p + token.length;
        if (end > view.byteLength || view.getUint32(p, true) !== first ||
            view.getUint32(p + 4, true) !== second || (token.length > 12 && view.getUint32(p + 8, true) !== third) ||
            view.getUint32(end - 4, true) !== last) throw orderedJsonMiss;
        this.position = end;
    }

    consume(token: string): boolean {
        if (token.length === 1) {
            if (this.text.charCodeAt(this.position) !== token.charCodeAt(0)) return false;
            this.position++;
            return true;
        }
        if (!this.text.startsWith(token, this.position)) return false;
        this.position += token.length;
        return true;
    }

    expect(token: string): void {
        if (token.length === 1 ? this.text.charCodeAt(this.position) !== token.charCodeAt(0) :
            !this.text.startsWith(token, this.position)) throw orderedJsonMiss;
        this.position += token.length;
    }

    depth(depth: number): void {
        if (depth > this.maxDepth) throw orderedJsonMiss;
    }

    end(): void {
        if (this.position !== this.text.length) throw orderedJsonMiss;
    }

    string(): string {
        if (this.text.charCodeAt(this.position) !== 34) throw orderedJsonMiss;
        const start = this.position + 1;
        for (let end = start; end < this.text.length; end++) {
            const code = this.text.charCodeAt(end);
            if (code === 34) {
                this.position = end + 1;
                return this.text.slice(start, end);
            }
            if (code === 92 || code < 32) throw orderedJsonMiss;
        }
        throw orderedJsonMiss;
    }

    miss(): never { throw orderedJsonMiss; }
    count(index: number): void { if (index >= this.maximumCount) throw orderedJsonMiss; }
    countKey(map: Map<string, unknown>, key: string): void {
        if (map.size >= this.maximumCount && !map.has(key)) throw orderedJsonMiss;
    }
    key(value: string): void { if (value.length > this.maxString) throw orderedJsonMiss; }
    checkedString(): string | null {
        if (this.consume("null")) return null;
        const value = this.string();
        if (value.length > this.maxString) throw orderedJsonMiss;
        return value;
    }

    boolean(): boolean {
        if (this.consume("true")) return true;
        this.expect("false");
        return false;
    }

    byte(): number {
        const n = this.int32();
        if (n < 0 || n > 255) throw orderedJsonMiss;
        return n;
    }

    long(): bigint {
        const start = this.position;
        let cursor = start;
        const negative = this.text.charCodeAt(cursor) === 45;
        if (negative) cursor++;
        const first = cursor;
        let value = 0;
        for (; cursor - first < 15; cursor++) {
            const digit = this.text.charCodeAt(cursor) - 48;
            if (!(digit >= 0 && digit <= 9)) break;
            if (cursor > first && value === 0) throw orderedJsonMiss;
            value = value * 10 + digit;
        }
        const next = this.text.charCodeAt(cursor);
        if (cursor > first && (next === 44 || next === 125 || next === 93 || next === 34 || cursor === this.text.length)) {
            this.position = cursor;
            return BigInt(negative ? -value : value);
        }
        const token = this.number();
        if (/[.eE]/.test(token)) throw orderedJsonMiss;
        const n = BigInt(token);
        if (BigInt.asIntN(64, n) !== n) throw orderedJsonMiss;
        return n;
    }

    number(): string {
        this.numberPattern.lastIndex = this.position;
        const match = this.numberPattern.exec(this.text);
        if (!match) throw orderedJsonMiss;
        this.position = this.numberPattern.lastIndex;
        return match[0];
    }

    floating(single: boolean): number {
        const start = this.position;
        let cursor = start;
        const negative = this.text.charCodeAt(cursor) === 45;
        if (negative) cursor++;
        let digit = this.text.charCodeAt(cursor) - 48;
        if (!(digit >= 0 && digit <= 9)) throw orderedJsonMiss;
        let value = digit;
        cursor++;
        if (value !== 0) {
            while ((digit = this.text.charCodeAt(cursor) - 48) >= 0 && digit <= 9 && cursor - start < 16) {
                value = value * 10 + digit;
                cursor++;
            }
        }
        let places = 0;
        if (this.text.charCodeAt(cursor) === 46) {
            const point = ++cursor;
            while ((digit = this.text.charCodeAt(cursor) - 48) >= 0 && digit <= 9 && cursor - start < 16) {
                value = value * 10 + digit;
                cursor++;
            }
            places = cursor - point;
            if (places === 0 && cursor - start < 16) throw orderedJsonMiss;
        }
        const next = this.text.charCodeAt(cursor);
        // Up to 15 digits and these powers of ten are exactly representable in binary64.
        // Their quotient has the same single rounding as parsing the decimal token.
        if (cursor - start <= 15 && places < decimalPowers.length && next !== 69 && next !== 101) {
            this.position = cursor;
            value /= decimalPowers[places];
            if (negative) value = -value;
        } else {
            value = Number(this.number());
        }
        const result = single ? Math.fround(value) : value;
        if (!Number.isFinite(result)) throw orderedJsonMiss;
        return result;
    }

    // A canonical Union head carries one unsigned decimal hash. Leave
    // whitespace, escapes and alternative field order to the manifest reader.
    unionHash(): number {
        this.expect('{"$type":');
        let cursor = this.position;
        let hash = this.text.charCodeAt(cursor++) - 48;
        if (!(hash >= 1 && hash <= 9)) throw orderedJsonMiss;
        for (;;) {
            const digit = this.text.charCodeAt(cursor) - 48;
            if (!(digit >= 0 && digit <= 9)) break;
            hash = hash * 10 + digit;
            if (hash > 0xffffffff) throw orderedJsonMiss;
            cursor++;
        }
        this.position = cursor;
        this.expect(',"$value":');
        return hash;
    }

    int32(): number {
        let cursor = this.position;
        const negative = this.text.charCodeAt(cursor) === 45;
        if (negative) cursor++;
        const first = this.text.charCodeAt(cursor) - 48;
        if (!(first >= 0 && first <= 9)) throw orderedJsonMiss;
        let number = first;
        cursor++;
        if (number !== 0) {
            for (;;) {
                const digit = this.text.charCodeAt(cursor) - 48;
                if (!(digit >= 0 && digit <= 9)) break;
                number = number * 10 + digit;
                if (number > 2147483648) throw orderedJsonMiss;
                cursor++;
            }
        }
        if (!negative && number === 2147483648) throw orderedJsonMiss;
        this.position = cursor;
        return negative ? -number : number;
    }
}

/** Retains number lexemes until the member codec knows their CLR width. */
export function parseJson(text: string, maxDepth: number, maxCollection: number, keyOrder?: WeakMap<object, string[]>, possiblePairs?: Set<JsonValue[]>): JsonValue {
    let index = 0;
    const number = /-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?/y;
    const bad = () => { throw new WireError("Invalid LuminPack JSON document."); };

    function space(): void {
        while (index < text.length) {
            const c = text.charCodeAt(index);
            if (c !== 32 && c !== 10 && c !== 13 && c !== 9) return;
            index++;
        }
    }

    function string(): string {
        const start = index++;
        let escaped = false;
        while (index < text.length) {
            const c = text.charCodeAt(index++);
            if (c === 34) {
                if (!escaped) return text.slice(start + 1, index - 1);
                try { return JSON.parse(text.slice(start, index)) as string; }
                catch { bad(); }
            }
            if (c === 92) { escaped = true; index++; }
            else if (c < 32) bad();
        }
        return bad();
    }

    function value(depth: number, arrayElement = false): JsonValue {
        space();
        const c = text[index];
        if (c === '"') return string();
        if (c === "{" || c === "[") {
            if (depth > maxDepth) throw new WireError("LuminPack JSON nesting exceeds its limit.");
            index++;
            space();
            if (c === "[") {
                const items: JsonValue[] = [];
                if (text[index] === "]") { index++; return items; }
                do {
                    if (items.length >= maxCollection) {
                        if (!possiblePairs || !arrayElement || items.length !== 1)
                            throw new WireError("LuminPack JSON array exceeds its limit.");
                        possiblePairs.add(items);
                    }
                    items.push(value(depth + 1, true));
                    space();
                    if (text[index] === "]") { index++; return items; }
                } while (text[index++] === ",");
                return bad();
            }
            const object: JsonObject = {};
            let keys: string[] | undefined;
            if (text[index] === "}") { index++; return object; }
            do {
                space();
                if (text[index] !== '"') return bad();
                const key = string();
                space();
                if (text[index++] !== ":") return bad();
                // JavaScript moves index properties ahead of earlier keys. Retain source order only
                // when that can change the order in which a reference definition is visited.
                if (keyOrder && !keys && key.charCodeAt(0) >= 48 && key.charCodeAt(0) <= 57) {
                    const index = Number(key) >>> 0;
                    if (index !== 0xffff_ffff && String(index) === key) {
                        keys = Object.keys(object);
                        keyOrder.set(object, keys);
                    }
                }
                if (keys && !Object.prototype.hasOwnProperty.call(object, key)) keys.push(key);
                put(object, key, value(depth + 1));
                space();
                if (text[index] === "}") { index++; return object; }
            } while (text[index++] === ",");
            return bad();
        }
        if (text.startsWith("true", index)) { index += 4; return true; }
        if (text.startsWith("false", index)) { index += 5; return false; }
        if (text.startsWith("null", index)) { index += 4; return null; }
        number.lastIndex = index;
        const match = number.exec(text);
        if (match === null) return bad();
        index = number.lastIndex;
        return new JsonNumber(match[0]);
    }

    const result = value(1);
    space();
    if (index !== text.length) return bad();
    return result;
}

export function stringifyJson(value: JsonValue, encodedNames: ReadonlyMap<string, string>): string {
    const parts: string[] = [];
    function append(item: JsonValue): void {
        if (item instanceof JsonNumber) {
            parts.push(item.text);
        } else if (item === null || typeof item !== "object") {
            parts.push(JSON.stringify(item));
        } else if (Array.isArray(item)) {
            parts.push("[");
            for (let index = 0; index < item.length; index++) {
                if (index !== 0) parts.push(",");
                append(item[index]);
            }
            parts.push("]");
        } else {
            parts.push("{");
            let first = true;
            for (const name of Object.keys(item)) {
                if (!first) parts.push(",");
                first = false;
                parts.push(encodedNames.get(name) ?? JSON.stringify(name) + ":");
                append(item[name]);
            }
            parts.push("}");
        }
    }
    append(value);
    return parts.join("");
}
