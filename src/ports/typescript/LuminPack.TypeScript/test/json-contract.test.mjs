import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { createJsonContractAdapter } from "../dist/index.js";

const fixture = readFileSync(new URL("../../../../../tests/LuminPack.Tests.JsonAdapters/Fixtures/public-envelope.json", import.meta.url), "utf8").trim();

test("projects the shared public envelope through JavaScript JSON", () => {
    const adapter = createJsonContractAdapter(
        model => ({
            items: model.scores.map(score => score === null ? null : { kind: "score", scores: { 42: score } }),
            tail: model.tail,
        }),
        contract => ({
            scores: contract.items.map(item => {
                if (item === null) return null;
                if (item.kind !== "score") throw new TypeError("Unknown public case.");
                return item.scores[42];
            }),
            tail: contract.tail,
        }),
    );
    const model = adapter.parse(fixture);
    assert.deepEqual(model, { scores: [7, null], tail: 9 });
    assert.equal(adapter.stringify(model), fixture);
    assert.throws(() => adapter.parse(fixture.replace('"score"', '"unknown"')), /Unknown public case/);
    assert.throws(() => adapter.parse(fixture + " {}"), SyntaxError);
});

test("requires a JSON value and lets the mapping handle explicit nulls", () => {
    const identity = createJsonContractAdapter(value => value, value => value);
    assert.equal(identity.parse("null"), null);
    assert.equal(identity.stringify(null), "null");
    assert.throws(() => identity.stringify(undefined), /must produce a JSON value/);
});
