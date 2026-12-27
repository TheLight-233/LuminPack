#if NET8_0_OR_GREATER
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Counts the complete array and consumes only an equal prefix of a same-length destination.</summary>
    /// <typeparam name="TOptions">The active JSON profile.</typeparam>
    /// <param name="prior">The destination slots before the read, empty when no strings are available.</param>
    /// <param name="matched">The number of values already consumed, zero on a length change.</param>
    /// <returns>The incoming length. The caller must consume the remaining elements and the closing token.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public int CountAndMatchStringArray<TOptions>(scoped ReadOnlySpan<string> prior, out int matched)
        where TOptions : struct, ILuminPackOptions
    {
        matched = 0;
        if (CurrentTokenType != JsonTokenType.ArrayStart || !CanSelectArrayLiteral<TOptions>(includeUtf8: true))
            return CountArrayElements<TOptions>();

        var scan = this;
        int prefix = scan.ReadMatchingStringRun<TOptions>(prior);
        if (!scan.TryCountStringSuffix<TOptions>(prefix, out int length))
        {
            // Only literals have been matched. Give the full grammar reader its own deep storage
            // before it can encounter any containers, escapes or invalid tokens in the suffix.
            if (prefix == 0)
                return CountArrayElements<TOptions>();
            length = scan.CountArrayElementsWithGrammarStorage<TOptions>(prefix);
        }
        if (prefix != 0 && length == prior.Length)
        {
            Advance(scan.Position - Position);
            GrammarState = scan.GrammarState;
            CompleteValue();
            matched = prefix;
        }
        return length;
    }

    /// <summary>Counts compact strings and nulls without changing the lookahead reader's position.</summary>
    /// <typeparam name="TOptions">The checked UTF-8 or UTF-16 profile.</typeparam>
    /// <param name="prefix">The verified prefix whose last separator is still unread.</param>
    /// <param name="count">The full length when every remaining token is a literal string or null.</param>
    /// <returns>Whether the suffix ends at a checked closing bracket.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryCountStringSuffix<TOptions>(int prefix, out int count) where TOptions : struct, ILuminPackOptions
    {
        count = prefix;
        int width = default(TOptions).JsonByteCount(1);
        long remaining = Remaining;
        if (remaining < width || remaining > Buffer.Length)
            return false;
        int available = (int)remaining / width;
        int offset = 0;
        ref byte first = ref Current;
        while (offset < available)
        {
            char head = width == 1 ? (char)Unsafe.Add(ref first, offset) : Unsafe.Add(ref Unsafe.As<byte, char>(ref first), offset);
            if (head == ']')
                return true;
            if (count != 0)
            {
                if (head != ',' || ++offset >= available)
                    return false;
                head = width == 1 ? (char)Unsafe.Add(ref first, offset) : Unsafe.Add(ref Unsafe.As<byte, char>(ref first), offset);
            }
            if (head == '"')
            {
                if (++offset >= available)
                    return false;
                int length;
                if (width == 1)
                {
                    var bytes = Buffer.Slice(Position + offset, available - offset);
                    length = FindUtf8StringSpecial(bytes, out bool ascii);
                    if (length < 0 || bytes[length] != '"' ||
                        (!ascii && IsBuiltInStrictJson<TOptions>() && !StringSerializer.IsValidUtf8(bytes.Slice(0, length))))
                        return false;
                }
                else
                {
                    ref char text = ref Unsafe.Add(ref Unsafe.As<byte, char>(ref first), offset);
                    length = LuminPackJsonStringScan.Utf16Stop(ref text, available - offset);
                    if (length < 0 || Unsafe.Add(ref text, length) != '"')
                        return false;
                }
                offset += length + 1;
            }
            else if (head == 'n' && available - offset > 4)
            {
                if (width == 1 ? Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref first, offset)) != 0x6C6C756Eu :
                    Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref first, offset * sizeof(char))) != 0x006C006C0075006Eul)
                    return false;
                offset += 4;
            }
            else
                return false;
            // Each accepted token consumes at least two code units in the bounded source.
            count++;
        }
        return false;
    }
}
#endif
