#if LUMINPACK_BURST
using System.Buffers;
using System.Runtime.InteropServices;
using LuminPack.Core;
using Unity.Burst;

namespace LuminPack.Burst
{
    /// <summary>Publishes Burst-compiled kernels to the existing netstandard2.1 Core hooks before scene loading or through explicit registration.</summary>
    /// <remarks>Core ABI version two provides copy refusal. Unity type formatters are independent of this backend.</remarks>
    [global::Unity.IL2CPP.CompilerServices.Il2CppEagerStaticClassConstruction]
    public static unsafe class BurstBackend
    {
        #region Registration state and delegate roots

        private static readonly object Sync = new object();

        // Root the original delegates for as long as any captured Core registration might invoke native code.
        private static readonly CapabilityFunction CapabilityRoot = BurstKernels.Capabilities;

        private static readonly CopyFunction CopyRoot = BurstKernels.Copy;

        private static readonly CountMatchFunction MatchRoot = BurstKernels.CountMatch;

        private static readonly XorFunction XorRoot = BurstKernels.Xor;

        private static readonly CopyMatchFunction ExpandRoot = BurstKernels.CopyMatch;

        private static LuminPackBurst.KernelTable _table;

        private static bool _compiled;

        private static readonly Document8Function Document8Root = BurstKernels.JsonDocumentUtf8;

        private static readonly Match16Function Match16Root = BurstKernels.JsonMatchUtf16;

        private static readonly JsonDigitsFunction JsonDigitsRoot = BurstKernels.JsonDigits;

        private static readonly JsonUtf8Function Json8Root = BurstKernels.JsonArrayHintUtf8;

        private static readonly JsonUtf16Function Json16Root = BurstKernels.JsonArrayHintUtf16;

        private static readonly JsonLiteral8Function Literal8Root = BurstKernels.JsonLiteralUtf8;

        private static readonly JsonLiteral16Function Literal16Root = BurstKernels.JsonLiteralUtf16;

        private static readonly EqualFunction EqualRoot = BurstKernels.Equal;

        private static readonly Utf8EncodeFunction EncodeRoot = BurstKernels.Utf8Encode;

        private static readonly Utf8DecodeFunction DecodeRoot = BurstKernels.Utf8Decode;

        private static readonly Utf8EqualFunction TextEqualRoot = BurstKernels.Utf8Equal;

        private static readonly AsciiEncodeFunction AsciiRoot = BurstKernels.AsciiEncode;

        private static readonly JsonUnicodeFunction JsonUnicodeRoot = BurstKernels.JsonUnicode;

        private static readonly JsonGuidFunction JsonGuidRoot = BurstKernels.JsonGuid;

        private static readonly ValidateBooleansFunction ValidateBooleansRoot = BurstKernels.ValidateBooleans;

        private static readonly IsZeroMagnitudeFunction IsZeroMagnitudeRoot = BurstKernels.IsZeroMagnitude;

        private static readonly ComplementMagnitudeFunction ComplementMagnitudeRoot = BurstKernels.ComplementMagnitude;

        private static readonly XxHash3Function XxHash3Root = BurstKernels.XxHash3Accumulate;

        private static readonly IsLatin1Function Latin1CheckRoot = BurstKernels.IsLatin1;

        private static readonly NarrowLatin1Function Latin1NarrowRoot = BurstKernels.NarrowLatin1;

        private static readonly WidenLatin1Function Latin1WidenRoot = BurstKernels.WidenLatin1;

        private static readonly Latin1EqualFunction Latin1EqualRoot = BurstKernels.Latin1Equal;

        private static readonly BooleanFunction BooleanRoot = BurstKernels.CopyBooleans;

        private static readonly CopyPayloadFunction CopyPayloadRoot = BurstKernels.CopyPayload;

        private static readonly Utf16RecordFunction Utf16RecordRoot = BurstKernels.Utf16Record;

        private static readonly MaskedEqualFunction MaskedEqualRoot = BurstKernels.MaskedEqual;

        private static readonly CopyRowsFunction CopyRowsRoot = BurstKernels.CopyRows;

        private static readonly Utf16EqualFunction Utf16EqualRoot = BurstKernels.Utf16Equal;

        private static readonly JsonEscapedFunction JsonEscapedRoot = BurstKernels.JsonEscaped;

        private static readonly GroupedLayoutFunction GroupedLayoutRoot = BurstKernels.GroupedLayout;

        private static readonly PortableLayoutFunction PortableLayoutRoot = BurstKernels.PortableLayout;

        private static readonly JsonWriteUtf8Function JsonWriteUtf8Root = BurstKernels.JsonWriteUtf8;

        private static readonly JsonUnescapeFunction JsonUnescapeRoot = BurstKernels.JsonUnescape;

        private static readonly Utf16TokenFunction Utf16TokenRoot = BurstKernels.Utf16Token;

        private static readonly Utf16RunFunction Utf16RunRoot = BurstKernels.Utf16Run;

        private static readonly JsonShortStringFunction JsonShortStringRoot = BurstKernels.JsonShortString;

        private static readonly JsonMixedUtf8Function JsonMixedUtf8Root = BurstKernels.JsonMixedUtf8;

        private static readonly InterleavedPairsFunction InterleavedPairsRoot = BurstKernels.InterleavedPairs;

        private static readonly PaddedPairsFunction PaddedPairsRoot = BurstKernels.PaddedPairs;

        private static readonly CollectionFunction CollectionRoot = BurstKernels.TransferCollection;

        private static readonly LayoutFunction LayoutRoot = BurstKernels.Layout;

        private static readonly ChaCha20Function ChaChaRoot = BurstKernels.ChaCha20;

        private static readonly LayoutPlannedFunction PlannedRoot = BurstKernels.LayoutPlanned;

        /// <summary>Gets the compiled capability mask. Bit 16 marks native execution without vector instructions.</summary>
        public static int Capabilities { get; private set; }

        #endregion

        #region Native signatures

        /// <summary>Returns the compiled backend capability mask.</summary>
        /// <returns>The available SIMD families or the native word fallback bit.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int CapabilityFunction();

        /// <summary>Copies exact non-overlapping bytes.</summary>
        /// <param name="destination">Output.</param>
        /// <param name="source">Input.</param>
        /// <param name="count">Bytes.</param>
        /// <returns>One on completion, or zero without writes for Core's native-copy fallback.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int CopyFunction(byte* destination, byte* source, uint count);

        /// <summary>Counts equal leading bytes.</summary>
        /// <param name="left">First input.</param>
        /// <param name="right">Second input.</param>
        /// <param name="count">Maximum bytes.</param>
        /// <returns>The matching prefix.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate uint CountMatchFunction(byte* left, byte* right, uint count);

        /// <summary>XORs complete input and keystream ranges.</summary>
        /// <param name="output">Output.</param>
        /// <param name="input">Input.</param>
        /// <param name="stream">Keystream.</param>
        /// <param name="count">Bytes.</param>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void XorFunction(byte* output, byte* input, byte* stream, uint count);

        /// <summary>Expands a validated periodic match.</summary>
        /// <param name="output">Output.</param>
        /// <param name="count">Bytes.</param>
        /// <param name="distance">Backward distance.</param>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void CopyMatchFunction(byte* output, uint count, uint distance);

        /// <summary>Counts structural UTF-8 array elements without changing the input.</summary>
        /// <param name="input">Complete input after the opening bracket.</param>
        /// <param name="length">Bytes.</param>
        /// <param name="flags">Zero for general arrays, one for flat scalar/string pairs.</param>
        /// <returns>The count or minus one.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonUtf8Function(byte* input, int length, uint flags);

        /// <summary>Counts structural UTF-16 array elements without changing the input.</summary>
        /// <param name="input">Complete code units after the opening bracket.</param>
        /// <param name="length">Code units.</param>
        /// <param name="flags">Zero for general arrays, one for flat scalar/string pairs.</param>
        /// <returns>The count or minus one.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonUtf16Function(ushort* input, int length, uint flags);

        /// <summary>Scans a bounded UTF-8 string body without writing or retaining its address.</summary>
        /// <param name="input">Read-only input.</param>
        /// <param name="length">Code units available.</param>
        /// <returns>Literal prefix length, or minus one to decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonLiteral8Function(byte* input, int length);

        /// <summary>Scans a bounded UTF-16 string body without writing or retaining its address.</summary>
        /// <param name="input">Read-only input.</param>
        /// <param name="length">Code units available.</param>
        /// <returns>Literal prefix length, or minus one to decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonLiteral16Function(ushort* input, int length);

        /// <summary>Scans a complete UTF-8 document window.</summary>
        /// <param name="input">Source bytes.</param>
        /// <param name="length">Byte count.</param>
        /// <param name="high">Receives one for possible non-ASCII.</param>
        /// <returns>Stop offset or negative status.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Document8Function(byte* input, int length, int* high);

        /// <summary>Compares a bounded UTF-16 literal prefix.</summary>
        /// <param name="input">Source units.</param>
        /// <param name="query">Query units.</param>
        /// <param name="length">Shared readable length.</param>
        /// <returns>Prefix length or negative status.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Match16Function(ushort* input, ushort* query, int length);

        /// <summary>Reduces sixteen decimal digits without consuming a reader cursor.</summary>
        /// <param name="input">Read-only digit window.</param>
        /// <param name="length">Exactly 16, 17 or 32 bytes.</param>
        /// <param name="point">Known UTF-8 decimal point offset or minus one.</param>
        /// <param name="result">Receives the magnitude only on success.</param>
        /// <returns>One for a complete result or zero to leave the output unchanged.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonDigitsFunction(byte* input, int length, int point, ulong* result);

        /// <summary>Compares two complete ordinary byte ranges.</summary>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <param name="count">Bytes.</param>
        /// <returns>One for equality.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int EqualFunction(byte* left, byte* right, uint count);

        /// <summary>Encodes a complete bounded UTF-16 window.</summary>
        /// <param name="source">Input.</param>
        /// <param name="length">Characters.</param>
        /// <param name="destination">Output.</param>
        /// <param name="capacity">Bytes.</param>
        /// <param name="consumed">Consumed characters.</param>
        /// <param name="written">Produced bytes.</param>
        /// <param name="flags">Policies.</param>
        /// <returns>OperationStatus.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Utf8EncodeFunction(ushort* source, int length, byte* destination,
            int capacity, int* consumed, int* written, uint flags);

        /// <summary>Decodes a complete bounded UTF-8 window.</summary>
        /// <param name="source">Input.</param>
        /// <param name="length">Bytes.</param>
        /// <param name="destination">Output.</param>
        /// <param name="capacity">Characters.</param>
        /// <param name="consumed">Consumed bytes.</param>
        /// <param name="written">Produced characters.</param>
        /// <param name="flags">Policies.</param>
        /// <returns>OperationStatus.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Utf8DecodeFunction(byte* source, int length, ushort* destination,
            int capacity, int* consumed, int* written, uint flags);

        /// <summary>Compares complete valid UTF-8 text.</summary>
        /// <param name="source">Input.</param>
        /// <param name="length">Bytes.</param>
        /// <param name="candidate">Candidate.</param>
        /// <param name="characters">Characters.</param>
        /// <returns>One for equality.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Utf8EqualFunction(byte* source, int length, ushort* candidate, int characters);

        /// <summary>Encodes bounded ASCII with a no-write refusal contract.</summary>
        /// <param name="source">Input.</param>
        /// <param name="length">Characters.</param>
        /// <param name="destination">Output.</param>
        /// <param name="flags">JSON escaping policy.</param>
        /// <returns>One on success.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int AsciiEncodeFunction(ushort* source, int length, byte* destination, uint flags);

        /// <summary>Decodes complete groups of four Unicode escapes.</summary>
        /// <param name="input">Input starting at a backslash.</param>
        /// <param name="length">Input units.</param>
        /// <param name="output">Disjoint writable window.</param>
        /// <param name="capacity">Output units.</param>
        /// <param name="step">One for UTF-8 or two for UTF-16.</param>
        /// <param name="written">Produced units.</param>
        /// <returns>Consumed units, or zero without writes when declined.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonUnicodeFunction(byte* input, int length, byte* output, int capacity, int step, int* written);

        /// <summary>Parses one dashed GUID into sixteen little-endian storage bytes.</summary>
        /// <param name="input">Complete unescaped token.</param>
        /// <param name="length">Input units.</param>
        /// <param name="step">One for UTF-8 or two for UTF-16.</param>
        /// <param name="output">Sixteen writable bytes.</param>
        /// <returns>One for success or zero without writes.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonGuidFunction(byte* input, int length, int step, byte* output);

        /// <summary>Checks canonical Boolean storage without copying.</summary>
        /// <param name="input">Read-only storage.</param>
        /// <param name="length">Number of bytes.</param>
        /// <returns>One for valid, zero for invalid or minus one to decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int ValidateBooleansFunction(byte* input, int length);

        /// <summary>Checks whether all integer magnitude bytes are zero.</summary>
        /// <param name="input">Read-only magnitude.</param>
        /// <param name="length">Number of bytes.</param>
        /// <returns>One for zero, zero for nonzero or minus one to decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int IsZeroMagnitudeFunction(byte* input, int length);

        /// <summary>Complements a complete integer magnitude after the carry has cleared.</summary>
        /// <param name="input">Input magnitude.</param>
        /// <param name="output">Disjoint output of the same length.</param>
        /// <param name="length">Byte count divisible by four.</param>
        /// <returns>One for success or zero without writes.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int ComplementMagnitudeFunction(byte* input, byte* output, int length);

        /// <summary>Accumulates all stripes of a long XXH3 input.</summary>
        /// <param name="source">Complete input.</param>
        /// <param name="length">Byte length.</param>
        /// <param name="secret">Core's 192-byte constant.</param>
        /// <param name="lanes">Eight initialized lanes.</param>
        /// <returns>One for success or zero without writes.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int XxHash3Function(byte* source, uint length, byte* secret, ulong* lanes);

        /// <summary>Checks complete code units for Latin-1 representability.</summary>
        /// <param name="source">Input.</param>
        /// <param name="length">Characters.</param>
        /// <returns>One when representable.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int IsLatin1Function(ushort* source, int length);

        /// <summary>Narrows a complete range with Core's existing partial-prefix-on-false contract.</summary>
        /// <param name="source">Input.</param>
        /// <param name="destination">Output.</param>
        /// <param name="length">Characters.</param>
        /// <returns>One on complete success.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int NarrowLatin1Function(ushort* source, byte* destination, int length);

        /// <summary>Widens complete Latin-1 into unpublished character storage.</summary>
        /// <param name="source">Input.</param>
        /// <param name="destination">Output.</param>
        /// <param name="length">Characters.</param>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void WidenLatin1Function(byte* source, ushort* destination, int length);

        /// <summary>Compares complete Latin-1 and UTF-16 ranges.</summary>
        /// <param name="source">Payload.</param>
        /// <param name="candidate">Candidate.</param>
        /// <param name="length">Characters.</param>
        /// <returns>One on equality.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Latin1EqualFunction(byte* source, ushort* candidate, int length);

        /// <summary>Copies and validates complete Boolean storage.</summary>
        /// <param name="input">The complete readable range.</param>
        /// <param name="output">The complete destination, which may equal the input.</param>
        /// <param name="length">The byte count of both ranges.</param>
        /// <returns>One for canonical storage, zero for invalid storage, or minus one when the kernel declines without writing.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int BooleanFunction(byte* input, byte* output, int length);

        /// <summary>Transfers complete records between two disjoint, validated ranges.</summary>
        /// <param name="source">First input byte.</param>
        /// <param name="destination">First output byte.</param>
        /// <param name="count">Complete records.</param>
        /// <param name="operation">Layout operation or negative element width.</param>
        /// <returns>One for completion, zero for decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int CollectionFunction(byte* source, byte* destination, int count, int operation);

        /// <summary>Transfers a bounded equal-width key and value prefix in wire order.</summary>
        /// <param name="payload">Wire bytes.</param><param name="keys">Key storage.</param>
        /// <param name="values">Value storage.</param><param name="count">Pairs.</param>
        /// <param name="width">Bytes per field.</param><param name="split">One reads the payload, zero writes it.</param>
        /// <returns>Completed pairs or zero on decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int InterleavedPairsFunction(byte* payload, byte* keys, byte* values, int count, int width, int split);

        /// <summary>Transfers verified padded tree pairs and their packed wire representation.</summary>
        /// <param name="input">First source byte.</param><param name="output">First destination byte.</param>
        /// <param name="count">Pairs.</param><param name="stride">Bytes per storage record.</param>
        /// <param name="keyOffset">First key byte.</param><param name="keyWidth">Key bytes.</param>
        /// <param name="valueOffset">First value byte.</param><param name="valueWidth">Value bytes.</param>
        /// <param name="expand">One unpacks, zero packs.</param>
        /// <returns>One for completion, zero without writes on decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int PaddedPairsFunction(byte* input, byte* output, int count, int stride,
            int keyOffset, int keyWidth, int valueOffset, int valueWidth, int expand);

        /// <summary>Copies a disjoint reused storage window or a collection payload.</summary>
        /// <param name="destination">Complete writable range.</param>
        /// <param name="source">Complete readable range.</param>
        /// <param name="count">Bytes.</param>
        /// <param name="collection">One for collection storage, zero otherwise.</param>
        /// <returns>One on completion or zero without writes.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int CopyPayloadFunction(byte* destination, byte* source, uint count, int collection);

        /// <summary>Writes a compact or raw UTF-16 payload into a reserved window.</summary>
        /// <param name="input">Complete input.</param>
        /// <param name="length">Number of characters.</param>
        /// <param name="output">Room for two bytes per character.</param>
        /// <returns>Positive record header, or zero without writes.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Utf16RecordFunction(ushort* input, int length, byte* output);

        /// <summary>Compares masked UTF-8 document bytes with a verified pattern.</summary>
        /// <param name="input">Readable document bytes.</param>
        /// <param name="expected">Expected bytes.</param>
        /// <param name="mask">Bytes to select.</param>
        /// <param name="length">Byte length of all three windows.</param>
        /// <returns>One for a match, zero for a mismatch.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int MaskedEqualFunction(byte* input, byte* expected, byte* mask, int length);

        /// <summary>Rebases the offsets of complete disjoint document rows.</summary>
        /// <param name="input">Source rows.</param>
        /// <param name="output">Output rows.</param>
        /// <param name="count">Number of 16-byte rows.</param>
        /// <param name="delta">Change in byte offset.</param>
        /// <returns>Number of complete rows copied.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int CopyRowsFunction(int* input, int* output, int count, int delta);

        /// <summary>Checks a raw UTF-16 payload against a reusable string.</summary>
        /// <param name="input">Raw UTF-16 bytes.</param>
        /// <param name="candidate">Candidate code units.</param>
        /// <param name="length">Common character count.</param>
        /// <returns>One for equal, zero for unequal.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Utf16EqualFunction(byte* input, ushort* candidate, int length);

        /// <summary>Scans complete JSON escape blocks starting at a backslash.</summary>
        /// <param name="input">Readable bytes.</param>
        /// <param name="length">Bytes available.</param>
        /// <param name="step">One for UTF-8 or two for UTF-16.</param>
        /// <param name="probe">Receives the next scan distance in units.</param>
        /// <returns>Completed bytes or zero on decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonEscapedFunction(byte* input, int length, int step, int* probe);

        /// <summary>Converts complete grouped layout blocks with verified field offsets.</summary>
        /// <param name="input">Source bytes.</param>
        /// <param name="output">Disjoint output.</param>
        /// <param name="count">Elements.</param>
        /// <param name="sourceStride">Bytes per source element.</param>
        /// <param name="destinationStride">Bytes per output element.</param>
        /// <param name="sourceOffsets">Source positions.</param>
        /// <param name="destinationOffsets">Output positions.</param>
        /// <param name="offsetCount">Number of mapped bytes.</param>
        /// <returns>Number of complete elements, zero on decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int GroupedLayoutFunction(byte* input, byte* output, int count, int sourceStride, int destinationStride, int* sourceOffsets, int* destinationOffsets, int offsetCount);

        /// <summary>Applies a cached portable layout plan to a disjoint prefix.</summary>
        /// <param name="input">Source bytes.</param>
        /// <param name="output">Destination bytes.</param>
        /// <param name="count">Complete elements.</param>
        /// <param name="descriptor">Validated portable layout descriptor.</param>
        /// <param name="unpack">One expands, zero packs.</param>
        /// <returns>Number of complete elements.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int PortableLayoutFunction(byte* input, byte* output, int count, void* descriptor, int unpack);

        /// <summary>Encodes a bounded JSON string body into private output.</summary>
        /// <param name="input">UTF-16 characters.</param>
        /// <param name="length">Character count.</param>
        /// <param name="output">Disjoint private output.</param>
        /// <param name="capacity">Available bytes.</param>
        /// <returns>Committed bytes or zero for a retry from the original position.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonWriteUtf8Function(ushort* input, int length, byte* output, int capacity);

        /// <summary>Decodes a bounded UTF-8 escape prefix into private scratch.</summary>
        /// <param name="input">Escaped body without quotes.</param>
        /// <param name="length">Available bytes.</param>
        /// <param name="output">Disjoint scratch of at least length bytes.</param>
        /// <param name="written">Receives the exact output length.</param>
        /// <returns>Consumed bytes or zero for a validated managed retry.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonUnescapeFunction(byte* input, int length, byte* output, int* written);

        /// <summary>Checks paired surrogates in a complete UTF-16 token.</summary>
        /// <param name="input">UTF-16 units.</param>
        /// <param name="length">Code unit count.</param>
        /// <returns>One for valid, zero for invalid or minus one on decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Utf16TokenFunction(ushort* input, int length);

        /// <summary>Writes one short record or two short compact records.</summary>
        /// <param name="first">First string.</param>
        /// <param name="length">First character count.</param>
        /// <param name="second">Optional second string.</param>
        /// <param name="other">Second character count, or zero.</param>
        /// <param name="output">Private record space.</param>
        /// <param name="room">Writable bytes.</param>
        /// <returns>Completed bytes or zero without writes.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int Utf16RunFunction(ushort* first, int length, ushort* second, int other, byte* output, uint room);

        /// <summary>Scans a short UTF-8 DOM key or value without consuming its opening quote.</summary>
        /// <param name="input">Bytes after the opening quote.</param>
        /// <param name="length">Available bytes.</param>
        /// <param name="key">One for a key, zero for a value.</param>
        /// <returns>Complete quoted width, complemented escape offset, or zero to retry.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonShortStringFunction(byte* input, int length, int key);

        /// <summary>Validates and decodes a mixed UTF-8 JSON literal in one pass.</summary>
        /// <param name="input">Bytes after the opening quote.</param>
        /// <param name="length">Available bytes.</param>
        /// <param name="output">Private UTF-16 scratch.</param>
        /// <param name="capacity">Capacity in code units.</param>
        /// <param name="written">Decoded units.</param>
        /// <returns>Bytes through the closing quote or zero on decline.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int JsonMixedUtf8Function(byte* input, int length, ushort* output, int capacity, int* written);

        /// <summary>Converts an eligible complete layout prefix.</summary>
        /// <param name="input">Source elements.</param>
        /// <param name="output">Destination elements.</param>
        /// <param name="count">Elements.</param>
        /// <param name="sourceStride">Input stride.</param>
        /// <param name="destinationStride">Output stride.</param>
        /// <param name="sourceOffsets">Source byte offsets.</param>
        /// <param name="destinationOffsets">Destination byte offsets.</param>
        /// <param name="offsetCount">Descriptor length.</param>
        /// <returns>Completed elements.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int LayoutFunction(byte* input, byte* output, int count, int sourceStride,
            int destinationStride, int* sourceOffsets, int* destinationOffsets, int offsetCount);

        /// <summary>Writes one, two or four consecutive ChaCha20 blocks.</summary>
        /// <param name="state">Read-only sixteen-word state.</param>
        /// <param name="output">Complete output.</param>
        /// <param name="blocks">Block count.</param>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void ChaCha20Function(uint* state, byte* output, int blocks);

        /// <summary>Converts complete leading elements using Core's pinned immutable plan.</summary>
        /// <param name="input">Input.</param>
        /// <param name="output">Output.</param>
        /// <param name="count">Elements.</param>
        /// <param name="plan">Complete descriptor.</param>
        /// <returns>Completed elements.</returns>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int LayoutPlannedFunction(byte* input, byte* output, int count, global::LuminPack.Utility.LuminLayoutPlan* plan);

        #endregion

        #region Registration

        /// <summary>Publishes available kernels after Burst has confirmed native execution.</summary>
        /// <returns>False without registration when Burst is disabled, unsupported, or another backend is already published.</returns>
        /// <remarks>Call at a controlled initialization boundary. Compilation errors propagate before any Core registration changes.</remarks>
        public static bool TryRegister()
        {
            lock (Sync)
            {
                if (LuminPackBurst.IsRegistered || !BurstCompiler.IsEnabled)
                    return false;
                if (!_compiled)
                {
                    var probe = BurstCompiler.CompileFunctionPointer<CapabilityFunction>(CapabilityRoot);
                    if (!probe.IsCreated)
                        return false;
                    int available = probe.Invoke();
                    if (available == 0)
                        return false;
                    var copy = BurstCompiler.CompileFunctionPointer<CopyFunction>(CopyRoot);
                    var match = BurstCompiler.CompileFunctionPointer<CountMatchFunction>(MatchRoot);
                    var xor = BurstCompiler.CompileFunctionPointer<XorFunction>(XorRoot);
                    var expand = BurstCompiler.CompileFunctionPointer<CopyMatchFunction>(ExpandRoot);
                    var table = new LuminPackBurst.KernelTable
                    {
                        Version = LuminPackBurst.AbiVersion,
                        Copy = (delegate* unmanaged[Cdecl]<byte*, byte*, uint, int>)(void*)copy.Value,
                        CountMatch = (delegate* unmanaged[Cdecl]<byte*, byte*, uint, uint>)(void*)match.Value,
                        Xor = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, uint, void>)(void*)xor.Value,
                        CopyMatch = (delegate* unmanaged[Cdecl]<byte*, uint, uint, void>)(void*)expand.Value
                    };
                    // Uncreated function pointers have a zero Value. A missing slot must
                    // leave its own Core fallback available without disabling other slots.
                    bool any = copy.IsCreated || match.IsCreated || xor.IsCreated || expand.IsCreated;
                    any |= CompileTextKernels(ref table);
                    any |= CompileLayoutAndCrypto(ref table);
                    any |= CompileLatin1Kernels(ref table);
                    any |= CompileJsonKernels(ref table);
                    var boolean = BurstCompiler.CompileFunctionPointer<BooleanFunction>(BooleanRoot);
                    table.CopyBooleans = (delegate* unmanaged[Cdecl]<byte*, byte*, int, int>)(void*)boolean.Value;
                    any |= boolean.IsCreated;
                    any |= CompileSimdKernels(ref table);
                    var collection = BurstCompiler.CompileFunctionPointer<CollectionFunction>(CollectionRoot);
                    table.TransferCollection = (delegate* unmanaged[Cdecl]<byte*, byte*, int, int, int>)(void*)collection.Value;
                    any |= collection.IsCreated;
                    var padded = BurstCompiler.CompileFunctionPointer<PaddedPairsFunction>(PaddedPairsRoot);
                    table.PaddedPairs = (delegate* unmanaged[Cdecl]<byte*, byte*, int, int, int, int, int, int, int, int>)(void*)padded.Value;
                    any |= padded.IsCreated;
                    var interleaved = BurstCompiler.CompileFunctionPointer<InterleavedPairsFunction>(InterleavedPairsRoot);
                    table.InterleavedPairs = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, int, int, int, int>)(void*)interleaved.Value;
                    any |= interleaved.IsCreated;
                    var copyPayload = BurstCompiler.CompileFunctionPointer<CopyPayloadFunction>(CopyPayloadRoot);
                    table.CopyPayload = (delegate* unmanaged[Cdecl]<byte*, byte*, uint, int, int>)(void*)copyPayload.Value;
                    any |= copyPayload.IsCreated;
                    var utf16Record = BurstCompiler.CompileFunctionPointer<Utf16RecordFunction>(Utf16RecordRoot);
                    table.Utf16Record = (delegate* unmanaged[Cdecl]<ushort*, int, byte*, int>)(void*)utf16Record.Value;
                    any |= utf16Record.IsCreated;
                    var maskedEqual = BurstCompiler.CompileFunctionPointer<MaskedEqualFunction>(MaskedEqualRoot);
                    table.MaskedEqual = (delegate* unmanaged[Cdecl]<byte*, byte*, byte*, int, int>)(void*)maskedEqual.Value;
                    any |= maskedEqual.IsCreated;
                    var copyRows = BurstCompiler.CompileFunctionPointer<CopyRowsFunction>(CopyRowsRoot);
                    table.CopyRows = (delegate* unmanaged[Cdecl]<int*, int*, int, int, int>)(void*)copyRows.Value;
                    any |= copyRows.IsCreated;
                    var utf16Equal = BurstCompiler.CompileFunctionPointer<Utf16EqualFunction>(Utf16EqualRoot);
                    table.Utf16Equal = (delegate* unmanaged[Cdecl]<byte*, ushort*, int, int>)(void*)utf16Equal.Value;
                    any |= utf16Equal.IsCreated;
                    var jsonEscaped = BurstCompiler.CompileFunctionPointer<JsonEscapedFunction>(JsonEscapedRoot);
                    table.JsonEscaped = (delegate* unmanaged[Cdecl]<byte*, int, int, int*, int>)(void*)jsonEscaped.Value;
                    any |= jsonEscaped.IsCreated;
                    var groupedLayout = BurstCompiler.CompileFunctionPointer<GroupedLayoutFunction>(GroupedLayoutRoot);
                    table.GroupedLayout = (delegate* unmanaged[Cdecl]<byte*, byte*, int, int, int, int*, int*, int, int>)(void*)groupedLayout.Value;
                    any |= groupedLayout.IsCreated;
                    var portableLayout = BurstCompiler.CompileFunctionPointer<PortableLayoutFunction>(PortableLayoutRoot);
                    table.PortableLayout = (delegate* unmanaged[Cdecl]<byte*, byte*, int, void*, int, int>)(void*)portableLayout.Value;
                    any |= portableLayout.IsCreated;
                    var jsonWriteUtf8 = BurstCompiler.CompileFunctionPointer<JsonWriteUtf8Function>(JsonWriteUtf8Root);
                    table.JsonWriteUtf8 = (delegate* unmanaged[Cdecl]<ushort*, int, byte*, int, int>)(void*)jsonWriteUtf8.Value;
                    any |= jsonWriteUtf8.IsCreated;
                    var jsonUnescape = BurstCompiler.CompileFunctionPointer<JsonUnescapeFunction>(JsonUnescapeRoot);
                    table.JsonUnescape = (delegate* unmanaged[Cdecl]<byte*, int, byte*, int*, int>)(void*)jsonUnescape.Value;
                    any |= jsonUnescape.IsCreated;
                    var utf16Token = BurstCompiler.CompileFunctionPointer<Utf16TokenFunction>(Utf16TokenRoot);
                    table.Utf16Token = (delegate* unmanaged[Cdecl]<ushort*, int, int>)(void*)utf16Token.Value;
                    any |= utf16Token.IsCreated;
                    var utf16Run = BurstCompiler.CompileFunctionPointer<Utf16RunFunction>(Utf16RunRoot);
                    table.Utf16Run = (delegate* unmanaged[Cdecl]<ushort*, int, ushort*, int, byte*, uint, int>)(void*)utf16Run.Value;
                    any |= utf16Run.IsCreated;
                    var jsonShortString = BurstCompiler.CompileFunctionPointer<JsonShortStringFunction>(JsonShortStringRoot);
                    table.JsonShortString = (delegate* unmanaged[Cdecl]<byte*, int, int, int>)(void*)jsonShortString.Value;
                    any |= jsonShortString.IsCreated;
                    var jsonMixedUtf8 = BurstCompiler.CompileFunctionPointer<JsonMixedUtf8Function>(JsonMixedUtf8Root);
                    table.JsonMixedUtf8 = (delegate* unmanaged[Cdecl]<byte*, int, ushort*, int, int*, int>)(void*)jsonMixedUtf8.Value;
                    any |= jsonMixedUtf8.IsCreated;
                    if (!any)
                        return false;
                    _table = table;
                    Capabilities = available;
                    _compiled = true;
                }

                LuminPackBurst.Register(_table);
                return true;
            }
        }

        /// <summary>Registers available Burst kernels before scene loading, retaining Core when compilation is disabled or unsupported.</summary>
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void Register() => TryRegister();

        /// <summary>Compiles shared Core structural and literal scans and appends their optional ABI slots.</summary>
        /// <param name="table">The unpublished registration.</param>
        /// <returns>Whether any function pointer was created.</returns>
        private static bool CompileJsonKernels(ref LuminPackBurst.KernelTable table)
        {
            var utf8 = BurstCompiler.CompileFunctionPointer<JsonUtf8Function>(Json8Root);
            var utf16 = BurstCompiler.CompileFunctionPointer<JsonUtf16Function>(Json16Root);
            table.JsonArrayHintUtf8 = (delegate* unmanaged[Cdecl]<byte*, int, uint, int>)(void*)utf8.Value;
            table.JsonArrayHintUtf16 = (delegate* unmanaged[Cdecl]<char*, int, uint, int>)(void*)utf16.Value;
            var literal8 = BurstCompiler.CompileFunctionPointer<JsonLiteral8Function>(Literal8Root);
            table.JsonLiteralUtf8 = (delegate* unmanaged[Cdecl]<byte*, int, int>)(void*)literal8.Value;
            var literal16 = BurstCompiler.CompileFunctionPointer<JsonLiteral16Function>(Literal16Root);
            table.JsonLiteralUtf16 = (delegate* unmanaged[Cdecl]<char*, int, int>)(void*)literal16.Value;
            var document = BurstCompiler.CompileFunctionPointer<Document8Function>(Document8Root);
            table.JsonDocumentUtf8 = (delegate* unmanaged[Cdecl]<byte*, int, int*, int>)(void*)document.Value;
            var match = BurstCompiler.CompileFunctionPointer<Match16Function>(Match16Root);
            table.JsonMatchUtf16 = (delegate* unmanaged[Cdecl]<char*, char*, int, int>)(void*)match.Value;
            var digits = BurstCompiler.CompileFunctionPointer<JsonDigitsFunction>(JsonDigitsRoot);
            table.JsonDigits = (delegate* unmanaged[Cdecl]<byte*, int, int, ulong*, int>)(void*)digits.Value;
            return utf8.IsCreated || utf16.IsCreated || literal8.IsCreated || literal16.IsCreated ||
                document.IsCreated || match.IsCreated || digits.IsCreated;
        }

        /// <summary>Compiles every text pointer before the registration table is published.</summary>
        /// <param name="table">The unpublished table.</param>
        /// <returns>Whether any function pointer was created.</returns>
        private static bool CompileTextKernels(ref LuminPackBurst.KernelTable table)
        {
            var equal = BurstCompiler.CompileFunctionPointer<EqualFunction>(EqualRoot);
            var encode = BurstCompiler.CompileFunctionPointer<Utf8EncodeFunction>(EncodeRoot);
            var decode = BurstCompiler.CompileFunctionPointer<Utf8DecodeFunction>(DecodeRoot);
            var textEqual = BurstCompiler.CompileFunctionPointer<Utf8EqualFunction>(TextEqualRoot);
            var ascii = BurstCompiler.CompileFunctionPointer<AsciiEncodeFunction>(AsciiRoot);
            table.Equal = (delegate* unmanaged[Cdecl]<byte*, byte*, uint, int>)(void*)equal.Value;
            table.Utf8Encode = (delegate* unmanaged[Cdecl]<char*, int, byte*, int, int*, int*, uint, int>)(void*)encode.Value;
            table.Utf8Decode = (delegate* unmanaged[Cdecl]<byte*, int, char*, int, int*, int*, uint, int>)(void*)decode.Value;
            table.Utf8Equal = (delegate* unmanaged[Cdecl]<byte*, int, char*, int, int>)(void*)textEqual.Value;
            table.AsciiEncode = (delegate* unmanaged[Cdecl]<char*, int, byte*, uint, int>)(void*)ascii.Value;
            return equal.IsCreated || encode.IsCreated || decode.IsCreated || textEqual.IsCreated || ascii.IsCreated;
        }

        /// <summary>Attaches the available text and storage kernels before publication.</summary>
        /// <param name="table">The unpublished table.</param>
        /// <returns>Whether any function pointer was created.</returns>
        private static bool CompileSimdKernels(ref LuminPackBurst.KernelTable table)
        {
            var hash = BurstCompiler.CompileFunctionPointer<XxHash3Function>(XxHash3Root);
            table.XxHash3Accumulate = (delegate* unmanaged[Cdecl]<byte*, uint, byte*, ulong*, int>)(void*)hash.Value;
            var jsonUnicode = BurstCompiler.CompileFunctionPointer<JsonUnicodeFunction>(JsonUnicodeRoot);
            table.JsonUnicode = (delegate* unmanaged[Cdecl]<byte*, int, byte*, int, int, int*, int>)(void*)jsonUnicode.Value;
            var jsonGuid = BurstCompiler.CompileFunctionPointer<JsonGuidFunction>(JsonGuidRoot);
            table.JsonGuid = (delegate* unmanaged[Cdecl]<byte*, int, int, byte*, int>)(void*)jsonGuid.Value;
            var validateBooleans = BurstCompiler.CompileFunctionPointer<ValidateBooleansFunction>(ValidateBooleansRoot);
            table.ValidateBooleans = (delegate* unmanaged[Cdecl]<byte*, int, int>)(void*)validateBooleans.Value;
            var isZeroMagnitude = BurstCompiler.CompileFunctionPointer<IsZeroMagnitudeFunction>(IsZeroMagnitudeRoot);
            table.IsZeroMagnitude = (delegate* unmanaged[Cdecl]<byte*, int, int>)(void*)isZeroMagnitude.Value;
            var complementMagnitude = BurstCompiler.CompileFunctionPointer<ComplementMagnitudeFunction>(ComplementMagnitudeRoot);
            table.ComplementMagnitude = (delegate* unmanaged[Cdecl]<byte*, byte*, int, int>)(void*)complementMagnitude.Value;
            return hash.IsCreated ||
                jsonUnicode.IsCreated ||
                jsonGuid.IsCreated ||
                validateBooleans.IsCreated ||
                isZeroMagnitude.IsCreated ||
                complementMagnitude.IsCreated;
        }

        /// <summary>Compiles compact-record kernels before publishing the complete table.</summary>
        /// <param name="table">Unpublished table.</param>
        /// <returns>Whether any function pointer was created.</returns>
        private static bool CompileLatin1Kernels(ref LuminPackBurst.KernelTable table)
        {
            var check = BurstCompiler.CompileFunctionPointer<IsLatin1Function>(Latin1CheckRoot);
            var narrow = BurstCompiler.CompileFunctionPointer<NarrowLatin1Function>(Latin1NarrowRoot);
            var widen = BurstCompiler.CompileFunctionPointer<WidenLatin1Function>(Latin1WidenRoot);
            var equal = BurstCompiler.CompileFunctionPointer<Latin1EqualFunction>(Latin1EqualRoot);
            table.IsLatin1 = (delegate* unmanaged[Cdecl]<char*, int, int>)(void*)check.Value;
            table.NarrowLatin1 = (delegate* unmanaged[Cdecl]<char*, byte*, int, int>)(void*)narrow.Value;
            table.WidenLatin1 = (delegate* unmanaged[Cdecl]<byte*, char*, int, void>)(void*)widen.Value;
            table.Latin1Equal = (delegate* unmanaged[Cdecl]<byte*, char*, int, int>)(void*)equal.Value;
            return check.IsCreated || narrow.IsCreated || widen.IsCreated || equal.IsCreated;
        }

        /// <summary>Compiles layout and cipher pointers before publishing the table.</summary>
        /// <param name="table">Unpublished table.</param>
        /// <returns>Whether any function pointer was created.</returns>
        private static bool CompileLayoutAndCrypto(ref LuminPackBurst.KernelTable table)
        {
            var layout = BurstCompiler.CompileFunctionPointer<LayoutFunction>(LayoutRoot);
            var cipher = BurstCompiler.CompileFunctionPointer<ChaCha20Function>(ChaChaRoot);
            var planned = BurstCompiler.CompileFunctionPointer<LayoutPlannedFunction>(PlannedRoot);
            table.Layout = (delegate* unmanaged[Cdecl]<byte*, byte*, int, int, int, int*, int*, int, int>)(void*)layout.Value;
            table.ChaCha20 = (delegate* unmanaged[Cdecl]<uint*, byte*, int, void>)(void*)cipher.Value;
            table.LayoutPlanned = (delegate* unmanaged[Cdecl]<byte*, byte*, int,
                global::LuminPack.Utility.LuminLayoutPlan*, int>)(void*)planned.Value;
            return layout.IsCreated || cipher.IsCreated || planned.IsCreated;
        }

        #endregion
    }
}
#endif
