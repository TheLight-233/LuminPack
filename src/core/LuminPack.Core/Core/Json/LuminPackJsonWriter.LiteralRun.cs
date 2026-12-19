#if NET8_0_OR_GREATER
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonWriter
{
    /// <summary>One weak candidate per thread across built-in strict UTF-8 profiles.</summary>
    [ThreadStatic]
    private static LiteralCandidate? t_literals;

    /// <summary>A new sequence must be observed twice before the writer retains any bytes.</summary>
    private enum LiteralState : byte
    {
        Observed,
        Active,
        Rejected
    }

    /// <summary>Samples only control admission. A match never authorizes an individual copy.</summary>
    private sealed class LiteralCandidate
    {
        internal readonly WeakReference<string> First = new(null!);
        internal readonly WeakReference<string> Middle = new(null!);
        internal readonly WeakReference<string> Last = new(null!);
        internal readonly WeakReference<LiteralRun> Previous = new(null!);
        internal int Count;
        internal LiteralState State;
        internal bool Busy;
    }

    /// <summary>The immutable string and the range of its unescaped body. A negative length disables reuse.</summary>
    private struct Literal
    {
        internal string? Key;
        internal int Offset;
        internal int Length;
    }

    /// <summary>The GC can reclaim all keys and private bytes together, even while the thread stays alive.</summary>
    private sealed class LiteralRun
    {
        internal const int MaximumBytes = 64 * 1024;
        internal Literal[] Entries = Array.Empty<Literal>();
        internal byte[] Bytes = Array.Empty<byte>();
    }

    /// <summary>Reuses validated literal bodies only after observing a stable sequence.</summary>
    /// <typeparam name="TOptions">The built-in strict UTF-8 profile.</typeparam>
    /// <param name="items">Strings in the active array or list.</param>
    /// <returns>Whether the complete sequence was written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryWriteLiteralRun<TOptions>(scoped ReadOnlySpan<string?> items)
        where TOptions : struct, ILuminPackOptions
    {
        string? first = items[0];
        string? middle = items[items.Length >> 1];
        string? last = items[^1];
        var candidate = t_literals ??= new LiteralCandidate();
        if (candidate.Busy)
            return false;
        int matches = 0;
        if (candidate.Count == items.Length)
        {
            if (candidate.First.TryGetTarget(out var a) && ReferenceEquals(first, a))
                matches++;
            if (candidate.Middle.TryGetTarget(out var b) && ReferenceEquals(middle, b))
                matches++;
            if (candidate.Last.TryGetTarget(out var c) && ReferenceEquals(last, c))
                matches++;
        }
        if (matches < 2)
        {
            candidate.First.SetTarget(first!);
            candidate.Middle.SetTarget(middle!);
            candidate.Last.SetTarget(last!);
            candidate.Count = items.Length;
            candidate.State = LiteralState.Observed;
            return false;
        }
        if (candidate.State == LiteralState.Rejected)
            return false;

        // Buffer growth may enter application code through pool diagnostics. A nested
        // operation must not replace the entry offsets or bytes of an active writer.
        candidate.Busy = true;
        try
        {
            if (candidate.State != LiteralState.Active || !candidate.Previous.TryGetTarget(out var run))
                return RecordLiterals<TOptions>(items, candidate);
            WriteLiterals<TOptions>(items, run);
            return true;
        }
        finally
        {
            candidate.Busy = false;
        }
    }

    /// <summary>Combines adjacent hits and resumes scalar writing at every miss or growth boundary.</summary>
    /// <typeparam name="TOptions">The built-in strict UTF-8 profile.</typeparam>
    /// <param name="items">The active array or list slots.</param>
    /// <param name="run">The private backing bytes and their validated ranges.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WriteLiterals<TOptions>(scoped ReadOnlySpan<string?> items, LiteralRun run)
        where TOptions : struct, ILuminPackOptions
    {
        var entries = run.Entries;
        ref byte source = ref MemoryMarshal.GetArrayDataReference(run.Bytes);
        int index = 0;
        do
        {
            ref byte output = ref Current;
            long room = Unsafe.ByteOffset(ref output, ref _end);
            if ((ulong)room > (uint)Buffer.Length)
                room = 0;
            int written = 0;
            while (index < items.Length)
            {
                ref var entry = ref entries[index];
                int length = entry.Length;
                // Negative length marks a slot that must use the normal writer.
                if ((uint)length > room - written - 3 || !ReferenceEquals(entry.Key, items[index]))
                    break;
                if (index != 0)
                    Unsafe.Add(ref output, written++) = Comma;
                Unsafe.Add(ref output, written++) = Quote;
                CopyLiteral(ref Unsafe.Add(ref source, entry.Offset), ref Unsafe.Add(ref output, written), length);
                written += length;
                Unsafe.Add(ref output, written++) = Quote;
                index++;
            }
            if (written != 0)
            {
                Advance(written);
                IsFirstElement = false;
            }
            if (index < items.Length)
                Write<TOptions>(items[index++]);
        } while (index < items.Length);
    }

    /// <summary>Copies a verified immutable body into a checked disjoint window.</summary>
    /// <param name="input">The first byte of the retained body.</param>
    /// <param name="output">The start of the checked private destination.</param>
    /// <param name="length">The exact byte length of the value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyLiteral(ref byte input, ref byte output, int length)
    {
        if ((uint)(length - 64) <= 128 && Vector128.IsHardwareAccelerated)
        {
            // Overlap only the checked leading, middle and trailing blocks.
            Copy64(ref input, ref output);
            if (length > 128)
                Copy64(ref Unsafe.Add(ref input, 64), ref Unsafe.Add(ref output, 64));
            Copy64(ref Unsafe.Add(ref input, length - 64), ref Unsafe.Add(ref output, length - 64));
        }
        else
            MemoryMarshal.CreateReadOnlySpan(ref input, length).CopyTo(MemoryMarshal.CreateSpan(ref output, length));
    }

    /// <summary>Transfers exactly 64 bytes between disjoint windows.</summary>
    /// <param name="input">A verified block of literal content.</param>
    /// <param name="output">The corresponding destination block.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Copy64(ref byte input, ref byte output)
    {
        Vector128.LoadUnsafe(ref input).StoreUnsafe(ref output);
        Vector128.LoadUnsafe(ref input, 16).StoreUnsafe(ref output, 16);
        Vector128.LoadUnsafe(ref input, 32).StoreUnsafe(ref output, 32);
        Vector128.LoadUnsafe(ref input, 48).StoreUnsafe(ref output, 48);
    }

    /// <summary>Records only checked, unescaped string content. Failed writes never publish a partial run.</summary>
    /// <typeparam name="TOptions">The built-in strict UTF-8 profile.</typeparam>
    /// <param name="items">The repeated input sequence.</param>
    /// <param name="candidate">The calling thread's weak admission record.</param>
    /// <returns>Whether the sequence was written.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool RecordLiterals<TOptions>(scoped ReadOnlySpan<string?> items, LiteralCandidate candidate)
        where TOptions : struct, ILuminPackOptions
    {
        candidate.State = LiteralState.Rejected;
        if (items[0].AsSpan().IndexOfAny(StringEscapeCharacters) >= 0 &&
            items[items.Length >> 1].AsSpan().IndexOfAny(StringEscapeCharacters) >= 0)
            return false;
        if (!candidate.Previous.TryGetTarget(out var run))
            run = new LiteralRun();
        if (run.Entries.Length < items.Length)
            run.Entries = new Literal[items.Length];
        else
            Array.Clear(run.Entries);

        // Capture the same reference the scalar writer consumed. Keep offsets, not
        // borrowed spans, since a later element can cause the owner to grow.
        int total = 0;
        for (int i = 0; i < items.Length; i++)
        {
            string? text = items[i];
            int start = Position + (i == 0 ? 1 : 2);
            Write<TOptions>(text);
            int length = Position - start - 1;
            ref var entry = ref run.Entries[i];
            if (text == null || length > LiteralRun.MaximumBytes - total || Buffer.Slice(start, length).Contains(Backslash))
            {
                entry.Length = -1;
                continue;
            }
            entry.Key = text;
            entry.Offset = start;
            entry.Length = length;
            total += length;
        }

        if (total < 256)
            return true;
        if (run.Bytes.Length < total)
            run.Bytes = new byte[total];
        int offset = 0;
        for (int i = 0; i < items.Length; i++)
        {
            ref var entry = ref run.Entries[i];
            if (entry.Length < 0)
                continue;
            Buffer.Slice(entry.Offset, entry.Length).CopyTo(run.Bytes.AsSpan(offset));
            entry.Offset = offset;
            offset += entry.Length;
        }
        candidate.Previous.SetTarget(run);
        candidate.State = LiteralState.Active;
        return true;
    }
}
#endif
