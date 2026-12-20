using System.Buffers;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack;

public sealed partial class LuminJsonDocument
{
    /// <summary>Captures one selected reader value in a document independent of the input buffer.</summary>
    /// <typeparam name="TOptions">The enclosing JSON profile.</typeparam>
    /// <param name="reader">The source reader.</param>
    /// <returns>The captured document.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static LuminJsonDocument ReadFrom<TOptions>(ref LuminPackJsonReader reader)
        where TOptions : struct, ILuminPackOptions => Capture<TOptions>(ref reader, false);

    /// <summary>Indexes one selected value, retaining only its token bytes and initialized rows.</summary>
    /// <typeparam name="TOptions">The enclosing JSON profile.</typeparam>
    /// <param name="reader">A reader positioned at the selected token.</param>
    /// <param name="detached">Whether the caller can only observe elements, without a disposable owner.</param>
    /// <returns>An independent document over the captured value.</returns>
    internal static LuminJsonDocument Capture<TOptions>(ref LuminPackJsonReader reader, bool detached)
        where TOptions : struct, ILuminPackOptions
    {
        int width = default(TOptions).JsonByteCount(1);
        int consumed = reader.CurrentTokenType switch
        {
            LuminPackJsonReader.JsonTokenType.ObjectStart or LuminPackJsonReader.JsonTokenType.ArrayStart => 1,
            LuminPackJsonReader.JsonTokenType.True or LuminPackJsonReader.JsonTokenType.Null => 4,
            LuminPackJsonReader.JsonTokenType.False => 5,
            LuminPackJsonReader.JsonTokenType.String or LuminPackJsonReader.JsonTokenType.Number => 0,
            _ => LuminPackExceptionHelper.ThrowInvalidOperationException<int>("Expected a selected JSON value.")
        };
        int start = reader.Position - consumed * width;
        int parentDepth = -1;
        ReadOnlySpan<byte> raw;
        if (LuminPackJsonReader.CanStageCollection<TOptions>(includeTokens: true)
#if NET8_0_OR_GREATER
            || LuminPackJsonReader.IsBuiltInStrictJson<TOptions>()
#endif
            )
        {
            parentDepth = reader.Depth - (consumed == 1 ? 1 : 0);
            if (parentDepth < 0)
                LuminPackExceptionHelper.ThrowInvalidOperationException("Expected an open JSON container.");
            raw = reader.Buffer.Slice(start);
        }
        else
        {
            // Custom profiles may have observable token, string and depth operations.
            reader.Skip<TOptions>();
            raw = reader.Buffer.Slice(start, reader.Position - start);
        }
        int limit = default(TOptions).MaxJsonDepth;
        Row[] rows = width == 1 ? Index(raw, limit, false, out var decoded, parentDepth)
            : Index(MemoryMarshal.Cast<byte, char>(raw), limit, false, out decoded, parentDepth);
        int length = LuminPackMarshal.GetNotNullArrayReference(rows).Length * width;
        if (parentDepth >= 0)
            reader.FinishDocumentValue<TOptions>(length - consumed * width, consumed == 1);
        else
            reader.CompleteValue();
        Storage storage = detached ? Storage.Detached : Storage.ManagedDocument;
        raw = raw.Slice(0, length);
        return width == 1 ? new LuminJsonDocument(rows, raw.ToArray(), null, storage, decoded)
            : new LuminJsonDocument(rows, default, new string(MemoryMarshal.Cast<byte, char>(raw)), storage);
    }
}

public abstract partial class LuminJsonNode
{
    /// <summary>Captures one selected reader value as a standalone mutable tree.</summary>
    /// <typeparam name="TOptions">The enclosing JSON profile.</typeparam>
    /// <param name="reader">The source reader.</param>
    /// <returns>The captured node.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static LuminJsonNode ReadFrom<TOptions>(ref LuminPackJsonReader reader)
        where TOptions : struct, ILuminPackOptions => Wrap(LuminJsonElement.ReadFrom<TOptions>(ref reader));
}

public readonly partial struct LuminJsonElement
{
    /// <summary>Appends this value to a writer using the default UTF-16 profile.</summary>
    /// <param name="writer">The writer receiving the complete value.</param>
    public void WriteTo(ref LuminPackJsonWriter writer) => WriteTo<LuminPackDefaultOptions>(ref writer);

    /// <summary>Appends one complete value, transcoding only when the document encodings differ.</summary>
    /// <typeparam name="TOptions">The writer's document profile.</typeparam>
    /// <param name="writer">The active writer, including its container and separator state.</param>
    public void WriteTo<TOptions>(ref LuminPackJsonWriter writer) where TOptions : struct, ILuminPackOptions =>
        writer.WriteDocumentValue<TOptions>(this);

    /// <summary>Writes just this value as UTF-8 to an external destination.</summary>
    /// <param name="output">The destination for the original JSON spelling.</param>
    public void WriteTo(IBufferWriter<byte> output)
    {
        if (output is null)
            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(output));
        if (IsUtf8)
        {
            output.Write(GetRawUtf8());
            return;
        }
        var writer = new LuminPackJsonWriter(output, null!, 256);
        try
        {
            WriteTo<LuminPackUtf8LengthOptions>(ref writer);
            writer.FlushToBufferWriter();
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>Copies this value to an independently owned UTF-8 array.</summary>
    /// <returns>The complete JSON value in UTF-8.</returns>
    public byte[] ToUtf8Bytes()
    {
        if (IsUtf8)
            return GetRawUtf8().ToArray();
        var chars = GetRawUtf16();
        var result = new byte[Encoding.UTF8.GetByteCount(chars)];
        Encoding.UTF8.GetBytes(chars, result);
        return result;
    }

    /// <summary>Captures a selected value into detached storage using the reader's document policy.</summary>
    /// <typeparam name="TOptions">The enclosing JSON profile.</typeparam>
    /// <param name="reader">A reader positioned on the value token.</param>
    /// <returns>A value independent of the caller's input and reader state.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static LuminJsonElement ReadFrom<TOptions>(ref LuminPackJsonReader reader)
        where TOptions : struct, ILuminPackOptions => LuminJsonDocument.Capture<TOptions>(ref reader, true).RootElement;
}
