#if NET8_0_OR_GREATER
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using LuminPack.Code;
using LuminPack.Internal;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonWriter
{
    /// <summary>Writes one captured string and its separator without advancing the enumerator.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="item">The item already obtained from the current traversal.</param>
    /// <param name="separate">Whether a comma precedes this item.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteEnumerationString<TOptions>(string? item, bool separate) where TOptions : struct, ILuminPackOptions
    {
        nuint room = (nuint)Unsafe.ByteOffset(ref Current, ref _end);
        if (room > (uint)Buffer.Length)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(Position);
        if (TryWriteUtf16Window<TOptions>(item, separate, property: false))
            return;
        if (Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian && Vector128.IsHardwareAccelerated &&
            (HasConstantGeneratedPropertyEncoding<TOptions>() || LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()) &&
            default(TOptions).JsonByteCount(1) == 1 && Owner != null && item is { Length: <= int.MaxValue - 3 })
        {
            int skip = separate ? 1 : 0;
            int width = item.Length + 2 + skip;
            if (room >= (uint)width)
            {
                ref byte output = ref Current;
                ref byte body = ref Unsafe.Add(ref output, skip + 1);
                bool literal = item.Length <= 32 ? TryCopyShortJsonAscii(item, ref body) : TryCopyLongJsonAscii(item, ref body);
                if (!literal)
                {
                    WriteMixedEnumerationString<TOptions>(item, separate);
                    return;
                }
                if (separate)
                    Unsafe.WriteUnaligned(ref output, (ushort)0x222c);
                else
                    output = Quote;
                Unsafe.Add(ref output, width - 1) = Quote;
                Advance(width);
                IsFirstElement = false;
                return;
            }
        }
        WriteScalarEnumerationString<TOptions>(item, separate);
    }

    /// <summary>Narrows a long ASCII value within a disjoint owned window.</summary>
    /// <param name="item">A string longer than 32 code units.</param>
    /// <param name="body">An uncommitted destination with at least one byte per input code unit.</param>
    /// <returns>True for a complete literal. On a miss the encoded prefix must be rewritten.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryCopyLongJsonAscii(string item, ref byte body) =>
        AdvSimd.Arm64.IsSupported && EncodeAsciiPrefixArm64(item, ref body) == item.Length;

    /// <summary>Writes the full string after a bounded ASCII miss without repeating the same short probe.</summary>
    /// <typeparam name="TOptions">The compiled UTF-8 profile.</typeparam>
    /// <param name="item">The original text, including any uncommitted prefix.</param>
    /// <param name="separate">Whether a comma precedes this item.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteMixedEnumerationString<TOptions>(string item, bool separate) where TOptions : struct, ILuminPackOptions
    {
        if (separate)
            WriteByteRaw<TOptions>(Comma);
        IsFirstElement = false;
        WriteByteRaw<TOptions>(Quote);
        if (item.Length < 4)
            WriteShortUtf8Fallback<TOptions>(item);
        else
            WriteStringContentUtf8Encoded<TOptions>(item);
        WriteByteRaw<TOptions>(Quote);
    }

    /// <summary>Preserves the scalar callback and failure order at an encoding or storage boundary.</summary>
    /// <typeparam name="TOptions">The original document profile.</typeparam>
    /// <param name="item">The item captured before any output callbacks.</param>
    /// <param name="separate">Whether a comma precedes this item.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteScalarEnumerationString<TOptions>(string? item, bool separate) where TOptions : struct, ILuminPackOptions
    {
        if (separate)
            WriteByteRaw<TOptions>(Comma);
        IsFirstElement = true;
        Write<TOptions>(item);
    }

    /// <summary>Writes the contents of a newly opened string array, preserving the scalar growth order.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">The array elements in document order.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void WriteStringRun<TOptions>(scoped ReadOnlySpan<string?> items) where TOptions : struct, ILuminPackOptions
    {
        bool compact = Unsafe.SizeOf<IntPtr>() == 8 && BitConverter.IsLittleEndian && ShortAsciiTranscoder.IsSupported &&
            (HasConstantGeneratedPropertyEncoding<TOptions>() || LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()) &&
            default(TOptions).JsonByteCount(1) == 1 && Owner != null;
        if (!compact)
        {
            // Capture each item before a separator can trigger growth or an external callback.
            for (int i = 0; i < items.Length; i++)
            {
                string? item = items[i];
                if (TryWriteUtf16Window<TOptions>(item, i != 0, property: false))
                    continue;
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
                    WriteComplexStringRun<TOptions>(items, index);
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

    /// <summary>Writes the remaining slots after the literal ASCII path encounters complex text.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="items">Strings in the active array or list.</param>
    /// <param name="index">The next slot, following at least one completed element.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteComplexStringRun<TOptions>(scoped ReadOnlySpan<string?> items, int index)
        where TOptions : struct, ILuminPackOptions
    {
        if (LuminPackJsonReader.IsBuiltInStrictJson<TOptions>() && Output == null)
        {
            while (items.Length - index >= 3 && items[index] is { Length: >= 32 and <= 1024 } seed)
            {
                // Capture an offset across scalar growth. The previous element
                // established the comma, followed here by the opening quote.
                int start = Position + 2;
                Write<TOptions>(seed);
                int length = Position - start - 1;
                index++;
                if (length <= seed.Length || items[index] is not { Length: >= 24 } following)
                    break;
                int count = WriteSharedStringPrefix(items.Slice(index), seed, following, start);
                if (count == 0)
                    break;
                index += count;
            }
        }
        while (index < items.Length)
            Write<TOptions>(items[index++]);
    }

    /// <summary>Copies an encoded prefix inside the same owned window after checking each source string.</summary>
    /// <param name="items">The unconsumed suffix of the current sequence.</param>
    /// <param name="seed">The actual immutable string just written by the scalar encoder.</param>
    /// <param name="following">The next candidate, used only to estimate a common prefix.</param>
    /// <param name="start">The offset of the seed's encoded body, excluding its opening quote.</param>
    /// <returns>The number of additional elements written without growth.</returns>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private int WriteSharedStringPrefix(scoped ReadOnlySpan<string?> items, string seed, string following, int start)
    {
        int shared = seed.AsSpan().CommonPrefixLength(following);
        int limit = Math.Max(24, Math.Max(shared - 4, seed.Length - 32));
        while (shared > limit && char.IsAsciiLetterOrDigit(seed[shared - 1]))
            shared--;
        if (shared < 24 || seed.Length - shared > 32 || char.IsHighSurrogate(seed[shared - 1]))
            return 0;
        // Only a plain ASCII suffix has one output byte per source unit.
        // Its width locates the exact end of the encoded prefix, escapes included.
        for (int i = shared; i < seed.Length; i++)
        {
            if (seed[i] > 127 || NeedsJsonEscape(seed[i]))
                return 0;
        }
        int length = Position - start - 1 - (seed.Length - shared);
        if (length < shared || !HasUtf8Window(seed, length + 3))
            return 0;
        // No writes in this loop can grow the buffer or invoke user code.
        // The already written body and the complete new destination are disjoint.
        ref byte output = ref Current;
        ref byte prefix = ref Buffer[start];
        ref byte expected = ref Unsafe.As<char, byte>(ref MemoryMarshal.GetReference(seed.AsSpan()));
        int remaining = Buffer.Length - Position;
        int index = 0;
        int written = 0;
        do
        {
            string? text = items[index];
            if (text == null || (uint)(text.Length - shared) > 32)
                break;
            int suffix = text.Length - shared;
            if (length + suffix + 3 > remaining - written)
                break;
            ref char src = ref MemoryMarshal.GetReference(text.AsSpan());
            if (!JsonLiteralBytes.EqualPrefix(ref expected, ref Unsafe.As<char, byte>(ref src), shared * 2) ||
                MemoryMarshal.AsBytes(text.AsSpan()).Overlaps(Buffer))
                break;
            ref byte next = ref Unsafe.Add(ref output, written);
            ref byte dst = ref Unsafe.Add(ref next, 2 + length);
            if (suffix < 4)
            {
                int i = 0;
                for (; i < suffix; i++)
                {
                    char c = Unsafe.Add(ref src, shared + i);
                    if (c > 127 || NeedsJsonEscape(c))
                        break;
                    Unsafe.Add(ref dst, i) = (byte)c;
                }
                if (i != suffix)
                    break;
            }
            else if (!ShortAsciiTranscoder.TryEncode(text.AsSpan(shared), MemoryMarshal.CreateSpan(ref dst, suffix), escapeJson: true))
                break;
            Unsafe.WriteUnaligned(ref next, (ushort)0x222c);
            JsonLiteralBytes.Copy(ref prefix, ref Unsafe.Add(ref next, 2), length);
            Unsafe.Add(ref dst, suffix) = Quote;
            written += length + suffix + 3;
            index++;
        } while (index < items.Length);
        if (written != 0)
            Advance(written);
        return index;
    }
}
#endif
