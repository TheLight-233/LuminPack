#if NETSTANDARD2_1
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using LuminPack.Code;

namespace LuminPack.Core;

/// <summary>Publishes netstandard2.1-only native acceleration hooks without depending on Unity or Burst assemblies.</summary>
/// <remarks>
/// Only trusted initialization code may register kernels. Native code owns ISA selection and must obey the documented
/// complete-range, validation, overlap and lifetime contracts. Registration is atomic; clearing a table does not wait
/// for calls already using its snapshot. Keep native code alive until those calls finish. No backend is installed by default.
/// </remarks>
public static unsafe partial class LuminPackBurst
{
    /// <summary>The supported native kernel table ABI.</summary>
    public const uint AbiVersion = 11;

    /// <summary>A copied table of optional Cdecl kernels; a null field leaves that operation on its existing path.</summary>
    /// <remarks>Pointers receive pinned, complete caller-owned ranges and must never retain them or throw across the ABI.</remarks>
    public struct KernelTable
    {
        /// <summary>Selects the current ABI or a supported legacy version; newer slots are disabled for legacy tables.</summary>
        public uint Version;

        /// <summary>Copies destination, source and byte count; returns one on completion, or zero without writes to retain Core's native copy.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, uint, int> Copy;

        /// <summary>Compares two complete byte ranges; returns one for equality and zero otherwise.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, uint, int> Equal;

        /// <summary>Encodes UTF-16 to UTF-8: source/count, destination/capacity, consumed, written, flags; returns OperationStatus or -1 without writes when unsupported.</summary>
        public delegate* unmanaged[Cdecl]<char*, int, byte*, int, int*, int*, uint, int> Utf8Encode;

        /// <summary>Decodes UTF-8 to UTF-16 with the same count/status/flag contract as <see cref="Utf8Encode"/>.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, char*, int, int*, int*, uint, int> Utf8Decode;

        /// <summary>Compares complete UTF-8 and UTF-16 ranges; returns one only for valid exactly equal text, zero for mismatch or invalid input.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, char*, int, int> Utf8Equal;

        /// <summary>Encodes complete unquoted ASCII text; flag bit zero excludes JSON escapes. Returns one on success, or zero without writes.</summary>
        public delegate* unmanaged[Cdecl]<char*, int, byte*, uint, int> AsciiEncode;

        /// <summary>Converts leading complete layout elements: input/output, count, strides, source/destination byte-offset arrays and their length; returns completed elements.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, int, int, int, int*, int*, int, int> Layout;

        /// <summary>Counts equal leading bytes within two complete ranges; returns at most the supplied byte count.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, uint, uint> CountMatch;

        /// <summary>Expands a periodic LZ match: destination, count and positive backward distance; supports overlap and bounded tails.</summary>
        public delegate* unmanaged[Cdecl]<byte*, uint, uint, void> CopyMatch;

        /// <summary>Writes one, two or four consecutive 64-byte ChaCha20 blocks from sixteen words without modifying the state.</summary>
        public delegate* unmanaged[Cdecl]<uint*, byte*, int, void> ChaCha20;

        /// <summary>XORs complete input and keystream ranges into output; exact in-place input/output aliasing is supported.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, byte*, uint, void> Xor;

        /// <summary>Checks complete UTF-16 code units for Latin-1 representability without writes.</summary>
        public delegate* unmanaged[Cdecl]<char*, int, int> IsLatin1;

        /// <summary>Narrows complete UTF-16 to Latin-1; zero means unrepresentable and may leave a narrowed prefix, matching Core's existing contract.</summary>
        public delegate* unmanaged[Cdecl]<char*, byte*, int, int> NarrowLatin1;

        /// <summary>Widens a complete Latin-1 payload into unpublished UTF-16 storage.</summary>
        public delegate* unmanaged[Cdecl]<byte*, char*, int, void> WidenLatin1;

        /// <summary>Compares a complete Latin-1 payload with the same number of UTF-16 code units.</summary>
        public delegate* unmanaged[Cdecl]<byte*, char*, int, int> Latin1Equal;

        /// <summary>Converts a complete element prefix using Core's immutable precomputed layout plan.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, int, global::LuminPack.Utility.LuminLayoutPlan*, int> LayoutPlanned;
        /// <summary>Returns a structural JSON array length hint for complete UTF-8 input after the opening bracket; flags select ordinary (zero) or flat entry (one) scanning.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, uint, int> JsonArrayHintUtf8;
        /// <summary>Returns a structural JSON array length hint for complete UTF-16 code units after the opening bracket; minus one declines sizing.</summary>
        public delegate* unmanaged[Cdecl]<char*, int, uint, int> JsonArrayHintUtf16;

        /// <summary>Copies and checks Boolean bytes, returning one for canonical, zero for invalid or minus one to decline before writing.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, int, int> CopyBooleans;

        /// <summary>Returns the first quote, backslash or control byte, the byte count if clean, or minus one to decline.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, int> JsonLiteralUtf8;
        /// <summary>Returns the first quote, backslash or control unit, the unit count if clean, or minus one to decline.</summary>
        public delegate* unmanaged[Cdecl]<char*, int, int> JsonLiteralUtf16;

        /// <summary>Decodes complete groups of four Unicode escapes. Consumed units, or zero without writes when declined.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, byte*, int, int, int*, int> JsonUnicode;
        /// <summary>Parses one dashed GUID into sixteen little-endian storage bytes. One for success or zero without writes.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, int, byte*, int> JsonGuid;
        /// <summary>Checks canonical Boolean storage without copying. One for valid, zero for invalid or minus one to decline.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, int> ValidateBooleans;
        /// <summary>Checks whether all integer magnitude bytes are zero. One for zero, zero for nonzero or minus one to decline.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, int> IsZeroMagnitude;
        /// <summary>Complements a complete integer magnitude after the carry has cleared. One for success or zero without writes.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, int, int> ComplementMagnitude;
        /// <summary>Updates eight XXH3 lanes for a complete long input and the standard 192-byte secret.</summary>
        public delegate* unmanaged[Cdecl]<byte*, uint, byte*, ulong*, int> XxHash3Accumulate;
        /// <summary>Scans a UTF-8 DOM literal, reporting possible non-ASCII input. Minus one means no stop, minus two declines.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, int*, int> JsonDocumentUtf8;
        /// <summary>Compares a UTF-16 literal prefix up to a backslash. Minus one indicates a mismatch, minus two declines.</summary>
        public delegate* unmanaged[Cdecl]<char*, char*, int, int> JsonMatchUtf16;
        /// <summary>Transfers validated disjoint collection storage. Operations 0 to 3 pack, expand, remove a gap, or gather set values.
        /// Negative operations reverse elements of the given absolute width. One means success, zero declines without writes.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, int, int, int> TransferCollection;
        /// <summary>Reduces sixteen UTF-8 or UTF-16 digits, optionally skipping a known UTF-8 decimal point.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, int, ulong*, int> JsonDigits;
        /// <summary>Transfers padded pairs using two proven field ranges and a complete disjoint wire window.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, int, int, int, int, int, int, int, int> PaddedPairs;
        /// <summary>Interleaves equal-width fields or splits a wire prefix into exclusive key and value arrays.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, byte*, int, int, int, int> InterleavedPairs;
        /// <summary>Copies a disjoint reused storage window or a collection payload.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, uint, int, int> CopyPayload;
        /// <summary>Writes a compact or raw UTF-16 payload into a reserved window.</summary>
        public delegate* unmanaged[Cdecl]<ushort*, int, byte*, int> Utf16Record;
        /// <summary>Compares masked UTF-8 document bytes with a verified pattern.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, byte*, int, int> MaskedEqual;
        /// <summary>Rebases the offsets of complete disjoint document rows.</summary>
        public delegate* unmanaged[Cdecl]<int*, int*, int, int, int> CopyRows;
        /// <summary>Checks a raw UTF-16 payload against a reusable string.</summary>
        public delegate* unmanaged[Cdecl]<byte*, ushort*, int, int> Utf16Equal;
        /// <summary>Scans complete JSON escape blocks starting at a backslash.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, int, int*, int> JsonEscaped;
        /// <summary>Converts complete grouped layout blocks with verified field offsets.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, int, int, int, int*, int*, int, int> GroupedLayout;
        /// <summary>Applies a cached portable layout plan to a disjoint prefix.</summary>
        public delegate* unmanaged[Cdecl]<byte*, byte*, int, void*, int, int> PortableLayout;
        /// <summary>Encodes a bounded JSON string body into private output.</summary>
        public delegate* unmanaged[Cdecl]<ushort*, int, byte*, int, int> JsonWriteUtf8;
        /// <summary>Decodes a bounded UTF-8 escape prefix into private scratch.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, byte*, int*, int> JsonUnescape;
        /// <summary>Checks paired surrogates in a complete UTF-16 token.</summary>
        public delegate* unmanaged[Cdecl]<ushort*, int, int> Utf16Token;
        /// <summary>Writes one short record or two short compact records.</summary>
        public delegate* unmanaged[Cdecl]<ushort*, int, ushort*, int, byte*, uint, int> Utf16Run;
        /// <summary>Scans a short UTF-8 DOM key or value without consuming its opening quote.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, int, int> JsonShortString;
        /// <summary>Validates and decodes a mixed UTF-8 JSON literal in one pass.</summary>
        public delegate* unmanaged[Cdecl]<byte*, int, ushort*, int, int*, int> JsonMixedUtf8;

    }

    private sealed class Registration
    {
        internal readonly KernelTable Table;

        /// <summary>Captures an immutable copy of a caller's kernel configuration.</summary>
        /// <param name="table">The ABI-validated kernel table.</param>
        internal Registration(KernelTable table) => Table = table;
    }

    private static Registration? _registration;

    /// <summary>Gets whether a table has been registered; individual slots can still be null.</summary>
    public static bool IsRegistered => Volatile.Read(ref _registration) is not null;

    /// <summary>Atomically installs a copied table whose kernels and native code remain owned by the caller.</summary>
    /// <param name="kernels">The table with <see cref="KernelTable.Version"/> set to <see cref="AbiVersion"/>.</param>
    public static void Register(KernelTable kernels)
    {
        if (kernels.Version < 2 || kernels.Version > AbiVersion)
            LuminPackExceptionHelper.ThrowArgumentException("Unsupported LuminPackBurst kernel table ABI.", nameof(kernels));
        if (kernels.Version == 2)
        {
            // Existing managed version-two callers keep their original table semantics.
            kernels.IsLatin1 = null;
            kernels.NarrowLatin1 = null;
            kernels.WidenLatin1 = null;
            kernels.Latin1Equal = null;
            kernels.LayoutPlanned = null;
        }
        if (kernels.Version < 4)
        {
            kernels.JsonArrayHintUtf8 = null;
            kernels.JsonArrayHintUtf16 = null;
        }
        if (kernels.Version < 5)
            kernels.CopyBooleans = null;
        if (kernels.Version < 6)
        {
            kernels.JsonLiteralUtf8 = null;
            kernels.JsonLiteralUtf16 = null;
        }
        if (kernels.Version < 7)
        {
            kernels.JsonUnicode = null;
            kernels.JsonGuid = null;
            kernels.ValidateBooleans = null;
            kernels.IsZeroMagnitude = null;
            kernels.ComplementMagnitude = null;
            kernels.XxHash3Accumulate = null;
        }
        if (kernels.Version < 8)
        {
            kernels.JsonDocumentUtf8 = null;
            kernels.JsonMatchUtf16 = null;
        }
        if (kernels.Version < 9)
        {
            kernels.TransferCollection = null;
            kernels.JsonDigits = null;
        }
        if (kernels.Version < 10)
        {
            kernels.PaddedPairs = null;
            kernels.InterleavedPairs = null;
        }
        if (kernels.Version < 11)
        {
            kernels.CopyPayload = null;
            kernels.Utf16Record = null;
            kernels.MaskedEqual = null;
            kernels.CopyRows = null;
            kernels.Utf16Equal = null;
            kernels.JsonEscaped = null;
            kernels.GroupedLayout = null;
            kernels.PortableLayout = null;
            kernels.JsonWriteUtf8 = null;
            kernels.JsonUnescape = null;
            kernels.Utf16Token = null;
            kernels.Utf16Run = null;
            kernels.JsonShortString = null;
            kernels.JsonMixedUtf8 = null;
        }
        Volatile.Write(ref _registration, new Registration(kernels));
    }

    /// <summary>Transfers a verified prefix while the wire buffer and both arrays are pinned.</summary>
    /// <param name="payload">Interleaved bytes.</param><param name="keys">Key bytes.</param>
    /// <param name="values">Value bytes.</param><param name="count">Complete pairs.</param>
    /// <param name="width">Bytes per field.</param><param name="split">True to read the wire payload.</param>
    /// <returns>The completed pair count, or zero on decline.</returns>
    internal static int InterleavedPrefix(ref byte payload, ref byte keys, ref byte values, int count, int width, bool split)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.InterleavedPairs == null)
            return 0;
        fixed (byte* wire = &payload)
        fixed (byte* firstKey = &keys)
        fixed (byte* firstValue = &values)
        {
            int done = registration.Table.InterleavedPairs(wire, firstKey, firstValue, count, width, split ? 1 : 0);
            return (uint)done <= (uint)count ? done : 0;
        }
    }

    /// <summary>Whether a backend can attempt verified tree pair layouts.</summary>
    internal static bool HasPaddedPairs
    {
        get
        {
            var registration = Volatile.Read(ref _registration);
            return registration is not null && registration.Table.PaddedPairs != null;
        }
    }

    /// <summary>Pins a validated tree snapshot and its disjoint wire payload for one call.</summary>
    /// <param name="input">Source bytes.</param><param name="output">Destination bytes.</param>
    /// <param name="count">Pairs.</param><param name="stride">Bytes per storage record.</param>
    /// <param name="keyOffset">First key byte.</param><param name="keyWidth">Key bytes.</param>
    /// <param name="valueOffset">First value byte.</param><param name="valueWidth">Value bytes.</param>
    /// <param name="expand">One unpacks, zero packs.</param><returns>Whether the transfer completed.</returns>
    internal static bool TryPaddedPairs(ReadOnlySpan<byte> input, Span<byte> output, int count, int stride,
        int keyOffset, int keyWidth, int valueOffset, int valueWidth, int expand)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.PaddedPairs == null)
            return false;
        fixed (byte* source = input)
        fixed (byte* destination = output)
            return registration.Table.PaddedPairs(source, destination, count, stride, keyOffset, keyWidth,
                valueOffset, valueWidth, expand) == 1;
    }

    /// <summary>Pins two disjoint collection ranges for one synchronous call after the caller proves the entry layout.</summary>
    /// <param name="input">First source byte.</param><param name="output">First destination byte.</param>
    /// <param name="count">Complete elements.</param><param name="operation">Storage operation or negative element width.</param>
    /// <returns>Whether the requested range was transferred.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryTransferCollection(ref byte input, ref byte output, int count, int operation)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.TransferCollection == null || count <= 0)
            return false;
        fixed (byte* source = &input)
        fixed (byte* destination = &output)
            return registration.Table.TransferCollection(source, destination, count, operation) == 1;
    }

    /// <summary>Copies and validates Boolean bytes through the optional native kernel.</summary>
    /// <param name="source">The first byte of the validated input.</param>
    /// <param name="destination">The first byte of the complete writable destination.</param>
    /// <param name="length">The length of both ranges.</param>
    /// <returns>One for canonical storage, zero for invalid storage, or minus one to use Core.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryCopyBooleans(ref byte source, ref byte destination, int length)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null)
            return -1;
        var kernel = registration.Table.CopyBooleans;
        return kernel == null ? -1 : InvokeCopyBooleans(kernel, ref source, ref destination, length);
    }

    /// <summary>Keeps the pinned native call frame off the managed Boolean copy path.</summary>
    /// <param name="kernel">The native function from the captured table.</param>
    /// <param name="source">The first byte of the validated input.</param>
    /// <param name="destination">The first byte of the complete writable destination.</param>
    /// <param name="length">The length of both ranges.</param>
    /// <returns>The native kernel's result.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int InvokeCopyBooleans(delegate* unmanaged[Cdecl]<byte*, byte*, int, int> kernel,
        ref byte source, ref byte destination, int length)
    {
        fixed (byte* input = &source)
        fixed (byte* output = &destination)
            return kernel(input, output, length);
    }

    /// <summary>Stops publishing native kernels to subsequent calls without unloading native code or draining active calls.</summary>
    public static void Clear() => Volatile.Write(ref _registration, null);

    /// <summary>Gets whether complete UTF-8 decoding can be attempted.</summary>
    internal static bool HasUtf8Decode
    {
        get
        {
            var registration = Volatile.Read(ref _registration);
            return registration is not null && registration.Table.Utf8Decode != null;
        }
    }

    /// <summary>Gets whether complete ASCII encoding can be attempted.</summary>
    internal static bool HasAsciiEncode
    {
        get
        {
            var registration = Volatile.Read(ref _registration);
            return registration is not null && registration.Table.AsciiEncode != null;
        }
    }

    /// <summary>Gets whether a layout conversion hook is currently available.</summary>
    internal static bool HasLayout
    {
        get
        {
            var registration = Volatile.Read(ref _registration);
            return registration is not null && (registration.Table.Layout != null || registration.Table.LayoutPlanned != null);
        }
    }

    /// <summary>Checks native layout eligibility before creating a converter's lazy descriptors.</summary>
    /// <param name="count">Complete elements.</param><returns>Whether the selected backend can receive this batch.</returns>
    internal static bool UseLayout(int count)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null)
            return false;
        if (registration.Table.LayoutPlanned != null)
            return LuminKernelPolicy.UseNativeLayout(count);
        return registration.Table.Layout != null || LuminKernelPolicy.UseNativeLayout(count) &&
            (registration.Table.GroupedLayout != null || registration.Table.PortableLayout != null);
    }

    /// <summary>Attempts the optional complete non-overlapping raw copy.</summary>
    /// <param name="destination">The first byte of the complete writable range.</param>
    /// <param name="source">The first byte of the complete readable range.</param>
    /// <param name="count">The byte count.</param>
    /// <returns>Whether a registered kernel completed the copy.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryCopy(ref byte destination, ref byte source, uint count)
    {
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.Copy == null || count == 0 || count > LuminKernelPolicy.ShortCopyLimit)
            return false;
        fixed (byte* output = &destination)
        fixed (byte* input = &source)
            return registration.Table.Copy(output, input, count) != 0;
    }

    /// <summary>Attempts a complete byte comparison while keeping both owners pinned.</summary>
    /// <param name="left">The first readable range.</param>
    /// <param name="right">The second readable range.</param>
    /// <param name="equal">Receives the comparison result.</param>
    /// <returns>Whether a registered kernel supplied the result.</returns>
    internal static bool TryEqual(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, out bool equal)
    {
        equal = false;
        var registration = Volatile.Read(ref _registration);
        if (registration is null || registration.Table.Equal == null)
            return false;
        if (left.Length != right.Length)
            return true;
        if (left.IsEmpty)
        {
            equal = true;
            return true; }
        fixed (byte* a = left)
        fixed (byte* b = right)
            equal = registration.Table.Equal(a, b, (uint)left.Length) != 0;
        return true;
    }

    /// <summary>Rejects a native result that would advance a caller outside its validated range.</summary>
    /// <param name="completed">The native completed count.</param>
    /// <param name="available">The complete validated count.</param>
    internal static void ValidateCompleted(int completed, int available)
    {
        if ((uint)completed > (uint)available)
            LuminPackExceptionHelper.ThrowInvalidOperationException("A LuminPackBurst kernel returned an out-of-range count.");
    }
}

#endif
