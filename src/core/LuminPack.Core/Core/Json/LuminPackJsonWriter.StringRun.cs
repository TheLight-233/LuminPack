#if NET8_0_OR_GREATER
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Internal;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonWriter
{
    /// <summary>Writes the contents of a newly opened string array, preserving the scalar growth order.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The array elements in document order.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void WriteStringRun<TOptions>(scoped ReadOnlySpan<string?> items) where TOptions : struct, ILuminPackOptions
    {
        bool compact = IntPtr.Size == 8 && BitConverter.IsLittleEndian && ShortAsciiTranscoder.IsSupported &&
            (HasConstantGeneratedPropertyEncoding<TOptions>() || LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()) &&
            default(TOptions).JsonByteCount(1) == 1 && Owner != null;
        int index = 0;
        while (index < items.Length)
        {
            // Capture the item before its separator can trigger growth or an external callback.
            string? item = items[index];
            if (index != 0)
                WriteByteRaw<TOptions>(Comma);
            IsFirstElement = true;
            Write<TOptions>(item);
            index++;
            if (!compact || index == items.Length)
                continue;

            ref byte output = ref Current;
            long room = Unsafe.ByteOffset(ref output, ref _end);
            if ((ulong)room > (uint)Buffer.Length)
                continue;
            int written = 0;
            do
            {
                string? text = items[index];
                if (text == null || (uint)(text.Length - 4) > 28 || text.Length + 3 > room - written)
                    break;
                ref byte next = ref Unsafe.Add(ref output, written);
                var target = MemoryMarshal.CreateSpan(ref Unsafe.Add(ref next, 2), text.Length);
                if (!ShortAsciiTranscoder.TryEncode(text.AsSpan(), target, escapeJson: true))
                    break;
                Unsafe.WriteUnaligned(ref next, (ushort)0x222c); // comma and opening quote
                Unsafe.Add(ref next, text.Length + 2) = Quote;
                written += text.Length + 3;
                index++;
            } while (index < items.Length);
            Advance(written);
        }
    }
}
#endif
