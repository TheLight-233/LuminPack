using System.Buffers;
using System.Runtime.CompilerServices;

namespace LuminPack;

public sealed partial class LuminJsonDocument
{
    /// <summary>Append-only UTF-8 storage shared by all escaped names and strings in one document.</summary>
    internal struct DecodedBuffer
    {
        internal byte[]? Buffer;
        internal int Used;

        /// <summary>Reserves a bounded initial lease and grows it only as decoded bytes are produced.</summary>
        /// <param name="written">The initialized prefix, including a partially decoded string.</param>
        /// <param name="additional">The next contiguous write size.</param>
        /// <param name="remaining">The remaining input window, an upper bound on further output.</param>
        /// <returns>The current writable lease.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal byte[] Grow(int written, int additional, int remaining)
        {
            int capacity = Buffer is null ? Math.Min(remaining, 65536) : Buffer.Length * 2;
            byte[] next = ArrayPool<byte>.Shared.Rent(Math.Max(written + additional, capacity));
            if (Buffer is not null)
            {
                Buffer.AsSpan(0, written).CopyTo(next);
                ReturnBytes(Buffer, written);
            }
            return Buffer = next;
        }

        /// <summary>Makes an exact, independent copy of a contiguous subtree's decoded text.</summary>
        /// <param name="start">First decoded byte.</param>
        /// <param name="end">First byte beyond the subtree.</param>
        /// <returns>A non-pooled buffer.</returns>
        internal readonly DecodedBuffer Copy(int start, int end) =>
            new() { Buffer = Buffer.AsSpan(start, end - start).ToArray(), Used = end - start };

        /// <summary>Copies UTF-8 bodies referenced by a detached subtree and rebases its rows.</summary>
        /// <param name="rows">The new rows before publication.</param>
        /// <param name="length">Sum of the UTF-8 body lengths for all escaped strings.</param>
        /// <returns>The exact owned buffer.</returns>
        internal readonly DecodedBuffer CopyRows(Row[] rows, int length)
        {
            byte[] copy = new byte[length];
            int next = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                Row row = rows[i];
                if (!row.IsEscapedString)
                    continue;
                Buffer.AsSpan(row.DecodedStart, row.DecodedLength).CopyTo(copy.AsSpan(next));
                rows[i] = new Row(row.Offset, row.Meta, ((ulong)(uint)next << 32) | (uint)row.DecodedLength);
                next += row.DecodedLength;
            }
            return new DecodedBuffer { Buffer = copy, Used = next };
        }

        /// <summary>Clears and returns the lease, including an unfinished string on failure.</summary>
        /// <param name="failed">Whether the parser may have written past the last complete string.</param>
        internal void Release(bool failed = false)
        {
            ReturnBytes(Buffer!, failed ? Buffer!.Length : Used);
            this = default;
        }
    }
}
