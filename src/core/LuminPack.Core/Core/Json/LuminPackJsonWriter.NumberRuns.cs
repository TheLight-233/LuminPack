using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonWriter
{
    /// <summary>Writes consecutive integer elements after the caller has opened an array.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The values in wire order.</param>
    /// <param name="readBeforeSeparator">Whether the original traversal copies an item before writing its separator.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteIntegerRun<TOptions>(scoped ReadOnlySpan<int> items, bool readBeforeSeparator)
        where TOptions : struct, ILuminPackOptions
    {
        if (items.Length == 1 && IsFirstElement)
            Write<TOptions>(items[0]);
        else if (!items.IsEmpty)
            WriteNumberRunCore<TOptions, int>(items, readBeforeSeparator);
    }

    /// <summary>Writes consecutive long elements after the caller has opened an array.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The values in wire order.</param>
    /// <param name="readBeforeSeparator">Whether the original traversal copies an item before writing its separator.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteIntegerRun<TOptions>(scoped ReadOnlySpan<long> items, bool readBeforeSeparator)
        where TOptions : struct, ILuminPackOptions
    {
        if (items.Length == 1 && IsFirstElement)
            Write<TOptions>(items[0]);
        else if (!items.IsEmpty)
            WriteNumberRunCore<TOptions, long>(items, readBeforeSeparator);
    }

    /// <summary>Writes consecutive float elements after the caller has opened an array.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The values in wire order.</param>
    /// <param name="readBeforeSeparator">Whether the original traversal copies an item before writing its separator.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteFloatingPointRun<TOptions>(scoped ReadOnlySpan<float> items, bool readBeforeSeparator)
        where TOptions : struct, ILuminPackOptions
    {
        if (items.Length == 1 && IsFirstElement)
            Write<TOptions>(items[0]);
        else if (!items.IsEmpty)
            WriteNumberRunCore<TOptions, float>(items, readBeforeSeparator);
    }

    /// <summary>Writes consecutive double elements after the caller has opened an array.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The values in wire order.</param>
    /// <param name="readBeforeSeparator">Whether the original traversal copies an item before writing its separator.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteFloatingPointRun<TOptions>(scoped ReadOnlySpan<double> items, bool readBeforeSeparator)
        where TOptions : struct, ILuminPackOptions
    {
        if (items.Length == 1 && IsFirstElement)
            Write<TOptions>(items[0]);
        else if (!items.IsEmpty)
            WriteNumberRunCore<TOptions, double>(items, readBeforeSeparator);
    }

    /// <summary>Writes an ordered integer run that fits the current window.</summary>
    /// <typeparam name="TOptions">The fixed document profile.</typeparam>
    /// <typeparam name="T">The exact framework integer type.</typeparam>
    /// <param name="items">The remaining values in storage order.</param>
    /// <param name="reverse">Whether the collection enumerates its storage backward.</param>
    /// <returns>The number of values written without calling the output owner.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int WriteOrderedIntegerWindow<TOptions, T>(scoped ReadOnlySpan<T> items, bool reverse)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        if (items.IsEmpty)
            return 0;
        ref T first = ref MemoryMarshal.GetReference(items);
        ref byte start = ref Current;
#if NET8_0_OR_GREATER
        long room = (long)Unsafe.ByteOffset(ref start, ref _end);
#else
        long room = (long)Unsafe.ByteOffset(ref Current, ref MemoryMarshal.GetReference(_end));
#endif
        bool utf8 = default(TOptions).JsonByteCount(1) == 1;
        int scale = utf8 ? 1 : 2;
        int digits = typeof(T) == typeof(int) ? 11 : 20;
        int maximum = (digits + 1) * scale;
        if (room < maximum || (!utf8 && CultureInfo.CurrentCulture.GetType() != typeof(CultureInfo)) ||
            NumberRunOverlaps(ref first, items.Length, ref start, room))
            return 0;
        int written = 0;
        int separator = IsFirstElement ? 0 : scale;
        int step = reverse ? -1 : 1;
        int index = reverse ? items.Length - 1 : 0;
        do
        {
            T item = Unsafe.Add(ref first, (nint)(uint)index);
            ref byte output = ref Unsafe.Add(ref start, (nint)(uint)written);
            if (utf8)
                output = Comma;
            else
                Unsafe.WriteUnaligned(ref output, ',');
            ref byte number = ref Unsafe.Add(ref output, (nint)(uint)separator);
            written += separator + WriteBoundedInteger(ref number, item, digits, utf8);
            separator = scale;
            index += step;
        } while ((uint)index < (uint)items.Length && room - written >= maximum);
        Advance(written);
        IsFirstElement = false;
        return reverse ? items.Length - 1 - index : index;
    }

    /// <summary>Writes a run using a local output offset until the next element needs a capacity check.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">A numeric type selected by the overload.</typeparam>
    /// <param name="items">The values in wire order.</param>
    /// <param name="readBeforeSeparator">Whether to capture the next item before a separate capacity check.</param>
    [MethodImpl(MethodImplOptions.NoInlining | LuminPackJit.Optimized)]
    private void WriteNumberRunCore<TOptions, T>(scoped ReadOnlySpan<T> items, bool readBeforeSeparator)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        bool floatingPoint = typeof(T) == typeof(float) || typeof(T) == typeof(double);
        bool local = !floatingPoint || HasConstantGeneratedPropertyEncoding<TOptions>();
        bool utf8 = local && default(TOptions).JsonByteCount(1) == 1;
        int scale = utf8 ? 1 : 2;
        int digits = floatingPoint
            ? (utf8 && typeof(T) == typeof(float) ? 24 : 32)
            : (typeof(T) == typeof(int) ? 11 : 20);
        int maximum = (digits + 1) * scale;
        int index = 0;
        ref T first = ref MemoryMarshal.GetReference(items);
        if (IsFirstElement)
        {
            WriteNumberRunValue<TOptions, T>(first);
            index = 1;
        }
        while (index < items.Length)
        {
            // Each format call uses at most its fixed bound, including any overstore inside the numeric kernel.
            ref byte start = ref Current;
#if NET8_0_OR_GREATER
            long room = (long)Unsafe.ByteOffset(ref start, ref _end);
#else
            long room = (long)Unsafe.ByteOffset(ref Current, ref MemoryMarshal.GetReference(_end));
#endif
            int written = 0;
            // Overlap requires the scalar load order. Only integer formatting consults the current culture.
            if (local && room >= maximum && (ulong)room <= (uint)Buffer.Length &&
                (floatingPoint || utf8 || CultureInfo.CurrentCulture.GetType() == typeof(CultureInfo)) &&
                !NumberRunOverlaps(ref Unsafe.Add(ref first, (nint)(uint)index), items.Length - index, ref start, room))
            {
                long lastOffset = room - maximum;
                do
                {
                    T item = Unsafe.Add(ref first, (nint)(uint)index);
                    // Let the scalar operation write the comma, check capacity and report a nonfinite value.
                    if (floatingPoint && !(typeof(T) == typeof(float)
                        ? float.IsFinite(Unsafe.As<T, float>(ref item))
                        : double.IsFinite(Unsafe.As<T, double>(ref item))))
                        break;
                    index++;
                    ref byte output = ref Unsafe.Add(ref start, (nint)(uint)written);
                    if (utf8)
                        output = Comma;
                    else
                        Unsafe.WriteUnaligned(ref output, ',');
                    ref byte number = ref Unsafe.Add(ref output, (nint)(uint)scale);
                    written += scale + (floatingPoint
                        ? WriteBoundedFloatingPoint(ref number, item, digits, utf8)
                        : WriteBoundedInteger(ref number, item, digits, utf8));
                } while (index < items.Length && written <= lastOffset);
                Advance(written);
            }
            if (index == items.Length)
                return;
            WriteNumberRunElement<TOptions, T>(in Unsafe.Add(ref first, (nint)(uint)index++), readBeforeSeparator);
        }
    }

    /// <summary>Formats a finite floating-point value within its complete scalar capacity.</summary>
    /// <typeparam name="T">Either Single or Double.</typeparam>
    /// <param name="output">The checked output cursor.</param>
    /// <param name="item">The finite value.</param>
    /// <param name="digits">The reserved number of code units.</param>
    /// <param name="utf8">Whether the output uses UTF-8.</param>
    /// <returns>The byte count.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteBoundedFloatingPoint<T>(ref byte output, T item, int digits, bool utf8) where T : unmanaged
    {
        if (utf8)
        {
            Span<byte> window = MemoryMarshal.CreateSpan(ref output, digits);
            return typeof(T) == typeof(float)
                ? LuminPackJsonFloatFormatter.WriteFloatUtf8(window, Unsafe.As<T, float>(ref item))
                : LuminPackJsonFloatFormatter.WriteDoubleUtf8(window, Unsafe.As<T, double>(ref item));
        }
        Span<char> text = MemoryMarshal.CreateSpan(ref Unsafe.As<byte, char>(ref output), digits);
        int length = typeof(T) == typeof(float)
            ? LuminPackJsonFloatFormatter.WriteFloatUtf16(text, Unsafe.As<T, float>(ref item))
            : LuminPackJsonFloatFormatter.WriteDoubleUtf16(text, Unsafe.As<T, double>(ref item));
        return length * sizeof(char);
    }

    // The caller has reserved enough room for the number, including any overstore in its scalar kernel.
    /// <summary>Writes bounded integer.</summary>
    /// <typeparam name="T">The value type processed by the operation.</typeparam>
    /// <param name="output">The output supplied to <c>WriteBoundedInteger</c>.</param>
    /// <param name="item">The current item.</param>
    /// <param name="digits">The digits supplied to <c>WriteBoundedInteger</c>.</param>
    /// <param name="utf8">Whether to enable utf8 for this operation.</param>
    /// <returns>The resulting <c>int</c>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteBoundedInteger<T>(ref byte output, T item, int digits, bool utf8) where T : unmanaged
    {
        if (utf8)
        {
            var destination = MemoryMarshal.CreateSpan(ref output, digits);
            return typeof(T) == typeof(int)
                ? LuminPackJsonNumberFormatter.WriteInt32(destination, Unsafe.As<T, int>(ref item))
                : LuminPackJsonNumberFormatter.WriteLong(destination, Unsafe.As<T, long>(ref item));
        }
        var characters = MemoryMarshal.CreateSpan(ref Unsafe.As<byte, char>(ref output), digits);
        int length;
        if (typeof(T) == typeof(int))
            length = FormatUtf16Int32(characters, Unsafe.As<T, int>(ref item));
        else
            Unsafe.As<T, long>(ref item).TryFormat(characters, out length);
        return length * sizeof(char);
    }

    /// <summary>Checks whether writing the current window can change a remaining input value.</summary>
    /// <typeparam name="T">The numeric storage type.</typeparam>
    /// <param name="first">The first remaining value in the validated input span.</param>
    /// <param name="count">The number of remaining values.</param>
    /// <param name="start">The writable cursor.</param>
    /// <param name="room">The remaining writable byte count.</param>
    /// <returns>Whether the input and output ranges intersect.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool NumberRunOverlaps<T>(ref T first, int count, ref byte start, long room) where T : unmanaged
    {
        ref byte input = ref Unsafe.As<T, byte>(ref first);
        long offset = (long)Unsafe.ByteOffset(ref start, ref input);
        return offset < room && offset > -(long)count * Unsafe.SizeOf<T>();
    }

    /// <summary>Writes a scalar at a window or callback boundary in the original traversal order.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The numeric storage type.</typeparam>
    /// <param name="item">The source element.</param>
    /// <param name="readBeforeSeparator">Whether to copy the item before reporting a completed output window.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteNumberRunElement<TOptions, T>(scoped in T item, bool readBeforeSeparator)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        T next = readBeforeSeparator ? item : default;
        if (!IsFirstElement)
            WriteByteRaw<TOptions>(Comma);
        IsFirstElement = true;
        if (!readBeforeSeparator)
            next = item;
        WriteNumberRunValue<TOptions, T>(next);
    }

    /// <summary>Dispatches to the existing scalar writer for the selected numeric type.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <typeparam name="T">The numeric storage type.</typeparam>
    /// <param name="next">The copied value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteNumberRunValue<TOptions, T>(T next)
        where TOptions : struct, ILuminPackOptions where T : unmanaged
    {
        if (typeof(T) == typeof(int))
            Write<TOptions>(Unsafe.As<T, int>(ref next));
        else if (typeof(T) == typeof(long))
            Write<TOptions>(Unsafe.As<T, long>(ref next));
        else if (typeof(T) == typeof(float))
            Write<TOptions>(Unsafe.As<T, float>(ref next));
        else
            Write<TOptions>(Unsafe.As<T, double>(ref next));
    }
}
