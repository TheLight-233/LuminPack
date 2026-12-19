using System.Buffers;
using System.Runtime.CompilerServices;
using System.Threading;
using LuminPack.Code;
using LuminPack.Core;

namespace LuminPack;

public sealed partial class LuminJsonDocument
{
    // An ordinary lookup table starts with a nonnegative container index.
    // A numeric index starts with the complemented first row, followed by
    // the count (complemented for doubles) and the contiguous values.
    internal const int NumericIndexThreshold = 128;
    private const int NumericIndexLimit = 65536;

    /// <summary>Checks for an immutable projection of a repeatedly traversed numeric array.</summary>
    /// <typeparam name="T">Int32 or Double.</typeparam>
    /// <param name="index">The absolute row of the requested value.</param>
    /// <param name="value">The unboxed result if the index covers this row and type.</param>
    /// <returns>Whether the stored projection is usable.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryIndexedNumber<T>(int index, out T value) where T : struct
    {
        value = default;
        int[]? table = Volatile.Read(ref _firstTable);
        if (table is null)
        {
            // Admission is a hint only. Validate the range again before building an index.
            if (_recent == ((index << 3) | Ready))
                TryPublishNumbers<T>(index);
            return false;
        }
        ref int header = ref LuminPackMarshal.GetNotNullArrayReference(table);
        if (header >= 0)
            return false;
        int item = index - ~header;
        int count = Unsafe.Add(ref header, 1);
        if (typeof(T) == typeof(int) && count > 0 && (uint)item < (uint)count)
        {
            Unsafe.As<T, int>(ref value) = Unsafe.Add(ref header, 2 + item);
            return true;
        }
        if (typeof(T) == typeof(double) && IntPtr.Size == 8 && count < 0 && (uint)item < (uint)~count)
        {
            ref int slot = ref Unsafe.Add(ref header, 2 + item * 2);
            Unsafe.As<T, double>(ref value) = Unsafe.As<int, double>(ref slot);
            return true;
        }
        return false;
    }

    // The two ordinary lookup fingerprints always have an odd low half.
    // Even tags describe scans of a single flat array. A missed update only
    // delays admission, and a failed projection is not retried on each pass.
    private const int Seen = 2;
    private const int Ready = 4;
    private const int Attempted = 6;

    /// <summary>Records a complete walk without converting unrequested numbers.</summary>
    /// <param name="start">First element row of a flat array.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal void ObserveArray(int start)
    {
        if (_firstTable is not null || start > int.MaxValue >> 3)
            return;
        int tag = start << 3;
        int recent = Volatile.Read(ref _recent);
        if (recent != (tag | Ready) && recent != (tag | Attempted))
            Volatile.Write(ref _recent, tag | (recent == (tag | Seen) ? Ready : Seen));
    }

    /// <summary>Checks the array shape and elects a builder on the first numeric read after repeated scans.</summary>
    /// <typeparam name="T">The projection requested by the caller.</typeparam>
    /// <param name="start">The first requested row.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TryPublishNumbers<T>(int start) where T : struct
    {
        if (start < 2 || start > int.MaxValue >> 3 || IntPtr.Size != 8 && typeof(T) == typeof(double))
            return;
        int tag = start << 3;
        if (Interlocked.CompareExchange(ref _recent, tag | Attempted, tag | Ready) != (tag | Ready))
            return;
        var array = At(start - 2);
        var link = At(start - 1);
        if (!array.Container || array.Size < 0 || link.Size < NumericIndexThreshold ||
            link.Size > NumericIndexLimit || link.Offset - start != link.Size ||
            (uint)link.Offset > (uint)Rows.Length ||
            !LuminJsonElement.TryReadNumber<T>(this, start, out _) ||
            !LuminJsonElement.TryReadNumber<T>(this, link.Offset - 1, out _))
            return;
        if (typeof(T) == typeof(int))
            PublishNumbers<int>(start, link.Size);
        else if (typeof(T) == typeof(double))
            PublishNumbers<double>(start, link.Size);
    }

    /// <summary>Publishes only complete projections. The first successful publisher owns the lease.</summary>
    /// <typeparam name="T">Int32 or Double.</typeparam>
    /// <param name="start">First array row.</param>
    /// <param name="count">Number of scalar rows.</param>
    private void PublishNumbers<T>(int start, int count) where T : unmanaged
    {
        int length = 2 + count * (Unsafe.SizeOf<T>() / sizeof(int));
        int[] table = Pooled ? ArrayPool<int>.Shared.Rent(length) : new int[length];
        bool keep = false;
        try
        {
            ref int header = ref LuminPackMarshal.GetNotNullArrayReference(table);
            header = ~start;
            Unsafe.Add(ref header, 1) = typeof(T) == typeof(int) ? count : ~count;
            ref T first = ref Unsafe.As<int, T>(ref Unsafe.Add(ref header, 2));
            for (int i = 0; i < count; i++)
            {
                if (!LuminJsonElement.TryReadNumber(this, start + i, out Unsafe.Add(ref first, i)))
                    return;
            }
            keep = Interlocked.CompareExchange(ref _firstTable, table, null) is null;
        }
        finally
        {
            if (!keep && Pooled)
            {
                table.AsSpan(0, length).Clear();
                ArrayPool<int>.Shared.Return(table);
            }
        }
    }
}
