using System;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared binary and JSON formatter owner of one closed <c>HashSet&lt;T&gt;</c> of raw scalars.</summary>
/// <remarks>The members mirror the legacy hash-set operations. The binary write copies the live entries through the shared raw
/// kernel. The binary read creates a presized set and rebuilds its buckets in entry order. Fixed callback-free elements
/// can build the buckets while loading the entries. An empty payload reuses and clears a non-null destination.</remarks>
internal static class HashSetOwnerFile
{
    private static readonly EnumerableOwnerSpec Spec = CreateSetSpec(allowStringRefill: true);

    /// <summary>Selects a per-element read when the enclosing root checks each string.</summary>
    /// <param name="allowStringRefill">Whether the shared string loop can consume the payload.</param>
    /// <returns>The set operations for the requested input policy.</returns>
    private static EnumerableOwnerSpec CreateSetSpec(bool allowStringRefill) =>
        new EnumerableOwnerSpec(Write, c => Read(c, allowStringRefill), "value.Add(item);",
            jsonBefore: PrepareJson, readInlining: "NoInlining", outlineJson: true);

    /// <summary>Exposes individual string reads to the enclosing root's quota projection.</summary>
    /// <param name="set">The shared owner catalog.</param>
    /// <param name="fact">The closed string set.</param>
    /// <returns>The projectable binary read body.</returns>
    internal static string RenderInputRead(SharedFormatterSet set, SequenceOwnerFact fact) =>
        EnumerableOwnerTemplate.Render(set, fact, GeneratedOperations.BinaryRead, CreateSetSpec(allowStringRefill: false));

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, Spec, nonEmptyRawHeaderBytes: sizeof(int), directRawWrite: WriteDirect);

    /// <summary>Uses a bounded structural hint to size a fresh set before reading its first element.</summary>
    /// <param name="c">The JSON owner being emitted.</param>
    private static void PrepareJson(EnumerableOwnerContext c)
    {
        var w = c.W;
        w.Line("if (value is null)");
        if (c.Supports("HashSetJsonCapacity"))
        {
            w.Open();
            w.Line("int capacity = global::LuminPack.Core.LuminPackJsonReader.CanStageCollection<TLuminProfile>()");
            w.Line("    ? reader.GetArrayCapacityHint<TLuminProfile>(128) : 0;");
            w.Line("value = new " + c.Sequence + "((uint)capacity <= 4096u ? capacity : 0);");
            ReadFreshJsonStrings(c, "value");
            w.Close();
        }
        else
            w.Indented(() => w.Line("value = new " + c.Sequence + "();"));
        w.Line("else");
        w.Indented(() => w.Line("value.Clear();"));
    }

    /// <summary>Lets the runtime check a presized string set against the shared key index.</summary>
    /// <param name="c">The current set or interface formatter.</param>
    /// <param name="target">The concrete set, private until completion for an interface.</param>
    internal static void ReadFreshJsonStrings(EnumerableOwnerContext c, string target)
    {
        if (!c.Text || !c.Supports("JsonStringSetRefill"))
            return;
        var w = c.W;
        w.Line("if (global::LuminPack.Code.LuminPackMarshal.TryReadJsonStringSet<TLuminProfile>(");
        w.Line("    ref reader, " + target + ", true) is { } prepared)");
        w.Open();
        w.Line("value = prepared;");
        w.Line("return;");
        w.Close();
    }

    /// <summary>Writes a nonempty or empty raw set to its fixed destination without copying writer state.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void WriteDirect(EnumerableOwnerContext c)
    {
        var w = c.W;
        w.Line("if (writer.Owner is null && input is not null)");
        w.Open();
        WriteRaw(c, "writer", "input");
        w.Line("return;");
        w.Close();
    }

    /// <summary>Handles write for <c>HashSetOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Write(EnumerableOwnerContext c)
    {
        if (c.NativeNullableElement && c.Supports("WriteNullableHashSetRaw"))
        {
            c.W.Line("global::LuminPack.Code.LuminPackMarshal.WriteNullableHashSetRaw(ref operationState, value);");
            return;
        }
        // The raw kernel needs unmanaged elements; strings are counted while the set is enumerated.
        if (c.Counted)
        {
            bool stringStorage = c.Text && c.Supports("StringSetWriter");
            bool entryStorage = c.Forwarded && c.Supports("HashSetTraversal");
            if (stringStorage)
            {
                c.W.Line("if (" + "default(TLuminProfile).SupportsUtf16Runs()" +
                    " && global::LuminPack.Code.LuminPackMarshal.TryWriteStringSet<TLuminProfile>(ref operationState, value))");
                c.W.Indented(() => c.W.Line("goto operationComplete_RootWrite;"));
            }
            if (entryStorage)
                WriteEntries(c, "value", c.VariableSetElement());
            if (entryStorage || stringStorage)
                c.CountedWriteFallback("value");
            else
                c.CountedWrite("value");
            return;
        }
        WriteRaw(c, "operationState", "value");
    }

    /// <summary>Writes checked live entries, retaining the enumerator's behavior across callbacks.</summary>
    /// <param name="c">The element formatter and output context.</param>
    /// <param name="source">The exact or checked framework set expression.</param>
    /// <param name="record">The eligible variable-width element, if any.</param>
    internal static void WriteEntries(EnumerableOwnerContext c, string source, PayloadRenderModel? record)
    {
        var w = c.W;
        w.Line("if (global::LuminPack.Code.LuminPackMarshal.TryGetHashSetTraversal(" + source + ", out var view))");
        w.Open();
        w.Line("int version = view._version;");
        w.Line("int expected = " + source + ".Count;");
        w.Line("operationState.EnsureAdditionalCapacity(sizeof(int));");
        w.Line("int position = operationState.Position;");
        w.Line("operationState.WriteCollectionHeader(expected);");
        w.Line("int written = 0;");
        if (record != null)
        {
            // No user code runs in the dense prefix. Commit it before a growth or profile fallback,
            // then resume with the live version check even when the last record filled the window.
            w.Line("if (global::System.Runtime.CompilerServices.Unsafe.SizeOf<global::System.IntPtr>() == 8 && " + BinaryEmitter.Utf16RecordProfiles(w, "TLuminProfile") +
                " && view._version == version && view._count == expected && view._freeCount == 0)");
            w.Open();
            w.Line("ref byte cursor = ref operationState.Cursor;");
            w.Line("var entries = view._entries;");
            w.Line("while (written < expected)");
            w.Open();
            w.Line("ref byte next = ref TryWriteRecord(ref operationState, ref cursor, operationState.RecordRoom(ref cursor), entries[written].Value);");
            w.Line("if (" + c.Memory + ".IsNullRef(ref next)) break;");
            w.Line("cursor = ref next;");
            w.Line("written++;");
            w.Close();
            w.Line("operationState.Cursor = ref cursor;");
            BinaryObjectWindow.WriteVariableHelper(w, record, c.Scalar);
            w.Close();
        }
        var window = record == null ? c.ObjectWindow : null;
        if (window != null)
        {
            w.Line("if (operationState.RecordRoom() >= (long)expected * " + window.Width + ")");
            w.Open();
            w.Line("ref byte cursor = ref operationState.Cursor;");
            WriteLiveEntries(w, () =>
            {
                w.Line("if (written == expected)");
                w.Indented(() => w.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();"));
                window.WriteItem(w);
                w.Line("written++;");
            });
            w.Line("operationState.Cursor = ref cursor;");
            w.Close();
            w.Line("else");
        }
        WriteLiveEntries(w, () =>
        {
            c.WriteElement("item");
            w.Line("written++;");
        }, resume: record != null);
        // Remove and Clear can succeed without invalidating a modern HashSet enumerator.
        w.Line("if (written != expected) operationState.EndCollection(position, written);");
        w.Line("operationState.CheckBuffer();");
        w.Line("goto operationComplete_RootWrite;");
        w.Close();
    }

    /// <summary>Writes each live item in the checked layout view's current enumeration order.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="writeItem">Emits the original element operation for the captured item.</param>
    /// <param name="resume">Whether to skip the prefix of dense records already written.</param>
    internal static void WriteLiveEntries(CodeWriter w, Action writeItem, bool resume = false)
    {
        w.Line("for (int index = " + (resume ? "written" : "0") + "; ; index++)");
        w.Open();
        w.Line("if (version != view._version)");
        w.Indented(() => w.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();"));
        w.Line("if (index >= view._count) break;");
        w.Line("ref var entry = ref view._entries[index];");
        w.Line("if (entry.Next < -1) continue;");
        w.Line("var item = entry.Value;");
        writeItem();
        w.Close();
    }

    /// <summary>Writes raw.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="state">The current operation state.</param>
    /// <param name="value">The value to process.</param>
    private static void WriteRaw(EnumerableOwnerContext c, string state, string value) =>
        c.W.Line("global::LuminPack.Code.LuminPackMarshal." + (c.Supports("SmallHashSetWrite") ? "WriteSmallHashSetRaw" : "WriteHashSetRaw") +
            "(ref " + state + ", " + value + ");");

    /// <summary>Handles read for <c>HashSetOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="allowStringRefill">Whether the shared string loop can consume the payload.</param>
    private static void Read(EnumerableOwnerContext c, bool allowStringRefill)
    {
        var w = c.W;
        w.Line("if (length == 0)");
        w.Open();
        w.Line("value ??= new " + c.Sequence + "(0);");
        w.Line("value.Clear();");
        w.Line("goto operationComplete_RootRead;");
        w.Close();
        w.Blank();
        if (c.HashSetRefill && !c.Counted && c.Supports("RetainIntegerSet"))
        {
            w.Line("if (value is not null && global::LuminPack.Code.LuminPackMarshal.TryRetainIntegerSet(ref operationState, value, length))");
            w.Indented(() => w.Line("goto operationComplete_RootRead;"));
        }
        if (allowStringRefill && c.HashSetRefill && c.Text && c.Supports("StringSetRefill"))
        {
            w.Line("if (global::LuminPack.Code.LuminPackMarshal.TryRefillStringSet<TLuminProfile>(ref operationState, value, length))");
            w.Indented(() => w.Line("goto operationComplete_RootRead;"));
        }
        bool nativeBlock = c.NativeNullableElement && c.Supports("ReadNullableHashSetRaw");
        if (nativeBlock)
            c.ValidateNativeNullableElements();
        w.Line(c.HashSetRefill
            ? "value = global::LuminPack.Code.LuminPackCollectionAccess.PrepareHashSetForRefill(value, length);"
            : "value = new " + c.Sequence + "(length);");
        w.Blank();
        if (allowStringRefill && c.HashSetRefill && c.Text && c.Supports("PreparedStringSet"))
        {
            w.Line("if (length >= 8 && global::LuminPack.Code.LuminPackMarshal.TryReadPreparedStringSet<TLuminProfile>(ref operationState, value, length))");
            w.Indented(() => w.Line("goto operationComplete_RootRead;"));
        }
        if (nativeBlock || !c.Counted && c.Supports("ReadRawHashSet"))
        {
            string method = c.NativeNullableElement ? "ReadNullableHashSetRaw" : "ReadRawHashSet";
            w.Line("global::LuminPack.Code.LuminPackMarshal." + method + "(ref operationState, value, length);");
            return;
        }
        w.Line("var setView = global::LuminPack.Code.LuminPackMarshal.GetHashSetView(value);");
        w.Line("ref var entryRef = ref global::LuminPack.Code.LuminPackMarshal.GetArrayReference(setView._entries);");
        w.Line("int index = 0;");
        w.Line("do");
        w.Open();
        w.Line("ref var entry = ref " + c.Memory + ".Add(ref entryRef, (nint)(uint)index);");
        c.ReadElement("entry.Value");
        w.Close();
        w.Line("while (++index < length);");
        w.Blank();
        w.Line("global::LuminPack.Code.LuminPackMarshal.RebuildHashSetBuckets(setView, length);");
    }
}
