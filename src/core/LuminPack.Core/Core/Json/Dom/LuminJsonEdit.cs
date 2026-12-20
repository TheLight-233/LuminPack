using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;
using Representation = LuminPack.LuminJsonValue.Representation;
using Row = LuminPack.LuminJsonDocument.Row;
using RowKind = LuminPack.LuminJsonDocument.RowKind;

namespace LuminPack;

/// <summary>A replacement for one indexed value when writing a JSON subtree.</summary>
/// <remarks>Edits are value types. The target and any replacement element must remain
/// live through the write. Reads of the original document continue to see its original values.</remarks>
public readonly struct LuminJsonEdit
{
    private readonly LuminJsonElement _target;
    private readonly LuminJsonElement _source;
    private readonly Representation _format;
    private readonly string? _text;
    private readonly long _bits;
    private readonly decimal _decimal;

    /// <summary>Replaces a value with a signed integer.</summary>
    /// <param name="target">The original indexed value.</param>
    /// <param name="value">The replacement.</param>
    public LuminJsonEdit(LuminJsonElement target, int value)
    {
        _target = target;
        _format = Representation.Signed;
        _bits = value;
    }

    /// <summary>Replaces a value with an unsigned integer.</summary>
    /// <param name="target">The original indexed value.</param>
    /// <param name="value">The replacement.</param>
    public LuminJsonEdit(LuminJsonElement target, uint value)
    {
        _target = target;
        _format = Representation.Unsigned;
        _bits = value;
    }

    /// <summary>Replaces a value with a signed 64-bit integer.</summary>
    /// <param name="target">The original indexed value.</param>
    /// <param name="value">The replacement.</param>
    public LuminJsonEdit(LuminJsonElement target, long value)
    {
        _target = target;
        _format = Representation.Signed;
        _bits = value;
    }

    /// <summary>Replaces a value with an unsigned 64-bit integer.</summary>
    /// <param name="target">The original indexed value.</param>
    /// <param name="value">The replacement.</param>
    public LuminJsonEdit(LuminJsonElement target, ulong value)
    {
        _target = target;
        _format = Representation.Unsigned;
        _bits = unchecked((long)value);
    }

    /// <summary>Replaces a value with a Boolean.</summary>
    /// <param name="target">The original indexed value.</param>
    /// <param name="value">The replacement.</param>
    public LuminJsonEdit(LuminJsonElement target, bool value)
    {
        _target = target;
        _format = Representation.Boolean;
        _bits = value ? 1 : 0;
    }

    /// <summary>Replaces a value with a finite single-precision number.</summary>
    /// <param name="target">The original indexed value.</param>
    /// <param name="value">The replacement.</param>
    public LuminJsonEdit(LuminJsonElement target, float value)
    {
        if (!float.IsFinite(value))
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(value), "JSON numbers must be finite.");
        _target = target;
        _format = Representation.Single;
        _bits = BitConverter.SingleToInt32Bits(value);
    }

    /// <summary>Replaces a value with a finite double-precision number.</summary>
    /// <param name="target">The original indexed value.</param>
    /// <param name="value">The replacement.</param>
    public LuminJsonEdit(LuminJsonElement target, double value)
    {
        if (!double.IsFinite(value))
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(value), "JSON numbers must be finite.");
        _target = target;
        _format = Representation.Double;
        _bits = BitConverter.DoubleToInt64Bits(value);
    }

    /// <summary>Replaces a value with an exact decimal.</summary>
    /// <param name="target">The original indexed value.</param>
    /// <param name="value">The replacement.</param>
    public LuminJsonEdit(LuminJsonElement target, decimal value)
    {
        _target = target;
        _format = Representation.Decimal;
        _decimal = value;
    }

    /// <summary>Replaces a value with an unescaped string or JSON null.</summary>
    /// <param name="target">The original indexed value.</param>
    /// <param name="value">The replacement.</param>
    public LuminJsonEdit(LuminJsonElement target, string? value)
    {
        if (value is not null)
            LuminPackJsonReader.ValidateDocumentText(value.AsSpan());
        _target = target;
        _format = value is null ? Representation.Null : Representation.String;
        _text = value;
    }

    /// <summary>Replaces a value with an existing subtree.</summary>
    /// <param name="target">The original indexed value.</param>
    /// <param name="value">The replacement.</param>
    public LuminJsonEdit(LuminJsonElement target, LuminJsonElement value)
    {
        _target = target;
        _format = Representation.Original;
        _source = value;
    }

    /// <summary>Checks identity, subtree containment, ordering and the property-name boundary.</summary>
    /// <param name="document">The source of the outer value.</param>
    /// <param name="first">First permitted row.</param>
    /// <param name="end">Exclusive end of the outer subtree.</param>
    /// <returns>The original target row.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Row Check(LuminJsonDocument document, int first, int end)
    {
        if (!_target.IsDefined || _target.Document != document ||
            _target.Index < first || _target.Index >= end)
            LuminPackExceptionHelper.ThrowArgumentException("Edits must target disjoint values in source order within this subtree.");
        Row row = document.At(_target.Index);
        if (row.Kind is RowKind.PlainString or RowKind.EscapedString && document.IsPropertyName(row))
            LuminPackExceptionHelper.ThrowArgumentException("A property name cannot be replaced as a value.");
        if (_format == Representation.Original)
            _ = _source.Document.Rows;
        return row;
    }

    internal int Index => _target.Index;
    internal bool IsInteger => _format is Representation.Signed or Representation.Unsigned;

    /// <summary>Formats a signed or unsigned replacement into a reserved UTF-8 window.</summary>
    /// <param name="destination">At least twenty writable bytes.</param>
    /// <returns>The number of bytes used.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int WriteInteger(Span<byte> destination) => _format == Representation.Signed
        ? LuminPackJsonNumberFormatter.WriteLong(destination, _bits)
        : LuminPackJsonNumberFormatter.WriteULong(destination, unchecked((ulong)_bits));

    /// <summary>Writes a replacement using the same formatting as editable tree nodes.</summary>
    /// <param name="writer">The destination with punctuation supplied by the source.</param>
    internal void WriteValue(ref LuminPackJsonWriter writer)
    {
        writer.IsFirstElement = true;
        LuminJsonValue.WriteScalar<LuminPackUtf8LengthOptions>(ref writer, _format, _text, _bits, _decimal, _source);
    }
}

public sealed partial class LuminJsonDocument
{
    /// <summary>Distinguishes a property name from a string value in validated input.</summary>
    /// <param name="row">The indexed string.</param>
    /// <returns>Whether a colon follows the closing quote and optional whitespace.</returns>
    internal bool IsPropertyName(Row row)
    {
        int next = row.Start + row.Length;
        if (Utf8)
        {
            var bytes = Bytes;
            return HeadUtf8(ref MemoryMarshal.GetReference(bytes), bytes.Length, ref next) == ':';
        }
        var chars = Text;
        return Head(ref MemoryMarshal.GetReference(chars), chars.Length, ref next) == ':';
    }
}

public readonly partial struct LuminJsonElement
{
    /// <summary>Writes this subtree as UTF-8 with one indexed value replaced.</summary>
    /// <param name="output">The output writer, independent of the source.</param>
    /// <param name="edit">A replacement targeting this value or a descendant.</param>
    public void WriteTo(IBufferWriter<byte> output, in LuminJsonEdit edit)
    {
        if (output is null)
            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(output));
        var document = Document;
        Row root = document.At(Index);
        Row target = edit.Check(document, Index, Index + root.Step);
        if (document.Utf8 && edit.IsInteger)
        {
            // One reservation covers both unchanged fragments and the longest
            // 64-bit integer, including the sign for a negative Int64.
            int prefix = target.Start - root.Start;
            int after = prefix + target.Length;
            int capacity = root.Length - target.Length + 20;
            Span<byte> result = output.GetSpan(capacity).Slice(0, capacity);
            ReadOnlySpan<byte> input = GetRawUtf8();
            input.Slice(0, prefix).CopyTo(result);
            int written = prefix + edit.WriteInteger(result.Slice(prefix));
            input.Slice(after).CopyTo(result.Slice(written));
            output.Advance(written + input.Length - after);
            return;
        }
        WriteReplacements(output, root, MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in edit), 1));
    }

    /// <summary>Writes this subtree as UTF-8 with ordered, non-overlapping replacements.</summary>
    /// <param name="output">The output writer, independent of the source.</param>
    /// <param name="edits">Replacements in document order. Keep the span and all input documents unchanged until the write ends.</param>
    public void WriteTo(IBufferWriter<byte> output, ReadOnlySpan<LuminJsonEdit> edits)
    {
        if (edits.IsEmpty)
        {
            WriteTo(output);
            return;
        }
        if (edits.Length == 1)
        {
            WriteTo(output, in edits[0]);
            return;
        }
        if (output is null)
            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(output));
        var document = Document;
        Row root = document.At(Index);
        int first = Index;
        int end = first + root.Step;
        foreach (ref readonly var edit in edits)
        {
            Row target = edit.Check(document, first, end);
            first = edit.Index + target.Step;
        }
        WriteReplacements(output, root, edits);
    }

    /// <summary>Streams validated edits and unchanged source slices in one forward pass.</summary>
    /// <param name="output">The output writer.</param>
    /// <param name="root">The full source window.</param>
    /// <param name="edits">A nonempty list of checked edits.</param>
    private void WriteReplacements(IBufferWriter<byte> output, Row root, ReadOnlySpan<LuminJsonEdit> edits)
    {
        var writer = new LuminPackJsonWriter(output, null!, 256);
        try
        {
            int position = root.Start;
            foreach (ref readonly var edit in edits)
            {
                var document = Document;
                Row target = document.At(edit.Index);
                writer.WriteDocumentSlice<LuminPackUtf8LengthOptions>(document, position, target.Start - position);
                edit.WriteValue(ref writer);
                position = target.Start + target.Length;
            }
            var owner = Document;
            _ = owner.Rows;
            writer.WriteDocumentSlice<LuminPackUtf8LengthOptions>(owner, position, root.Start + root.Length - position);
            writer.FlushToBufferWriter();
        }
        finally
        {
            writer.Dispose();
        }
    }
}
