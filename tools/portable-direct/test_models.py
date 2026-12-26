"""Compile a small CPython codec and exercise framing and schema rejection."""

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from generate import Schema


def manifest():
    profile = {"binary": 2, "maxCollection": 2, "maxString": 8}
    scalar = {"kind": "scalar", "type": "int"}
    dictionary = {"kind": "dictionary", "key": scalar, "value": scalar}
    flags = {"kind": "sequence", "element": {"kind": "scalar", "type": "bool"}}
    return {
        "binaryProfile": 2,
        "root": "Message",
        "contracts": [
            {
                "kind": "Record",
                "type": "Message",
                "name": "Message",
                "profile": profile,
                "members": [
                    {"name": "text", "profile": profile, "wire": {"kind": "string"}},
                    {"name": "flags", "profile": profile, "wire": flags},
                    {"name": "pairs", "profile": profile, "wire": dictionary},
                ],
            }
        ],
    }


class ModelTests(unittest.TestCase):
    def test_document_only_contracts(self):
        for feature in ("versioned", "unionWideTags", "storage"):
            projection = manifest()
            projection["contracts"][0][feature] = True
            with self.assertRaises(ValueError):
                Schema(projection)
        projection = manifest()
        projection["contracts"][0]["members"][0]["wire"] = {
            "kind": "contract",
            "type": "Message",
        }
        with self.assertRaises(ValueError):
            Schema(projection)

    def check_module(self, fixture, code):
        with tempfile.TemporaryDirectory() as temporary:
            work = Path(temporary)
            projection = work / "projection.json"
            projection.write_text(json.dumps(fixture), encoding="utf-8")
            subprocess.run(
                [
                    sys.executable,
                    str(Path(__file__).with_name("build_python.py")),
                    str(projection),
                    "message",
                    temporary,
                ],
                check=True,
            )
            # Import in a child so Windows can release the extension before cleanup.
            subprocess.run([sys.executable, "-c", code], cwd=work, check=True)

    def test_compiled_wire_contract(self):
        self.check_module(manifest(), """
import message
def rejected(f, *args):
    try: f(*args)
    except ValueError: return
    raise AssertionError(args)
value = {"text": chr(0xd800), "flags": [True, False], "pairs": [[3, 7]]}
wire = bytes.fromhex("03 02000000 00d8 02000000 0100 01000000 03000000 07000000")
assert message.encode_binary(value) == wire
assert message.decode_binary(wire) == value
assert message.serialize(value) == wire
assert message.deserialize(wire) == value
assert message.decode_binary(bytes([255])) is None

class LegacyCodec:
    def decode(self, data, fmt=0):
        self.data, self.fmt = data, fmt
        return self
    def encode_into(self, output, fmt=0):
        assert (self.fmt, fmt) in ((0, 2), (2, 0))
        output[:len(self.data)] = self.data
        return len(self.data)

class NativeCodec(LegacyCodec):
    def decode(self, *args):
        raise AssertionError("Unexpected document allocation")
    def _transcode(self, data, source, output, target):
        assert (source, target) in ((0, 2), (2, 0))
        output[:len(data)] = data
        return len(data)

for codec in (LegacyCodec(), NativeCodec()):
    scratch = bytearray(len(wire) + 10)
    assert message.encode_json_into(codec, value, scratch, 2) == len(wire)
    assert scratch[:len(wire)] == wire
    assert message.decode_json(codec, wire, scratch, 2) == value
for i in range(len(wire)):
    rejected(message.decode_binary, wire[:i])
rejected(message.decode_binary, wire + bytes(1))
rejected(message.encode_binary, dict(value, pairs=[[3,7],[3,8]]))
rejected(message.decode_binary, wire[:-12] + bytes.fromhex("02000000") + wire[-8:] * 2)
rejected(message.decode_binary, wire[:12] + bytes([2]) + wire[13:])
for flags in (None, [], [False], [True, True]):
    sample = dict(value, flags=flags)
    assert message.decode_binary(message.encode_binary(sample)) == sample
for key in (0, 63, 64, 127, 128, 191, 192, 255, 256, -1, 2147483647, -2147483648):
    sample = dict(value, pairs=[[key, 1], [key ^ 256, 2]])
    assert message.decode_binary(message.encode_binary(sample)) == sample
    rejected(message.encode_binary, dict(value, pairs=[[key, 1], [key, 2]]))
    data = message.encode_binary(sample)
    rejected(message.decode_binary, data[:-8] + data[-16:-8])

class Alias(int):
    def __hash__(self): return hash(3)
    def __eq__(self, other): return other == 3

for keys in ([3, Alias(7)], [Alias(7), 3]):
    rejected(message.encode_binary, dict(value, pairs=[[k, 1] for k in keys]))

class InvalidSize(NativeCodec):
    def _transcode(self, data, source, output, target):
        return len(output) + 1

rejected(message.encode_json_into, InvalidSize(), value, scratch, 2)
rejected(message.decode_json, InvalidSize(), wire, scratch, 2)
rejected(message.decode_binary, message.encode_binary(dict(value, text="123456789")))
rejected(message.decode_binary, message.encode_binary(dict(value, pairs=[[1,1],[2,2],[3,3]])))
""")

    def test_compiled_record_windows(self):
        projection = manifest()
        record = projection["contracts"][0]
        profile = record["profile"]
        profile.update(maxCollection=2048, maxString=4096)
        shapes = {key: {"kind": "scalar", "type": key} for key in ("byte", "int", "long", "float", "bool")}
        shapes["text"] = {"kind": "string"}

        def member(name, wire):
            return {"name": name, "profile": profile, "wire": wire}

        projection["contracts"].append({
            "kind": "Record", "type": "Row", "name": "Row", "profile": profile,
            "members": [member(key, wire) for key, wire in shapes.items()],
        })
        record["members"] = [member("row", {"kind": "contract", "type": "Row"})]
        record["members"].extend(
            member(key, {"kind": "sequence", "element": wire})
            for key, wire in shapes.items() if key != "text"
        )
        record["members"].append(member("map", {
            "kind": "dictionary", "key": shapes["text"], "value": shapes["int"],
        }))
        self.check_module(projection, """
import message
import struct

row = dict(byte=255, int=-2147483648, long=9223372036854775807, float=-0.0, bool=True, text='a\\xff')
value = dict(row=row, byte=[0,255], int=[-1,42], long=[-1,42],
             float=[-0.0,2.25], bool=[True,False], map={'k':-1})
wire = (bytes([7,6]) + struct.pack('<BiqfBi',255,-2147483648,9223372036854775807,-0.0,1,5)
        + b'a\\xff' + struct.pack('<iBBiii iqq iff iBB iiBi',2,0,255,2,-1,42,2,-1,42,2,-0.0,2.25,
                                 2,1,0,1,3,107,-1))
def rejected(f, x, errors):
    try: f(x)
    except errors: return
    raise AssertionError(x)

# Use keys created by the extension itself and exercise a full warm window.
assert message.encode_binary(value) == wire
owned=message.decode_binary(wire)
assert message.encode_binary(owned) == wire
for end in range(len(wire)):
    rejected(message.decode_binary, wire[:end], ValueError)
# The first Boolean follows the unaligned numeric window. Its validation
# must run before any attempt to read the following string.
flag = 2 + struct.calcsize('<Biqf')
try: message.decode_binary(wire[:flag] + bytes([2]))
except ValueError as error: assert str(error) == 'Invalid boolean'
else: raise AssertionError('Accepted an invalid record Boolean')
assert message.encode_binary(dict(owned, row=dict(reversed(owned['row'].items())))) == wire
for name in ('byte','int','long','float','bool'):
    assert message.encode_binary(dict(owned, **{name:tuple(owned[name])})) == wire
for name, item in [('byte',256),('int',2**31),('long',2**63),('float','2.25'),('bool',1)]:
    errors=(OverflowError,TypeError)
    rejected(message.encode_binary, dict(owned, **{name:[owned[name][0],item]}), errors)
    rejected(message.encode_binary, dict(owned, row=dict(owned['row'], **{name:item})), errors)
    assert message.encode_binary(owned)==wire
for text in [None,'','a'*1000,'b\\xffc','\\u96ea',chr(0xd800)]:
    obj=dict(owned, row=dict(owned['row'], text=text))
    first=message.encode_binary(obj)
    assert message.encode_binary(message.decode_binary(first)) == first
for length in [0, 1, 2, 3, 7, 8, 15, 16, 31, 32, 63, 64, 65, 128, 4096]:
    for byte in range(256):
        text = (chr(0) * (length // 2) + chr(byte) + 't' * length)[:length]
        data = message.encode_binary(dict(owned, row=dict(owned['row'], text=text)))
        result = message.decode_binary(data)['row']['text']
        assert text == result and text.isascii() == result.isascii() and hash(text) == hash(result)
for size in [0,1,1024,1025,2048]:
    obj=dict(owned, byte=[255]*size, int=list(range(size)), long=[-(2**63)]*size,
             float=[-0.0]*size, map={str(i):i for i in range(size)})
    data=message.encode_binary(obj)
    decoded=message.decode_binary(data)
    assert decoded==obj and message.encode_binary(decoded)==data
    rejected(message.decode_binary, data[:len(data)//2], ValueError)
rejected(message.decode_binary, message.encode_binary(dict(owned, long=[0]*2049)), ValueError)
rejected(message.decode_binary, wire[:-13]+struct.pack('<i',2)+wire[-9:]*2, ValueError)

class Number(int): pass
class Scalar(float): pass
assert message.encode_binary(dict(owned, int=[-1, Number(42)])) == wire
assert message.encode_binary(dict(owned, row=dict(owned['row'],float=Scalar(-0.0)))) == wire
assert message.encode_binary(dict(owned, row=dict(owned['row'],extra=object()))) == wire
""")

    def test_compiled_scalar_rows(self):
        projection = manifest()
        root = projection["contracts"][0]
        profile = root["profile"]
        profile["maxCollection"] = 2048
        root["members"] = []
        projection["valueLayouts"] = []
        for kind in ("byte", "int", "long", "float", "bool"):
            name = kind.title() + "Row"
            scalar = {"kind": "scalar", "type": kind}
            fields = ["left", "right"]
            projection["valueLayouts"].append({"type": name, "fields": fields})
            projection["contracts"].append({
                "kind": "Struct", "storageKind": "RawUnmanaged", "type": name, "name": name,
                "profile": profile,
                "members": [{"name": f, "profile": profile, "wire": scalar} for f in fields],
            })
            root["members"].append({
                "name": kind, "profile": profile,
                "wire": {"kind": "sequence", "element": {"kind": "contract", "type": name}},
            })
        self.check_module(projection, """
import message
import struct
rows = [('byte','B',0,255),('int','i',-2**31,2**31-1),('long','q',-2**63,2**63-1),
        ('float','f',-0.0,1.25),('bool','?',True,False)]
def rejected(data):
    try: message.decode_binary(data)
    except ValueError: return
    raise AssertionError('Accepted malformed scalar rows')
for count in (0,1,2,1024,1025,2048):
    data = bytes([len(rows)])
    for key, fmt, a, b in rows:
        data += struct.pack('<i',count) + struct.pack('<'+fmt*2,a,b)*count
    result = message.decode_binary(data)
    assert message.encode_binary(result) == data
    for key, _, a, b in rows:
        assert result[key] == [dict(left=a, right=b)] * count
        if count > 1:
            assert result[key][0] is not result[key][1]
    if count:
        rejected(data[:-1] + bytes([2]))
    if count == 2:
        for end in range(len(data)): rejected(data[:end])
    rejected(data[:len(data)//2])
rejected(bytes([len(rows)]) + struct.pack('<i',2049) + bytes(4098))
""")


if __name__ == "__main__":
    unittest.main()
