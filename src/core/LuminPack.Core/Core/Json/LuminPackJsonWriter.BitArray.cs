#if NET8_0_OR_GREATER
using System;
using System.Collections;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonWriter
{
    /// <summary>Writes bit values as Boolean tokens inside an already opened JSON array.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <param name="bits">The source whose indexer supplies each logical bit.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void WriteBitArrayItems<TOptions>(BitArray bits) where TOptions : struct, ILuminPackOptions
    {
        int index = 0;
        if (!BitConverter.IsLittleEndian || !LuminPackMarshal.ConstantStringProfile<TOptions>())
        {
            while (index < bits.Count)
                Write<TOptions>(bits[index++]);
            return;
        }
        bool utf8 = default(TOptions).JsonByteCount(1) == 1;
        int step = utf8 ? 1 : 2;
        while (index < bits.Count)
        {
            ref byte start = ref Current;
            long last = (long)Unsafe.ByteOffset(ref start, ref _end) - 6 * step;
            if (last < 0)
            {
                // An output commit can mutate the source. Capture the bit before the separator.
                Write<TOptions>(bits[index++]);
                continue;
            }
            int written = 0;
            int separator = IsFirstElement ? 0 : step;
            do
            {
                bool set = bits[index++];
                ref byte output = ref Unsafe.Add(ref start, (nint)(uint)written);
                if (utf8)
                    output = Comma;
                else
                    LuminPackWriter.Write(ref output, ',');
                ref byte token = ref Unsafe.Add(ref output, (nint)(uint)separator);
                if (utf8)
                {
                    LuminPackWriter.Write(ref token, set ? 0x65757274u : 0x736C6166u);
                    if (!set)
                        Unsafe.Add(ref token, 4) = (byte)'e';
                }
                else
                {
                    LuminPackWriter.Write(ref token, set ? 0x0065007500720074UL : 0x0073006C00610066UL);
                    if (!set)
                        LuminPackWriter.Write(ref Unsafe.Add(ref token, 8), 'e');
                }
                written += separator + (set ? 4 : 5) * step;
                separator = step;
            } while (index < bits.Count && written <= last);
            Advance(written);
            IsFirstElement = false;
        }
    }
}
#endif
