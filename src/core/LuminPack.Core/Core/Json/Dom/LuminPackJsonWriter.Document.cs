using System.Buffers;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonWriter
{
    /// <summary>Appends one validated, unquoted-by-the-writer JSON fragment in the active encoding.</summary>
    /// <typeparam name="TOptions">The writer's document profile.</typeparam>
    /// <param name="element">The original complete JSON token.</param>
    internal void WriteDocumentValue<TOptions>(LuminJsonElement element) where TOptions : struct, ILuminPackOptions
    {
        var document = element.Document;
        var row = document.At(element.Index);
        WriteCommaIfNeeded<TOptions>();
        WriteDocumentSlice<TOptions>(document, row.Start, row.Length);
    }

    /// <summary>Starts a container whose original punctuation is supplied by indexed source fragments.</summary>
    /// <typeparam name="TOptions">The active profile.</typeparam>
    internal void BeginDocumentPatch<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        WriteCommaIfNeeded<TOptions>();
        Depth++;
    }

    /// <summary>Writes an unchanged range, preserving whitespace, escapes and number spellings.</summary>
    /// <typeparam name="TOptions">The active profile.</typeparam>
    /// <param name="document">The original document.</param>
    /// <param name="start">The first source unit.</param>
    /// <param name="length">The number of units to copy.</param>
    internal void WriteDocumentSlice<TOptions>(LuminJsonDocument document, int start, int length)
        where TOptions : struct, ILuminPackOptions
    {
        if (default(TOptions).JsonByteCount(1) == 1)
        {
            if (document.Utf8)
                WriteRaw(document.Bytes.Slice(start, length));
            else
#if NET8_0_OR_GREATER
                WriteUtf8StringSegment(document.Text.Slice(start, length));
#else
                TranscodeDocument(document.Text.Slice(start, length));
#endif
        }
        else if (document.Utf8)
            TranscodeDocument(document.Bytes.Slice(start, length));
        else
            WriteRaw(document.Text.Slice(start, length));
    }

    /// <summary>Transcodes a validated UTF-8 subtree in bounded chunks, preserving its original spelling.</summary>
    /// <param name="remaining">The raw UTF-8 subtree.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TranscodeDocument(scoped ReadOnlySpan<byte> remaining)
    {
        Span<char> chars = stackalloc char[512];
        while (!remaining.IsEmpty)
        {
            var status = StringSerializer.Deserialize<LuminPackUtf8LengthOptions>(remaining, chars, out int read, out int written, false);
            if (status is not (OperationStatus.Done or OperationStatus.DestinationTooSmall) || read == 0)
                LuminPackExceptionHelper.ThrowFailedEncoding(status);
            WriteRaw(chars.Slice(0, written));
            remaining = remaining.Slice(read);
        }
    }

#if !NET8_0_OR_GREATER
    /// <summary>Transcodes a validated UTF-16 subtree in bounded chunks on portable runtimes.</summary>
    /// <param name="remaining">The raw UTF-16 subtree.</param>
    private void TranscodeDocument(scoped ReadOnlySpan<char> remaining)
    {
        Span<byte> bytes = stackalloc byte[1024];
        while (!remaining.IsEmpty)
        {
            var status = StringSerializer.Serialize<LuminPackUtf8LengthOptions>(remaining, bytes, out int read, out int written, false);
            if (status is not (OperationStatus.Done or OperationStatus.DestinationTooSmall) || read == 0)
                LuminPackExceptionHelper.ThrowFailedEncoding(status);
            WriteRaw(bytes.Slice(0, written));
            remaining = remaining.Slice(read);
        }
    }
#endif
}
