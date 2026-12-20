#if LUMINPACK_BURST
using System;
using AOT;
using Unity.Burst;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Adapts the Core algorithm projection to the pointer ABI; it owns no alternative traversal algorithms.</summary>
    [BurstCompile(CompileSynchronously = true)]
    public static unsafe class BurstKernels
    {
        #region Capabilities

        /// <summary>Identifies native compiled instruction families.</summary>
        /// <returns>SSE2 bit 1, AVX2 bit 2, Neon bit 4, byte shuffle bit 8, native word fallback bit 16, or zero in managed execution.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.CapabilityFunction))]
        public static int Capabilities()
        {
            // A Burst target can have no mapped SIMD instructions. Only a
            // managed callback must decline registration in that case.
            int value = 0;
            if (X86.Sse2.IsSse2Supported)
                value |= 1;
            if (X86.Avx2.IsAvx2Supported)
                value |= 2;
            if (Arm.Neon.IsNeonSupported)
                value |= 4;
            if (Simd128.CanShuffle)
                value |= 8;
            if (value == 0)
            {
                value = 16;
                RejectManagedProbe(ref value);
            }

            return value;
        }

        /// <summary>Distinguishes Burst-compiled scalar code from a managed delegate fallback.</summary>
        /// <param name="value">Probe result reset only outside Burst.</param>
        [BurstDiscard]
        private static void RejectManagedProbe(ref int value) => value = 0;

        #endregion

        #region Raw storage

        /// <summary>Executes Core's eligible short-copy algorithm, declining into Core's native copy otherwise.</summary>
        /// <param name="destination">Complete output.</param>
        /// <param name="source">Complete input.</param>
        /// <param name="count">Bytes.</param>
        /// <returns>One on completion; zero without writes when Core must perform its existing cpblk fallback.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.CopyFunction))]
        public static int Copy(byte* destination, byte* source, uint count)
        {
            if (!global::LuminPack.Code.LuminKernelPolicy.UseShortCopy(KernelMemory.Is64Bit,
                Vector128.IsHardwareAccelerated, Vector256.IsHardwareAccelerated, Vector512.IsHardwareAccelerated, count))
                return 0;
            CoreCopy.CopyShortBlock(ref *destination, ref *source, count);
            return 1;
        }

        /// <summary>Compares complete ordinary byte ranges using the shared Core comparison; never used for authentication tags.</summary>
        /// <param name="left">First range.</param>
        /// <param name="right">Second range.</param>
        /// <param name="count">Byte count.</param>
        /// <returns>One for equality.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.EqualFunction))]
        public static int Equal(byte* left, byte* right, uint count) =>
            CoreEquality.CompareBytes(new ReadOnlySpan<byte>(left, (int)count), new ReadOnlySpan<byte>(right, (int)count)) ? 1 : 0;

        /// <summary>Checks canonical Boolean storage without copying.</summary>
        /// <param name="input">Read-only storage.</param>
        /// <param name="length">Number of bytes.</param>
        /// <returns>One for valid, zero for invalid or minus one to decline.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.ValidateBooleansFunction))]
        public static int ValidateBooleans(byte* input, int length)
        {
            if (length < 16)
                return -1;
            return CoreBooleanValidation.AreCanonicalBooleans(new ReadOnlySpan<byte>(input, length)) ? 1 : 0;
        }

        /// <summary>Executes Core's fused Boolean transfer with its vector, native-word and scalar paths.</summary>
        /// <param name="input">The first byte of the validated input.</param>
        /// <param name="output">The start of the complete writable range.</param>
        /// <param name="length">The number of bytes to transfer.</param>
        /// <returns>One for canonical storage, zero for invalid storage, or minus one without writes if unavailable.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.BooleanFunction))]
        public static int CopyBooleans(byte* input, byte* output, int length)
        {
            if (length < 16)
                return -1;
            return CoreBooleanCopy.CopyBooleans(ref *input, ref *output, length) ? 1 : 0;
        }

        /// <summary>Checks whether all integer magnitude bytes are zero.</summary>
        /// <param name="input">Read-only magnitude.</param>
        /// <param name="length">Number of bytes.</param>
        /// <returns>One for zero, zero for nonzero or minus one to decline.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.IsZeroMagnitudeFunction))]
        public static int IsZeroMagnitude(byte* input, int length)
        {
            if (length < 32 || (length & 3) != 0)
                return -1;
            return CoreBigInteger.IsZeroBigIntegerMagnitude(new ReadOnlySpan<byte>(input, length)) ? 1 : 0;
        }

        /// <summary>Complements a complete integer magnitude after the carry has cleared.</summary>
        /// <param name="input">Input magnitude.</param>
        /// <param name="output">Disjoint output of the same length.</param>
        /// <param name="length">Byte count divisible by four.</param>
        /// <returns>One for success or zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.ComplementMagnitudeFunction))]
        public static int ComplementMagnitude(byte* input, byte* output, int length)
        {
            if (length < 16 || (length & 3) != 0)
                return 0;
            CoreBigInteger.ComplementBigIntegerMagnitude(ref *input, ref *output, length);
            return 1;
        }

        #endregion

        #region Collections and layout

        /// <summary>Dispatches validated collection ranges to the projected Core storage operations.</summary>
        /// <param name="source">First input byte.</param>
        /// <param name="destination">First output byte.</param>
        /// <param name="count">Complete records.</param>
        /// <param name="operation">Layout operation or negative element width.</param>
        /// <returns>One for completion, zero without writes for an unsupported request.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.CollectionFunction))]
        public static int TransferCollection(byte* source, byte* destination, int count, int operation)
        {
            if (count <= 0 || source == null || destination == null)
                return 0;
            switch (operation)
            {
                case 0:
                    if (!KernelMemory.CanTransfer(source, 16, destination, 8, count))
                        return 0;
                    CoreCollections.CopyPackedDensePairLanes(ref KernelMemory.AsRef<ulong>(source), ref KernelMemory.AsRef<ulong>(destination), count);
                    break;
                case 1:
                    if (!KernelMemory.CanTransfer(source, 8, destination, 16, count))
                        return 0;
                    CoreCollections.ExpandPairs(ref KernelMemory.AsRef<ulong>(source), ref KernelMemory.AsRef<ulong>(destination), count);
                    break;
                case 2:
                    if (!KernelMemory.CanTransfer(source, 24, destination, 12, count))
                        return 0;
                    CoreCollections.CopyVersionPairLanes(ref *source, ref *destination, count);
                    break;
                case 3:
                    if (!KernelMemory.CanTransfer(source, 12, destination, 4, count))
                        return 0;
                    CoreCollections.WriteDenseHashSetInt32(ref *destination, ref *source, count);
                    break;
                case -1:
                case -2:
                case -4:
                case -8:
                case -16:
                    if (!KernelMemory.CanTransfer(source, -operation, destination, -operation, count))
                        return 0;
                    CoreCollections.ReverseElements(ref *source, ref *destination, count, -operation);
                    break;
                default:
                    return 0;
            }

            return 1;
        }

        /// <summary>Transfers a bounded equal-width key and value prefix in wire order.</summary>
        /// <param name="payload">Wire bytes.</param><param name="keys">Key storage.</param>
        /// <param name="values">Value storage.</param><param name="count">Pairs.</param>
        /// <param name="width">Bytes per field.</param><param name="split">One reads the payload, zero writes it.</param>
        /// <returns>Completed pairs or zero on decline.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.InterleavedPairsFunction))]
        public static int InterleavedPairs(byte* payload, byte* keys, byte* values, int count, int width, int split)
        {
            if (payload == null || keys == null || values == null || count <= 0 || (uint)split > 1 ||
                (width != 1 && width != 2 && width != 4 && width != 8) || count > int.MaxValue / (2 * width))
                return 0;
            int length = count * width;
            if (KernelMemory.Overlaps(payload, 2 * length, keys, length) ||
                KernelMemory.Overlaps(payload, 2 * length, values, length) ||
                (split != 0 && KernelMemory.Overlaps(keys, length, values, length)))
                return 0;
            return CoreInterleavedPairs.TransferInterleaved(ref *payload, ref *keys, ref *values, count, width, split != 0);
        }

        /// <summary>Transfers verified padded tree pairs and their packed wire representation.</summary>
        /// <param name="input">First source byte.</param><param name="output">First destination byte.</param>
        /// <param name="count">Pairs.</param><param name="stride">Bytes per storage record.</param>
        /// <param name="keyOffset">First key byte.</param><param name="keyWidth">Key bytes.</param>
        /// <param name="valueOffset">First value byte.</param><param name="valueWidth">Value bytes.</param>
        /// <param name="expand">One unpacks, zero packs.</param>
        /// <returns>One for completion, zero without writes on decline.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.PaddedPairsFunction))]
        public static int PaddedPairs(byte* input, byte* output, int count, int stride,
            int keyOffset, int keyWidth, int valueOffset, int valueWidth, int expand)
        {
            if (input == null || output == null || count <= 0 || (uint)expand > 1 ||
                !CoreTreePairs.ValidPairFields(stride, keyOffset, keyWidth, valueOffset, valueWidth) ||
                count > int.MaxValue / stride)
                return 0;
            int width = keyWidth + valueWidth;
            int sourceBytes = count * (expand != 0 ? width : stride);
            int destinationBytes = count * (expand != 0 ? stride : width);
            if (KernelMemory.Overlaps(input, sourceBytes, output, destinationBytes))
                return 0;
            var mask = CoreTreePairs.CreateMask(stride, width, keyWidth, keyOffset, valueOffset, expand != 0);
            CoreTreePairs.TransferPaddedPairs(new ReadOnlySpan<byte>(input, sourceBytes), new Span<byte>(output, destinationBytes),
                count, stride, keyOffset, keyWidth, valueOffset, valueWidth, expand != 0, mask);
            return 1;
        }

        /// <summary>Copies a disjoint reused storage window or a collection payload.</summary>
        /// <param name="destination">Complete writable range.</param>
        /// <param name="source">Complete readable range.</param>
        /// <param name="count">Bytes.</param>
        /// <param name="collection">One for collection storage, zero otherwise.</param>
        /// <returns>One on completion or zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.CopyPayloadFunction))]
        public static int CopyPayload(byte* destination, byte* source, uint count, int collection)
        {
            if (!KernelMemory.Is64Bit || !Vector256.IsHardwareAccelerated || count <= 32 ||
                count > global::LuminPack.Code.LuminKernelPolicy.MediumCopyLimit || (uint)collection > 1 ||
                KernelMemory.Overlaps(source, (int)count, destination, (int)count))
                return 0;
            if (collection != 0 && count < 256)
                CoreCopy.CopyShortCollection(ref *destination, ref *source, count);
            else if (Vector512.IsHardwareAccelerated && count >= 128)
                CoreCopy.CopyWideBlock(ref *destination, ref *source, count);
            else if (global::LuminPack.Code.LuminKernelPolicy.UseMediumCopy(true, true, count))
                CoreCopy.CopyMediumBlockCore(ref *destination, ref *source, count);
            else
                return 0;
            return 1;
        }

        /// <summary>Writes a compact or raw UTF-16 payload into a reserved window.</summary>
        /// <param name="input">Complete input.</param>
        /// <param name="length">Number of characters.</param>
        /// <param name="output">Room for two bytes per character.</param>
        /// <returns>Positive record header, or zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf16RecordFunction))]
        public static int Utf16Record(ushort* input, int length, byte* output)
        {
            if (length <= 0 || length > int.MaxValue / 2 || input == null || output == null ||
                !KernelMemory.Disjoint(input, length, output, length * 2))
                return 0;
            return CoreLatin1Records.WriteUtf16RecordPayload(ref *output, new ReadOnlySpan<char>(input, length));
        }

        /// <summary>Compares masked UTF-8 document bytes with a verified pattern.</summary>
        /// <param name="input">Readable document bytes.</param>
        /// <param name="expected">Expected bytes.</param>
        /// <param name="mask">Bytes to select.</param>
        /// <param name="length">Byte length of all three windows.</param>
        /// <returns>One for a match, zero for a mismatch.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.MaskedEqualFunction))]
        public static int MaskedEqual(byte* input, byte* expected, byte* mask, int length)
        {
            if (length == 0)
                return 1;
            return length > 0 && input != null && expected != null && mask != null && CoreLiteralBytes.Matches(ref *input, ref *expected, ref *mask, length) ? 1 : 0;
        }

        /// <summary>Rebases the offsets of complete disjoint document rows.</summary>
        /// <param name="input">Source rows.</param>
        /// <param name="output">Output rows.</param>
        /// <param name="count">Number of 16-byte rows.</param>
        /// <param name="delta">Change in byte offset.</param>
        /// <returns>Number of complete rows copied.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.CopyRowsFunction))]
        public static int CopyRows(int* input, int* output, int count, int delta)
        {
            if (!KernelMemory.CanTransfer((byte*)input, 16, (byte*)output, 16, count))
                return 0;
            return CoreLiteralBytes.CopyRecordPrefix(ref *input, ref *output, count, delta);
        }

        /// <summary>Checks a raw UTF-16 payload against a reusable string.</summary>
        /// <param name="input">Raw UTF-16 bytes.</param>
        /// <param name="candidate">Candidate code units.</param>
        /// <param name="length">Common character count.</param>
        /// <returns>One for equal, zero for unequal.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf16EqualFunction))]
        public static int Utf16Equal(byte* input, ushort* candidate, int length)
        {
            if (length <= 0 || length > int.MaxValue / 2 || input == null || candidate == null)
                return length == 0 ? 1 : 0;
            var text = new ReadOnlySpan<char>(candidate, length);
            bool equal = length <= 16 ? CoreStringSerializer.MatchesUtf16Record(ref *input, text)
                : CoreStringSerializer.MatchesUtf16Payload(ref *input, text);
            return equal ? 1 : 0;
        }

        /// <summary>Scans complete JSON escape blocks starting at a backslash.</summary>
        /// <param name="input">Readable bytes.</param>
        /// <param name="length">Bytes available.</param>
        /// <param name="step">One for UTF-8 or two for UTF-16.</param>
        /// <param name="probe">Receives the next scan distance in units.</param>
        /// <returns>Completed bytes or zero on decline.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonEscapedFunction))]
        public static int JsonEscaped(byte* input, int length, int step, int* probe)
        {
            if (length < 16 || input == null || probe == null || (uint)(step - 1) > 1 ||
                !Vector128.IsHardwareAccelerated || !BitConverter.IsLittleEndian)
                return 0;
            var source = new ReadOnlySpan<byte>(input, length);
            return step == 1 ? CoreJsonReader.ScanEscapedBlocks<byte>(source, 92, 34, 32, out *probe)
                : CoreJsonReader.ScanEscapedBlocks<ushort>(new ReadOnlySpan<ushort>(input, length / 2), 92, 34, 32, out *probe);
        }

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
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.GroupedLayoutFunction))]
        public static int GroupedLayout(byte* input, byte* output, int count, int sourceStride, int destinationStride, int* sourceOffsets, int* destinationOffsets, int offsetCount)
        {
            if (!global::LuminPack.Code.LuminKernelPolicy.UseNativeLayout(count) || offsetCount <= 0 ||
                sourceOffsets == null || destinationOffsets == null || offsetCount > int.MaxValue / sizeof(int) ||
                !KernelMemory.CanTransfer(input, sourceStride, output, destinationStride, count))
                return 0;
            var plan = CoreGroupedLayout.Create(new ReadOnlySpan<int>(sourceOffsets, offsetCount), sourceStride,
                new ReadOnlySpan<int>(destinationOffsets, offsetCount), destinationStride);
            return plan.PerBlock > 0 && count >= plan.Reserve ? plan.ConvertPrefix(ref *input, ref *output, count) : 0;
        }

        /// <summary>Applies a cached portable layout plan to a disjoint prefix.</summary>
        /// <param name="input">Source bytes.</param>
        /// <param name="output">Destination bytes.</param>
        /// <param name="count">Complete elements.</param>
        /// <param name="descriptor">Validated portable layout descriptor.</param>
        /// <param name="unpack">One expands, zero packs.</param>
        /// <returns>Number of complete elements.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.PortableLayoutFunction))]
        public static int PortableLayout(byte* input, byte* output, int count, void* descriptor, int unpack)
        {
            if (!global::LuminPack.Code.LuminKernelPolicy.UseNativeLayout(count) || descriptor == null ||
                !Simd128.CanShuffle || !KernelMemory.Is64Bit || (uint)unpack > 1)
                return 0;
            var plan = KernelMemory.ReadUnaligned<global::LuminPack.Utility.LuminLayoutPlan>(descriptor);
            if (!ValidLayout(input, output, count, in plan) ||
                (plan.Mode == 2 && (unpack == 0 ? plan.InputVectors : plan.OutputVectors) != 2))
                return 0;
            CorePortable portable = default;
            portable.Size = unpack == 0 ? plan.SourceStride : plan.DestinationStride;
            portable.Wire = unpack == 0 ? plan.DestinationStride : plan.SourceStride;
            portable.Mode = plan.Mode;
            portable.PerBlock = plan.PerBlock;
            portable.Reserve = plan.Reserve;
            portable.Pack0 = portable.Unpack0 = Vector128.Create(plan.Mask0Low, plan.Mask0High).AsByte();
            portable.Pack1 = portable.Unpack1 = Vector128.Create(plan.Mask1Low, plan.Mask1High).AsByte();
            portable.Pack2 = portable.Unpack2 = Vector128.Create(plan.Mask2Low, plan.Mask2High).AsByte();
            portable.Pack3 = portable.Unpack3 = Vector128.Create(plan.Mask3Low, plan.Mask3High).AsByte();
            return unpack == 0 ? portable.PackCore(ref *input, count, ref *output) : portable.UnpackCore(ref *input, count, ref *output);
        }

        /// <summary>Encodes a bounded JSON string body into private output.</summary>
        /// <param name="input">UTF-16 characters.</param>
        /// <param name="length">Character count.</param>
        /// <param name="output">Disjoint private output.</param>
        /// <param name="capacity">Available bytes.</param>
        /// <returns>Committed bytes or zero for a retry from the original position.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonWriteUtf8Function))]
        public static int JsonWriteUtf8(ushort* input, int length, byte* output, int capacity)
        {
            if (length < 16 || length > int.MaxValue / 3 || capacity < length || !BitConverter.IsLittleEndian ||
                input == null || output == null || !KernelMemory.Disjoint(input, length, output, capacity))
                return 0;
            var value = new ReadOnlySpan<char>(input, length);
            CoreJsonWriter writer = default;
            writer.Window = new WriterWindow { Start = output, Capacity = capacity, Owned = true };
            if (length >= 32 && value[0] < 0x800 && writer.TryWriteNarrowUtf8(value) ||
                value[0] >= 0x800 && writer.TryWriteUtf8Triples(value))
                return writer.Window.Written;
            if (length <= 128 && capacity >= length * 6 && writer.WriteAsciiEscapeRun(value) == length)
                return writer.Window.Written;
            return 0;
        }

        /// <summary>Decodes a bounded UTF-8 escape prefix into private scratch.</summary>
        /// <param name="input">Escaped body without quotes.</param>
        /// <param name="length">Available bytes.</param>
        /// <param name="output">Disjoint scratch of at least length bytes.</param>
        /// <param name="written">Receives the exact output length.</param>
        /// <returns>Consumed bytes or zero for a validated managed retry.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonUnescapeFunction))]
        public static int JsonUnescape(byte* input, int length, byte* output, int* written)
        {
            if (!Simd128.CanShuffle || !BitConverter.IsLittleEndian || length < 16 || input == null ||
                output == null || written == null || KernelMemory.Overlaps(input, length, output, length))
                return 0;
            int offset = 0, count = 0;
            var status = CoreJsonReader.DecodeEscapedBlocks(new ReadOnlySpan<byte>(input, length),
                new Span<byte>(output, length), ref offset, ref count);
            if (status != System.Buffers.OperationStatus.DestinationTooSmall || offset <= 0)
                return 0;
            *written = count;
            return offset;
        }

        /// <summary>Checks paired surrogates in a complete UTF-16 token.</summary>
        /// <param name="input">UTF-16 units.</param>
        /// <param name="length">Code unit count.</param>
        /// <returns>One for valid, zero for invalid or minus one on decline.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf16TokenFunction))]
        public static int Utf16Token(ushort* input, int length)
        {
            if (!Avx2.IsSupported || !KernelMemory.Is64Bit || length < 16)
                return -1;
            return CoreLatin1Records.ValidateTokenSurrogatesAvx2(new ReadOnlySpan<char>(input, length)) ? 1 : 0;
        }

        /// <summary>Writes one short record or two short compact records.</summary>
        /// <param name="first">First string.</param>
        /// <param name="length">First character count.</param>
        /// <param name="second">Optional second string.</param>
        /// <param name="other">Second character count, or zero.</param>
        /// <param name="output">Private record space.</param>
        /// <param name="room">Writable bytes.</param>
        /// <returns>Completed bytes or zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf16RunFunction))]
        public static int Utf16Run(ushort* first, int length, ushort* second, int other, byte* output, uint room)
        {
            if (!KernelMemory.Is64Bit || !Vector128.IsHardwareAccelerated || (uint)(length - 8) > 24 ||
                first == null || output == null || room < 4 + 2 * length)
                return 0;
            var text = new ReadOnlySpan<char>(first, length);
            if (other != 0)
            {
                if (second == null || length > 16 || (uint)(other - 8) > 8 || room < 8 + length + other ||
                    !KernelMemory.Disjoint(first, length, output, 8 + length + other) ||
                    !KernelMemory.Disjoint(second, other, output, 8 + length + other))
                    return 0;
                return CoreLatin1Records.TryWriteShortLatin1Pair(ref *output, text, new ReadOnlySpan<char>(second, other));
            }
            if (!KernelMemory.Disjoint(first, length, output, 4 + 2 * length))
                return 0;
            return length <= 16 ? CoreLatin1Records.WriteShortUtf16Record(ref *output, text, length) :
                CoreLatin1Records.WriteMediumUtf16Record(ref *output, text, length);
        }

        /// <summary>Scans a short UTF-8 DOM key or value without consuming its opening quote.</summary>
        /// <param name="input">Bytes after the opening quote.</param>
        /// <param name="length">Available bytes.</param>
        /// <param name="key">One for a key, zero for a value.</param>
        /// <returns>Complete quoted width, complemented escape offset, or zero to retry.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonShortStringFunction))]
        public static int JsonShortString(byte* input, int length, int key)
        {
            if (length <= 0 || input == null || !Vector128.IsHardwareAccelerated)
                return 0;
            var tail = new ReadOnlySpan<byte>(input, length);
            return key != 0 ? CoreJsonReader.ShortDocumentKey(tail) : CoreJsonReader.ShortDocumentString(tail);
        }

        /// <summary>Validates and decodes a mixed UTF-8 JSON literal in one pass.</summary>
        /// <param name="input">Bytes after the opening quote.</param>
        /// <param name="length">Available bytes.</param>
        /// <param name="output">Private UTF-16 scratch.</param>
        /// <param name="capacity">Capacity in code units.</param>
        /// <param name="written">Decoded units.</param>
        /// <returns>Bytes through the closing quote or zero on decline.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonMixedUtf8Function))]
        public static int JsonMixedUtf8(byte* input, int length, ushort* output, int capacity, int* written)
        {
            if (!AdvSimd.Arm64.IsSupported || !BitConverter.IsLittleEndian || length < 16 || capacity < 16 ||
                capacity > int.MaxValue / 3 || input == null || output == null || written == null ||
                !KernelMemory.Disjoint(output, capacity, input, length) ||
                !Vector128.GreaterThanAny(Vector128.LoadUnsafe(ref *input), Vector128.Create((byte)0xdf)))
                return 0;
            int chars = CoreJsonReader.DecodeMixedLiteral(new ReadOnlySpan<byte>(input, length),
                new Span<char>(output, capacity), out int taken);
            if (chars < 0)
                return 0;
            *written = chars;
            return taken;
        }

        /// <summary>Builds Core's same shuffle plan and returns only its complete vector prefix for the existing Core byte-run tail.</summary>
        /// <param name="input">Input.</param>
        /// <param name="output">Output.</param>
        /// <param name="count">Element count.</param>
        /// <param name="sourceStride">Input stride.</param>
        /// <param name="destinationStride">Output stride.</param>
        /// <param name="sourceOffsets">Source offsets in declaration order.</param>
        /// <param name="destinationOffsets">Destination offsets in declaration order.</param>
        /// <param name="offsetCount">Descriptor count.</param>
        /// <returns>Completed elements.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.LayoutFunction))]
        public static int Layout(byte* input, byte* output, int count, int sourceStride,
            int destinationStride, int* sourceOffsets, int* destinationOffsets, int offsetCount)
        {
            if (offsetCount <= 0 || offsetCount > int.MaxValue / sizeof(int) ||
                sourceOffsets == null || destinationOffsets == null ||
                !KernelMemory.CanTransfer(input, sourceStride, output, destinationStride, count))
                return 0;
            CoreLayout plan = default;
            plan.Initialize(new ReadOnlySpan<int>(sourceOffsets, offsetCount), sourceStride,
                new ReadOnlySpan<int>(destinationOffsets, offsetCount), destinationStride, true);
            return plan.Prefix(ref *input, ref *output, count);
        }

        /// <summary>Runs Core's unchanged complete-vector prefix with its precomputed masks.</summary>
        /// <param name="input">Complete input.</param>
        /// <param name="output">Complete output.</param>
        /// <param name="count">Elements.</param>
        /// <param name="descriptor">Pinned immutable descriptor.</param>
        /// <returns>Completed elements.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.LayoutPlannedFunction))]
        public static int LayoutPlanned(byte* input, byte* output, int count, global::LuminPack.Utility.LuminLayoutPlan* descriptor)
        {
            if (!global::LuminPack.Code.LuminKernelPolicy.UseNativeLayout(count) || descriptor == null)
                return 0;
            CoreLayout plan = default;
            if (KernelMemory.Is64Bit && ((nuint)descriptor & 7) == 0)
            {
                if (!ValidLayout(input, output, count, in *descriptor))
                    return 0;
                plan.Initialize(in *descriptor);
            }
            else
            {
                var local = KernelMemory.ReadUnaligned<global::LuminPack.Utility.LuminLayoutPlan>(descriptor);
                if (!ValidLayout(input, output, count, in local))
                    return 0;
                plan.Initialize(in local);
            }
            return plan.Prefix(ref *input, ref *output, count);
        }

        /// <summary>Checks the descriptor geometry before a block loop divides or issues full vector accesses.</summary>
        /// <param name="input">Source storage.</param><param name="output">Destination storage.</param>
        /// <param name="count">Elements.</param><param name="plan">Aligned descriptor snapshot.</param>
        /// <returns>Whether the last block fits both windows.</returns>
        private static bool ValidLayout(byte* input, byte* output, int count, in global::LuminPack.Utility.LuminLayoutPlan plan)
        {
            if (plan.PerBlock <= 0 || plan.Reserve < plan.PerBlock || count < plan.Reserve ||
                !KernelMemory.CanTransfer(input, plan.SourceStride, output, plan.DestinationStride, count))
                return false;
            if (plan.Mode == 1)
            {
                if (plan.InputVectors != 1 || plan.OutputVectors != 1)
                    return false;
            }
            else if (plan.Mode != 2 || plan.PerBlock != 1 || (uint)(plan.InputVectors - 1) > 1 ||
                (uint)(plan.OutputVectors - 1) > 1)
                return false;

            int read = plan.InputVectors * 16, written = plan.OutputVectors * 16;
            return plan.PerBlock * plan.SourceStride <= read && plan.PerBlock * plan.DestinationStride <= written &&
                plan.Reserve * plan.SourceStride >= read && plan.Reserve * plan.DestinationStride >= written;
        }

        #endregion

        #region Text

        /// <summary>Uses Core's existing short ASCII eligibility, full validation and exact stores.</summary>
        /// <param name="source">Input.</param>
        /// <param name="length">Character count.</param>
        /// <param name="destination">Output with complete input-sized capacity.</param>
        /// <param name="flags">JSON escaping bit zero.</param>
        /// <returns>One on success; zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.AsciiEncodeFunction))]
        public static int AsciiEncode(ushort* source, int length, byte* destination, uint flags) =>
            CoreShortAsciiTranscoder.TryEncode(new ReadOnlySpan<char>((char*)source, length), new Span<byte>(destination, length), (flags & 1) != 0)
                ? 1
                : 0;

        /// <summary>Adapts Core's UTF-8 encoder without changing replacement, streaming or bounded-tail semantics.</summary>
        /// <param name="source">Input.</param>
        /// <param name="length">Character count.</param>
        /// <param name="destination">Output.</param>
        /// <param name="capacity">Byte capacity.</param>
        /// <param name="consumed">Consumed characters.</param>
        /// <param name="written">Produced bytes.</param>
        /// <param name="flags">Replacement bit zero and final-block bit one.</param>
        /// <returns>The operation status.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf8EncodeFunction))]
        public static int Utf8Encode(ushort* source, int length, byte* destination, int capacity, int* consumed, int* written, uint flags)
        {
            var text = new ReadOnlySpan<char>(source, length);
            var output = new Span<byte>(destination, capacity);
            if (flags == 2 && length >= 8 && length <= capacity / 3 && KernelMemory.Disjoint(source, length, destination, capacity) &&
                CoreStringSerializer.EncodeUtf8Record(text, output, out int recordBytes) == System.Buffers.OperationStatus.Done)
            {
                *consumed = length;
                *written = recordBytes;
                return (int)System.Buffers.OperationStatus.Done;
            }
            int bytes = 0;
            int prefix = KernelMemory.Disjoint(source, length, destination, capacity) ? CoreUtf8Runs.EncodePrefix(text, output, out bytes) : 0;
            var status = CoreStringSerializer.SerializeAsUtf8(text.Slice(prefix), output.Slice(bytes),
                out int read, out int produced, (flags & 1) != 0, (flags & 2) != 0);
            *consumed = prefix + read;
            *written = bytes + produced;
            return (int)status;
        }

        /// <summary>Adapts Core's UTF-8 decoder and its complete ASCII widening fast path.</summary>
        /// <param name="source">Input.</param>
        /// <param name="length">Byte count.</param>
        /// <param name="destination">Output.</param>
        /// <param name="capacity">Character capacity.</param>
        /// <param name="consumed">Consumed bytes.</param>
        /// <param name="written">Produced characters.</param>
        /// <param name="flags">Replacement bit zero, final-block bit one and unpublished exact output bit two.</param>
        /// <returns>The operation status.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf8DecodeFunction))]
        public static int Utf8Decode(byte* source, int length, ushort* destination, int capacity, int* consumed, int* written, uint flags)
        {
            var input = new ReadOnlySpan<byte>(source, length);
            var output = new Span<char>(destination, capacity);
            int bytes = 0;
            int prefix = KernelMemory.Disjoint(destination, capacity, source, length)
                    ? CoreUtf8Runs.DecodePrefix(input, output, (flags & 7) == 6, out bytes)
                    : 0;
            var status = PortableUtf8.ToUtf16(input.Slice(bytes), output.Slice(prefix),
                out int read, out int produced, (flags & 1) != 0, (flags & 2) != 0);
            *consumed = bytes + read;
            *written = prefix + produced;
            return (int)status;
        }

        /// <summary>Compares complete UTF-8 input to a candidate using Core's strict comparison paths.</summary>
        /// <param name="source">Input.</param>
        /// <param name="length">Byte count.</param>
        /// <param name="candidate">Candidate.</param>
        /// <param name="characters">Character count.</param>
        /// <returns>One only for valid equal text.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Utf8EqualFunction))]
        public static int Utf8Equal(byte* source, int length, ushort* candidate, int characters)
        {
            var bytes = new ReadOnlySpan<byte>(source, length);
            var text = new ReadOnlySpan<char>(candidate, characters);
            if (characters == length && (uint)length <= 16)
                return CoreStringSerializer.MatchesAsciiRecord(ref *source, text) ? 1 : 0;
            return CoreStringSerializer.MatchesUtf8Record(bytes, text) ? 1 : 0;
        }

        /// <summary>Runs Core's complete Latin-1 classification.</summary>
        /// <param name="source">Input.</param>
        /// <param name="length">Characters.</param>
        /// <returns>One when representable.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.IsLatin1Function))]
        public static int IsLatin1(ushort* source, int length) =>
            CoreLatin1Records.IsLatin1(new ReadOnlySpan<char>((char*)source, length)) ? 1 : 0;

        /// <summary>Runs Core's same validation, narrowing and bounded stores.</summary>
        /// <param name="source">Input.</param>
        /// <param name="destination">Output.</param>
        /// <param name="length">Characters.</param>
        /// <returns>One on complete success.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.NarrowLatin1Function))]
        public static int NarrowLatin1(ushort* source, byte* destination, int length) =>
            CoreLatin1Records.TryNarrowLatin1(ref *(char*)source, ref *destination, length) ? 1 : 0;

        /// <summary>Runs Core's Latin-1 widening with complete input and output ranges.</summary>
        /// <param name="source">Input.</param>
        /// <param name="destination">Unpublished output.</param>
        /// <param name="length">Characters.</param>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.WidenLatin1Function))]
        public static void WidenLatin1(byte* source, ushort* destination, int length)
        {
            if (UseMediumLatin1(length))
                CoreLatin1Records.Latin1Medium(ref *source, ref *destination, length, false);
            else
                CoreLatin1Records.WidenLatin1(ref *source, ref *destination, length);
        }

        /// <summary>Runs Core's same-length compact-record reuse comparison.</summary>
        /// <param name="source">Payload.</param>
        /// <param name="candidate">Candidate.</param>
        /// <param name="length">Characters.</param>
        /// <returns>One on equality.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Latin1EqualFunction))]
        public static int Latin1Equal(byte* source, ushort* candidate, int length)
        {
            if (UseMediumLatin1(length))
                return CoreLatin1Records.Latin1Medium(ref *source, ref *candidate, length, true) ? 1 : 0;
            return CoreLatin1Records.MatchesLatin1(ref *source, new ReadOnlySpan<char>((char*)candidate, length)) ? 1 : 0;
        }

        /// <summary>Checks the overlapping first and last block widths for compact strings.</summary>
        /// <param name="length">Number of Latin-1 code units.</param><returns>Whether both windows fit.</returns>
        private static bool UseMediumLatin1(int length) =>
            KernelMemory.Is64Bit && Vector128.IsHardwareAccelerated && (uint)(length - 17) <= 47 &&
            (length <= 32 || Vector256.IsHardwareAccelerated);

        #endregion

        #region JSON

        /// <summary>Runs Core's read-only structural sizing algorithm over complete UTF-8 input.</summary>
        /// <param name="input">Input after ArrayStart.</param>
        /// <param name="length">Complete byte count.</param>
        /// <param name="flags">Zero for general arrays, one for flat scalar/string pairs.</param>
        /// <returns>The count or minus one.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonUtf8Function))]
        public static int JsonArrayHintUtf8(byte* input, int length, uint flags) =>
            length < 0 || flags > 1 ? -1 : CoreJsonCapacity.ScanHintByte(new ReadOnlySpan<byte>(input, length), flags != 0);

        /// <summary>Runs Core's read-only structural sizing algorithm over complete UTF-16 code units.</summary>
        /// <param name="input">Input after ArrayStart.</param>
        /// <param name="length">Complete code-unit count.</param>
        /// <param name="flags">Zero for general arrays, one for flat scalar/string pairs.</param>
        /// <returns>The count or minus one.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonUtf16Function))]
        public static int JsonArrayHintUtf16(ushort* input, int length, uint flags) =>
            length < 0 || flags > 1 ? -1 : CoreJsonCapacity.ScanHintChar(new ReadOnlySpan<char>(input, length), flags != 0);

        /// <summary>Returns the length of the literal UTF-8 prefix before an escape, control or quote.</summary>
        /// <param name="input">Read-only input.</param>
        /// <param name="length">Number of available units.</param>
        /// <returns>The complete literal prefix length, or minus one for an invalid window.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonLiteral8Function))]
        public static int JsonLiteralUtf8(byte* input, int length)
        {
            if (length < 0 || (input == null && length != 0))
                return -1;
            if (Vector128.IsHardwareAccelerated && length >= 16)
            {
                int stop = CoreJsonReader.FindUtf8StringSpecial(new ReadOnlySpan<byte>(input, length), out _);
                return stop < 0 ? length : stop;
            }
            return CoreJsonString.LiteralLength<byte>(new ReadOnlySpan<byte>(input, length), 34, 92, 32);
        }

        /// <summary>Returns the length of the literal UTF-16 prefix before an escape, control or quote.</summary>
        /// <param name="input">Read-only input.</param>
        /// <param name="length">Number of available units.</param>
        /// <returns>The complete literal prefix length, or minus one for an invalid window.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonLiteral16Function))]
        public static int JsonLiteralUtf16(ushort* input, int length)
        {
            if (length < 0 || (input == null && length != 0))
                return -1;
            if (Vector128.IsHardwareAccelerated && length >= 8)
            {
                if (length >= 16)
                {
                    int prefix = CoreJsonReader.DocumentLiteralPrefix(new ReadOnlySpan<char>(input, length));
                    if (prefix == length || KernelMemory.ReadUnaligned<ushort>(input + prefix) == 34)
                        return prefix;
                    int stop = CoreJsonString.IndexOfSpecialInRun(new ReadOnlySpan<char>(input + prefix, length - prefix));
                    return stop < 0 ? length : prefix + stop;
                }
                int quote = CoreJsonReader.FindPlainUtf16Quote(new ReadOnlySpan<char>(input, length));
                if (quote >= 0)
                    return quote;
            }
            int special = CoreJsonString.IndexOfSpecial(new ReadOnlySpan<char>(input, length));
            return special < 0 ? length : special;
        }

        /// <summary>Runs the Core DOM scanner over a complete remaining string window.</summary>
        /// <param name="input">Source bytes.</param>
        /// <param name="length">Byte count.</param>
        /// <param name="high">Receives possible non-ASCII input.</param>
        /// <returns>Stop offset or negative status.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Document8Function))]
        public static int JsonDocumentUtf8(byte* input, int length, int* high)
        {
            if (length < 0 || high == null || (length != 0 && input == null))
                return -2;
            int stop = CoreDocument.ScanDocumentStringUtf8(new ReadOnlySpan<byte>(input, length), 0, out bool nonAscii);
            *high = nonAscii ? 1 : 0;
            return stop;
        }

        /// <summary>Matches a UTF-16 literal up to the first backslash or mismatch.</summary>
        /// <param name="input">Source units.</param>
        /// <param name="query">Query units.</param>
        /// <param name="length">Shared readable length.</param>
        /// <returns>Prefix length or negative status.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.Match16Function))]
        public static int JsonMatchUtf16(ushort* input, ushort* query, int length)
        {
            if (length == 0)
                return 0;
            if (length < 0 || input == null || query == null)
                return -2;
            return CoreDocument.MatchDocumentLiteralUtf16(ref *(char*)input, ref *(char*)query, length);
        }

        /// <summary>Decodes complete groups of four Unicode escapes.</summary>
        /// <param name="input">Input starting at a backslash.</param>
        /// <param name="length">Input units.</param>
        /// <param name="output">Disjoint writable window.</param>
        /// <param name="capacity">Output units.</param>
        /// <param name="step">One for UTF-8 or two for UTF-16.</param>
        /// <param name="written">Produced units.</param>
        /// <returns>Consumed units, or zero without writes when declined.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonUnicodeFunction))]
        public static int JsonUnicode(byte* input, int length, byte* output, int capacity, int step, int* written)
        {
            *written = 0;
            if (!BitConverter.IsLittleEndian || length < 24)
                return 0;
            if (step == 1 && capacity >= 12)
            {
                var run = CoreJsonReader.DecodeUnicodeRun(new ReadOnlySpan<byte>(input, length), new Span<byte>(output, capacity));
                *written = run.Written;
                return run.Consumed;
            }

            if (step == 2 && capacity >= 4)
            {
                int groups = Math.Min(length / 24, capacity / 4);
                int count = CoreJsonReader.DecodeUnicodeRun(new ReadOnlySpan<char>(input,
                    groups * 24), new Span<char>(output, groups * 4));
                *written = count * 4;
                return count * 24;
            }

            return 0;
        }

        /// <summary>Parses one dashed GUID into sixteen little-endian storage bytes.</summary>
        /// <param name="input">Complete unescaped token.</param>
        /// <param name="length">Input units.</param>
        /// <param name="step">One for UTF-8 or two for UTF-16.</param>
        /// <param name="output">Sixteen writable bytes.</param>
        /// <returns>One for success or zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonGuidFunction))]
        public static int JsonGuid(byte* input, int length, int step, byte* output)
        {
            if (length != 36 || (step != 1 && step != 2))
                return 0;
            bool parsed = step == 1
                ? CoreJsonReader.TryParseGuidBytes(new ReadOnlySpan<byte>(input, length), ref *output)
                : CoreJsonReader.TryParseGuidBytes(new ReadOnlySpan<char>(input, length), ref *output);
            return parsed ? 1 : 0;
        }

        /// <summary>Validates an exact digit window and publishes a magnitude only after all lanes succeed.</summary>
        /// <param name="input">First byte.</param>
        /// <param name="length">Exact byte length.</param>
        /// <param name="point">UTF-8 decimal point offset or minus one.</param>
        /// <param name="result">Eight writable bytes.</param>
        /// <returns>One on success, otherwise zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.JsonDigitsFunction))]
        public static int JsonDigits(byte* input, int length, int point, ulong* result)
        {
            if (input == null || result == null || !BitConverter.IsLittleEndian)
                return 0;
            ulong magnitude;
            if (point == -1 && (length == 16 || length == 32))
            {
                if (!CoreJsonReader.TryReadSixteenDigits(ref *input, length / 16, out magnitude))
                    return 0;
            }
            else if (length != 17 || (uint)point >= 16 ||
                (AdvSimd.Arm64.IsSupported ? CoreJsonReader.FirstDecimalPointArm64(ref *input) != point : input[point] != '.') ||
                !CoreJsonReader.TryReadDecimalBlock(ref *input, point, out magnitude))
                return 0;
            KernelMemory.WriteUnaligned(result, magnitude);
            return 1;
        }

        #endregion

        #region Compression, hashing and encryption

        /// <summary>Runs the original Core match-extension algorithm with mapped vector primitives.</summary>
        /// <param name="left">First range.</param>
        /// <param name="right">Second range.</param>
        /// <param name="maximum">Complete comparison length.</param>
        /// <returns>The equal prefix length.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.CountMatchFunction))]
        public static uint CountMatch(byte* left, byte* right, uint maximum)
        {
            if (maximum == 0 || maximum > int.MaxValue || left == null || right == null ||
                maximum - 1 > ~(nuint)left || maximum - 1 > ~(nuint)right)
                return 0;
            ref byte limit = ref *(left + maximum);
            return (uint)CoreCompression.ExtendMatch(ref *left, ref *right, ref limit);
        }

        /// <summary>Runs Core's overlap, fill, vector-threshold and eight-byte-tail algorithm.</summary>
        /// <param name="destination">Validated output.</param>
        /// <param name="count">Bytes.</param>
        /// <param name="distance">Validated backward distance.</param>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.CopyMatchFunction))]
        public static void CopyMatch(byte* destination, uint count, uint distance)
        {
            if (count == 0 || count > int.MaxValue || distance == 0 || distance > int.MaxValue ||
                (nuint)destination <= distance || count - 1 > ~(nuint)destination)
                return;
            CoreCompression.CopyMatch(ref *destination, ref *(destination - distance), (int)count, (int)distance);
        }

        /// <summary>Accumulates all stripes of a long XXH3 input.</summary>
        /// <param name="source">Complete input.</param>
        /// <param name="length">Byte length.</param>
        /// <param name="secret">Core's 192-byte constant.</param>
        /// <param name="lanes">Eight initialized lanes.</param>
        /// <returns>One for success or zero without writes.</returns>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.XxHash3Function))]
        public static int XxHash3Accumulate(byte* source, uint length, byte* secret, ulong* lanes)
        {
            if (length <= 240 || source == null || secret == null || lanes == null)
                return 0;
            if (KernelMemory.Is64Bit && ((nuint)lanes & 7) == 0)
            {
                CoreXxHash3.HashInternalLoop(new Span<ulong>(lanes, 8), ref *source, length, ref *secret);
                return 1;
            }

            // The scalar loop indexes ulong lanes. Keep unaligned ABI storage out of that loop.
            ulong* scratch = stackalloc ulong[8];
            KernelMemory.CopyBlockUnaligned(ref *(byte*)scratch, ref *(byte*)lanes, 64);
            CoreXxHash3.HashInternalLoop(new Span<ulong>(scratch, 8), ref *source, length, ref *secret);
            KernelMemory.CopyBlockUnaligned(ref *(byte*)lanes, ref *(byte*)scratch, 64);
            return 1;
        }

        /// <summary>Runs Core's existing XOR width sequence and four-byte/scalar tail.</summary>
        /// <param name="output">Output.</param>
        /// <param name="input">Input, with exact in-place alias allowed.</param>
        /// <param name="stream">Keystream.</param>
        /// <param name="count">Bytes.</param>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.XorFunction))]
        public static void Xor(byte* output, byte* input, byte* stream, uint count) =>
            CoreXor.XorKeystream(output, input, stream, (int)count);

        /// <summary>Runs Core's cipher block dispatch over a private state copy, preserving the ABI's read-only input contract.</summary>
        /// <param name="state">Read-only state.</param>
        /// <param name="output">Complete output.</param>
        /// <param name="blocks">One, two or four blocks.</param>
        [BurstCompile(CompileSynchronously = true)]
        [MonoPInvokeCallback(typeof(BurstBackend.ChaCha20Function))]
        public static void ChaCha20(uint* state, byte* output, int blocks)
        {
            uint* copy = stackalloc uint[16];
            KernelMemory.CopyBlockUnaligned(ref *(byte*)copy, ref *(byte*)state, 64);
            if (blocks == 1)
                CoreChaCha20.Block(copy, output);
            else if (blocks == 2)
                CoreChaCha20.Block2(copy, output);
            else if (blocks == 4)
                CoreChaCha20.Block4(copy, output);
        }

        #endregion
    }
}
#endif
