using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Utility;

namespace LuminPack;

/// <summary>Indexes successive UTF-8 inputs using the same document and working storage.</summary>
/// <remarks>Use one parser per sequential consumer. Finish reading before the next call or disposal.
/// A parse attempt invalidates all previous elements, properties, enumerators and borrowed spans,
/// including on failure. Clone a value to retain it across calls.</remarks>
public sealed class LuminJsonParser : IDisposable
{
    private LuminJsonDocument? _document = LuminJsonDocument.CreateReusable();
    private LuminJsonDocument.MessageLayouts _layout;

    /// <summary>Indexes a caller-owned UTF-8 window, replacing the previous result.</summary>
    /// <param name="utf8Json">One complete document. Keep it alive and unchanged until the next call or disposal.</param>
    /// <param name="maxDepth">Maximum container depth, or a nonpositive value for no limit.</param>
    /// <returns>The root element valid until the next parse attempt or disposal.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LuminJsonElement ParseBorrowed(ReadOnlyMemory<byte> utf8Json, int maxDepth = 1024)
    {
        var document = _document;
        if (document is null)
            LuminPackExceptionHelper.ThrowJsonDocumentDisposed();
        // A custom MemoryManager can call back during GetSpan.
        if (_layout.Reading)
            LuminPackExceptionHelper.ThrowInvalidOperationException("A JSON parse is already in progress.");
        // Rotate the owner before its generation can collide with an old view.
        if (document.Version == uint.MaxValue)
        {
            _layout.Reset(true);
            document.Dispose();
            _document = document = LuminJsonDocument.CreateReusable();
        }
        return document.Reload(utf8Json, maxDepth, ref _layout);
    }

    /// <summary>Invalidates the current result and returns all leases.</summary>
    public void Dispose()
    {
        if (_layout.Reading)
            LuminPackExceptionHelper.ThrowInvalidOperationException("A JSON parse is already in progress.");
        _layout.Reset(true);
        _document?.Dispose();
        _document = null;
    }
}

public sealed partial class LuminJsonDocument
{
    // Version zero belongs to ordinary documents. The version travels in the
    // padding alongside the row index in each element and property view.
    internal uint Version { get; private set; }

    /// <summary>Creates the private owner of a sequential parser.</summary>
    /// <returns>An unpublished document whose index can be reused across inputs.</returns>
    internal static LuminJsonDocument CreateReusable() =>
        new(ArrayPool<Row>.Shared.Rent(256), default, null, Storage.RentedIndex);

    /// <summary>Rejects views from an earlier input before dereferencing their row index.</summary>
    /// <param name="version">The generation in which the view was published.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void EnsureVersion(uint version)
    {
        if (Version != version)
            LuminPackExceptionHelper.ThrowJsonDocumentDisposed();
    }

    /// <summary>Reuses this parser's row array and decoded byte storage for one complete input.</summary>
    /// <param name="input">The stable, borrowed UTF-8 window.</param>
    /// <param name="maxDepth">The current depth limit.</param>
    /// <param name="layout">Structural information for the current stream.</param>
    /// <returns>The first validated row in the new generation.</returns>
    // Keep the structural verifier out of caller loops so that number,
    // string and property access can be inlined at their actual use sites.
#if NET8_0_OR_GREATER
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
#else
    [MethodImpl(MethodImplOptions.NoInlining)]
#endif
    internal LuminJsonElement Reload(ReadOnlyMemory<byte> input, int maxDepth, ref MessageLayouts layout)
    {
        Version++;
        if (_firstTable is not null)
            ReleaseTables();
        _recent = 0;
        var decoded = new DecodedBuffer { Buffer = DecodedBytes };
        if (_decodedLength != 0)
            decoded.Buffer.AsSpan(0, _decodedLength).Clear();
        Row[] rows = Rows;
        bool complete = false;
        try
        {
            if ((uint)input.Length > Row.MaxLength)
                LuminPackExceptionHelper.ThrowFormatException("JSON document exceeds the supported input length.");
            layout.Reading = true;
            var span = input.Span;
            if (!layout.Read(span, rows, maxDepth, ref decoded, out bool clearHints))
            {
                _rootKey0 = _rootKey1 = _rootKey2 = 0;
                if (decoded.Used != 0)
                {
                    decoded.Buffer.AsSpan(0, decoded.Used).Clear();
                    decoded.Used = 0;
                }
                ParseValueUtf8(span, ref rows, maxDepth, 0, ref decoded);
                ref Row root = ref LuminPackMarshal.GetNotNullArrayReference(rows);
                int end = root.Start + root.Length;
                if (end < span.Length && HeadUtf8(ref MemoryMarshal.GetReference(span), span.Length, ref end) != -1)
                    InvalidJson(end, "Unexpected data after the top-level JSON value");
                layout.Capture(span, rows, maxDepth);
            }
            else if (clearHints)
                _rootKey0 = _rootKey1 = _rootKey2 = 0;
            _utf8 = input;
            complete = true;
            return new LuminJsonElement(this, 0);
        }
        finally
        {
            layout.Reading = false;
            // Growth can replace the lease even if the new document is invalid.
            _rows = rows;
            if (!complete)
            {
                layout.Reset(false);
                _utf8 = default;
                if (decoded.Buffer is not null)
                    decoded.Release(failed: true);
            }
            _textStorage = decoded.Buffer;
            _decodedLength = decoded.Used;
        }
    }
}
