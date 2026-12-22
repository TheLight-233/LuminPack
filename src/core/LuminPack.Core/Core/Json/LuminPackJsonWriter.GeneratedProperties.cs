using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Option;

namespace LuminPack.Core
{
    public ref partial struct LuminPackJsonWriter
    {
#if NET8_0_OR_GREATER
        /// <summary>Checks the complete UTF-8 output bound for a generated group without growing or publishing it.</summary>
        /// <typeparam name="TOptions">The compiled document profile.</typeparam>
        /// <param name="capacity">Combined head widths and maximum signed integer widths in bytes.</param>
        /// <param name="destination">The current output window, valid until the next operation on this writer.</param>
        /// <returns>True when all group stores can be made without a segment change.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetGeneratedInt32Window<TOptions>(int capacity, out Span<byte> destination)
            where TOptions : struct, ILuminPackOptions
        {
            destination = default;
            if (Unsafe.SizeOf<IntPtr>() != 8 || !BitConverter.IsLittleEndian ||
                !(HasConstantGeneratedPropertyEncoding<TOptions>() || LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()) ||
                default(TOptions).JsonByteCount(1) != 1)
                return false;
            Span<byte> buffer = Buffer;
            nuint position = (nuint)Unsafe.ByteOffset(ref MemoryMarshal.GetReference(buffer), ref Current);
            if (capacity < 11 || capacity > buffer.Length || position > (uint)(buffer.Length - capacity))
                return false;
            destination = MemoryMarshal.CreateSpan(ref Current, capacity);
            return true;
        }

        /// <summary>Writes a complete UTF-8 property head and an Int32 into the remaining group window.</summary>
        /// <param name="dest">The remaining output window, disjoint from the static head and including eleven bytes for the integer.</param>
        /// <param name="head">The static property fragment, including its separator and colon.</param>
        /// <param name="value">The field value.</param>
        /// <returns>The number of bytes to publish or skip for the next field.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int WriteGeneratedInt32(Span<byte> dest, ReadOnlySpan<byte> head, int value)
        {
            if (!BitConverter.IsLittleEndian || dest.Length - head.Length < 11)
                LuminPackExceptionHelper.ThrowSpanOutOfRange(dest.Length);
            ref byte dst = ref MemoryMarshal.GetReference(dest);
            LuminPackMarshal.CopyBlockUnaligned(ref dst, ref MemoryMarshal.GetReference(head), (uint)head.Length);
            var digits = MemoryMarshal.CreateSpan(ref Unsafe.Add(ref dst, (nint)(uint)head.Length), 11);
            return head.Length + LuminPackJsonNumberFormatter.WriteGeneratedInt32(digits, value);
        }
#endif

        /// <summary>Attempts a generated property-name write with the default JSON profile.</summary>
        /// <param name="utf8">The complete UTF-8 property head, starting with a comma.</param>
        /// <param name="utf16">The complete UTF-16 property head, starting with a comma.</param>
        /// <returns>Whether the property head fit and was written.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryWriteGeneratedPropertyName(ReadOnlySpan<byte> utf8, ReadOnlySpan<char> utf16) =>
            TryWriteGeneratedPropertyName<LuminPackDefaultOptions>(utf8, utf16);

        /// <summary>Copies a generated comma, quoted name and colon into the current window.</summary>
        /// <typeparam name="TOptions">The closed document profile.</typeparam>
        /// <param name="utf8">The complete UTF-8 property head, starting with a comma.</param>
        /// <param name="utf16">The complete UTF-16 property head, starting with a comma.</param>
        /// <returns>Whether the property head fit and was written.</returns>
        /// <remarks>Generated callers supply a correctly encoded static literal. A false result leaves the writer unchanged.</remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryWriteGeneratedPropertyName<TOptions>(ReadOnlySpan<byte> utf8, ReadOnlySpan<char> utf16)
            where TOptions : struct, ILuminPackOptions
        {
            if (Unsafe.SizeOf<IntPtr>() != 8 || !HasConstantGeneratedPropertyEncoding<TOptions>())
                return false;

            bool useUtf8 = default(TOptions).JsonByteCount(1) == 1;
            ReadOnlySpan<byte> head = useUtf8 ? utf8 : MemoryMarshal.AsBytes(utf16);
            int skip = IsFirstElement ? (useUtf8 ? 1 : 2) : 0;
            int count = head.Length - skip;
            if (count <= 0 || !HasEnumerationCapacity(count))
                return false;

            ref byte destination = ref Current;
            if ((long)Unsafe.ByteOffset(ref MemoryMarshal.GetReference(Buffer), ref destination) < 0)
                return false;
            ref byte source = ref Unsafe.Add(ref MemoryMarshal.GetReference(head), (nint)(uint)skip);
            LuminPackMarshal.CopyBlockUnaligned(ref destination, ref source, (uint)count);
            Advance(count);
            IsFirstElement = true;
            return true;
        }

        /// <summary>Recognizes profiles whose encoding getters have no user callbacks.</summary>
        /// <typeparam name="TOptions">The closed document profile.</typeparam>
        /// <returns>Whether the encoding is fixed through the property head.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool HasConstantGeneratedPropertyEncoding<TOptions>() where TOptions : struct, ILuminPackOptions =>
            LuminPackMarshal.ConstantStringProfile<TOptions>() ||
            typeof(TOptions) == typeof(LuminPackOptions<LuminPackUtf8LengthOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>) ||
            typeof(TOptions) == typeof(LuminPackOptions<LuminPackUtf16LengthOptions, LuminPackGeneralFormat, LuminPackDefaultDepth, LuminPackStrictJson>);
    }
}
