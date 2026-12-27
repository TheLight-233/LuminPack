using System.Buffers;
using LuminPack.Core;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Code;
using LuminPack.Internal;
using LuminPack.Option;
using LuminPack.Utility;
using LuminPack.Utility.ViewModel;
using static LuminPack.Code.LuminPackMarshal;

#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Numerics;
using System.Text.Unicode;

#endif
namespace LuminPack.Core
{
    public ref partial struct LuminPackReader
    {
        /// <summary>Peeks at a complete fixed-width length prefix for a reuse hint.</summary>
        /// <typeparam name="TUnit">The encoded code unit.</typeparam>
        /// <param name="count">Receives the character-count hint from the selected prefix.</param>
        /// <returns>Whether the complete prefix was present.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TryPeekCharacterCount<TUnit>(out int count) where TUnit : unmanaged
        {
            bool utf8 = typeof(TUnit) == typeof(byte);
            int width = utf8 ? 2 * sizeof(int) : sizeof(int);
            count = 0;
            if (Buffer.Length - Position < width)
                return false;
            ref byte cursor = ref CurrentReference;
            count = utf8 ? Read<int>(ref Unsafe.Add(ref cursor, sizeof(int))) : Read<int>(ref cursor) >> 1;
            return true;
        }

        /// <summary>Validates the header and complete payload for a retained UTF-16 text of a known length.</summary>
        /// <param name="length">The retained character count.</param>
        /// <param name="bytes">Receives the validated payload width.</param>
        /// <param name="latin1">Whether the payload contains compact Latin-1 characters.</param>
        /// <returns>Whether the header matches the retained length.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TryPeekUtf16Payload(int length, out int bytes, out bool latin1)
        {
            EnsureReadable(Position, sizeof(int));
            int header = Read<int>(ref CurrentReference);
            latin1 = length > 0 && header == StringSerializer.Latin1Header(length);
            bytes = latin1 ? length : length * sizeof(char);
            if (!latin1 && header != bytes)
                return false;
            EnsureReadable(Position, bytes + sizeof(int));
            return true;
        }

        /// <summary>Validates string length before the operation continues.</summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <param name = "index">The position at which the operation starts.</param>
        /// <param name = "length">The number of bytes or elements to process.</param>
        /// <typeparam name="TUnit">The codec’s byte or UTF-16 code unit.</typeparam>
        /// <typeparam name="TFraming">The codec’s binary record framing.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static void ValidateStringLength<TUnit, TFraming>(Span<byte> buffer, int index, int length)
            where TUnit : unmanaged where TFraming : struct
        {
            if (length < 0 && length != LuminPackCode.NullCollection)
                LuminPackExceptionHelper.ThrowInvalidStringLength(length);
            int headerSize = (typeof(TUnit) == typeof(byte)) ? sizeof(int) * 2 : sizeof(int);
            if ((uint)index > (uint)buffer.Length || (uint)headerSize > (uint)(buffer.Length - index) || (length >= 0 && (uint)length > (uint)(buffer.Length - index - headerSize)))
                LuminPackExceptionHelper.ThrowInSufficientBuffer(length);
        }

        /// <summary>
        /// Calculates the binary string encoding length.
        /// </summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <param name = "index"></param>
        /// <param name = "length"></param>
        /// <typeparam name="TUnit">The codec’s byte or UTF-16 code unit.</typeparam>
        /// <typeparam name="TFraming">The codec’s binary record framing.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static void ReadStringLength<TUnit, TFraming>(Span<byte> buffer, ref int index, out int length)
            where TUnit : unmanaged where TFraming : struct
        {
            if ((typeof(TFraming) == typeof(TokenStringFraming)))
            {
                length = FindStringTerminator<TUnit>(buffer.Slice(index));

                if (length < 0)
                    LuminPackExceptionHelper.ThrowInvalidDataException("String token terminator was not found.");
                return;
            }

            EnsureReadable(buffer, index, sizeof(int));
#if NET8_0_OR_GREATER
            length = LuminPackReader.Read<int>(ref Unsafe.Add(ref MemoryMarshal.GetReference(buffer), (nint)(uint)index));
#else
            length = LuminPackReader.Read<int>(ref Unsafe.Add(ref Unsafe.AsRef<byte>(MemoryMarshal.GetReference(buffer)), (nint)(uint)index));
#endif
            ValidateStringLength<TUnit, TFraming>(buffer, index, length);
        }

        /// <summary>Finds the first aligned terminator in a bounded token payload.</summary>
        /// <typeparam name="TUnit">The codec's encoding unit.</typeparam>
        /// <param name="source">The available input.</param>
        /// <returns>The payload byte length, or minus one for a missing terminator.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int FindStringTerminator<TUnit>(ReadOnlySpan<byte> source) where TUnit : unmanaged
        {
            if (typeof(TUnit) == typeof(byte))
                return source.IndexOf((byte)0);
            int end = MemoryMarshal.Cast<byte, ushort>(source).IndexOf((ushort)0);
            return end < 0 ? -1 : end * sizeof(ushort);
        }

        /// <summary>
        /// Reads one string record and advances the supplied absolute offset.
        /// Intended for source-generated parsers so the JIT sees a single call and
        /// does not have to keep the offset live across four string helpers.
        /// </summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <param name = "index">The position at which the operation starts.</param>
        /// <returns>The result of the operation.</returns>
        /// <typeparam name="TUnit">The codec’s byte or UTF-16 code unit.</typeparam>
        /// <typeparam name="TFraming">The codec’s binary record framing.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static string? ReadStringAndAdvance<TUnit, TFraming>(Span<byte> buffer, ref int index)
            where TUnit : unmanaged where TFraming : struct
        {
            bool isUtf8 = (typeof(TUnit) == typeof(byte));
            if (typeof(TFraming) == typeof(TokenStringFraming))
            {
                return ReadTokenStringAndAdvance<TUnit>(buffer, ref index);
            }

            int recordLength = isUtf8 ? sizeof(int) * 2 : sizeof(int);
            int bufferLength = buffer.Length;
            if ((uint)index > (uint)bufferLength || (uint)recordLength > (uint)(bufferLength - index))
            {
                LuminPackExceptionHelper.ThrowInSufficientBuffer(recordLength);
            }

#if NET8_0_OR_GREATER
            int length = LuminPackReader.Read<int>(ref Unsafe.Add(ref MemoryMarshal.GetReference(buffer), (nint)(uint)index));
#else
            int length = LuminPackReader.Read<int>(ref Unsafe.Add(ref Unsafe.AsRef<byte>(MemoryMarshal.GetReference(buffer)), (nint)(uint)index));
#endif
            if (length < 0)
            {
                if (length != LuminPackCode.NullCollection)
                    LuminPackExceptionHelper.ThrowInvalidStringLength(length);
                index += recordLength;
                return null;
            }

            // A UTF-16 header is the raw byte count or the compact Latin-1 form; both carry their payload width.
            int payload = isUtf8 ? length : StringSerializer.Utf16RecordPayload(length);
            if ((uint)payload > (uint)(bufferLength - index - recordLength))
            {
                LuminPackExceptionHelper.ThrowInSufficientBuffer(payload);
            }

            var value = payload == 0 ? string.Empty : isUtf8 ? ReadUtf8StringWithLength(buffer, index, length) : ReadUtf16StringWithLength(buffer, index, length);
            index += payload + recordLength;
            return value;
        }

        /// <summary>Reads token string and advance from the current input.</summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <param name = "index">The position at which the operation starts.</param>
        /// <returns>The result of the operation.</returns>
        /// <typeparam name="TUnit">The codec’s byte or UTF-16 code unit.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static string? ReadTokenStringAndAdvance<TUnit>(Span<byte> buffer, ref int index)
            where TUnit : unmanaged
        {
            bool isUtf8 = typeof(TUnit) == typeof(byte);
            ReadStringLength<TUnit, TokenStringFraming>(buffer, ref index, out var length);
            // Token mode has no null marker: null and empty are both encoded as an empty
            // token and must therefore deserialize to string.Empty.
            var value = isUtf8 ? ReadUtf8StringWithToken(buffer, index, length) : ReadUtf16StringWithToken(buffer, index, length);
            index += length + (isUtf8 ? 1 : 2);
            return value;
        }

        /// <summary>Reads utf8 string with token from the current input.</summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <param name = "index">The position at which the operation starts.</param>
        /// <param name = "length">The number of bytes or elements to process.</param>
        /// <returns>The result of the operation.</returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static string? ReadUtf8StringWithToken(Span<byte> buffer, int index, int length)
        {
#if NET8_0_OR_GREATER
            ref var spanRef = ref Unsafe.Add(ref MemoryMarshal.GetReference(buffer), (nint)(uint)index);
            if (StringSerializer.TryReadShortAsciiString(ref spanRef, length) is { } ascii)
                return ascii;
#else
            ref var spanRef = ref Unsafe.Add(ref Unsafe.AsRef<byte>(MemoryMarshal.GetReference(buffer)), (nint)(uint)index);
#endif
            return Encoding.UTF8.GetString(CreateSpan(ref spanRef, length));
        }

        /// <summary>Reads utf16 string with token from the current input.</summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <param name = "index">The position at which the operation starts.</param>
        /// <param name = "length">The number of bytes or elements to process.</param>
        /// <returns>The result of the operation.</returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static string? ReadUtf16StringWithToken(Span<byte> buffer, int index, int length)
        {
#if NET8_0_OR_GREATER
            ref var spanRef = ref Unsafe.Add(ref MemoryMarshal.GetReference(buffer), (nint)(uint)index);
            if (BitConverter.IsLittleEndian)
            {
                ReadOnlySpan<byte> payload = MemoryMarshal.CreateReadOnlySpan(ref spanRef, length);
                ReadOnlySpan<char> chars = MemoryMarshal.Cast<byte, char>(payload);
                if (!chars.ContainsAny(TokenSurrogates.Values))
                    return StringSerializer.DeserializeUtf16(payload);
            }
#else
            ref var spanRef = ref Unsafe.Add(ref Unsafe.AsRef<byte>(MemoryMarshal.GetReference(buffer)), (nint)(uint)index);
#endif
            return Encoding.Unicode.GetString(CreateSpan(ref spanRef, length));
        }

        /// <summary>Reads utf8 string with length from the current input.</summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <param name = "index">The position at which the operation starts.</param>
        /// <param name = "length">The number of bytes or elements to process.</param>
        /// <returns>The result of the operation.</returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static string? ReadUtf8StringWithLength(Span<byte> buffer, int index, int length)
        {
            if (length < 0)
                return null;
            if (length == 0)
                return string.Empty;
            ref byte count = ref Unsafe.Add(ref MemoryMarshal.GetReference(buffer), (nint)(uint)(index + sizeof(int)));
            return StringSerializer.DeserializeUtf8(ref Unsafe.Add(ref count, sizeof(int)), length, LuminPackReader.Read<int>(ref count));
        }

        /// <summary>Reads utf16 string with length from the current input.</summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <param name = "index">The position at which the operation starts.</param>
        /// <param name = "length">The number of bytes or elements to process.</param>
        /// <returns>The result of the operation.</returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static string? ReadUtf16StringWithLength(Span<byte> buffer, int index, int length)
        {
            if (length < 0)
                return null;
            int payload = StringSerializer.Utf16RecordPayload(length);
            if (payload == 0)
                return string.Empty;
            int index1 = index + 4;
#if NET8_0_OR_GREATER
            ref var spanRef = ref Unsafe.Add(ref MemoryMarshal.GetReference(buffer), (nint)(uint)index1);
#else
            ref var spanRef = ref Unsafe.Add(ref Unsafe.AsRef<byte>(MemoryMarshal.GetReference(buffer)), (nint)(uint)index1);
#endif
            if ((length & 1) != 0)
                return StringSerializer.CreateLatin1String(ref spanRef, payload);
            return StringSerializer.DeserializeUtf16(MemoryMarshal.CreateReadOnlySpan(ref spanRef, length));
        }

        /// <summary>Reads a compiled-profile string record without allocating an unchanged string.</summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <typeparam name="TUnit">The codec’s byte or UTF-16 code unit.</typeparam>
        /// <typeparam name="TFraming">The codec’s binary record framing.</typeparam>
        /// <param name = "index">The absolute input cursor, advanced only after a successful read.</param>
        /// <param name = "current">The string available for reuse.</param>
        /// <returns>The existing string when equal, or the normally decoded value.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static string? ReadStringAndAdvance<TUnit, TFraming>(Span<byte> buffer, ref int index, string? current)
            where TUnit : unmanaged where TFraming : struct
        {
            if (current is null)
                return ReadStringAndAdvance<TUnit, TFraming>(buffer, ref index);
            if (typeof(TUnit) == typeof(char) && typeof(TFraming) == typeof(LengthStringFraming))
            {
                // The shared record reader validates the complete record, compares either payload form once and
                // publishes the cursor only after success.
                int start = index;
                if ((uint)start <= (uint)buffer.Length)
                {
                    string? text = StringSerializer.ReadUtf16Record(ref Unsafe.Add(ref MemoryMarshal.GetReference(buffer), (nint)(uint)start), buffer.Length - start, current, out int consumed);
                    index = start + consumed;
                    return text;
                }
            }
#if NET8_0_OR_GREATER
            if (typeof(TUnit) == typeof(byte) && typeof(TFraming) == typeof(LengthStringFraming))
            {
                int start = index;
                int available = buffer.Length;
                if ((uint)start <= (uint)available && available - start >= sizeof(int) * 2)
                {
                    ref byte destination = ref Unsafe.Add(ref MemoryMarshal.GetReference(buffer), (nint)(uint)(start));
                    int length = 0;
                    length += LuminPackReader.Read(ref Unsafe.Add(ref destination, (nint)(uint)length), out int bytes);
                    length += LuminPackReader.Read(ref Unsafe.Add(ref destination, (nint)(uint)length), out int characters);
                    if (bytes > 0 && bytes <= available - start - sizeof(int) * 2)
                    {
                        ref byte payload = ref Unsafe.Add(ref destination, sizeof(int) * 2);
                        string result = ReadUtf8Payload(ref payload, bytes, characters, current);
                        index = start + sizeof(int) * 2 + bytes;
                        return result;
                    }
                }
            }
#endif
            return ReadExistingStringAndAdvance<TUnit, TFraming>(buffer, ref index, current);
        }

        /// <summary>Isolates fallback comparison work from the original fresh-string reader.</summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <typeparam name="TUnit">The codec’s byte or UTF-16 code unit.</typeparam>
        /// <typeparam name="TFraming">The codec’s binary record framing.</typeparam>
        /// <param name = "index">The absolute record cursor.</param>
        /// <param name = "current">The non-null candidate string.</param>
        /// <returns>The reused or normally decoded string.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string? ReadExistingStringAndAdvance<TUnit, TFraming>(Span<byte> buffer, ref int index, string current)
            where TUnit : unmanaged where TFraming : struct
        {
            if (MatchesStringRecord<TUnit, TFraming>(buffer, index, current, out int end))
            {
                index = end;
                return current;
            }

            return ReadStringAndAdvance<TUnit, TFraming>(buffer, ref index);
        }

        /// <summary>Compares validated string payload bytes without publishing a cursor or creating text.</summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <typeparam name="TUnit">The codec’s byte or UTF-16 code unit.</typeparam>
        /// <typeparam name="TFraming">The codec’s binary record framing.</typeparam>
        /// <param name = "index">The original record cursor.</param>
        /// <param name = "current">The candidate immutable string.</param>
        /// <param name = "end">Receives the complete record end after a match.</param>
        /// <returns>Whether the ordinary reader would produce the candidate text.</returns>
        private static bool MatchesStringRecord<TUnit, TFraming>(Span<byte> buffer, int index, string current, out int end)
            where TUnit : unmanaged where TFraming : struct
        {
            end = index;
            bool utf8 = typeof(TUnit) == typeof(byte);
            bool token = typeof(TFraming) == typeof(TokenStringFraming);
            int header = token ? 0 : utf8 ? 8 : 4;
            int available = buffer.Length;
            if ((uint)index > (uint)available || (uint)header > (uint)(available - index))
                return false;
            ReadStringLength<TUnit, TFraming>(buffer, ref index, out int length);
            // Null, empty and malformed records retain the original reader's normalization and failures.
            if (length <= 0)
                return false;
            if ((uint)length > (uint)(available - index - header))
                return false;
            ReadOnlySpan<byte> payload = buffer.Slice(index + header, length);
            bool matches;
            if (utf8)
            {
                if (!token)
                {
                    int characterIndex = index + 4;
                    LuminPackReader.Read(ref Unsafe.Add(ref MemoryMarshal.GetReference(buffer), (nint)(uint)(characterIndex)), out int characters);
                    if (characters > 0 && characters != current.Length)
                        return false;
                }

                matches = StringSerializer.MatchesUtf8Record(payload, current);
            }
            else
            {
                matches = token ? MatchesUtf16Token(payload, current)
                    : LuminPackMarshal.MemoryCompare(payload, MemoryMarshal.AsBytes(current.AsSpan()));
            }

            if (matches)
                end = index + header + length + (token ? utf8 ? 1 : 2 : 0);
            return matches;
        }

        /// <summary>Matches an entire UTF-16 token and rejects unpaired surrogates replaced by the decoder.</summary>
        /// <param name="payload">The bytes before the validated terminator.</param>
        /// <param name="current">The candidate immutable string.</param>
        /// <returns>Whether the existing string may be retained.</returns>
        // The optimized range search avoids boxing its character bounds during tiered startup.
        [MethodImpl(LuminPackJit.Optimized)]
        private static bool MatchesUtf16Token(ReadOnlySpan<byte> payload, string current)
        {
            if (!LuminPackMarshal.MemoryCompare(payload, MemoryMarshal.AsBytes(current.AsSpan())))
                return false;
#if NETSTANDARD2_1
            if (current.Length >= 16)
            {
                int valid = LuminPackBurst.CheckToken(current);
                if (valid >= 0)
                    return valid != 0;
            }
#endif
            for (int i = 0; i < current.Length; i++)
            {
                if (!char.IsSurrogate(current[i]))
                {
#if NET8_0_OR_GREATER
                    int next = current.AsSpan(i).IndexOfAny(TokenSurrogates.Values);
                    if (next < 0)
                        return true;
                    i += next;
#else
                    continue;
#endif
                }

                if (!char.IsHighSurrogate(current[i]) || ++i == current.Length || !char.IsLowSurrogate(current[i]))
                    return false;
#if NET8_0_OR_GREATER
                if (Avx2.IsSupported && Unsafe.SizeOf<IntPtr>() == 8 && current.Length - (i - 1) >= Vector256<ushort>.Count)
                {
                    // One pair followed by plain text can finish with the existing bounded range search.
                    ReadOnlySpan<char> tail = current.AsSpan(i + 1);
                    if (!char.IsSurrogate(tail[0]) && tail.IndexOfAny(TokenSurrogates.Values) < 0)
                        return true;
                    return ValidateTokenSurrogatesAvx2(current.AsSpan(i - 1));
                }
#endif
            }
            return true;
        }

#if NET8_0_OR_GREATER
        /// <summary>Shares a contiguous range search without boxing the two character bounds on unoptimized runtimes.</summary>
        private static class TokenSurrogates
        {
            internal static readonly SearchValues<char> Values = Create();

            /// <summary>Builds the high and low surrogate range once for token readers.</summary>
            /// <returns>All UTF-16 surrogate code units.</returns>
            private static SearchValues<char> Create()
            {
                var range = new char[0x800];
                for (int i = 0; i < range.Length; i++)
                    range[i] = (char)(0xD800 + i);
                return SearchValues.Create(range);
            }
        }

        /// <summary>Checks a UTF-16 suffix for matched adjacent surrogate halves.</summary>
        /// <param name="suffix">The validated token units beginning with its first surrogate.</param>
        /// <returns>Whether all surrogate halves form complete pairs.</returns>
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        private static bool ValidateTokenSurrogatesAvx2(ReadOnlySpan<char> suffix)
        {
            var mask = Vector256.Create((ushort)0xfc00);
            var highTag = Vector256.Create((ushort)0xd800);
            var lowTag = Vector256.Create((ushort)0xdc00);
            ref ushort units = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(suffix));
            uint pendingLow = 0;
            int index = 0;
            for (; index <= suffix.Length - Vector256<ushort>.Count; index += Vector256<ushort>.Count)
            {
                var tags = Vector256.LoadUnsafe(ref units, (nuint)index) & mask;
                uint high = Vector256.Equals(tags, highTag).AsByte().ExtractMostSignificantBits();
                uint low = Vector256.Equals(tags, lowTag).AsByte().ExtractMostSignificantBits();
                // Each UTF-16 lane supplies two mask bits. A high half requires the following lane to be low.
                if (((high << 2) | pendingLow) != low)
                    return false;
                pendingLow = high >> 30;
            }

            if (pendingLow != 0)
                index--;
            for (; index < suffix.Length; index++)
            {
                if (char.IsSurrogate(suffix[index]) &&
                    (!char.IsHighSurrogate(suffix[index]) || ++index == suffix.Length || !char.IsLowSurrogate(suffix[index])))
                    return false;
            }
            return true;
        }
#endif

        /// <summary>Validates that the requested bytes remain in the input window in every build.</summary>
        /// <param name = "buffer">The complete retained input window.</param>
        /// <param name = "index">The position at which the operation starts.</param>
        /// <param name = "count">The number of bytes required.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void EnsureReadable(Span<byte> buffer, int index, int count)
        {
            if (IsOutOfRange(index, count, buffer.Length))
                LuminPackExceptionHelper.ThrowSpanOutOfRange(checked(index + count));
        }

        /// <summary>Checks whether a compiled string key can reuse its enumerated dictionary value.</summary>
        /// <typeparam name="TOptions">The profile used to decode the key.</typeparam>
        /// <param name="comparer">The destination dictionary's comparer.</param>
        /// <returns>Whether the profile is a known framework profile and the dictionary uses the default string comparer.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool CanReuseEnumeratedStringKey<TOptions>(IEqualityComparer<string> comparer)
            where TOptions : struct, ILuminPackOptions =>
            ConstantStringProfile<TOptions>() && ReferenceEquals(comparer, EqualityComparer<string>.Default);

        /// <summary>Gets the reusable row-major slots for a validated default-profile string matrix.</summary>
        /// <param name="matrix">The existing target.</param>
        /// <param name="rows">The validated incoming row count.</param>
        /// <param name="columns">The validated incoming column count.</param>
        /// <param name="slots">The matching slots, including an empty span for matching empty shapes.</param>
        /// <returns>Whether the existing matrix can be filled in place.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetStringMatrixSlots(string?[,]? matrix, int rows, int columns, out Span<string?> slots) =>
            TryGetStringMatrixSlots<LuminPackUtf16LengthOptions>(matrix, rows, columns, out slots);

        /// <summary>Gets the reusable slots for the framework's default binary UTF-16 length profile.</summary>
        /// <typeparam name="TOptions">The effective compiled profile.</typeparam>
        /// <param name="matrix">The existing target.</param>
        /// <param name="rows">The validated incoming row count.</param>
        /// <param name="columns">The validated incoming column count.</param>
        /// <param name="slots">The matching row-major string slots.</param>
        /// <returns>Whether this profile and shape permit reuse.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetStringMatrixSlots<TOptions>(string?[,]? matrix, int rows, int columns, out Span<string?> slots)
            where TOptions : struct, ILuminPackOptions
        {
            slots = default;
            if (typeof(TOptions) != typeof(LuminPackUtf16LengthOptions) || matrix is null ||
                matrix.GetLength(0) != rows || matrix.GetLength(1) != columns ||
                matrix.GetLowerBound(0) != 0 || matrix.GetLowerBound(1) != 0)
                return false;
            if (matrix.Length != 0)
                slots = MemoryMarshal.CreateSpan(ref matrix[0, 0], matrix.Length);
            return true;
        }

        /// <summary>Reads a string with the default compiled profile, retaining equal immutable storage.</summary>
        /// <param name = "value">The current string and destination for the parsed string.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read(ref string? value) => Read<LuminPackDefaultOptions>(ref value);

        /// <summary>Reads a complete string record and owns its successful cursor advancement.</summary>
        /// <typeparam name = "TOptions">The stateless binary profile.</typeparam>
        /// <param name = "value">The current string and destination for the parsed string.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Read<TOptions>(ref string? value)
            where TOptions : struct, ILuminPackOptions
        {
            string? decoded = Read<TOptions>(value);
            // An equal record returns the current reference, which needs no store.
            if (!ReferenceEquals(value, decoded))
                value = decoded;
        }

        /// <summary>Reads a complete default-profile record without exposing an integer cursor.</summary>
        /// <param name = "current">The immutable string available for reuse.</param>
        /// <returns>The parsed string, retaining equal storage.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public string? Read(string? current = null) => Read<LuminPackDefaultOptions>(current);

#if NET8_0_OR_GREATER
        /// <summary>Consumes one complete raw or compact key when the verified UTF-16 map profile matches it.</summary>
        /// <param name="key">A known immutable key from a bounded index.</param>
        /// <returns>Whether the entire record matched and advanced the cursor.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TryConsumeStringKey(string key)
        {
            nint available = Unsafe.ByteOffset(ref Cursor, ref _boundary.End);
            if (available < sizeof(int) || available > _buffer.Length)
                return false;
            int header = Read<int>(ref Current);
            int length = key.Length;
            if ((uint)length > 64)
                return false;
            bool latin1 = length != 0 && header == StringSerializer.Latin1Header(length);
            int bytes = latin1 ? length : length * sizeof(char);
            if ((!latin1 && header != bytes) || bytes > available - sizeof(int))
                return false;
            ref byte payload = ref Unsafe.Add(ref Current, sizeof(int));
            if (latin1 ? !StringSerializer.MatchesLatin1(ref payload, key) :
                !MemoryMarshal.CreateReadOnlySpan(ref payload, bytes).SequenceEqual(MemoryMarshal.AsBytes(key.AsSpan())))
                return false;
            AdvanceValidated(sizeof(int) + bytes);
            return true;
        }

        /// <summary>Consumes a complete positional payload with two short strings and checked fixed fields.</summary>
        /// <typeparam name="TOptions">The compiled binary profile of both strings.</typeparam>
        /// <param name="first">The first retained field, updated only for different text.</param>
        /// <param name="second">The second retained field, updated only for different text.</param>
        /// <param name="prefix">The fixed bytes before the first header.</param>
        /// <param name="middle">The fixed bytes between the end of the first string and the second header.</param>
        /// <param name="suffix">The fixed bytes after the second string.</param>
        /// <param name="middleFlag">The Boolean offset in the middle fields, or -1 for none.</param>
        /// <param name="suffixFlag">The Boolean offset in the suffix, or -1 for none.</param>
        /// <param name="middleOffset">Receives the offset of the middle fields from the original cursor.</param>
        /// <returns>True on success. A miss leaves both fields and the cursor untouched.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReadShortStringPair<TOptions>(scoped ref string? first, scoped ref string? second,
            int prefix, int middle, int suffix, int middleFlag, int suffixFlag, out int middleOffset)
            where TOptions : struct, ILuminPackOptions
        {
            middleOffset = 0;
            if (typeof(TOptions) != typeof(LuminPackUtf16LengthOptions) || Unsafe.SizeOf<IntPtr>() != 8 ||
                !Vector128.IsHardwareAccelerated || unchecked((uint)prefix) > 256 || unchecked((uint)middle) > 256 ||
                unchecked((uint)suffix) > 256 || middleFlag < -1 || middleFlag >= middle ||
                suffixFlag < -1 || suffixFlag >= suffix)
                return false;
            int overhead = prefix + sizeof(int) * 2 + middle + suffix;
            nint available = Unsafe.ByteOffset(ref Cursor, ref _boundary.End);
            if (available < overhead || available > _buffer.Length)
                return false;

            ref byte head = ref Unsafe.Add(ref Current, prefix);
            int header = Read<int>(ref head);
            // Headers -1, 0 and 1 have no payload. Even values count UTF-16 bytes and
            // odd values encode twice the Latin-1 length plus one. Cap each at 32 characters.
            const int maximumHeader = 2 * 32 + 1;
            int count = PayloadBytes(header);
            if (unchecked((uint)(header + 1)) > maximumHeader + 1 || available < overhead + count)
                return false;

            ref byte data = ref Unsafe.Add(ref head, sizeof(int));
            ref byte center = ref Unsafe.Add(ref data, count);
            ref byte next = ref Unsafe.Add(ref center, middle);
            int secondHeader = Read<int>(ref next);
            if (unchecked((uint)(secondHeader + 1)) > maximumHeader + 1)
                return false;
            int secondCount = PayloadBytes(secondHeader);
            int total = overhead + count + secondCount;
            // Let the ordinary reader publish earlier fields and throw at the original
            // Boolean if either fixed run is malformed. No field has been touched yet.
            if (available < total || middleFlag >= 0 && Unsafe.Add(ref center, middleFlag) > 1 ||
                suffixFlag >= 0 && Unsafe.Add(ref Current, total - suffix + suffixFlag) > 1)
                return false;

            middleOffset = prefix + sizeof(int) + count;
            AdvanceValidated(total);
            ReadShortPairField(ref data, count, header, ref first);
            ReadShortPairField(ref Unsafe.Add(ref next, sizeof(int)), secondCount, secondHeader, ref second);
            return true;

            static int PayloadBytes(int bits) => bits <= 1 ? 0 : (bits & 1) == 0 ? bits : bits >> 1;
        }

        /// <summary>Reads one validated field in a short positional pair.</summary>
        /// <param name="data">The payload after the checked header.</param>
        /// <param name="count">The validated payload size in bytes.</param>
        /// <param name="bits">The original length and encoding header.</param>
        /// <param name="destination">The retained field to compare and update.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ReadShortPairField(ref byte data, int count, int bits, scoped ref string? destination)
        {
            string? old = destination;
            if (bits <= 1)
            {
                string? value = bits == LuminPackCode.NullCollection ? null : string.Empty;
                if (!ReferenceEquals(value, old))
                    destination = value;
                return;
            }
            if (bits < 9 || (bits & 1) == 0)
            {
                ReadRawOrTinyPairField(ref data, count, bits, ref destination, old);
                return;
            }
            if (old is not null && old.Length == count &&
                (count <= 16 ? StringSerializer.MatchesShortLatin1(ref data, old, count)
                             : StringSerializer.MatchesMediumLatin1(ref data, old)))
                return;
            destination = StringSerializer.ReadLatin1Payload(ref data, count, null);
        }

        /// <summary>Decodes a positive raw UTF-16 field or a compact field shorter than four bytes.</summary>
        /// <param name="data">The validated payload.</param>
        /// <param name="count">The payload length in bytes.</param>
        /// <param name="bits">The original encoding and length.</param>
        /// <param name="destination">Receives a replacement when the text differs.</param>
        /// <param name="old">The string available for reuse.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadRawOrTinyPairField(ref byte data, int count, int bits, scoped ref string? destination, string? old)
        {
            string value = (bits & 1) == 0 ? StringSerializer.ReadUtf16Payload(ref data, count, old)
                : BitConverter.IsLittleEndian && count is 2 or 3 ? StringSerializer.ReadTinyLatin1(ref data, count, old)
                : StringSerializer.ReadLatin1Payload(ref data, count, old);
            if (!ReferenceEquals(value, old))
                destination = value;
        }

        /// <summary>Reads a checked positional window containing a short UTF-16 length record.</summary>
        /// <typeparam name="TOptions">The compiled binary profile.</typeparam>
        /// <param name="text">The existing field. Receives the decoded string on success.</param>
        /// <param name="members">The non-null marker or zero for a preframed payload.</param>
        /// <param name="prefix">The fixed payload bytes before the string header.</param>
        /// <param name="suffix">The fixed bytes following the string.</param>
        /// <returns>Whether the complete window was consumed. A miss leaves the reader and field unchanged.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReadShortStringWindow<TOptions>(scoped ref string? text, byte members, int prefix, int suffix)
            where TOptions : struct, ILuminPackOptions =>
            TryReadStringWindow<TOptions>(ref text, members, prefix, suffix, decode: true);

        /// <summary>Consumes a checked positional window when its compact string matches an occupied slot.</summary>
        /// <typeparam name="TOptions">The compiled record profile.</typeparam>
        /// <param name="text">The current immutable field value.</param>
        /// <param name="members">The expected non-null object marker, or zero for a framed payload.</param>
        /// <param name="prefix">The fixed bytes between the marker and string header.</param>
        /// <param name="suffix">The fixed bytes following the string in this window.</param>
        /// <returns>Whether the checked window matched. A miss leaves the cursor unchanged.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReadMatchedStringWindow<TOptions>(string? text, byte members, int prefix, int suffix)
            where TOptions : struct, ILuminPackOptions =>
            TryReadStringWindow<TOptions>(ref text, members, prefix, suffix, decode: false);

        /// <summary>Validates the fixed fields and short text as one record before consuming any of it.</summary>
        /// <typeparam name="TOptions">The compiled binary profile.</typeparam>
        /// <param name="text">The retained string and optional replacement destination.</param>
        /// <param name="members">The expected marker, or zero for a framed payload.</param>
        /// <param name="prefix">The fixed bytes before the string header.</param>
        /// <param name="suffix">The fixed bytes following the string.</param>
        /// <param name="decode">Whether to accept changed text and raw UTF-16 records.</param>
        /// <returns>Whether this call consumed the window.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TryReadStringWindow<TOptions>(scoped ref string? text, byte members, int prefix, int suffix, bool decode)
            where TOptions : struct, ILuminPackOptions
        {
            if (typeof(TOptions) != typeof(LuminPackUtf16LengthOptions) || Unsafe.SizeOf<IntPtr>() != 8 ||
                !Vector128.IsHardwareAccelerated || unchecked((uint)prefix) > 256 || unchecked((uint)suffix) > 256 ||
                members == LuminPackCode.NullObject)
                return false;
            var current = text;
            if (current is null || unchecked((uint)(current.Length - 4)) > 28)
                return false;

            int offset = members == 0 ? prefix : 1 + prefix;
            int fixedBytes = offset + sizeof(int) + suffix;
            int width = fixedBytes + current.Length;
            nint available = Unsafe.ByteOffset(ref Cursor, ref _boundary.End);
            if (available < width || available > _buffer.Length || members != 0 && Current != members)
                return false;

            ref byte header = ref Unsafe.Add(ref Current, offset);
            int bits = Read<int>(ref header);
            ref byte payload = ref Unsafe.Add(ref header, sizeof(int));
            if (bits == current.Length * 2 + 1)
            {
                // Only a decoder can consume this record regardless of the comparison result.
                if (decode)
                    AdvanceValidated(width);
                if (current.Length <= 16 ? StringSerializer.MatchesShortLatin1(ref payload, current, current.Length)
                                         : StringSerializer.MatchesMediumLatin1(ref payload, current))
                {
                    if (!decode)
                        AdvanceValidated(width);
                    return true;
                }
                if (!decode)
                    return false;
            }
            else
            {
                // An even header counts raw bytes, an odd header encodes twice the character count plus one.
                if (!decode || unchecked((uint)(bits - 8)) > 57)
                    return false;
                width = fixedBytes + ((bits & 1) != 0 ? bits >> 1 : bits);
                if (width > available)
                    return false;
                AdvanceValidated(width);
            }
            if ((bits & 1) != 0)
            {
                // A matching length has already failed the full comparison.
                text = StringSerializer.ReadLatin1Payload(ref payload, bits >> 1, null);
                return true;
            }

            string decoded = StringSerializer.ReadUtf16Payload(ref payload, bits, current);
            if (!ReferenceEquals(current, decoded))
                text = decoded;
            return true;
        }
#endif

        /// <summary>Reads two consecutive string records, publishing each field at its original boundary.</summary>
        /// <typeparam name="TOptions">The compiled string profile.</typeparam>
        /// <param name="first">The first string field.</param>
        /// <param name="second">The second string field.</param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ReadStringPair<TOptions>(scoped ref string? first, scoped ref string? second)
            where TOptions : struct, ILuminPackOptions => default(TOptions).ReadPair(ref this, ref first, ref second);

        /// <summary>Reads a pair of UTF-16 length records in their original publication order.</summary>
        /// <param name="first">The first destination and its retained string.</param>
        /// <param name="second">The second destination, read after publishing the first.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ReadUtf16LengthPair(scoped ref string? first, scoped ref string? second)
        {
#if NET8_0_OR_GREATER
            if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8)
            {
                // Reserve both headers, then prove each payload against the same window. The second header
                // is read only after the first slot has been published, even when the two slots alias.
                const int overhead = 2 * sizeof(int);
                nint available = Unsafe.ByteOffset(ref Cursor, ref _boundary.End);
                if (available >= overhead && available <= _buffer.Length)
                {
                    int firstHeader = Read<int>(ref Current);
                    if (firstHeader > 1 && (firstHeader & 1) != 0 && (firstHeader >> 1) <= available - overhead)
                    {
                        ReadProvenLatin1String(firstHeader, ref first);
                        int secondHeader = Read<int>(ref Current);
                        if (secondHeader > 1 && (secondHeader & 1) != 0 &&
                            (secondHeader >> 1) <= available - overhead - (firstHeader >> 1))
                        {
                            ReadProvenLatin1String(secondHeader, ref second);
                            return;
                        }
                        ReadStringPairTail<LuminPackUtf16LengthOptions>(ref second);
                        return;
                    }
                }
            }
#endif
            ReadStringPairFallback<LuminPackUtf16LengthOptions>(ref first, ref second);
        }

        /// <summary>Reads each field through its individual decoder when the first compact record and the next header do not fit.</summary>
        /// <typeparam name="TOptions">The compiled string profile.</typeparam>
        /// <param name="first">The first destination, published before reading the second.</param>
        /// <param name="second">The second destination.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ReadStringPairFallback<TOptions>(scoped ref string? first, scoped ref string? second)
            where TOptions : struct, ILuminPackOptions
        {
            Read<TOptions>(ref first);
            ReadStringPairTail<TOptions>(ref second);
        }

        /// <summary>Reads the second field at its original cursor after the first field has been published.</summary>
        /// <typeparam name="TOptions">The compiled string profile.</typeparam>
        /// <param name="slot">The second destination and its retained string.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ReadStringPairTail<TOptions>(scoped ref string? slot)
            where TOptions : struct, ILuminPackOptions => Read<TOptions>(ref slot);

#if NET8_0_OR_GREATER
        /// <summary>Publishes one Latin-1 payload whose complete byte range has been checked.</summary>
        /// <param name="header">The validated Latin-1 header.</param>
        /// <param name="slot">The destination and optional retained string.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ReadProvenLatin1String(int header, scoped ref string? slot)
        {
            int length = header >> 1;
            ref byte payload = ref Unsafe.Add(ref Current, sizeof(int));
            AdvanceValidated(sizeof(int) + length);
            string? current = slot;
            string decoded = StringSerializer.ReadLatin1Payload(ref payload, length, current);
            if (!ReferenceEquals(current, decoded))
                slot = decoded;
        }
#endif

        /// <summary>Reads validated string slots with the default profile, retaining equal immutable values.</summary>
        /// <param name="strings">The destination slots after their collection framing has been validated.</param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ReadStrings(Span<string?> strings) => ReadStrings<LuminPackDefaultOptions>(strings);

        /// <summary>Reads validated string slots while retaining per-record checks and unchanged heap references.</summary>
        /// <typeparam name="TOptions">The stateless binary string profile.</typeparam>
        /// <param name="strings">The destination slots after their collection framing has been validated.</param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        public void ReadStrings<TOptions>(Span<string?> strings) where TOptions : struct, ILuminPackOptions => default(TOptions).ReadSlots(ref this, strings);

        /// <summary>Consumes checked runs of strings before the remaining UTF-16 length records.</summary>
        /// <param name="strings">The destination slots, in wire order.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ReadUtf16LengthSlots(scoped Span<string?> strings)
        {
#if NET8_0_OR_GREATER
            if (Vector128.IsHardwareAccelerated && Unsafe.SizeOf<IntPtr>() == 8 &&
                !strings.IsEmpty)
            {
                nint available = Unsafe.ByteOffset(ref Cursor, ref _boundary.End);
                if (available >= sizeof(int) && available <= _buffer.Length)
                {
                    int header = Read<int>(ref Current);
                    if (IsShortLatin1Header(header))
                        strings = strings.Slice(ReadShortLatin1Prefix(strings, header, (uint)available));
                    else if (System.Runtime.Intrinsics.Arm.AdvSimd.Arm64.IsSupported &&
                        (uint)(header - 34) <= 15)
                        strings = strings.Slice(strings[0] is null ? ReadEmptyMediumPrefix(strings, header, (uint)available) :
                            ReadMediumPrefix(strings, header, (uint)available));
                    else if (header >= 50 && System.Runtime.Intrinsics.Arm.AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian)
                        strings = strings.Slice(ReadExtendedPrefix(strings, header, (uint)available));
                    else if (header == 3 && available > sizeof(int))
                        strings = strings.Slice(ReadCharacterPrefix(strings, (uint)available));
                    else if (header is 5 or 7)
                        strings = strings.Slice(ReadTinyPrefix(strings, header, (uint)available));
                }
            }
#endif
            ReadStringSlots<LuminPackUtf16LengthOptions>(strings);
        }

        /// <summary>Publishes each decoded record into its existing slot.</summary>
        /// <param name="strings">The destination slots, in wire order.</param>
        /// <typeparam name="TOptions">The compiled string profile.</typeparam>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ReadStringSlots<TOptions>(scoped Span<string?> strings) where TOptions : struct, ILuminPackOptions
        {
            ref string? first = ref MemoryMarshal.GetReference(strings);
            for (int i = 0; i < strings.Length; i++)
            {
                ref string? slot = ref Unsafe.Add(ref first, (nint)(uint)i);
                string? current = slot;
                string? decoded = Read<TOptions>(current);
                if (!ReferenceEquals(current, decoded))
                    slot = decoded;
            }
        }

#if NET8_0_OR_GREATER
        /// <summary>Reads a prefix of single-character compact records.</summary>
        /// <param name="slots">The destination strings.</param>
        /// <param name="remaining">Bytes in the validated input window.</param>
        /// <returns>The number of records published.</returns>
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        private int ReadCharacterPrefix(scoped Span<string?> slots, uint remaining)
        {
            ref byte cursor = ref Current;
            ReadOnlySpan<string> characters = StringSerializer.Latin1Characters;
            int i = 0;
            do
            {
                ref byte payload = ref Unsafe.Add(ref cursor, sizeof(int));
                cursor = ref NextStringCursor(ref cursor, sizeof(int) + 1, remaining);
                Cursor = ref cursor;
                remaining -= sizeof(int) + 1;
                ref string? slot = ref slots[i++];
                string? old = slot;
                if (old is null || old.Length != 1 || old[0] != payload)
                    slot = characters[payload];
                if (i == slots.Length || remaining < sizeof(int))
                    break;
            } while (Read<int>(ref cursor) == 3);
            return i;
        }

        /// <summary>Reads a prefix of two- and three-character Latin-1 strings with a shared window.</summary>
        /// <param name="slots">The destination and candidates for reuse.</param>
        /// <param name="header">The first validated compact header, either 5 or 7.</param>
        /// <param name="remaining">The validated input window.</param>
        /// <returns>The number of complete strings published.</returns>
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        private int ReadTinyPrefix(scoped Span<string?> slots, int header, uint remaining)
        {
            ref string? first = ref MemoryMarshal.GetReference(slots);
            ref byte cursor = ref Current;
            int i = 0;
            do
            {
                int length = header >> 1;
                int width = sizeof(int) + length;
                ref byte payload = ref Unsafe.Add(ref cursor, sizeof(int));
                cursor = ref NextStringCursor(ref cursor, width, remaining);
                Cursor = ref cursor;
                remaining -= (uint)width;
                ref string? slot = ref Unsafe.Add(ref first, (nint)(uint)i++);
                string? current = slot;
                string decoded = StringSerializer.ReadTinyLatin1(ref payload, length, current);
                if (!ReferenceEquals(current, decoded))
                    slot = decoded;
                if (i == slots.Length || remaining < sizeof(int))
                    break;
                header = Read<int>(ref cursor);
            } while (header is 5 or 7);
            return i;
        }

        /// <summary>Selects a decoder for each run of records at least 25 characters long.</summary>
        /// <param name="slots">Destination slots in input order.</param>
        /// <param name="header">The first checked header, at least 50.</param>
        /// <param name="remaining">The validated input window.</param>
        /// <returns>The number of complete records read.</returns>
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        private int ReadExtendedPrefix(scoped Span<string?> slots, int header, uint remaining)
        {
            int count = 0;
            do
            {
                ref byte start = ref Current;
                // Empty longer slots allocate before loading the text. Occupied slots up to 48
                // characters can keep the comparison vectors for the store on a mismatch.
                int filled = header <= 65 ? Read32UnitPrefix(slots, header, remaining) :
                    header <= 97 && slots[0] is not null ? Read48UnitPrefix(slots, header, remaining) :
                    ReadLongPrefix(slots, header, remaining);
                count += filled;
                if (filled == slots.Length)
                    break;
                remaining -= (uint)Unsafe.ByteOffset(ref start, ref Current);
                if (remaining < sizeof(int))
                    break;
                slots = slots.Slice(filled);
                header = Read<int>(ref Current);
            } while (header >= 50);
            return count;
        }

        /// <summary>Consumes a run of checked strings containing 17 to 32 UTF-16 code units.</summary>
        /// <param name="slots">The destination slots in collection order.</param>
        /// <param name="header">The first checked length header.</param>
        /// <param name="remaining">Bytes from the current header to the end of the input.</param>
        /// <returns>The number of records published.</returns>
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        private int Read32UnitPrefix(scoped Span<string?> slots, int header, uint remaining)
            => ReadBlockSlots(slots, header, remaining, 32);

        /// <summary>Consumes a run of checked strings containing 33 to 48 UTF-16 code units.</summary>
        /// <param name="slots">The destination slots in collection order.</param>
        /// <param name="header">The first checked length header.</param>
        /// <param name="remaining">Bytes from the current header to the end of the input.</param>
        /// <returns>The number of records published.</returns>
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        private int Read48UnitPrefix(scoped Span<string?> slots, int header, uint remaining)
            => ReadBlockSlots(slots, header, remaining, 48);

        /// <summary>Validates the complete record before computing the next cursor in the captured window.</summary>
        /// <param name="cursor">The local copy of the current cursor.</param>
        /// <param name="width">The record size, including the length word.</param>
        /// <param name="remaining">Bytes still readable at this cursor.</param>
        /// <returns>The next header position.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ref byte NextStringCursor(ref byte cursor, int width, uint remaining)
        {
            if (unchecked((uint)width) > remaining)
                LuminPackExceptionHelper.ThrowReaderSpanOutOfRange(
                    Unsafe.ByteOffset(ref MemoryMarshal.GetReference(_buffer), ref cursor), width);
            return ref Unsafe.Add(ref cursor, (nint)(uint)width);
        }

        /// <summary>Reads a run of checked records using overlapping blocks of sixteen characters.</summary>
        /// <param name="slots">The destination slots in collection order.</param>
        /// <param name="header">The first checked length header.</param>
        /// <param name="remaining">Bytes from the current header to the end of the input.</param>
        /// <param name="limit">The supported character count rounded up to sixteen.</param>
        /// <returns>The number of complete records published.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ReadBlockSlots(scoped Span<string?> slots, int header, uint remaining, int limit)
        {
            ref string? first = ref MemoryMarshal.GetReference(slots);
            ref byte cursor = ref Current;
            int i = 0;
            do
            {
                int length = header >> 1;
                bool compact = (header & 1) != 0;
                int width = sizeof(int) + (compact ? length : header);
                ref byte payload = ref Unsafe.Add(ref cursor, sizeof(int));
                cursor = ref NextStringCursor(ref cursor, width, remaining);
                Cursor = ref cursor;
                remaining -= (uint)width;
                ref string? slot = ref Unsafe.Add(ref first, (nint)(uint)i++);
                string? old = slot;
                nuint tail = (uint)length - 16;
                // For (limit - 16, limit] characters the final load overlaps only the preceding
                // block. The same bytes are written twice in the overlap, always inside the string.
                Vector128<ushort> a, b, c = default, d = default, e, f;
                if (compact)
                {
                    (a, b) = Vector128.Widen(Vector128.LoadUnsafe(ref payload));
                    if (limit > 32)
                        (c, d) = Vector128.Widen(Vector128.LoadUnsafe(ref payload, 16));
                    (e, f) = Vector128.Widen(Vector128.LoadUnsafe(ref payload, tail));
                }
                else
                {
                    ref ushort units = ref Unsafe.As<byte, ushort>(ref payload);
                    a = Vector128.LoadUnsafe(ref units);
                    b = Vector128.LoadUnsafe(ref units, 8);
                    if (limit > 32)
                    {
                        c = Vector128.LoadUnsafe(ref units, 16);
                        d = Vector128.LoadUnsafe(ref units, 24);
                    }
                    e = Vector128.LoadUnsafe(ref units, tail);
                    f = Vector128.LoadUnsafe(ref units, tail + 8);
                }
                bool match = false;
                if (old is not null && old.Length == length)
                {
                    ref ushort prev = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(old.AsSpan()));
                    var diff = (a ^ Vector128.LoadUnsafe(ref prev)) | (b ^ Vector128.LoadUnsafe(ref prev, 8));
                    if (limit > 32)
                        diff |= (c ^ Vector128.LoadUnsafe(ref prev, 16)) | (d ^ Vector128.LoadUnsafe(ref prev, 24));
                    match = (diff | (e ^ Vector128.LoadUnsafe(ref prev, tail)) |
                        (f ^ Vector128.LoadUnsafe(ref prev, tail + 8))) == Vector128<ushort>.Zero;
                }
                if (!match)
                {
                    string next = FastString.Allocate(length);
                    ref ushort dest = ref Unsafe.As<char, ushort>(ref Unsafe.AsRef(in next.GetPinnableReference()));
                    a.StoreUnsafe(ref dest);
                    b.StoreUnsafe(ref dest, 8);
                    if (limit > 32)
                    {
                        c.StoreUnsafe(ref dest, 16);
                        d.StoreUnsafe(ref dest, 24);
                    }
                    e.StoreUnsafe(ref dest, tail);
                    f.StoreUnsafe(ref dest, tail + 8);
                    slot = next;
                }
                if (i == slots.Length || remaining < sizeof(int))
                    break;
                header = Read<int>(ref cursor);
            } while (unchecked((uint)((header >> 1) - (limit - 15))) < 16);
            return i;
        }

        /// <summary>Consumes a run of checked strings containing at least 33 UTF-16 code units.</summary>
        /// <param name="slots">The destination slots in collection order.</param>
        /// <param name="header">The first checked length header.</param>
        /// <param name="remaining">Bytes from the current header to the end of the input.</param>
        /// <returns>The number of records published.</returns>
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        private int ReadLongPrefix(scoped Span<string?> slots, int header, uint remaining)
        {
            ref string? first = ref MemoryMarshal.GetReference(slots);
            ref byte cursor = ref Current;
            int i = 0;
            do
            {
                int length = header >> 1;
                bool compact = (header & 1) != 0;
                int width = unchecked(sizeof(int) + (compact ? length : header));
                ref byte payload = ref Unsafe.Add(ref cursor, sizeof(int));
                cursor = ref NextStringCursor(ref cursor, width, remaining);
                Cursor = ref cursor;
                remaining -= (uint)width;
                ref string? slot = ref Unsafe.Add(ref first, (nint)(uint)i++);
                string? old = slot;
                if (compact)
                {
                    if (old is null || old.Length != length || !StringSerializer.MatchesLongRunPayload(ref payload, old, true))
                        slot = StringSerializer.CreateLongRunString(ref payload, length, true);
                }
                else if (old is null || old.Length != length || !StringSerializer.MatchesLongRunPayload(ref payload, old, false))
                    slot = StringSerializer.CreateLongRunString(ref payload, length, false);
                if (i == slots.Length || remaining < sizeof(int))
                    break;
                header = Read<int>(ref cursor);
            } while (header >= 66);
            return i;
        }

        /// <summary>Decodes a run of 17 to 24 characters in either UTF-16 length encoding.</summary>
        /// <param name="slots">The candidate strings in collection order.</param>
        /// <param name="header">The first checked header, from 34 through 49.</param>
        /// <param name="remaining">The validated bytes from the current header to the end.</param>
        /// <returns>The number of complete records published to the destination.</returns>
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        private int ReadMediumPrefix(scoped Span<string?> slots, int header, uint remaining)
            => ReadMediumSlots(slots, header, remaining, empty: false);

        /// <summary>Fills empty medium slots with no live vectors across string allocation.</summary>
        /// <param name="slots">The destination, starting with an empty slot.</param>
        /// <param name="header">The first checked header, from 34 through 49.</param>
        /// <param name="remaining">The complete validated input window.</param>
        /// <returns>The number of complete records published to the destination.</returns>
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        private int ReadEmptyMediumPrefix(scoped Span<string?> slots, int header, uint remaining)
            => ReadMediumSlots(slots, header, remaining, empty: true);

        /// <summary>Specializes the allocation order for empty and occupied spans.</summary>
        /// <param name="slots">The candidate strings in collection order.</param>
        /// <param name="header">The first checked header, from 34 through 49.</param>
        /// <param name="remaining">The complete validated input window.</param>
        /// <param name="empty">Whether to stop at the first occupied slot and allocate before decoding.</param>
        /// <returns>The number of complete records published to the destination.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ReadMediumSlots(scoped Span<string?> slots, int header, uint remaining, bool empty)
        {
            int index = 0;
            do
            {
                bool compact = (header & 1) != 0;
                // Even headers already count bytes. Compact headers encode twice the byte count plus one.
                int bytes = header >> (header & 1);
                int width = sizeof(int) + bytes;
                ref byte payload = ref Unsafe.Add(ref Current, sizeof(int));
                AdvanceInStringWindow(width, remaining);
                remaining -= (uint)width;
                ref string? slot = ref slots[index++];
                string? current = empty ? null : slot;
                int length = header >> 1;
                nuint tail = (uint)(length - 8);
                string? result = empty ? FastString.Allocate(length) : null;
                Vector128<ushort> first, middle, last;
                if (compact)
                {
                    (first, middle) = Vector128.Widen(Vector128.LoadUnsafe(ref payload));
                    last = System.Runtime.Intrinsics.Arm.AdvSimd.ZeroExtendWideningLower(Vector64.LoadUnsafe(ref payload, tail));
                }
                else
                {
                    first = Vector128.LoadUnsafe(ref payload).AsUInt16();
                    middle = Vector128.LoadUnsafe(ref payload, 16).AsUInt16();
                    last = Vector128.LoadUnsafe(ref payload, tail * 2).AsUInt16();
                }
                // Empty slots allocate before any vector load. Occupied slots reuse the decoded blocks on a miss.
                bool match = false;
                if (!empty && current is not null && current.Length == length)
                {
                    ref ushort previous = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(current.AsSpan()));
                    match = ((first ^ Vector128.LoadUnsafe(ref previous)) | (middle ^ Vector128.LoadUnsafe(ref previous, 8)) |
                        (last ^ Vector128.LoadUnsafe(ref previous, tail))) == Vector128<ushort>.Zero;
                }
                if (!match)
                {
                    if (!empty)
                        result = FastString.Allocate(length);
                    ref ushort destination = ref Unsafe.As<char, ushort>(ref Unsafe.AsRef(in result!.GetPinnableReference()));
                    first.StoreUnsafe(ref destination);
                    middle.StoreUnsafe(ref destination, 8);
                    last.StoreUnsafe(ref destination, tail);
                    slot = result;
                }
                if (index == slots.Length || remaining < sizeof(int) || (empty && slots[index] is not null))
                    break;
                header = Read<int>(ref Current);
            } while ((uint)(header - 34) <= 15);
            return index;
        }

        /// <summary>Tests for a compact length header carrying four to sixteen Latin-1 bytes.</summary>
        /// <param name="header">The complete length header.</param>
        /// <returns>Whether the short decoder can consume the payload.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsShortLatin1Header(int header) =>
            (header & 1) != 0 && (uint)((header >> 1) - 4) <= 12;

        /// <summary>Checks two equal-length compact records of four to seven bytes in one vector.</summary>
        /// <param name="cursor">The start of the two complete checked records including their headers.</param>
        /// <param name="a">The first equal-length candidate.</param>
        /// <param name="b">The second equal-length candidate.</param>
        /// <param name="back">The distance between the first and last four payload bytes.</param>
        /// <returns>Whether both complete strings match.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool MatchSmallLatin1Pair(ref byte cursor, string a, string b, uint back)
        {
            // The last eight bytes of each record include one to four header bytes. The
            // shuffle selects the first and last four payload bytes of each record only.
            var tails = Vector128.Create(Vector64.LoadUnsafe(ref cursor, back), Vector64.LoadUnsafe(ref cursor, 8 + 2 * back));
            var indices = Vector128.Create((byte)4, 5, 6, 7, 4, 5, 6, 7, 12, 13, 14, 15, 12, 13, 14, 15) -
                Vector128.Create(0x01010101UL * back).AsByte();
            var input = Internal.Simd128.Shuffle(tails, indices);
            ref ushort left = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(a.AsSpan()));
            ref ushort right = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(b.AsSpan()));
            var first = Vector128.Create(Vector64.LoadUnsafe(ref left), Vector64.LoadUnsafe(ref left, back));
            var second = Vector128.Create(Vector64.LoadUnsafe(ref right), Vector64.LoadUnsafe(ref right, back));
            var high = (first | second) & Vector128.Create((ushort)0xff00);
            return ((StringSerializer.NarrowValidatedLatin1(first, second) ^ input) | high.AsByte()) == Vector128<byte>.Zero;
        }

        /// <summary>Checks the unchanged prefix locally before publishing its complete byte count once.</summary>
        /// <param name="slots">Candidate strings in collection order.</param>
        /// <param name="header">The first checked compact header.</param>
        /// <param name="remaining">The complete validated input window.</param>
        /// <param name="consumed">The width of all matched records.</param>
        /// <returns>The number of unchanged strings.</returns>
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        private int MatchShortLatin1Prefix(scoped Span<string?> slots, int header, uint remaining, out uint consumed)
        {
            uint initial = remaining;
            ref byte cursor = ref Current;
            ref string? first = ref MemoryMarshal.GetReference(slots);
            int count = 0;
            // Read adjacent equal-width records under a single bound. Check each header before
            // using the common stride, then resume at the first width change or unmatched slot.
            do
            {
                int length = header >> 1;
                uint stride = (uint)(sizeof(int) + length);
                uint pairBytes = 2 * stride;
                while (count <= slots.Length - 2 && remaining >= pairBytes &&
                       Read<int>(ref cursor) == header && Read<int>(ref Unsafe.Add(ref cursor, (nint)stride)) == header)
                {
                    string? a = Unsafe.Add(ref first, (nint)(uint)count);
                    string? b = Unsafe.Add(ref first, (nint)(uint)(count + 1));
                    if (a is null || b is null || a.Length != length || b.Length != length)
                        break;
                    ref byte bytes = ref Unsafe.Add(ref cursor, sizeof(int));
                    if (length < 8 && Internal.Simd128.CanShuffle && BitConverter.IsLittleEndian)
                    {
                        if (!MatchSmallLatin1Pair(ref cursor, a, b, (uint)(length - 4)))
                            break;
                    }
                    else if (!(StringSerializer.MatchesShortLatin1(ref bytes, a, length) &
                               StringSerializer.MatchesShortLatin1(ref Unsafe.Add(ref bytes, (nint)stride), b, length)))
                        break;
                    cursor = ref Unsafe.Add(ref cursor, (nint)pairBytes);
                    remaining -= pairBytes;
                    count += 2;
                }
                if (count == slots.Length || remaining < sizeof(int))
                    break;
                int next = Read<int>(ref cursor);
                if (next == header)
                {
                    string? text = Unsafe.Add(ref first, (nint)(uint)count);
                    if (text is null || text.Length != length || stride > remaining ||
                        !StringSerializer.MatchesShortLatin1(ref Unsafe.Add(ref cursor, sizeof(int)), text, length))
                        break;
                    count++;
                    cursor = ref Unsafe.Add(ref cursor, (nint)stride);
                    remaining -= stride;
                    if (count == slots.Length || remaining < sizeof(int))
                        break;
                    next = Read<int>(ref cursor);
                }
                header = next;
            } while (IsShortLatin1Header(header));
            consumed = initial - remaining;
            AdvanceInStringWindow((int)consumed, initial);
            return count;
        }

        /// <summary>Reads consecutive short Latin-1 length records with one captured input window.</summary>
        /// <param name="slots">The destination slots, including any candidates for reuse.</param>
        /// <param name="header">The first short Latin-1 header, already read at the cursor.</param>
        /// <param name="remaining">The validated number of bytes from the current position.</param>
        /// <returns>The number of complete string records read.</returns>
        [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
        private int ReadShortLatin1Prefix(scoped Span<string?> slots, int header, uint remaining)
        {
            int i = 0;
            ref string? first = ref MemoryMarshal.GetReference(slots);
            if (slots.Length >= 4 && first is not null)
            {
                i = MatchShortLatin1Prefix(slots, header, remaining, out uint consumed);
                remaining -= consumed;
                if (i == slots.Length || remaining < sizeof(int))
                    return i;
                header = Read<int>(ref Current);
                if (!IsShortLatin1Header(header))
                    return i;
            }
            do
            {
                int length = header >> 1;
                ref byte payload = ref Unsafe.Add(ref Current, sizeof(int));
                int recordBytes = sizeof(int) + length;
                AdvanceInStringWindow(recordBytes, remaining);
                remaining -= (uint)recordBytes;
                ref string? slot = ref Unsafe.Add(ref first, (nint)(uint)i++);
                string? current = slot;
                // A fresh slot needs no comparison or live reference across the allocation.
                if (current is null)
                    slot = StringSerializer.ReadShortLatin1Payload(ref payload, length, null);
                else
                {
                    string decoded = StringSerializer.ReadShortLatin1Payload(ref payload, length, current);
                    if (!ReferenceEquals(current, decoded))
                        slot = decoded;
                }
                if (i == slots.Length || remaining < sizeof(int))
                    break;
                header = Read<int>(ref Current);
            } while (IsShortLatin1Header(header));
            return i;
        }
#endif

        /// <summary>Gets the same relative readable width directly from the cached window end.</summary>
        private int RemainingWindowBytes
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get =>
#if NET8_0_OR_GREATER
                (int)Unsafe.ByteOffset(ref Cursor, ref _boundary.End);
#else
                (int)Unsafe.ByteOffset(ref Current, ref MemoryMarshal.GetReference(_end));
#endif
        }

        /// <summary>Reads a complete compiled-profile record without exposing an integer cursor.</summary>
        /// <typeparam name = "TOptions">The stateless binary profile.</typeparam>
        /// <param name = "current">The immutable string available for reuse.</param>
        /// <returns>The parsed string, retaining equal storage.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining | LuminPackJit.Optimized)]
        public string? Read<TOptions>(string? current)
            where TOptions : struct, ILuminPackOptions => default(TOptions).Read(ref this, current);

        /// <summary>Reads one Utf16Length string record with the existing reuse and validation boundaries.</summary>
        /// <param name="current">The immutable string available for reuse.</param>
        /// <returns>The decoded string, retaining an equal existing instance.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal string? ReadUtf16LengthString(string? current) => ReadUtf16LengthString(current, mixedWidths: false);

        /// <summary>Reads one length record, optionally using the bounded mixed-width kernels.</summary>
        /// <param name="current">The previous string to retain on an exact match.</param>
        /// <param name="mixedWidths">True only for a little-endian ARM64 run with varying string lengths.</param>
        /// <returns>The checked value or the equal existing string.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private string? ReadUtf16LengthString(string? current, bool mixedWidths)
        {
#if NET8_0_OR_GREATER
            mixedWidths = mixedWidths && System.Runtime.Intrinsics.Arm.AdvSimd.Arm64.IsSupported && BitConverter.IsLittleEndian;
            // Check both ends before the first load. Keep the measured window through the payload check.
            nint available = Unsafe.ByteOffset(ref Cursor, ref _boundary.End);
            if (available < sizeof(int) || available > _buffer.Length)
                LuminPackExceptionHelper.ThrowSpanOutOfRange(sizeof(int));
            int header = LuminPackReader.Read<int>(ref Current);
            if (header > 1)
            {
                ref byte text = ref Unsafe.Add(ref Current, sizeof(int));
                if ((header & 1) != 0)
                {
                    int length = header >> 1;
                    AdvanceInStringWindow(sizeof(int) + length, (uint)available);
                    if (mixedWidths && length > 32)
                        return current is not null && current.Length == length && StringSerializer.MatchesLongRunPayload(ref text, current, true)
                            ? current : StringSerializer.CreateLongRunString(ref text, length, true);
                    if (mixedWidths && length is 2 or 3)
                        return StringSerializer.ReadTinyLatin1(ref text, length, current);
                    return StringSerializer.ReadLatin1Payload(ref text, length, current);
                }

                AdvanceInStringWindow(unchecked(sizeof(int) + header), (uint)available);
                if (mixedWidths && header > 64)
                    return current is not null && current.Length == (header >> 1) && StringSerializer.MatchesLongRunPayload(ref text, current, false)
                        ? current : StringSerializer.CreateLongRunString(ref text, header >> 1, false);
                return StringSerializer.ReadUtf16Payload(ref text, header, current);
            }
            if (header < LuminPackCode.NullCollection)
                LuminPackExceptionHelper.ThrowInvalidStringLength(header);
            AdvanceValidated(sizeof(int));
            return header == LuminPackCode.NullCollection ? null : string.Empty;
#else
            string? value = StringSerializer.ReadUtf16Record(ref Current, RemainingWindowBytes, current, out int bytes);
            Advance(bytes);
            return value;
#endif
        }

#if NET8_0_OR_GREATER
        /// <summary>Compares or decodes an exact, nonempty UTF-8 payload before publishing the record.</summary>
        /// <param name="payload">The first of the checked payload bytes.</param>
        /// <param name="bytes">The positive byte count.</param>
        /// <param name="characters">The recorded character count.</param>
        /// <param name="current">A previous string to retain on an exact match.</param>
        /// <returns>The validated value.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static string ReadUtf8Payload(ref byte payload, int bytes, int characters, string? current)
        {
            if (current is not null && (characters <= 0 || characters == current.Length))
            {
                bool matches = bytes == current.Length
                    ? bytes <= 16 ? StringSerializer.MatchesAsciiRecord(ref payload, current) :
                        Ascii.Equals(MemoryMarshal.CreateReadOnlySpan(ref payload, bytes), current.AsSpan())
                    : StringSerializer.MatchesUtf8Record(MemoryMarshal.CreateReadOnlySpan(ref payload, bytes), current);
                if (matches)
                    return current;
            }
            if (Vector128.IsHardwareAccelerated && bytes == characters && (uint)(bytes - 4) <= 12 &&
                StringSerializer.ReadShortAsciiString(ref payload, bytes) is { } ascii)
                return ascii;
            return StringSerializer.DeserializeUtf8(ref payload, bytes, characters);
        }
#endif

        /// <summary>Reads one Utf8Length string record with the existing reuse and validation boundaries.</summary>
        /// <param name="current">The immutable string available for reuse.</param>
        /// <returns>The decoded string, retaining an equal existing instance.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal string? ReadUtf8LengthString(string? current)
        {
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian)
            {
                nint available = Unsafe.ByteOffset(ref Cursor, ref _boundary.End);
                if (available >= sizeof(long) && available <= _buffer.Length)
                {
                    long header = LuminPackReader.Read<long>(ref Current);
                    int bytes = (int)header;
                    int characters = (int)(header >> 32);
                    if (bytes > 0 && bytes <= available - sizeof(long))
                    {
                        ref byte payload = ref Unsafe.Add(ref Current, sizeof(long));
                        string text = ReadUtf8Payload(ref payload, bytes, characters, current);
                        AdvanceValidated(sizeof(long) + bytes);
                        return text;
                    }
                }
            }
#endif
            return ReadUtf8LengthOutsideWindow(current);
        }

        /// <summary>Retains the original marker, short-window and portable read behavior.</summary>
        /// <param name="current">The existing string, if any.</param>
        /// <returns>The original record value.</returns>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.NoInlining)]
#else
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        private string? ReadUtf8LengthOutsideWindow(string? current)
        {
            int start = Position;
            int index = start;
            string? result = ReadStringAndAdvance<byte, LengthStringFraming>(_buffer, ref index, current);
            Advance(index - start);
            return result;
        }

        /// <summary>Reads one Utf8Token string record with the existing reuse and validation boundaries.</summary>
        /// <param name="current">The immutable string available for reuse.</param>
        /// <returns>The decoded string, retaining an equal existing instance.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal string? ReadUtf8TokenString(string? current)
        {
            int index = Position;
            ReadStringLength<byte, TokenStringFraming>(_buffer, ref index, out int length);
            string? result;
            if (length == 0)
                result = string.Empty;
            else if (current is not null && StringSerializer.MatchesUtf8Record(_buffer.Slice(index, length), current))
                result = current;
            else
                result = ReadUtf8StringWithToken(_buffer, index, length);
            Advance(length + 1);
            return result;
        }

        /// <summary>Reads one Utf16Token string record with the existing reuse and validation boundaries.</summary>
        /// <param name="current">The immutable string available for reuse.</param>
        /// <returns>The decoded string, retaining an equal existing instance.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal string? ReadUtf16TokenString(string? current)
        {
            int index = Position;
            ReadStringLength<char, TokenStringFraming>(_buffer, ref index, out int length);
            string? result;
            if (length == 0)
                result = string.Empty;
            else if (current is not null && MatchesUtf16Token(_buffer.Slice(index, length), current))
                result = current;
            else
                result = ReadUtf16StringWithToken(_buffer, index, length);
            Advance(length + sizeof(char));
            return result;
        }

        /// <summary>Reads one Utf8VarInt string record with the existing reuse and validation boundaries.</summary>
        /// <param name="current">The immutable string available for reuse.</param>
        /// <returns>The decoded string, retaining an equal existing instance.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal string? ReadUtf8VarIntString(string? current)
        {
            return ReadVarIntString<byte>(current);
        }

        /// <summary>Reads one Utf16VarInt string record with the existing reuse and validation boundaries.</summary>
        /// <param name="current">The immutable string available for reuse.</param>
        /// <returns>The decoded string, retaining an equal existing instance.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal string? ReadUtf16VarIntString(string? current)
        {
            return ReadVarIntString<char>(current);
        }

#if NET8_0_OR_GREATER
        /// <summary>Consumes a length record after checking its full width against the captured input window.</summary>
        /// <param name="byteCount">The complete record width, with a negative value indicating overflow.</param>
        /// <param name="available">The previously measured readable window, at most <see cref="int.MaxValue"/>.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void AdvanceInStringWindow(int byteCount, uint available)
        {
            Cursor = ref NextStringCursor(ref Cursor, byteCount, available);
        }
#endif

        /// <summary>Validates a variable-length record before decoding and publishing its successful cursor.</summary>
        /// <typeparam name="TUnit">The codec’s byte or UTF-16 code unit.</typeparam>
        /// <param name="current">The immutable candidate available for reuse.</param>
        /// <returns>The decoded or reused string, including null.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private string? ReadVarIntString<TUnit>(string? current) where TUnit : unmanaged
        {
            string? result = ReadVarIntRecord<TUnit>(_buffer.Slice(Position), current, out int consumed);
            Advance(consumed);
            return result;
        }

        /// <summary>Reads a canonical bounded header without publishing a partial cursor on failure.</summary>
        /// <param name="source">The complete available input.</param>
        /// <param name="offset">The header position, advanced only after a complete valid header.</param>
        /// <returns>The original length header, or minus one for null.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ReadVarIntHeader(ReadOnlySpan<byte> source, ref int offset)
        {
            int position = offset;
            if ((uint)position >= (uint)source.Length)
                LuminPackExceptionHelper.ThrowInSufficientBuffer(1);
            uint first = source[position++];
            if (first < 128)
            {
                offset = position;
                return unchecked((int)(first - 1));
            }
            if ((uint)position >= (uint)source.Length)
                LuminPackExceptionHelper.ThrowInSufficientBuffer(1);
            uint second = source[position++];
            uint value = (first & 127) | ((second & 127) << 7);
            if (second < 128)
            {
                if (second == 0)
                    LuminPackExceptionHelper.ThrowInvalidStringLength(-2);
                offset = position;
                return unchecked((int)(value - 1));
            }
            return ReadVarIntHeaderTail(source, position, value, ref offset);
        }

        /// <summary>Decodes the checked remainder of a canonical multi-byte string header.</summary>
        /// <param name="source">The complete input window.</param>
        /// <param name="position">The position after two continuation bytes.</param>
        /// <param name="value">The low fourteen payload bits.</param>
        /// <param name="offset">Published only after the complete valid header.</param>
        /// <returns>The original length header.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadVarIntHeaderTail(ReadOnlySpan<byte> source, int position, uint value, ref int offset)
        {
            for (int shift = 14; shift <= 28; shift += 7)
            {
                if ((uint)position >= (uint)source.Length)
                    LuminPackExceptionHelper.ThrowInSufficientBuffer(1);
                uint next = source[position++];
                if (shift == 28 && next > 8)
                    LuminPackExceptionHelper.ThrowInvalidStringLength(-2);
                value |= (next & 127) << shift;
                if (next < 128)
                {
                    if (shift != 0 && next == 0 || value > 0x80000000u)
                        LuminPackExceptionHelper.ThrowInvalidStringLength(-2);
                    offset = position;
                    return unchecked((int)(value - 1));
                }
            }
            LuminPackExceptionHelper.ThrowInvalidStringLength(-2);
            return 0;
        }

        /// <summary>Validates both variable headers and the complete payload before allocation.</summary>
        /// <typeparam name="TUnit">The codec’s byte or UTF-16 code unit.</typeparam>
        /// <param name="source">The complete available record window.</param>
        /// <param name="prefix">Receives the complete framing width.</param>
        /// <param name="bytes">Receives the payload byte count, or minus one for null.</param>
        /// <param name="characters">Receives the decoded character count.</param>
        /// <param name="latin1">Receives whether the payload is compact Latin-1.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void ReadVarIntRecordHeader<TUnit>(ReadOnlySpan<byte> source, out int prefix, out int bytes, out int characters, out bool latin1) where TUnit : unmanaged
        {
            bool utf8 = typeof(TUnit) == typeof(byte);
            prefix = 0;
            int header;
            if (utf8 && source.Length >= 2 && (source[0] | source[1]) < 128)
            {
                // Short UTF-8 records carry both lengths in the first two bytes.
                header = source[0] - 1;
                characters = source[1] - 1;
                prefix = 2;
            }
            else if (utf8)
            {
                header = ReadUtf8VarIntHeaders(source, out prefix, out characters);
            }
            else
            {
                header = ReadVarIntHeader(source, ref prefix);
                characters = header >> 1;
            }
            latin1 = !utf8 && header >= 0 && (header & 1) != 0;
            bytes = header == -1 ? -1 : utf8 ? header : StringSerializer.Utf16RecordPayload(header);
            if (utf8 && (header == -1 ? characters != -1 : characters < 0 || characters > bytes || bytes != 0 && characters == 0))
                LuminPackExceptionHelper.ThrowInvalidStringLength(characters);
            if (bytes >= 0 && (uint)bytes > (uint)(source.Length - prefix))
                LuminPackExceptionHelper.ThrowInSufficientBuffer(bytes);
        }

        /// <summary>Decodes the UTF-8 length pair when either header needs the general canonical decoder.</summary>
        /// <param name="source">The available record window.</param>
        /// <param name="prefix">The total width of the two validated headers.</param>
        /// <param name="characters">The decoded character count, or minus one for null.</param>
        /// <returns>The decoded payload byte count, or minus one for null.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadUtf8VarIntHeaders(ReadOnlySpan<byte> source, out int prefix, out int characters)
        {
            prefix = 0;
            int bytes = ReadVarIntHeader(source, ref prefix);
            characters = ReadVarIntHeader(source, ref prefix);
            return bytes;
        }

        /// <summary>Decodes a validated opt-in record while preserving equal immutable string storage.</summary>
        /// <typeparam name="TUnit">The codec’s byte or UTF-16 code unit.</typeparam>
        /// <param name="source">The complete available input.</param>
        /// <param name="current">The immutable candidate available for reuse.</param>
        /// <param name="consumed">Receives the complete validated record width.</param>
        /// <returns>The decoded or reused string, including null.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static string? ReadVarIntRecord<TUnit>(ReadOnlySpan<byte> source, string? current, out int consumed) where TUnit : unmanaged
        {
            ReadVarIntRecordHeader<TUnit>(source, out int prefix, out int bytes, out int characters, out bool latin1);
            consumed = prefix + Math.Max(bytes, 0);
            if (bytes < 0)
                return null;
            var payload = source.Slice(prefix, bytes);
            if (typeof(TUnit) == typeof(byte) && current is not null && current.Length == characters && StringSerializer.MatchesUtf8Record(payload, current))
                return current;
            if (bytes == 0)
                return string.Empty;
            ref byte text = ref MemoryMarshal.GetReference(payload);
            if (typeof(TUnit) == typeof(byte))
                return StringSerializer.DeserializeUtf8(ref text, bytes, characters);
            return latin1 ? StringSerializer.ReadLatin1Payload(ref text, bytes, current) : StringSerializer.ReadUtf16Payload(ref text, bytes, current);
        }
    }
}
