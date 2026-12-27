using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
#if NET8_0_OR_GREATER
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif
using System.Buffers.Text;
namespace LuminPack.Utility;

public static partial class LuminCompressor
{
    private static partial class Lum3
    {

        private const int MaxFields = 32;
        private const int TemplateMinimum = 768;

        private struct Token
        {
            internal int Start;
            internal int End;
            internal bool Flag;
        }

        private struct Field
        {
            internal int Text;
            internal int Length;
            internal bool Flag;
        }

        /// <summary>Tests for an ASCII decimal digit.</summary>
        /// <param name="value">The value to encode or inspect.</param>
        /// <returns>True for a decimal digit.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsDigit(byte value) => (uint)(value - 48) < 10;

        /// <summary>Recognizes a lowercase boolean literal at a bounded position.</summary>
        /// <param name="src">The first input byte. The caller guarantees five available bytes at p.</param>
        /// <param name="p">The current byte position.</param>
        /// <returns>Four for true, five for false, or zero for neither.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int FlagLength(ref byte src, int p)
        {
            uint tag = U32(ref src, p);
            return tag == 0x65757274 ? 4 : tag == 0x736c6166 && At(ref src, p + 4) == 101 ? 5 : 0;
        }

        /// <summary>Screens the sample for variable ASCII fields.</summary>
        /// <param name="input">The input for this operation.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <returns>The encoded byte count, or zero to select a fallback.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int TryTemplate(ReadOnlySpan<byte> input, int n, Span<byte> output)
        {
            ref byte src = ref MemoryMarshal.GetReference(input);
            if (n < TemplateMinimum || (U64(ref src, 0) & 0x8080808080808080UL) != 0)
                return 0;
#if NET8_0_OR_GREATER
            if (Unsafe.SizeOf<IntPtr>() == 8 && Vector128.IsHardwareAccelerated)
            {
                var lo = Vector128.Create((byte)48);
                var hi = Vector128.Create((byte)9);
                var any = Vector128<byte>.Zero;
                for (int i = 0; i < 128; i += 16)
                    any |= Vector128.LessThanOrEqual(Unsafe.ReadUnaligned<Vector128<byte>>(ref At(ref src, i)) - lo, hi);
                if (BitOperations.PopCount(any.ExtractMostSignificantBits()) < 3)
                    return 0;
            }
            else
#endif
            {
                int digits = 0;
                for (int i = 0; i < 128; i++)
                    if (IsDigit(At(ref src, i)))
                        digits++;
                if (digits < 3)
                    return 0;
            }
            return FindTemplate(input, n, output);
        }

        /// <summary>Identifies repeating fields and their literal separators.</summary>
        /// <param name="input">The input for this operation.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <returns>The encoded byte count, or zero to select a fallback.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int FindTemplate(ReadOnlySpan<byte> input, int n, Span<byte> output)
        {
            ref byte src = ref MemoryMarshal.GetReference(input);
            // Three rows plus the next delimiter bound every token comparison.
            const int sampleLimit = 3 * MaxFields + 1;
            Span<Token> sample = stackalloc Token[sampleLimit];
            ref Token tokens = ref MemoryMarshal.GetReference(sample);
            int count = 0;
            int limit = Math.Min(n - 16, 2048);
            for (int i = 0; i < limit && count < sampleLimit;)
            {
                int at = i;
                // The 16-byte sample guard covers a flag and a decimal probe of at most ten bytes.
                byte value = At(ref src, i);
                bool flag = !IsDigit(value);
                if (flag)
                {
                    int length = value == 't' || value == 'f' ? FlagLength(ref src, i) : 0;
                    if (length == 0)
                    {
                        i++;
                        continue;
                    }
                    i += length;
                }
                else
                {
                    while (IsDigit(At(ref src, i)))
                    {
                        i++;
                        if (i - at > 9)
                            return 0;
                    }
                }
                At(ref tokens, count++) = new Token { Start = at, End = i, Flag = flag };
            }
            for (int width = 1; 3 * width < count; width++)
            {
                int j = 0;
                for (; j < 2 * width; j++)
                {
                    int next = j + width;
                    ref Token current = ref At(ref tokens, j);
                    ref Token following = ref At(ref tokens, next);
                    int chars = At(ref tokens, j + 1).Start - current.End;
                    if (current.Flag != following.Flag || At(ref tokens, next + 1).Start - following.End != chars)
                        break;
                    if (!input.Slice(current.End, chars).SequenceEqual(input.Slice(following.End, chars)))
                        break;
                }
                if (j != 2 * width)
                    continue;
                Span<int> indices = stackalloc int[MaxFields + 1];
                ref int variables = ref MemoryMarshal.GetReference(indices);
                int columns = 0;
                int rows = Math.Min(count / width, 8);
                for (j = 0; j < width; j++)
                {
                    ref Token token = ref At(ref tokens, j);
                    int bytes = token.End - token.Start;
                    var first = input.Slice(token.Start, bytes);
                    for (int r = 1; r < rows; r++)
                    {
                        ref Token other = ref At(ref tokens, j + r * width);
                        if (other.End - other.Start != bytes || !first.SequenceEqual(input.Slice(other.Start, bytes)))
                        {
                            At(ref variables, columns++) = j;
                            break;
                        }
                    }
                }
                if (columns == 0)
                    return 0;
                int firstColumn = variables;
                At(ref variables, columns) = firstColumn + width;
                int prefix = At(ref tokens, firstColumn).Start;
                int worst = 0;
                Span<Field> descriptors = stackalloc Field[MaxFields];
                ref Field fields = ref MemoryMarshal.GetReference(descriptors);
                for (j = 0; j < columns; j++)
                {
                    ref Token token = ref At(ref tokens, At(ref variables, j));
                    int chars = At(ref tokens, At(ref variables, j + 1)).Start - token.End;
                    int p = token.End;
                    At(ref fields, j) = new Field
                    {
                        Text = p,
                        Length = chars,
                        Flag = token.Flag,
                    };
                    worst += chars + (token.Flag ? 5 : 9);
                }
                return WriteTemplate(input, n, output, ref fields, columns, prefix, worst);
            }
            return 0;
        }

        /// <summary>Verifies and emits rows followed by an exact unencoded suffix.</summary>
        /// <param name="input">The input for this operation.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <param name="fields">The text and type of each field.</param>
        /// <param name="columns">The number of variable fields per row.</param>
        /// <param name="prefix">The number of leading literal bytes.</param>
        /// <param name="worst">The maximum decoded row width.</param>
        /// <returns>The encoded byte count, or zero to select a fallback.</returns>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static int WriteTemplate(ReadOnlySpan<byte> input, int n, Span<byte> output, ref Field fields, int columns, int prefix, int worst)
        {
            if ((long)prefix + worst + columns * 2 + 7 >= n)
                return 0;
            ref byte src = ref MemoryMarshal.GetReference(input);
            ref byte target = ref MemoryMarshal.GetReference(output);
            target = (byte)columns;
            BinaryPrimitives.WriteUInt16LittleEndian(output.Slice(1), (ushort)prefix);
            int dst = 7;
            input.Slice(0, prefix).CopyTo(output.Slice(dst));
            dst += prefix;
            for (int i = 0; i < columns; i++)
            {
                ref Field f = ref At(ref fields, i);
                BinaryPrimitives.WriteUInt16LittleEndian(output.Slice(dst), (ushort)(f.Length | (f.Flag ? 32768 : 0)));
                input.Slice(f.Text, f.Length).CopyTo(output.Slice(dst + 2));
                dst += 2 + f.Length;
            }
            int p = prefix;
            int end = n;
            int rows = 0;
            int slack = Math.Max(columns * 5, 16);
            // One row has room for all separators, up to nine digits per number
            // and a lookahead byte. A field can emit at most five coded bytes.
            while (end - p >= worst + slack)
            {
                if (n - dst < columns * 5)
                    return 0;
                for (int j = 0; j < columns; j++)
                {
                    ref Field f = ref At(ref fields, j);
                    if (!f.Flag)
                    {
                        if (!IsDigit(At(ref src, p)) || At(ref src, p) == 48 && IsDigit(At(ref src, p + 1)))
                            return 0;
                        uint value = 0;
                        int start = p;
                        do
                        {
                            if (p - start >= 9)
                                return 0;
                            value = value * 10 + At(ref src, p++) - 48u;
                        } while (IsDigit(At(ref src, p)));
                        if (value < 240)
                            At(ref target, dst++) = (byte)value;
                        else if (value < 4080)
                        {
                            value -= 240;
                            At(ref target, dst++) = (byte)(240 + (value >> 8));
                            At(ref target, dst++) = (byte)value;
                        }
                        else
                        {
                            At(ref target, dst++) = 255;
                            W32(ref target, dst, value);
                            dst += 4;
                        }
                    }
                    else
                    {
                        int width = FlagLength(ref src, p);
                        if (width == 0)
                            return 0;
                        At(ref target, dst++) = (byte)(width - 4);
                        p += width;
                    }
                    if (!input.Slice(p, f.Length).SequenceEqual(input.Slice(f.Text, f.Length)))
                        return 0;
                    p += f.Length;
                }
                rows++;
            }
            int tail = (int)(end - p);
            if (rows < 4 || n - dst <= tail)
                return 0;
            input.Slice(p).CopyTo(output.Slice(dst));
            W32(ref target, 3, (uint)rows);

            return dst + tail;
        }

        private static class Digits
        {
            internal static readonly ulong[] Table = Make();
            /// <summary>Caches the decimal spelling and width of small field values.</summary>
            /// <returns>Packed little-endian digits and their lengths.</returns>
            private static ulong[] Make()
            {
                ulong[] table = new ulong[4080];
                ref ulong first = ref LuminPackMarshal.DangerousGetArrayDataReference(table);
                Span<byte> bytes = stackalloc byte[4];
                for (int i = 0; i < table.Length; i++)
                {
                    bytes.Clear();
                    if (!Utf8Formatter.TryFormat(i, bytes, out int chars))
                        LuminPackExceptionHelper.ThrowInvalidOperationException();

                    At(ref first, i) = BinaryPrimitives.ReadUInt32LittleEndian(bytes) | ((ulong)chars << 32);
                }
                return table;
            }
        }

        /// <summary>Checks the field descriptors and restores complete rows and the literal suffix.</summary>
        /// <param name="input">The input for this operation.</param>
        /// <param name="output">The destination for the encoded or restored bytes.</param>
        /// <param name="n">The number of bytes in the logical block.</param>
        /// <param name="inspect">True to validate the structure without expanding matches into output.</param>
#if NET8_0_OR_GREATER
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        private static void RestoreTemplate(ReadOnlySpan<byte> input, Span<byte> output, int n, bool inspect)
        {
            int size = input.Length;
            Span<byte> scratch = stackalloc byte[9];
            if (n < TemplateMinimum || size < 7)
                ThrowInvalidData();
            ref byte src = ref MemoryMarshal.GetReference(input);
            ref byte target = ref MemoryMarshal.GetReference(output);
            int columns = src;
            int prefix = BinaryPrimitives.ReadUInt16LittleEndian(input.Slice(1));
            int rows = BinaryPrimitives.ReadInt32LittleEndian(input.Slice(3));
            if (columns < 1 || columns > MaxFields || prefix > size - 7 || rows < 4 || rows > n / columns)
                ThrowInvalidData();
            if (!inspect)
                input.Slice(7, prefix).CopyTo(output);
            int p = 7 + prefix;
            int end = size;
            Span<Field> descriptors = stackalloc Field[MaxFields];
            ref Field fields = ref MemoryMarshal.GetReference(descriptors);
            int worst = 0;
            for (int j = 0; j < columns; j++)
            {
                if (end - p < 2)
                    ThrowInvalidData();
                int code = BinaryPrimitives.ReadUInt16LittleEndian(input.Slice(p));
                p += 2;
                int length = code & 32767;
                if (length > end - p)
                    ThrowInvalidData();
                At(ref fields, j) = new Field { Text = p, Length = length, Flag = code >= 32768 };
                p += length;
                worst += length + (code >= 32768 ? 5 : 9);
            }
            int slack = Math.Max(16, columns * 5);
            int t = prefix;
            for (int r = 0; r < rows; r++)
            {
                if (end - p < slack || n - t < worst + slack)
                    ThrowInvalidData();
                for (int j = 0; j < columns; j++)
                {
                    ref Field f = ref At(ref fields, j);
                    uint value = At(ref src, p++);
                    if (f.Flag)
                    {
                        if (value > 1)
                            ThrowInvalidData();
                        if (!inspect)
                        {
                            W32(ref target, t, value == 0 ? 0x65757274u : 0x736c6166u);
                            At(ref target, t + 4) = 101;
                        }
                        t += 4 + (int)value;
                    }
                    else
                    {
                        if (value >= 240)
                        {
                            if (value == 255)
                            {
                                value = U32(ref src, p);
                                if (value < 4080 || value > 999999999)
                                    ThrowInvalidData();
                                p += 4;
                            }
                            else
                                value = ((value - 240) << 8) + 240 + At(ref src, p++);
                        }
                        if (value < 4080)
                        {
                            ulong packed = At(ref LuminPackMarshal.DangerousGetArrayDataReference(Digits.Table), (int)value);
                            if (!inspect)
                                W32(ref target, t, (uint)packed);
                            t += (int)(packed >> 32);
                        }
                        else
                        {
                            if (!Utf8Formatter.TryFormat(value, inspect ? scratch : output.Slice(t, 9), out int written))
                                ThrowInvalidData();
                            t += written;
                        }
                    }
                    if (!inspect)
                        input.Slice(f.Text, f.Length).CopyTo(output.Slice(t));
                    t += f.Length;
                }
            }
            if (end - p < slack || end - p != n - t)
                ThrowInvalidData();
            if (!inspect)
                input.Slice(p).CopyTo(output.Slice(t));
        }
    }
}
