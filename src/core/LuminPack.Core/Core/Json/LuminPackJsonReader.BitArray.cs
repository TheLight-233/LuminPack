#if NET8_0_OR_GREATER
using System;
using System.Collections;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Fills a private bit vector from a bounded array of plain Boolean tokens.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <param name="result">The independent completed result on success.</param>
    /// <returns>Whether the entire array was consumed. Failure preserves the opening token.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool TryReadBitArray<TOptions>(out BitArray? result) where TOptions : struct, ILuminPackOptions
    {
        result = null;
        if (!BitConverter.IsLittleEndian || !CanStageCollection<TOptions>(includeTokens: true) ||
            CurrentTokenType != JsonTokenType.ArrayStart || !HasArrayCapacityInput<TOptions>(40))
            return false;
        bool utf8 = default(TOptions).JsonByteCount(1) == 1;
        var tail = Buffer.Slice(Position);
        int count = utf8 ? IntegerArrayCapacity(tail, (byte)']', (byte)',') :
            IntegerArrayCapacity(MemoryMarshal.Cast<byte, char>(tail), ']', ',');
        int step = utf8 ? 1 : 2;
        if (count < 8 || count > tail.Length / (5 * step) ||
            !LuminPackCollectionAccess.TryCreateBitArrayPayload(count, out var bits, out var payload))
            return false;

        ref byte first = ref MemoryMarshal.GetReference(tail);
        int offset = 0;
        for (int index = 0; index < count; index++)
        {
            // Four code units and a delimiter must be present even for the shorter literal.
            if (offset > tail.Length - 5 * step)
                return false;
            ref byte token = ref Unsafe.Add(ref first, (nint)(uint)offset);
            ulong prefix = utf8 ? LuminPackReader.Read<uint>(ref token) : LuminPackReader.Read<ulong>(ref token);
            offset += 4 * step;
            if (prefix == (utf8 ? 0x65757274UL : 0x0065007500720074UL))
                payload[index >> 3] |= (byte)(1 << (index & 7));
            else
            {
                if (prefix != (utf8 ? 0x736C6166UL : 0x0073006C00610066UL) || offset > tail.Length - 2 * step ||
                    LoadPlainNumberCodeUnit(ref first, offset, step) != 'e')
                    return false;
                offset += step;
            }
            if (LoadPlainNumberCodeUnit(ref first, offset, step) != (index == count - 1 ? ']' : ','))
                return false;
            offset += step;
        }
        bits!.Length = count;
        result = bits;
        Position += offset;
        Depth--;
        CurrentTokenType = JsonTokenType.ArrayEnd;
        return true;
    }
}
#endif
