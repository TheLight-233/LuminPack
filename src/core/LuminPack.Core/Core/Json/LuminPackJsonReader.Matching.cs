#if NET8_0_OR_GREATER
using System;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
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
        PriorTextCursor cursor = default;
        return MatchStringRun<TOptions, PriorTextCursor>(prior, ref cursor);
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
        var cursor = new PriorTextCursor { Chain = chain };
        int matched = MatchStringRun<TOptions, PriorTextCursor>(default, ref cursor);
        chain = cursor.Chain;
        return matched;
    }

    /// <summary>Supplies a candidate without advancing past a difference.</summary>
    private interface ITextCursor
    {
        /// <summary>Gets the next candidate, which can itself be null.</summary>
        /// <param name="prior">Contiguous slots, empty for a linked source.</param>
        /// <param name="index">The offset from the first candidate.</param>
        /// <param name="expected">The next candidate if present.</param>
        /// <returns>Whether the candidate exists.</returns>
        bool TryPeek(scoped ReadOnlySpan<string> prior, int index, out string? expected);

        /// <summary>Advances over one verified string.</summary>
        void Accept();
    }

    /// <summary>Uses a contiguous prior span or an immutable stack.</summary>
    private struct PriorTextCursor : ITextCursor
    {
        internal ImmutableStack<string>? Chain;

        /// <inheritdoc/>
        public readonly bool TryPeek(scoped ReadOnlySpan<string> prior, int index, out string? expected)
        {
            if (Chain is null)
            {
                if (index < prior.Length)
                {
                    expected = prior[index];
                    return true;
                }
            }
            else if (!Chain.IsEmpty)
            {
                expected = Chain.Peek();
                return true;
            }
            expected = null;
            return false;
        }

        /// <inheritdoc/>
        public void Accept()
        {
            if (Chain is not null)
                Chain = Chain.Pop();
        }
    }

#if NET10_0_OR_GREATER
    /// <summary>Walks a copy of a verified immutable node chain without acquiring the stack head again.</summary>
    private struct ConcurrentTextCursor : ITextCursor
    {
        internal LuminPackCollectionAccess.ConcurrentStackTraversal<string> Nodes;
        internal bool HasValue;

        /// <inheritdoc/>
        public readonly bool TryPeek(scoped ReadOnlySpan<string> prior, int index, out string? expected)
        {
            expected = Nodes.Current;
            return HasValue;
        }

        /// <inheritdoc/>
        public void Accept() => HasValue = Nodes.MoveNext();
    }

    /// <summary>Checks successive stack entries and consumes the closing bracket only on an exact match.</summary>
    /// <typeparam name="TOptions">The trusted built-in string profile.</typeparam>
    /// <param name="snapshot">The remaining chain after a matching top, or an empty traversal for a single new value.</param>
    /// <param name="matched">The number of additional verified values consumed.</param>
    /// <returns>Whether both the chain and the JSON array ended together.</returns>
    internal bool TryMatchConcurrentStackTail<TOptions>(LuminPackCollectionAccess.ConcurrentStackTraversal<string> snapshot,
        out int matched) where TOptions : struct, ILuminPackOptions
    {
        matched = 0;
        if (CurrentTokenType != JsonTokenType.None || !CanSelectArrayLiteral<TOptions>(includeUtf8: true))
            return false;
        var cursor = new ConcurrentTextCursor { Nodes = snapshot };
        cursor.Accept();
        if (cursor.HasValue)
            matched = MatchStringRun<TOptions, ConcurrentTextCursor>(default, ref cursor);
        int width = default(TOptions).JsonByteCount(1);
        if (cursor.HasValue || Remaining < width || Remaining > Buffer.Length ||
            (width == 1 ? Current != ']' : Unsafe.ReadUnaligned<ushort>(ref Current) != ']'))
            return false;
        return Read<TOptions>() && CurrentTokenType == JsonTokenType.ArrayEnd;
    }
#endif

    /// <summary>Checks the string delimiters and contents before committing a matching prefix together.</summary>
    /// <typeparam name="TOptions">The admitted UTF-8 or UTF-16 profile.</typeparam>
    /// <typeparam name="TCursor">The concrete source of comparison strings.</typeparam>
    /// <param name="prior">The existing contiguous sequence, empty for a stack.</param>
    /// <param name="cursor">The remaining candidates, advanced only over matching values.</param>
    /// <returns>The exact number of complete values consumed.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int MatchStringRun<TOptions, TCursor>(scoped ReadOnlySpan<string> prior, scoped ref TCursor cursor)
        where TOptions : struct, ILuminPackOptions where TCursor : struct, ITextCursor
    {
        int width = default(TOptions).JsonByteCount(1);
        long remaining = Remaining;
        if (remaining < 2 * width || remaining > Buffer.Length)
            return 0;

        int available = (int)remaining / width;
        ref byte root = ref Current;
        int prefix = CurrentTokenType == JsonTokenType.ArrayStart ? 1 : 2;
        int consumed = 0, count = 0;
        var source = cursor;
        while (available - consumed > prefix)
        {
            if (!source.TryPeek(prior, count, out string? expected))
                break;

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
            source.Accept();
        }
        if (count != 0)
        {
            Advance(consumed * width);
            if (IsBuiltInStrictJson<TOptions>())
                GrammarState = JsonStateAfterValue;
            CompleteValue();
            cursor = source;
        }
        return count;
    }
}
#endif
