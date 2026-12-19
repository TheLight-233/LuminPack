#if NET8_0_OR_GREATER
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.Arm;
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
        if (!compact)
        {
            // Capture each item before a separator can trigger growth or an external callback.
            for (int i = 0; i < items.Length; i++)
            {
                string? item = items[i];
                if (i != 0)
                    WriteByteRaw<TOptions>(Comma);
                IsFirstElement = true;
                Write<TOptions>(item);
            }
            return;
        }

        if ((uint)(items.Length - 8) <= 512 - 8 &&
            (items[0] is { Length: > 32 } || items[items.Length >> 1] is { Length: > 32 }) &&
            IsFirstElement && LuminPackJsonReader.IsBuiltInStrictJson<TOptions>() &&
            TryWriteLiteralRun<TOptions>(items))
            return;

        int index = 0;
        if (!items.IsEmpty)
            Write<TOptions>(items[index++]);
        while (index < items.Length)
        {
            ref byte output = ref Current;
            long room = Unsafe.ByteOffset(ref output, ref _end);
            if ((ulong)room > (uint)Buffer.Length)
            {
                Write<TOptions>(items[index++]);
                continue;
            }
            int written = 0;
            do
            {
                string? text = items[index];
                if (text == null || text.Length < 4 || text.Length > room - written - 3)
                    break;
                ref byte next = ref Unsafe.Add(ref output, written);
                ref byte content = ref Unsafe.Add(ref next, 2);
                if (text.Length <= 32)
                {
                    if (!ShortAsciiTranscoder.TryEncode(text.AsSpan(), MemoryMarshal.CreateSpan(ref content, text.Length), escapeJson: true))
                        break;
                }
                else if (!AdvSimd.Arm64.IsSupported || text[0] > 127 || !HasUtf8Window(text, text.Length) ||
                    EncodeAsciiPrefixArm64(text, ref content) != text.Length)
                {
                    // Do not keep retrying the ASCII kernel on long non-ASCII or escaped arrays.
                    Advance(written);
                    while (index < items.Length)
                        Write<TOptions>(items[index++]);
                    return;
                }
                Unsafe.WriteUnaligned(ref next, (ushort)0x222c); // comma and opening quote
                Unsafe.Add(ref next, text.Length + 2) = Quote;
                written += text.Length + 3;
                index++;
            } while (index < items.Length);
            if (written != 0)
                Advance(written);
            if (index < items.Length)
                Write<TOptions>(items[index++]);
        }
    }
}
#endif
