using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack;

public abstract partial class LuminJsonNode
{
    /// <summary>Gets the current JSON text, preserving unedited source ranges.</summary>
    /// <returns>The complete value as UTF-16 text.</returns>
    public string ToJsonString()
    {
        if (!Changed)
            return Source.GetRawText();
        var buffer = LuminBufferWriterPool.Rent();
        try
        {
            var writer = new LuminPackJsonWriter(buffer);
            WriteTo<LuminPackUtf16LengthOptions>(ref writer);
            return new string(MemoryMarshal.Cast<byte, char>(writer.GetSpan()));
        }
        finally
        {
            LuminBufferWriterPool.Return(buffer);
        }
    }

    /// <summary>Gets the current JSON text.</summary>
    /// <returns>The complete JSON value.</returns>
    public override string ToString() => ToJsonString();

    /// <summary>Creates a UTF-8 snapshot of this subtree.</summary>
    /// <returns>The independently owned UTF-8 array.</returns>
    public byte[] ToUtf8Bytes()
    {
        if (!Changed)
            return Source.ToUtf8Bytes();
        var buffer = LuminBufferWriterPool.Rent();
        try
        {
            var writer = new LuminPackJsonWriter(buffer);
            WriteTo<LuminPackUtf8LengthOptions>(ref writer);
            return writer.GetSpan().ToArray();
        }
        finally
        {
            LuminBufferWriterPool.Return(buffer);
        }
    }

    /// <summary>Writes the current subtree as UTF-8 to a caller-owned destination.</summary>
    /// <param name="output">The destination for the complete value.</param>
    public void WriteTo(IBufferWriter<byte> output)
    {
        if (output is null)
            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(output));
        if (!Changed)
        {
            Source.WriteTo(output);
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

    /// <summary>Appends this value to a writer using the default UTF-16 profile.</summary>
    /// <param name="writer">The active writer.</param>
    public void WriteTo(ref LuminPackJsonWriter writer) => WriteTo<LuminPackDefaultOptions>(ref writer);

    /// <summary>Writes a complete value under the enclosing document profile.</summary>
    /// <typeparam name="TOptions">The active JSON profile.</typeparam>
    /// <param name="writer">The destination and its current separator state.</param>
    public void WriteTo<TOptions>(ref LuminPackJsonWriter writer) where TOptions : struct, ILuminPackOptions
    {
        if (!Changed)
            Source.WriteTo<TOptions>(ref writer);
        else if (this is LuminJsonValue value)
            value.WriteScalar<TOptions>(ref writer);
        else
            WriteTree<TOptions>(ref writer, (LuminJsonContainer)this);
    }

#if NET8_0_OR_GREATER
    // Short edit paths fit in a local frame stack. Deeper edits spill to the same pooled traversal.
    [InlineArray(4)]
    private struct LocalFrames
    {
        private Frame _first;
    }
#endif

    /// <summary>Combines unchanged ranges around a single scalar edit in one source document.</summary>
    /// <typeparam name="TOptions">The active document profile.</typeparam>
    /// <param name="writer">The destination writer.</param>
    /// <param name="root">The first edited container.</param>
    /// <param name="path">Local frames for validating the path across output callbacks.</param>
    /// <returns>True after writing the patch, or false without changing the writer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryWriteSinglePatch<TOptions>(ref LuminPackJsonWriter writer, LuminJsonContainer root,
        scoped Span<Frame> path) where TOptions : struct, ILuminPackOptions
    {
        var current = root;
        for (int i = 0; i < path.Length; i++)
        {
            if (current.Expanded || current.SlotCount != 1)
                return false;
            ref readonly var slot = ref current.SlotAt(0);
            var node = slot.Node!;
            if (!node.Changed)
                return false;
            path[i] = new Frame(current);
            if (node is LuminJsonValue scalar)
            {
                var source = root.Source;
                var doc = source.Document;
                var outer = doc.At(source.Index);
                var previous = doc.At(slot.Row);
                writer.BeginDocumentPatch<TOptions>();
                writer.WriteDocumentSlice<TOptions>(doc, outer.Start, previous.Start - outer.Start);
                writer.Depth += i;
                writer.IsFirstElement = true;
                scalar.WriteScalar<TOptions>(ref writer);
                for (int j = i; j >= 0; j--)
                    path[j].CheckUnchanged();
                int after = previous.Start + previous.Length;
                writer.WriteDocumentSlice<TOptions>(doc, after, outer.Start + outer.Length - after);
                writer.Depth -= i + 1;
                writer.IsFirstElement = false;
                for (int j = i; j >= 0; j--)
                    path[j].CheckUnchanged();
                return true;
            }
            // A container grafted from another tree, or moved within this tree,
            // needs its own source offsets and the normal traversal.
            if (node.Source.Index != slot.Row || node.Source.Document != root.Source.Document)
                return false;
            current = (LuminJsonContainer)node;
        }
        return false;
    }

    /// <summary>Walks only edited containers, with bounded call stack even for deeply nested changes.</summary>
    /// <typeparam name="TOptions">The document profile.</typeparam>
    /// <param name="writer">The active writer.</param>
    /// <param name="root">The first modified container.</param>
    private static void WriteTree<TOptions>(ref LuminPackJsonWriter writer, LuminJsonContainer root)
        where TOptions : struct, ILuminPackOptions
    {
        Frame[]? rental = null;
#if NET8_0_OR_GREATER
        LocalFrames local = default;
        scoped Span<Frame> stack = local;
        if (TryWriteSinglePatch<TOptions>(ref writer, root, stack))
            return;
#else
        Span<Frame> stack = default;
#endif
        int depth = 0;
        var frame = new Frame(root);
        try
        {
#if NETSTANDARD2_1
            // A nested edit already needs a traversal lease on portable targets.
            // Capture its path before the first output callback can change a child.
            if (!root.Expanded && root.SlotCount == 1 && root.SlotAt(0).Node is LuminJsonContainer { Changed: true })
            {
                stack = rental = ArrayPool<Frame>.Shared.Rent(4);
                if (TryWriteSinglePatch<TOptions>(ref writer, root, stack.Slice(0, 4)))
                    return;
            }
#endif
            frame.Begin<TOptions>(ref writer);
            while (true)
            {
                var next = frame.WriteNext<TOptions>(ref writer);
                if (next is null)
                {
                    if (depth == 0)
                        return;
                    frame = Unsafe.Add(ref MemoryMarshal.GetReference(stack), --depth);
                    continue;
                }
                if (depth == stack.Length)
                {
                    var larger = ArrayPool<Frame>.Shared.Rent(checked(depth + 1));
                    stack.CopyTo(larger);
                    if (rental is not null)
                        ArrayPool<Frame>.Shared.Return(rental, true);
                    stack = rental = larger;
                }
                Unsafe.Add(ref MemoryMarshal.GetReference(stack), depth++) = frame;
                frame = new Frame(next);
                frame.Begin<TOptions>(ref writer);
            }
        }
        finally
        {
            if (rental is not null)
                ArrayPool<Frame>.Shared.Return(rental, true);
        }
    }

    /// <summary>Tracks either a sequence of source patches or an edited container's ordered slots.</summary>
    private struct Frame
    {
        private readonly LuminJsonContainer _container;
        private readonly int _version;
        private readonly int _count;
        private int _index;
        private int _offset;

        /// <summary>Checks both structural edits and newly materialized sparse slots.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal readonly void CheckUnchanged()
        {
            _container.CheckVersion(_version);
            if (_container.SlotCount != _count)
                LuminPackExceptionHelper.ThrowInvalidOperationException("JSON children changed during writing.");
        }

        /// <summary>Captures the original slot order before any output callbacks.</summary>
        /// <param name="container">A changed object or array.</param>
        internal Frame(LuminJsonContainer container)
        {
            _container = container;
            _version = container.Version;
            _count = container.SlotCount;
            _index = 0;
            _offset = 0;
        }

        /// <summary>Begins an ordinary container or an exact range replacement.</summary>
        /// <typeparam name="TOptions">The active profile.</typeparam>
        /// <param name="writer">The destination.</param>
        internal void Begin<TOptions>(ref LuminPackJsonWriter writer) where TOptions : struct, ILuminPackOptions
        {
            if (!_container.Expanded)
            {
                var source = _container.Source;
                _offset = source.Document.At(source.Index).Start;
                writer.BeginDocumentPatch<TOptions>();
            }
            else if (_container is LuminJsonObject)
                writer.WriteObjectStart<TOptions>();
            else
                writer.WriteArrayStart<TOptions>();
        }

        /// <summary>Writes through the next nested edit or the end of this frame.</summary>
        /// <typeparam name="TOptions">The active profile.</typeparam>
        /// <param name="writer">The destination.</param>
        /// <returns>The edited child to traverse, or null when the frame is complete.</returns>
        internal LuminJsonContainer? WriteNext<TOptions>(ref LuminPackJsonWriter writer)
            where TOptions : struct, ILuminPackOptions
        {
            var source = _container.Source;
            while (true)
            {
                CheckUnchanged();
                if (_index == _count)
                    break;
                var slot = _container.SlotAt(_index++);
                var node = slot.Node;
                if (!_container.Expanded)
                {
                    if (!node!.Changed && node.Source.Index == slot.Row && node.Source.Document == source.Document)
                        continue;
                    var original = source.Document.At(slot.Row);
                    writer.WriteDocumentSlice<TOptions>(source.Document, _offset, original.Start - _offset);
                    writer.IsFirstElement = true;
                    _offset = original.Start + original.Length;
                }
                else if (_container is LuminJsonObject)
                {
                    if (slot.Key is not null)
                        writer.WritePropertyName<TOptions>(slot.Key);
                    else
                    {
                        new LuminJsonElement(source.Document, slot.Row - 1).WriteTo<TOptions>(ref writer);
                        writer.WriteByteRaw<TOptions>((byte)':');
                        writer.IsFirstElement = true;
                    }
                }

                if (node is null)
                    new LuminJsonElement(source.Document, slot.Row).WriteTo<TOptions>(ref writer);
                else if (!node.Changed)
                    node.Source.WriteTo<TOptions>(ref writer);
                else if (node is LuminJsonValue value)
                    value.WriteScalar<TOptions>(ref writer);
                else
                    return (LuminJsonContainer)node;
            }

            if (!_container.Expanded)
            {
                var row = source.Document.At(source.Index);
                writer.WriteDocumentSlice<TOptions>(source.Document, _offset, row.Start + row.Length - _offset);
                writer.Depth--;
                writer.IsFirstElement = false;
            }
            else if (_container is LuminJsonObject)
                writer.WriteObjectEnd<TOptions>();
            else
                writer.WriteArrayEnd<TOptions>();
            return null;
        }
    }
}
