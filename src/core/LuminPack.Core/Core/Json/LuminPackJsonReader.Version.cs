#if NET8_0_OR_GREATER
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Reads an ordinary version and reuses a matching immutable destination.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <param name="current">The current immutable value, when available.</param>
    /// <returns>The complete version or null.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public Version? ReadVersion<TOptions>(Version? current) where TOptions : struct, ILuminPackOptions
    {
        if (CurrentTokenType != JsonTokenType.String || !CanStageCollection<TOptions>(includeTokens: true))
            return ReadVersion<TOptions>();
        if (default(TOptions).JsonByteCount(1) != 1)
        {
            var text = ReadStringUtf16<TOptions>();
            CompleteValue();
            return PlainVersion(text, current) ?? Version.Parse(text);
        }

        var utf8 = ReadStringUtf8<TOptions>();
#if NET10_0_OR_GREATER
        CompleteValue();
        return PlainVersion(utf8, current) ?? Version.Parse(utf8);
#else
        var parsed = PlainVersion(utf8, current);
        if (parsed is null)
            return ParseVersionUtf8(utf8);
        CompleteValue();
        return parsed;
#endif
    }

    /// <summary>Recognizes two to four unsigned decimal components with exact dot separators.</summary>
    /// <typeparam name="TCodeUnit">A byte or a UTF-16 character.</typeparam>
    /// <param name="text">The complete unescaped token.</param>
    /// <param name="current">An optional immutable result to match.</param>
    /// <returns>The parsed value, or null to preserve the framework parser and its errors.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Version? PlainVersion<TCodeUnit>(ReadOnlySpan<TCodeUnit> text, Version? current)
        where TCodeUnit : unmanaged
    {
        if ((uint)(text.Length - 3) > 40)
            return null;
        int step = Unsafe.SizeOf<TCodeUnit>();
        ref byte first = ref Unsafe.As<TCodeUnit, byte>(ref MemoryMarshal.GetReference(text));
        int length = text.Length * step;
        int offset = 0;
        int count = 0;
        Span<int> parts = stackalloc int[4];
        parts[2] = -1;
        parts[3] = -1;
        do
        {
            if (count == 4)
                return null;
            uint number = 0;
            int start = offset;
            do
            {
                uint digit = (uint)(LoadPlainNumberCodeUnit(ref first, offset, step) - '0');
                if (digit > 9)
                    break;
                if (number > int.MaxValue / 10 || number == int.MaxValue / 10 && digit > 7)
                    return null;
                number = number * 10 + digit;
                offset += step;
            } while (offset < length);
            if (offset == start)
                return null;
            parts[count++] = (int)number;
            if (offset == length)
                break;
            if (LoadPlainNumberCodeUnit(ref first, offset, step) != '.')
                return null;
            offset += step;
            if (offset == length)
                return null;
        } while (true);
        if (count < 2)
            return null;
        if (current is not null && current.Major == parts[0] && current.Minor == parts[1] &&
            current.Build == parts[2] && current.Revision == parts[3])
            return current;
        return count switch
        {
            2 => new Version(parts[0], parts[1]),
            3 => new Version(parts[0], parts[1], parts[2]),
            _ => new Version(parts[0], parts[1], parts[2], parts[3]),
        };
    }
}
#endif
