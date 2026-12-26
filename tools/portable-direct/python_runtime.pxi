# Shared runtime embedded into each generated Cython model module.
from libc.stdint cimport int32_t, int64_t, uint32_t, uint8_t, uint64_t
from libc.string cimport memcpy, memset
from cpython.list cimport PyList_New, PyList_SET_ITEM, PyList_GET_ITEM
from cpython.ref cimport Py_INCREF, PyObject
from cpython.dict cimport PyDict_Next
from cpython.float cimport PyFloat_AS_DOUBLE
from cpython.bytes cimport PyBytes_AS_STRING, PyBytes_FromStringAndSize
from cpython.pycapsule cimport PyCapsule_IsValid, PyCapsule_GetPointer
from cpython.buffer cimport Py_buffer, PyObject_GetBuffer, PyBuffer_Release, PyBUF_WRITABLE, PyBUF_SIMPLE
import sys

cdef extern from *:
    """
    #include <algorithm>
    #include <cstring>
    #include <limits>
    #include <new>
    #include <stdexcept>

    // Every compact byte is a Latin-1 scalar. Select the canonical CPython
    // representation before filling the unshared string. Leave singletons
    // and longer scans to the interpreter.
    static PyObject* lp_latin1(const char* data, Py_ssize_t length) {
        if (length < 2 || length > 64)
            return PyUnicode_DecodeLatin1(data, length, nullptr);
        unsigned char mask = 0;
        for (Py_ssize_t i = 0; i < length; ++i)
            mask |= static_cast<unsigned char>(data[i]);
        PyObject* text = PyUnicode_New(length, mask < 128 ? 127 : 255);
        if (text) std::memcpy(PyUnicode_1BYTE_DATA(text), data, length);
        return text;
    }

    class DirectBytes {
        PyObject* value = nullptr;
        Py_ssize_t used = 0, capacity = 0;
        void grow(Py_ssize_t extra) {
            constexpr auto maximum = PY_SSIZE_T_MAX;
            if (extra > maximum - used) throw std::length_error("Output too large");
            Py_ssize_t next = std::max(used + extra, capacity > maximum / 2 ? maximum : std::max<Py_ssize_t>(256, capacity * 2));
            if (value) {
                if (_PyBytes_Resize(&value, next) < 0) throw std::bad_alloc();
            } else {
                value = PyBytes_FromStringAndSize(nullptr, next);
                if (!value) throw std::bad_alloc();
            }
            capacity = next;
        }
    public:
        DirectBytes() = default;
        DirectBytes(const DirectBytes&) = delete;
        ~DirectBytes() { Py_XDECREF(value); }
        void reserve(Py_ssize_t n) { if (n > capacity) grow(n); }
        void append(const char* p, Py_ssize_t n) {
            if (!n) return;
            if (n > capacity - used) grow(n);
            std::memcpy(PyBytes_AS_STRING(value) + used, p, n);
            used += n;
        }
        void push_back(char c) { append(&c, 1); }
        // Advance only after filling the checked window. A failed attempt
        // leaves the cursor in place for the ordinary writer.
        char* window(Py_ssize_t count, Py_ssize_t width) noexcept {
            if (!value || count < 0 || width <= 0 || count > (capacity - used) / width)
                return nullptr;
            return PyBytes_AS_STRING(value) + used;
        }
        void advance(Py_ssize_t size) noexcept { used += size; }
        void latin1(const char* p, Py_ssize_t length) {
            // The caller has checked that the compact length fits a signed wire header.
            const int32_t header = static_cast<int32_t>(2 * length + (length != 0));
            const Py_ssize_t span = sizeof(header) + length;
            if (span > capacity - used) grow(span);
            char* dest = PyBytes_AS_STRING(value) + used;
            std::memcpy(dest, &header, sizeof(header));
            std::memcpy(dest + sizeof(header), p, length);
            used += span;
        }
        PyObject* finish() {
            if (!value) return PyBytes_FromStringAndSize("",0);
            if (used != capacity && _PyBytes_Resize(&value, used) < 0) return nullptr;
            PyObject* result = value;
            value = nullptr;
            return result;
        }
    };
    """
    object lp_latin1(const char*, Py_ssize_t)
    cppclass DirectBytes:
        DirectBytes() noexcept
        void reserve(Py_ssize_t) except +
        void append(const char*, Py_ssize_t) except +
        void push_back(char) except +
        char* window(Py_ssize_t, Py_ssize_t) noexcept
        void advance(Py_ssize_t) noexcept
        void latin1(const char*, Py_ssize_t) except +
        bytes finish()

cdef Py_ssize_t previous_size = 256

if sys.byteorder != "little":
    raise ImportError("Generated binary extension requires a little-endian host")

cdef extern from "Python.h":
    dict _PyDict_NewPresized(Py_ssize_t)
    int PyUnicode_KIND(object)
    const unsigned char* PyUnicode_1BYTE_DATA(object)
    Py_ssize_t PyUnicode_GET_LENGTH(object)

cdef extern from *:
    """
    #ifdef Py_GIL_DISABLED
    #define lp_has_gil 0
    #else
    #define lp_has_gil 1
    #endif
    """
    int lp_has_gil


# A reference from PyDict_Next remains borrowed only under the GIL, while
# checking exact types and copying built-in values without callbacks.
cdef inline bint next_field(dict record, Py_ssize_t* pos, object expected, PyObject** item) noexcept:
    cdef PyObject* key
    return PyDict_Next(record,pos,&key,item) and key == <PyObject*>expected


cdef inline bint compact_text(PyObject* item) noexcept:
    return (<object>item is None or
            (type(<object>item) is str and PyUnicode_KIND(<object>item) == 1 and
             PyUnicode_GET_LENGTH(<object>item) <= 1048576))


cdef class Reader:
    cdef const char* pos
    cdef Py_ssize_t remaining

    cdef inline const char* take(self, Py_ssize_t n) except NULL:
        if n < 0 or n > self.remaining:
            raise ValueError("Truncated binary input")
        cdef const char* p = self.pos
        self.pos += n
        self.remaining -= n
        return p

    cdef inline int32_t integer(self) except? -1:
        cdef int32_t n
        memcpy(&n, self.take(4), 4)
        return n

    cdef inline int64_t wide(self) except? -1:
        cdef int64_t n
        memcpy(&n, self.take(8), 8)
        return n

    cdef inline float single(self) except? -1:
        cdef float n
        memcpy(&n, self.take(4), 4)
        return n

    cdef inline uint8_t byte(self) except? 255:
        return <uint8_t>self.take(1)[0]

    cdef inline bint boolean(self) except -1:
        cdef unsigned int v = self.byte()
        if v > 1:
            raise ValueError("Invalid boolean")
        return v != 0

    cdef inline int32_t count(self, int minimum) except? -2:
        cdef int32_t n = self.integer()
        if n < -1 or n > COLLECTION_LIMIT or <int64_t>n * minimum > self.remaining:
            raise ValueError("Invalid collection length")
        return n

    cdef inline object text(self):
        cdef int32_t h = self.integer()
        if h == -1:
            return None
        if h < 0 or (h >> 1) > STRING_LIMIT:
            raise ValueError("Invalid string length")
        if h & 1:
            return lp_latin1(self.take(h >> 1), h >> 1)
        return self.take(h)[:h].decode('utf-16-le','surrogatepass')

cdef inline int write_int(DirectBytes& out, int32_t v) except -1:
    out.append(<const char*>&v, 4)
    return 0

cdef inline int write_long(DirectBytes& out, int64_t v) except -1:
    out.append(<const char*>&v, 8)
    return 0

cdef inline int write_float(DirectBytes& out, float v) except -1:
    out.append(<const char*>&v, 4)
    return 0

cdef inline int write_text(DirectBytes& out, object text) except -1:
    cdef bytes data
    cdef Py_ssize_t n
    if text is None:
        write_int(out, -1)
    elif not isinstance(text, str):
        raise TypeError("Expected a string")
    elif PyUnicode_KIND(text) == 1:
        n = PyUnicode_GET_LENGTH(text)
        if n > 1073741823:
            raise ValueError("String too large")
        out.latin1(<const char*>PyUnicode_1BYTE_DATA(text), n)
    else:
        data = str.encode(text, 'utf-16-le','surrogatepass')
        if len(data) > 2147483647:
            raise ValueError("String too large")
        write_int(out, <int32_t>len(data))
        out.append(PyBytes_AS_STRING(data), len(data))
    return 0


# Exact integers in the byte domain cannot collide. At the first other
# key, materialize the prefix once so Python subclasses retain equality
# and hashing against every prior key.
cdef inline set track_key(uint64_t* bits, set seen, object key):
    cdef int64_t number
    cdef uint64_t bit
    if seen is None:
        if type(key) is int:
            number = key
            if <uint64_t>number < 256:
                bit = (<uint64_t>1) << (number & 63)
                if bits[number >> 6] & bit:
                    raise ValueError("Duplicate key")
                bits[number >> 6] |= bit
                return None
        seen = expand_keys(bits)
    if key in seen:
        raise ValueError("Duplicate key")
    seen.add(key)
    return seen


cdef set expand_keys(uint64_t* bits):
    cdef set seen = set()
    cdef int word, i
    for word in range(4):
        if bits[word]:
            for i in range(64):
                if bits[word] & ((<uint64_t>1) << i):
                    seen.add((word << 6) + i)
    return seen


ctypedef int (*Convert)(const char*, size_t, int, char*, size_t, int, size_t*, char*, size_t) noexcept nogil


# Hold the binding and export the destination for the whole native call.
# A concurrent resize must fail while the library is using the buffer.
cdef Py_ssize_t native_convert(tuple binding, bytes data, int source, bytearray output, int target) except -1:
    cdef Convert convert = <Convert>PyCapsule_GetPointer(binding[4], "luminpack.lp_transcode.1")
    cdef char error[256]
    cdef size_t written = 0
    cdef int status
    cdef Py_buffer view
    cdef const char* begin = PyBytes_AS_STRING(data)
    cdef size_t length = len(data)
    memset(error, 0, sizeof(error))
    PyObject_GetBuffer(output, &view, PyBUF_WRITABLE)
    try:
        with nogil:
            status = convert(begin, length, source, <char*>view.buf, view.len, target,
                             &written, error, sizeof(error))
        if status:
            raise ValueError(error[:256].split(b'\0', 1)[0].decode(errors='replace'))
        if written > <size_t>view.len:
            raise ValueError("Invalid native result length")
        return <Py_ssize_t>written
    finally:
        PyBuffer_Release(&view)


cdef Py_ssize_t transcode(codec, bytes data, source, bytearray output, target, bint reading) except -1:
    cdef Py_ssize_t size
    convert = getattr(codec, '_transcode', None)
    if convert is None:
        if reading:
            size = codec.decode(data, source).encode_into(output)
        else:
            size = codec.decode(data).encode_into(output, target)
    else:
        # Third-party codecs keep their own converter, including any custom
        # attribute access. Only inspect the built-in class for the capsule.
        module = sys.modules.get('luminpack')
        binding = getattr(codec, '_native_transcode', None) if type(codec) is getattr(module, 'Codec', None) else None
        if (type(data) is bytes and type(output) is bytearray and
                type(binding) is tuple and len(binding) == 5 and type(codec) is binding[0] and
                getattr(convert, '__func__', None) is binding[1] and
                getattr(convert, '__self__', None) is codec and getattr(codec, '_lib', None) is binding[2] and
                PyCapsule_IsValid(binding[4], "luminpack.lp_transcode.1")):
            return native_convert(binding, data, source, output, target)
        size = convert(data, source, output, target)
    if output is None or size < 0 or size > len(output):
        raise ValueError('Invalid native result length')
    return size


cdef bytes copy_binary(bytearray scratch, Py_ssize_t size):
    # Keep the immutable snapshot used by the generated binary reader.
    cdef Py_buffer view
    PyObject_GetBuffer(scratch, &view, PyBUF_SIMPLE)
    try:
        if size < 0 or size > view.len:
            raise ValueError("Invalid native result length")
        return PyBytes_FromStringAndSize(<const char*>view.buf, size)
    finally:
        PyBuffer_Release(&view)
