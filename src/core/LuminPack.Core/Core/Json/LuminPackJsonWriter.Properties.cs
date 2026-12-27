#if NET8_0_OR_GREATER
using System.ComponentModel;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using LuminPack.Internal;
using LuminPack.Option;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonWriter
{
    /// <summary>Writes a captured string property and its text value in an owned output window.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="key">The original property name.</param>
    /// <param name="value">The complete value captured with the name, including null.</param>
    /// <returns>True after the complete pair, or false with no output for the generated scalar fallback.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryWriteStringKeyProperty<TOptions>(string key, string? value) where TOptions : struct, ILuminPackOptions
    {
        if (value is { Length: > 32 })
            return false;
        int head = TryWritePropertyHead<TOptions>(key, value is null ? 4 : value.Length + 2, negative: false);
        if (head == 0)
            return false;
        if (default(TOptions).JsonByteCount(1) == 1 && head < 0)
        {
            Write<TOptions>(value);
            return true;
        }

        return CompleteTextProperty<TOptions>(head, value);
    }

    /// <summary>Finishes a bounded short string or null after an uncommitted property head.</summary>
    /// <typeparam name="TOptions">The admitted profile.</typeparam>
    /// <param name="head">The property head width in bytes.</param>
    /// <param name="value">The captured short string or null.</param>
    /// <returns>True after completing the property, including any scalar escape fallback.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool CompleteTextProperty<TOptions>(int head, string? value) where TOptions : struct, ILuminPackOptions
    {
        ref byte token = ref Unsafe.Add(ref Current, head);
        bool utf8 = default(TOptions).JsonByteCount(1) == 1;
        if (value is null)
        {
            if (utf8)
                Unsafe.WriteUnaligned(ref token, 0x6c6c756eu);
            else
                Unsafe.WriteUnaligned(ref token, 0x006c006c0075006eUL);
            Advance(head + (utf8 ? 4 : 8));
        }
        else if (utf8)
        {
            if (!TryCopyShortJsonAscii(value, ref Unsafe.Add(ref token, 1)))
                return FinishPropertyText<TOptions>(head, value);
            token = Quote;
            Unsafe.Add(ref token, value.Length + 1) = Quote;
            Advance(head + value.Length + 2);
        }
        else
        {
            int bytes = (value.Length + 2) * sizeof(char);
            ref byte body = ref Unsafe.Add(ref token, sizeof(char));
            uint escapes = CopyLiteralOrFindEscapes(value, ref body);
            if (escapes != 0)
            {
                int extra = WritePropertyEscapes(value, ref body, escapes, head + bytes);
                if (extra < 0)
                    return FinishPropertyText<TOptions>(head, value);
                bytes += extra;
            }
            Unsafe.WriteUnaligned(ref token, (ushort)Quote);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref token, bytes - sizeof(char)), (ushort)Quote);
            Advance(head + bytes);
        }
        IsFirstElement = false;
        return true;
    }

    /// <summary>Writes a captured string property and a bounded Int32 in one owned output window.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="key">The original property name.</param>
    /// <param name="value">The integer captured with the key.</param>
    /// <returns>True after the complete pair, or false without changing the writer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryWriteStringKeyProperty<TOptions>(string key, int value) where TOptions : struct, ILuminPackOptions
    {
        int head = TryWritePropertyHead<TOptions>(key, 11, value < 0);
        if (head == 0)
            return false;
        if (default(TOptions).JsonByteCount(1) == 1 && head < 0)
        {
            Write<TOptions>(value);
            return true;
        }
        int bytes = WriteBoundedInteger(ref Unsafe.Add(ref Current, head), value, 11, default(TOptions).JsonByteCount(1) == 1);
        Advance(head + bytes);
        IsFirstElement = false;
        return true;
    }

    /// <summary>Checks the property bound and copies the name before the captured value.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="key">The property name before escaping.</param>
    /// <param name="tail">Maximum following scalar width in code units before escaping.</param>
    /// <param name="negative">Whether UTF-16 formatting can invoke a custom negative sign provider.</param>
    /// <returns>The uncommitted head width in bytes, zero for an untouched window, or a negative result
    /// after a UTF-8 miss has committed the name and selected the ordinary value writer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int TryWritePropertyHead<TOptions>(string key, int tail, bool negative) where TOptions : struct, ILuminPackOptions
    {
        // Allow the full six-character escape bound plus all punctuation and the longest short value.
        if (Unsafe.SizeOf<IntPtr>() != 8 || !BitConverter.IsLittleEndian || !Vector128.IsHardwareAccelerated ||
            !(HasConstantGeneratedPropertyEncoding<TOptions>() || LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()) ||
            key is not { Length: <= int.MaxValue / 12 - 64 } || Owner is null)
            return 0;

        bool utf8 = default(TOptions).JsonByteCount(1) == 1;
        int skip = IsFirstElement ? 0 : 1;
        int head = skip + key.Length + 3;
        nuint room = (nuint)Unsafe.ByteOffset(ref Current, ref _end);
        if (room > (uint)Buffer.Length || room < (uint)((head + tail) * (utf8 ? 1 : sizeof(char))) || (!utf8 && negative))
            return 0;

        ref byte output = ref Current;
        if (utf8)
        {
            ref byte name = ref Unsafe.Add(ref output, skip + 1);
            if (key.Length > 32)
            {
                if (!AdvSimd.Arm64.IsSupported)
                    return 0;
                if (EncodeAsciiPrefixArm64(key, ref name) != key.Length)
                    return FinishUtf8PropertyName<TOptions>(key);
            }
            else if (!TryCopyShortJsonAscii(key, ref name))
                return FinishUtf8PropertyName<TOptions>(key);
            if (skip == 0)
                output = Quote;
            else
                Unsafe.WriteUnaligned(ref output, (ushort)0x222c);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref name, key.Length), (ushort)0x3a22);
            return head;
        }

        int bytes = head * sizeof(char);
        ref byte body = ref Unsafe.Add(ref output, (skip + 1) * sizeof(char));
        if (key.Length > 32)
        {
            if (!HasEnumerationCapacity(bytes + (5 * key.Length + tail) * sizeof(char)))
                return 0;
            bytes += (WriteUtf16Blocks(key, ref body) - key.Length) * sizeof(char);
        }
        else
        {
            uint escapes = CopyLiteralOrFindEscapes(key, ref body);
            if (escapes != 0)
            {
                int extra = WritePropertyEscapes(key, ref body, escapes, bytes + tail * sizeof(char));
                if (extra < 0)
                    return 0;
                bytes += extra;
            }
        }
        if (skip == 0)
            Unsafe.WriteUnaligned(ref output, (ushort)Quote);
        else
            Unsafe.WriteUnaligned(ref output, 0x0022002cu);
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, bytes - 2 * sizeof(char)), 0x003a0022u);
        return bytes;
    }

    /// <summary>Completes an escaped or non-ASCII UTF-8 key after the bounded ASCII check.</summary>
    /// <typeparam name="TOptions">The compiled UTF-8 document profile.</typeparam>
    /// <param name="key">The original property name, including any copied but uncommitted ASCII prefix.</param>
    /// <returns>A negative result so the caller writes the value at the updated cursor.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int FinishUtf8PropertyName<TOptions>(string key) where TOptions : struct, ILuminPackOptions
    {
        WriteCommaIfNeeded<TOptions>();
        WriteByteRaw<TOptions>(Quote);
        if (key.Length <= 32)
            WriteShortUtf8Fallback<TOptions>(key);
        else
            WriteStringContentUtf8Encoded<TOptions>(key);
        WriteByteRaw<TOptions>(Quote);
        WriteByteRaw<TOptions>(Colon);
        IsFirstElement = true;
        return -1;
    }

    /// <summary>Validates a complete literal before narrowing it in the checked destination.</summary>
    /// <param name="text">Zero to 32 UTF-16 code units.</param>
    /// <param name="body">Space for at least one output byte per input unit.</param>
    /// <returns>Whether the literal required neither transcoding nor escapes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryCopyShortJsonAscii(string text, ref byte body) => text.Length < 4
        ? text.Length == 0 || TryWriteTinyName(text, ref body)
        : ShortAsciiTranscoder.TryEncode(text, MemoryMarshal.CreateSpan(ref body, text.Length), escapeJson: true);

    /// <summary>Expands known escape positions only if the complete property still fits.</summary>
    /// <param name="text">The original short name or value.</param>
    /// <param name="body">The first code unit after the opening quote.</param>
    /// <param name="escapes">One bit for each code unit to escape.</param>
    /// <param name="bytes">Complete property width in bytes before this expansion.</param>
    /// <returns>The additional byte count, or a negative result without touching the body.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int WritePropertyEscapes(string text, ref byte body, uint escapes, int bytes)
    {
        int extra = 5 * BitOperations.PopCount(escapes);
        if (!HasEnumerationCapacity(bytes + extra * sizeof(char)))
            return -1;
        var target = MemoryMarshal.CreateSpan(ref Unsafe.As<byte, char>(ref body), text.Length + extra);
        return (WriteEscapedUtf16Block(text, target, escapes) - text.Length) * sizeof(char);
    }

    /// <summary>Commits the validated name before a string value needs transcoding or more space.</summary>
    /// <typeparam name="TOptions">The compiled document profile.</typeparam>
    /// <param name="head">The head width in bytes through the colon.</param>
    /// <param name="value">The unmodified string captured by the enumerator.</param>
    /// <returns>True after the original scalar writer completes.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool FinishPropertyText<TOptions>(int head, string value) where TOptions : struct, ILuminPackOptions
    {
        Advance(head);
        IsFirstElement = true;
        Write<TOptions>(value);
        return true;
    }
}
#endif
