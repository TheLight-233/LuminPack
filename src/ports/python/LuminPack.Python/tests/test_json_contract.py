from pathlib import Path
import unittest

from luminpack import JsonContractAdapter


FIXTURE = (Path(__file__).resolve().parents[3] / "tests" / "LuminPack.Tests.JsonAdapters" /
           "Fixtures" / "public-envelope.json").read_bytes().strip()


def to_contract(model):
    return {
        "items": [None if score is None else {"kind": "score", "scores": {"42": score}}
                  for score in model["scores"]],
        "tail": model["tail"],
    }


def from_contract(contract):
    scores = []
    for item in contract["items"]:
        if item is None:
            scores.append(None)
        elif item["kind"] == "score":
            scores.append(item["scores"]["42"])
        else:
            raise ValueError("Unknown public case")
    return {"scores": scores, "tail": contract["tail"]}


class JsonContractTests(unittest.TestCase):
    def test_standard_library(self):
        self.check_envelope(JsonContractAdapter(to_contract, from_contract), FIXTURE.decode("utf-8"))
        identity = JsonContractAdapter(lambda value: value, lambda value: value)
        self.assertIsNone(identity.loads("null"))
        self.assertEqual(identity.dumps(None), "null")
        with self.assertRaises(ValueError):
            identity.dumps(float("inf"))
        with self.assertRaises(ValueError):
            identity.loads("NaN")

    def test_orjson(self):
        try:
            import orjson
        except ImportError:
            self.skipTest("orjson is an optional backend")
        adapter = JsonContractAdapter(to_contract, from_contract, encode=orjson.dumps, decode=orjson.loads)
        self.check_envelope(adapter, FIXTURE)

    def check_envelope(self, adapter, fixture):
        model = adapter.loads(FIXTURE)
        self.assertEqual(model, {"scores": [7, None], "tail": 9})
        self.assertEqual(adapter.dumps(model), fixture)
        with self.assertRaisesRegex(ValueError, "Unknown public case"):
            adapter.loads(FIXTURE.replace(b'"score"', b'"unknown"'))
        with self.assertRaises(ValueError):
            adapter.loads(FIXTURE + b" {}")
