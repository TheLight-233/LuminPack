"""Compare generated CPython business model codecs with native Python serializers."""

import csv, json, os, sys, time, random, pickle, importlib
from pathlib import Path
import msgspec, msgpack, orjson, luminpack as lp

models = Path(os.environ["LP_MODELS"])
sys.path.insert(0, str(models))
integer_fields = {"simple": "Map1", "serialize": "SkillLevels"}


def direct_model(model, document):
    # The generated binary codec represents integer dictionaries as ordered pairs.
    field = integer_fields[model]
    return {**document, field: [[int(k), v] for k, v in document[field].items()]}


def generic_model(model, value):
    field = integer_fields[model]
    return {**value, field: {str(k): v for k, v in value[field]}}


def run(m):
    path = models
    blob = (path / (m + ".bin")).read_bytes()
    js = (path / (m + ".utf8.json")).read_bytes()
    direct = importlib.import_module(m)
    generic = json.loads(js)
    assert direct.encode_binary(direct_model(m, generic)) == blob
    value = direct.decode_binary(blob)
    expected = generic_model(m, value)
    suffix = (
        ".dll" if os.name == "nt" else ".dylib" if sys.platform == "darwin" else ".so"
    )
    codec = lp.Codec(models / (m + suffix))
    out = bytearray(262144)
    tasks = []
    for fmt, l, e, d in [
        ("binary", "pickle5", lambda v: pickle.dumps(v, protocol=5), pickle.loads),
        ("binary", "msgpack", msgpack.packb, msgpack.unpackb),
        ("binary", "msgspec", msgspec.msgpack.encode, msgspec.msgpack.decode),
        (
            "json",
            "json",
            lambda v: json.dumps(
                v, separators=(",", ":"), ensure_ascii=False, allow_nan=False
            ).encode(),
            json.loads,
        ),
        ("json", "orjson", orjson.dumps, orjson.loads),
        ("json", "msgspec", msgspec.json.encode, msgspec.json.decode),
    ]:
        encoded = e(generic)
        assert d(encoded) == generic
        b = js if fmt == "json" else encoded
        assert d(b) == generic
        tasks.extend(
            [
                (fmt, l, "encode", len(encoded), lambda e=e: e(generic)),
                (fmt, l, "decode", len(b), lambda d=d, b=b: d(b)),
            ]
        )
    encoded = direct.encode_binary(value)
    assert encoded == blob, m
    assert generic_model(m, direct.decode_binary(blob)) == expected
    tasks.extend(
        [
            (
                "binary",
                "LuminPack",
                "encode",
                len(encoded),
                lambda: direct.encode_binary(value),
            ),
            (
                "binary",
                "LuminPack",
                "decode",
                len(blob),
                lambda: direct.decode_binary(blob),
            ),
        ]
    )
    assert generic_model(m, direct.decode_json(codec, js, out)) == expected

    def jenc():
        return bytes(memoryview(out)[: direct.encode_json_into(codec, value, out)])

    assert generic_model(m, direct.decode_json(codec, jenc(), out)) == expected
    tasks.extend(
        [
            ("json", "LuminPack", "encode", len(jenc()), jenc),
            (
                "json",
                "LuminPack",
                "decode",
                len(js),
                lambda: direct.decode_json(codec, js, out),
            ),
        ]
    )
    rng = random.Random(57)
    for sample in range(10):
        rng.shuffle(tasks)
        for fmt, l, op, size, func in tasks:
            start = time.perf_counter_ns()
            n = 0
            while time.perf_counter_ns() - start < 30_000_000:
                for _ in range(8):
                    func()
                n += 8
            if sample:
                yield [
                    "python",
                    m,
                    fmt,
                    l,
                    op,
                    sample,
                    (time.perf_counter_ns() - start) / n,
                    size,
                    "",
                ]


writer = csv.writer(sys.stdout, lineterminator="\n")
writer.writerow(
    [
        "language",
        "model",
        "format",
        "library",
        "operation",
        "sample",
        "ns_per_op",
        "bytes",
        "alloc_bytes_per_op",
    ]
)
for model in ["simple", "serialize"]:
    writer.writerows(run(model))
