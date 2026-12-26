"""Generate CPython binary operations over dictionaries and lists."""

from itertools import groupby
from pathlib import Path

from generate import SCALARS


NATIVE_TYPES = {
    "int": "int32_t",
    "long": "int64_t",
    "float": "float",
    "byte": "uint8_t",
    "bool": "uint8_t",
}

# Every bit pattern is valid for these codecs. Booleans must still be validated.
NUMERIC_TYPES = ("byte", "int", "long", "float")


def exact_type(shape):
    return shape if shape in ("float", "bool") else "int"


def scalar_value(item, shape):
    if shape == "bool":
        return f"(<object>{item} is True)"
    if shape == "float":
        return f"<float>PyFloat_AS_DOUBLE(<object>{item})"
    return f"<object>{item}"


def write_scalar_list(shape):
    width = SCALARS[shape][3]
    # Only an exact list of built-ins can be borrowed without callbacks.
    # A miss leaves the cursor untouched for the ordinary iterable writer.
    return [
        "cdef Py_ssize_t i",
        "cdef PyObject* item",
        f"cdef {NATIVE_TYPES[shape]} raw",
        "if not lp_has_gil or type(v) is not list: return False",
        "cdef Py_ssize_t n=len(v)",
        f"cdef char* dst=out.window(n,{width})",
        "if dst == NULL: return False",
        "for i in range(n):",
        "    item=PyList_GET_ITEM(v,i)",
        f"    if type(<object>item) is not {exact_type(shape)}: return False",
        f"    raw={scalar_value('item', shape)}",
        f"    memcpy(dst+{width}*i,&raw,{width})",
        f"out.advance(n*{width})",
        "return True",
    ]


def read_numeric_rows(contract):
    """Schema has verified uniform scalar storage in declaration order."""
    if not contract or contract["kind"] != "Struct":
        return []
    fields = contract["members"]
    shape = fields[0]["wire"]["type"]
    if shape not in NUMERIC_TYPES or not 2 <= len(fields) <= 16:
        return []
    width = SCALARS[shape][3]
    initial = "{}" if len(fields) <= 5 else f"_PyDict_NewPresized({len(fields)})"
    body = [
        f"cdef const char* data=r.take(count*{width * len(fields)})",
        f"cdef {NATIVE_TYPES[shape]} raw",
        "cdef dict item",
        "for i in range(count):",
        f"    item={initial}",
    ]
    for field in fields:
        body.extend([
            f"    memcpy(&raw,data,{width})",
            f"    data+={width}",
            f"    item[{field['name']!r}]=raw",
        ])
    return body


def ordered_fields(pairs):
    """Write a flat record in one existing bytes window when every key matches."""
    count = len(pairs)
    if not 2 <= count <= 16 or any(
        shape not in NATIVE_TYPES and shape != "text" for _, shape in pairs
    ):
        return []
    declarations = [
        "cdef Py_ssize_t pos=0",
        f"cdef PyObject* items[{count}]",
        "cdef char* dst",
        "cdef Py_ssize_t width",
    ]
    checks = ["lp_has_gil", "type(v) is dict", f"len(v)=={count}"]
    sizes, stores = [], []
    fixed = 0
    for i, (key, shape) in enumerate(pairs):
        item = f"items[{i}]"
        checks.append(f"next_field(v,&pos,{key},&{item})")
        if shape == "text":
            fixed += 4
            length = f"length{i}"
            declarations += [f"cdef Py_ssize_t {length}", f"cdef int32_t header{i}"]
            checks.append(f"compact_text({item})")
            sizes += [
                f"{length}=0 if <object>{item} is None else PyUnicode_GET_LENGTH(<object>{item})",
                f"width+={length}",
            ]
            stores += [
                f"header{i}=-1 if <object>{item} is None else <int32_t>(2*{length}+({length}!=0))",
                f"memcpy(dst,&header{i},4)",
                f"if {length}: memcpy(dst+4,PyUnicode_1BYTE_DATA(<object>{item}),{length})",
                f"dst+=4+{length}",
            ]
        else:
            width = SCALARS[shape][3]
            fixed += width
            declarations.append(f"cdef {NATIVE_TYPES[shape]} raw{i}")
            checks.append(f"type(<object>{item}) is {exact_type(shape)}")
            stores += [
                f"raw{i}={scalar_value(item, shape)}",
                f"memcpy(dst,&raw{i},{width})",
                f"dst+={width}",
            ]
    # Each string is limited to the warm buffer bound before computing the
    # sum. Even sixteen such fields fit a 32-bit Py_ssize_t.
    return (
        declarations
        + ["if (" + " and\n        ".join(checks) + "):", f"    width={fixed}"]
        + [f"    {line}" for line in sizes]
        + ["    dst=out.window(width,1)", "    if dst != NULL:"]
        + [f"        {line}" for line in stores]
        + ["        out.advance(width)", "        return 0"]
    )


def load_fields(pairs):
    """Read adjacent numeric fields from one checked, unaligned window."""
    # A fresh compact dictionary can hold five Unicode keys before resizing.
    initial = f"_PyDict_NewPresized({len(pairs)})" if len(pairs) >= 6 else "{}"
    declarations, body = [], [f"cdef dict value={initial}"]
    for index, (numeric, run) in enumerate(
        groupby(pairs, key=lambda pair: pair[1] in NUMERIC_TYPES)
    ):
        fields = list(run)
        if not numeric or len(fields) == 1:
            body.extend(f"value[{key}]=rd_{ch}(r)" for key, ch in fields)
            continue
        if not declarations:
            declarations.append("cdef const char* data")
        width = sum(SCALARS[ch][3] for _, ch in fields)
        body.append(f"data=r.take({width})")
        offset = 0
        for key, ch in fields:
            name = f"field{index}_{offset}"
            size = SCALARS[ch][3]
            declarations.append(f"cdef {NATIVE_TYPES[ch]} {name}")
            body.append(f"memcpy(&{name},data+{offset},{size})")
            body.append(f"value[{key}]={name}")
            offset += size
    return declarations + body + ["return value"]


def store_fields(pairs):
    declarations, body = [], ["if v is None: raise TypeError('Expected record')"]
    for index, (scalar, run) in enumerate(
        groupby(pairs, key=lambda pair: pair[1] in NATIVE_TYPES)
    ):
        fields = list(run)
        if not scalar or len(fields) == 1:
            body.extend(f"wr_{ch}(out,v[{key}])" for key, ch in fields)
            continue
        width = sum(SCALARS[ch][3] for _, ch in fields)
        declarations.append(f"cdef char block{index}[{width}]")
        offset = 0
        for key, ch in fields:
            name = f"field{index}_{offset}"
            declarations.append(f"cdef {NATIVE_TYPES[ch]} {name}")
            body.append(f"x=v[{key}]")
            if ch == "bool":
                body.append("if type(x) is not bool: raise TypeError('Expected bool')")
            elif ch == "float":
                body.append(
                    "if type(x) is not float and (not isinstance(x,(int,float)) or type(x) is bool): raise TypeError('Expected number')"
                )
            else:
                body.append(
                    "if type(x) is not int and (not isinstance(x,int) or type(x) is bool): raise TypeError('Expected integer')"
                )
            body.extend(
                [
                    f"{name}=x",
                    f"memcpy(block{index}+{offset}, &{name}, {SCALARS[ch][3]})",
                ]
            )
            offset += SCALARS[ch][3]
        body.append(f"out.append(block{index},{width})")
    return declarations + ordered_fields(pairs) + body


def emit(s):
    out = [
        "# distutils: language = c++",
        "# cython: language_level=3",
        f"DEF COLLECTION_LIMIT = {s.limits[1]}",
        f"DEF STRING_LIMIT = {s.limits[2]}",
        Path(__file__).with_name("python_runtime.pxi").read_text(encoding="utf-8"),
    ]

    def fn(sig, body):
        out.append(sig + ":\n" + "\n".join("    " + line for line in body))

    for n, w in list(s.shapes.items()):
        k = w["kind"]
        if k == "scalar":
            rd = [f"return r.{SCALARS[n][2]}()"]
            if n == "bool":
                wr = [
                    "if type(v) is not bool: raise TypeError('Expected bool')",
                    "out.push_back(<char>(1 if v else 0))",
                ]
            else:
                wr = [
                    (
                        "if not isinstance(v,(int,float)) or type(v) is bool: raise TypeError('Expected number')"
                        if n == "float"
                        else "if not isinstance(v,int) or type(v) is bool: raise TypeError('Expected integer')"
                    )
                ]
                wr += [
                    "out.push_back(<char><uint8_t>v)"
                    if n == "byte"
                    else f"write_{n}(out,v)"
                ]
        elif k == "string":
            rd = ["return r.text()"]
            wr = ["write_text(out,v)"]
        else:
            dic = k == "dictionary"
            strings = dic and w["key"]["kind"] == "string"
            elem = w["value" if dic else "element"]
            ch = s.shape(elem)
            minimum = s.width(elem) + (s.width(w["key"]) if dic else 0)
            rd = [
                f"cdef int32_t count=r.count({minimum})",
                "cdef Py_ssize_t i",
                "if count == -1: return None",
            ]
            wr = [
                "if v is None:",
                "    write_int(out,-1)",
                "    return 0",
                "if not isinstance(v,"
                + ("dict" if strings else "(list,tuple)")
                + "): raise TypeError('Invalid collection')",
                "if len(v)>2147483647: raise ValueError('Collection too large')",
                "write_int(out,<int32_t>len(v))",
            ]
            if dic:
                key = s.shape(w["key"])
                if strings:
                    rd += [
                        "cdef dict result=_PyDict_NewPresized(min(count,1024))",
                        "for i in range(count):",
                        f"    key=rd_{key}(r)",
                        "    if key is None: raise ValueError('Null key')",
                    ]
                    # A complete integer or Single cannot fail validation. In
                    # that case the insertion itself can detect duplicates.
                    if ch in NUMERIC_TYPES:
                        width = SCALARS[ch][3]
                        rd += [
                            f"    if r.remaining < {width} and key in result: raise ValueError('Duplicate key')",
                            f"    result[key]=rd_{ch}(r)",
                            "    if len(result)!=i+1: raise ValueError('Duplicate key')",
                        ]
                    else:
                        rd += [
                            "    if key in result: raise ValueError('Duplicate key')",
                            f"    result[key]=rd_{ch}(r)",
                        ]
                    rd.append("return result")
                    wr += [
                        "for key,x in (<dict>v).items():",
                        "    if key is None: raise ValueError('Null key')",
                        f"    wr_{key}(out,key)",
                        f"    wr_{ch}(out,x)",
                    ]
                else:
                    track = [
                        "cdef uint64_t bits[4]",
                        "cdef set seen=None",
                        "memset(bits,0,sizeof(bits))",
                    ]
                    rd += track + [
                        "cdef list result=PyList_New(count) if count<=1024 else []",
                        "for i in range(count):",
                        f"    key=rd_{key}(r)",
                        "    seen=track_key(bits,seen,key)",
                        f"    pair=[key,rd_{ch}(r)]",
                        "    if count<=1024:",
                        "        Py_INCREF(pair)",
                        "        PyList_SET_ITEM(result,i,pair)",
                        "    else: result.append(pair)",
                        "return result",
                    ]
                    wr += track + [
                        "for key,x in v:",
                        "    if key is None: raise ValueError('Null key')",
                        "    seen=track_key(bits,seen,key)",
                        f"    wr_{key}(out,key)",
                        f"    wr_{ch}(out,x)",
                    ]
            else:
                # count() validated the input and limits. Cap speculative list
                # storage and transfer one owned reference into each fresh slot.
                rd += [
                    "cdef list values",
                    "if count > 1024:",
                    f"    return [rd_{ch}(r) for i in range(count)]",
                    "values=PyList_New(count)",
                ]
                rows = read_numeric_rows(
                    s.contracts[elem["type"].replace("global::", "")]
                    if elem["kind"] == "contract" else None
                )
                if rows:
                    rd += rows
                elif ch in NUMERIC_TYPES:
                    width = SCALARS[ch][3]
                    rd += [
                        "cdef object item",
                        f"cdef {NATIVE_TYPES[ch]} raw",
                        f"cdef const char* data=r.take(count*{width})",
                        "for i in range(count):",
                        f"    memcpy(&raw,data+i*{width},{width})",
                        "    item=raw",
                    ]
                else:
                    rd += ["for i in range(count):", f"    item=rd_{ch}(r)"]
                rd += [
                    "    Py_INCREF(item)",
                    "    PyList_SET_ITEM(values,i,item)",
                    "return values",
                ]
                if ch in SCALARS:
                    fn(
                        f"cdef inline bint dense_{n}(DirectBytes& out,object v) except -1",
                        write_scalar_list(ch),
                    )
                    wr.append(f"if dense_{n}(out,v): return 0")
                wr += ["for x in v:", f"    wr_{ch}(out,x)"]
        fn(f"cdef inline object rd_{n}(Reader r)", rd)
        fn(f"cdef inline int wr_{n}(DirectBytes& out,object v) except -1", wr + ["return 0"])
    for t, c in s.contracts.items():
        n = s.names[t]
        fields = c["members"]
        record = c["kind"] == "Record"
        if c["kind"] == "Union":
            rd = ["cdef uint32_t tag=<uint32_t>r.integer()", "if tag==0: return None"]
            wr = [
                "cdef uint32_t tag",
                "if v is None:",
                "    write_int(out,0)",
                "    return 0",
                "raw_tag=v['$type']",
                "if type(raw_tag) is not int: raise TypeError('Expected Union tag')",
                "tag=raw_tag",
            ]
            for x in c["cases"]:
                case = s.names[x["type"].replace("global::", "")]
                h = x["hash"]
                rd += [f"if tag=={h}: return {{'$type':{h},'$value':body_{case}(r)}}"]
                wr += [
                    f"if tag=={h}:",
                    f"    write_int(out,<int32_t><uint32_t>{h})",
                    f"    store_{case}(out,v['$value'])",
                    "    return 0",
                ]
            rd += ["raise ValueError('Unknown Union tag')"]
            wr += ["raise ValueError('Unknown Union tag')"]
        else:
            pairs = [(repr(m["name"]), s.shape(m["wire"])) for m in fields]
            fn(f"cdef inline object body_{n}(Reader r)", load_fields(pairs))
            fn(
                f"cdef inline int store_{n}(DirectBytes& out,dict v) except -1",
                store_fields(pairs) + ["return 0"],
            )
            rd = []
            wr = []
            if record:
                rd = [
                    "cdef uint8_t header=r.byte()",
                    "if header==255: return None",
                    f"if header!={len(fields)}: raise ValueError('Invalid record header')",
                ]
                wr = [
                    "if v is None:",
                    "    out.push_back(<char>255)",
                    "    return 0",
                    f"out.push_back(<char>{len(fields)})",
                ]
            rd += [f"return body_{n}(r)"]
            wr += [f"store_{n}(out,v)"]
        fn(f"cdef inline object rd_{n}(Reader r)", rd)
        if c["kind"] != "Union":
            wr.append("return 0")
        fn(f"cdef inline int wr_{n}(DirectBytes& out,object v) except -1", wr)
    root = s.names[s.root]
    rd = [
        f"if data is None or len(data)>{s.limits[0]}: raise ValueError('Invalid binary input')",
        "cdef Reader r=Reader.__new__(Reader)",
        "r.pos=PyBytes_AS_STRING(data)",
        "r.remaining=len(data)",
        f"v=rd_{root}(r)",
    ]
    if s.complete:
        rd += ["if r.remaining: raise ValueError('Trailing bytes')"]
    fn("def decode_binary(bytes data)", rd + ["return v"])
    fn(
        "def encode_binary(value)",
        [
            "global previous_size",
            "cdef DirectBytes out",
            "out.reserve(previous_size)",
            f"wr_{root}(out,value)",
            "result=out.finish()",
            "previous_size=min(len(result),1048576)",
            "return result",
        ],
    )
    fn(
        "def decode_json(codec,bytes data,bytearray binary_scratch,fmt=1)",
        [
            "cdef Py_ssize_t size=transcode(codec,data,fmt,binary_scratch,0,True)",
            "return decode_binary(copy_binary(binary_scratch,size))",
        ],
    )
    fn(
        "def encode_json_into(codec,value,bytearray output,fmt=1)",
        [
            "data=encode_binary(value)",
            "return transcode(codec,data,0,output,fmt,False)",
        ],
    )
    out.extend(["serialize = encode_binary", "deserialize = decode_binary"])
    return "\n\n".join(out) + "\n"
