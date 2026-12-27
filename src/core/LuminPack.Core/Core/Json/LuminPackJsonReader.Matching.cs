#if NET8_0_OR_GREATER
using System;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Internal;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Consumes a matching run of literal strings without changing the candidate slots.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="prior">Initialized slots in input order.</param>
    /// <returns>The number of verified slots before the first difference or unselected token.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadMatchingStringRun<TOptions>(scoped ReadOnlySpan<string> prior) where TOptions : struct, ILuminPackOptions
    {
        if (prior.IsEmpty || !CanSelectArrayLiteral<TOptions>(includeUtf8: true))
            return 0;
        ImmutableStack<string>? chain = null;
        return MatchStringRun<TOptions>(prior, ref chain);
    }

    /// <summary>Consumes a matching literal prefix of an immutable forward chain.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="chain">The first unchecked node, advanced only over verified strings.</param>
    /// <returns>The number of matched nodes. The first unmatched separator is left to the reader.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadMatchingStackRun<TOptions>(scoped ref ImmutableStack<string>? chain) where TOptions : struct, ILuminPackOptions
    {
        if (chain is null || chain.IsEmpty || !CanSelectArrayLiteral<TOptions>(includeUtf8: true))
            return 0;
        return MatchStringRun<TOptions>(default, ref chain);
    }

    /// <summary>Checks the string delimiters and contents before committing a matching prefix together.</summary>
    /// <typeparam name="TOptions">The admitted UTF-8 or UTF-16 profile.</typeparam>
    /// <param name="prior">The existing contiguous sequence, empty for a stack.</param>
    /// <param name="chain">The remaining candidate stack, null for a contiguous sequence.</param>
    /// <returns>The exact number of complete values consumed.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int MatchStringRun<TOptions>(scoped ReadOnlySpan<string> prior, scoped ref ImmutableStack<string>? chain)
        where TOptions : struct, ILuminPackOptions
    {
        int width = default(TOptions).JsonByteCount(1);
        long remaining = Remaining;
        if (remaining < 2 * width || remaining > Buffer.Length)
            return 0;

        int available = (int)remaining / width;
        ref byte root = ref Current;
        int prefix = CurrentTokenType == JsonTokenType.ArrayStart ? 1 : 2;
        int consumed = 0, count = 0;
        var tail = chain;
        while (available - consumed > prefix)
        {
            string? expected;
            if (tail is null)
            {
                if (count >= prior.Length)
                    break;
                expected = prior[count];
            }
            else
            {
                if (tail.IsEmpty)
                    break;
                expected = tail.Peek();
            }

            int window = available - consumed - prefix;
            if (expected is null)
            {
                // A null has no opening quote. Check the following delimiter as well as its four letters.
                int separator = prefix - 1;
                if (window < 4)
                    break;
                if (width == 1)
                {
                    ref byte start = ref Unsafe.Add(ref root, consumed);
                    if ((separator != 0 && start != ',') || Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref start, separator)) != 0x6C6C756Eu ||
                        Unsafe.Add(ref start, separator + 4) is not ((byte)',' or (byte)']'))
                        break;
                }
                else
                {
                    ref char start = ref Unsafe.Add(ref Unsafe.As<byte, char>(ref root), consumed);
                    if ((separator != 0 && start != ',') ||
                        Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<char, byte>(ref Unsafe.Add(ref start, separator))) != 0x006C006C0075006Eul ||
                        Unsafe.Add(ref start, separator + 4) is not (',' or ']'))
                        break;
                }
                consumed += separator + 4;
            }
            else if (expected.Length >= window)
                break;
            else if (width == 1)
            {
                ref byte start = ref Unsafe.Add(ref root, consumed);
                if (prefix == 1 ? start != '"' : Unsafe.ReadUnaligned<ushort>(ref start) != 0x222C)
                    break;
                ref byte text = ref Unsafe.Add(ref start, prefix);
                int length = expected.Length;
                if (window >= 16 && length < 16 && Unsafe.Add(ref text, length) == '"')
                {
                    if (FirstAsciiStop(ref text) != length ||
                        !System.Text.Ascii.Equals(MemoryMarshal.CreateReadOnlySpan(ref text, length), expected.AsSpan()))
                        break;
                }
                else
                {
                    var input = MemoryMarshal.CreateReadOnlySpan(ref text, window);
                    length = FindUtf8StringSpecial(input, out bool ascii);
                    if (length < 0 || input[length] != '"' || !StringSerializer.MatchesUtf8(input.Slice(0, length), expected))
                        break;
                    if (!IsBuiltInStrictJson<TOptions>() || !ascii)
                        default(TOptions).ValidateJsonUtf8(input.Slice(0, length));
                }
                consumed += prefix + length + 1;
            }
            else
            {
                ref char start = ref Unsafe.Add(ref Unsafe.As<byte, char>(ref root), consumed);
                if (prefix == 1 ? start != '"' : Unsafe.ReadUnaligned<uint>(ref Unsafe.As<char, byte>(ref start)) != 0x0022002Cu)
                    break;

                // Equality alone cannot prove that the original text is one unescaped JSON literal.
                ref char text = ref Unsafe.Add(ref start, prefix);
                int length = LuminPackJsonStringScan.Utf16Stop(ref text, window);
                if (length != expected.Length || Unsafe.Add(ref text, length) != '"' ||
                    !MemoryMarshal.CreateReadOnlySpan(ref text, length).SequenceEqual(expected.AsSpan()))
                    break;
                consumed += prefix + length + 1;
            }
            prefix = 2;
            count++;
            if (tail is not null)
                tail = tail.Pop();
        }
        if (count != 0)
        {
            Advance(consumed * width);
            if (IsBuiltInStrictJson<TOptions>())
                GrammarState = JsonStateAfterValue;
            CompleteValue();
            chain = tail;
        }
        return count;
    }
}
#endif
