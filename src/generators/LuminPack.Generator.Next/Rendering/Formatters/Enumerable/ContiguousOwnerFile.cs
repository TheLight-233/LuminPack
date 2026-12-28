using System;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;
/// <summary>The storage API of a contiguous framework container.</summary>
internal enum ContiguousShape
{
    Array,
    List,
    ImmutableArray,
    Memory,
    ReadOnlyMemory,
    ArraySegment,
    ReadOnlySequence,
}

/// <summary>Renders contiguous containers using their element storage contract and static element formatter.</summary>
internal static class ContiguousOwnerFile
{
    // Keep the optimized statement and its checked projection together. The input
    // renderer redirects the exposed span read to the enclosing root's string policy.
    internal const string ChangedStringsKernel = "changed = reader.ReadChangedUtf16LengthStrings(prior, i, decoded);";
    internal const string ChangedStringsFallback = "changed = prior.ToArray(); changed[i] = decoded!; " +
        "reader.ReadStrings<TLuminProfile>(new global::System.Span<string>(changed).Slice(i + 1));";

    private const string Marshal = "global::LuminPack.Code.LuminPackMarshal";
    private const string WriterType = "global::LuminPack.Core.LuminPackWriter";
    private const string Unsafe = "global::System.Runtime.CompilerServices.Unsafe";
    private const string MemoryMarshal = "global::System.Runtime.InteropServices.MemoryMarshal";
    /// <summary>Renders one closed contiguous family without constraining its element category.</summary>
    /// <param name = "set">The shared formatter publication facts.</param>
    /// <param name = "model">The normalized formatter or storage contract.</param>
    /// <param name = "operations">The binary and JSON operations to publish.</param>
    /// <param name = "shape">The shape used by this operation.</param>
    /// <returns>The generated source or selected source-ready name.</returns>
    /// <param name="checkedUnion">The fresh Union element read under the enclosing root's limits, if supplied.</param>
    internal static string Render(SharedFormatterSet set, FormatterModel model, GeneratedOperations operations, ContiguousShape shape,
        PayloadRenderModel? checkedUnion = null)
    {
        FormatterModel element = model.Arguments[0];
        PayloadRenderModel? variable = null;
        BinaryObjectWindow? window = (operations & GeneratedOperations.BinaryWrite) != 0
            ? BinaryObjectWindow.Create(set, model, element, out variable) : null;
        string suffix = ReadableTypeName.Of(GeneratedNames.PayloadKey(model.Type));
        bool reference = shape is ContiguousShape.Array or ContiguousShape.List;
        // Only a concrete flat element can inline its entire state-accessing read path.
        var slotRecord = reference && (operations & GeneratedOperations.BinaryRead) != 0 &&
            element is { OrdinaryObject: true, Payload: RecordModel record } && set.Options?.Net8 == true
            ? window?.Record ?? variable ?? RenderModelFactory.Create(record, set.Options) : null;
        bool localRead = slotRecord != null && DirectInlining.FlatRecord(slotRecord, read: true);
        // Lists and arrays can use the local Union case plans. Fresh lists also have a separate allocation loop.
        PayloadRenderModel? freshUnion = checkedUnion ?? (element.Definition != FormatterDefinitions.GenericUnion &&
            element.Payload is UnionModel union && set.Options != null && set.Options.Net8
            ? RenderModelFactory.Create(union, set.Options) : null);
        if (freshUnion is { UnionRoot: false })
            freshUnion = null;
        // Let the caller inline a local Union traversal so nested lists can share writer
        // state with the enclosing record. Checked and indirect dispatch keep their boundary.
        bool localUnion = reference && checkedUnion == null && freshUnion != null;
        bool scalarElements = shape == ContiguousShape.ReadOnlySequence;
        // A sequence of reference-free elements writes its count first and copies each segment's storage, as the original did.
        bool rawSequence = scalarElements && element.RawCollection && element.Layout == null;
        bool raw = element.RawCollection && !scalarElements;
        FormatterStorageModel? layout = scalarElements ? null : element.Layout;
        NullableCollectionEmitter? nullableBlock = scalarElements ? null : NullableCollectionEmitter.For(element, "LuminRoots_" + suffix);
        string empty = reference ? "null" : "default";
        string absent = shape switch
        {
            ContiguousShape.Array or ContiguousShape.List => "value is null",
            ContiguousShape.ImmutableArray => "value.IsDefault",
            ContiguousShape.ArraySegment => "value.Array is null",
            _ => "false",
        };
        string span = shape switch
        {
            ContiguousShape.List => Marshal + ".GetListSpan(value)",
            ContiguousShape.Array => "new global::System.ReadOnlySpan<" + element.Type + ">(value)",
            ContiguousShape.ArraySegment => "new global::System.ReadOnlySpan<" + element.Type + ">(value.Array, value.Offset, value.Count)",
            ContiguousShape.ImmutableArray => "value.AsSpan()",
            _ => "value.Span",
        };
        bool measure = element.RawCollection && layout == null && shape is
            (ContiguousShape.Memory or ContiguousShape.ReadOnlyMemory or ContiguousShape.ArraySegment);
        return SpecialOwnerFile.Render(set, operations, suffix, model.Type, reference, BinaryWrite, BinaryRead, JsonWrite, JsonRead, w =>
        {
            if (nullableBlock != null)
                nullableBlock.Support(w, (operations & GeneratedOperations.BinaryRead) != 0);
            else if (layout != null)
                FormatterStorageEmitter.Support(w, layout);
        }, compressedEntries: shape is ContiguousShape.Array or ContiguousShape.List, outlineJson: true,
            outlineBinaryWrite: scalarElements || (!localUnion && !raw && layout == null && nullableBlock == null && element.Type != "string"),
            outlineBinaryRead: !raw && !rawSequence && layout == null && nullableBlock == null && element.Type != "string",
            binaryWriteEntries: measure ? MeasureRecord : null,
            jsonWriteRun: !scalarElements && JsonNumberRunWriter.Supports(set, model.Type, element.Type), optimizedRoots: true,
            // Let tiered compilation specialize the mix of new definitions and repeated identities.
            tierBinaryWrite: window?.Record.TrackReferences ?? BinaryTraversalTiering.PreferPgo(element.Type, element));

        void MeasureRecord(CodeWriter w)
        {
            string count = shape == ContiguousShape.ArraySegment ? "value.Count" : "value.Length";
            w.Line(w.Preserve);
            w.Line(w.MethodImpl("AggressiveInlining"));
            w.Line("internal static void MeasureRecord_" + suffix + "<TLuminProfile>(scoped ref global::LuminPack.Core.LuminPackEvaluator evaluator,");
            w.Line("    scoped ref " + model.Type + " value)");
            w.Line("    where TLuminProfile : struct, " + w.A("ILuminPackOptions"));
            w.Open();
            w.Line("evaluator.Add(checked(sizeof(int) + " + count + " * " + Unsafe + ".SizeOf<" + element.Type + ">()));");
            w.Close();
            w.Blank();
        }

        void NullWrite(CodeWriter w, bool json)
        {
            if (absent == "false")
                return;
            w.Line("if (" + absent + ")");
            w.Open();
            w.Line(json ? "writer.WriteNull<TLuminProfile>();" : "writer.EnsureAdditionalCapacity(4);");
            if (!json)
                w.Line("writer.WriteNullCollectionHeader();");
            w.Line("return;");
            w.Close();
        }

        void BinaryWrite(CodeWriter w, SpecialOwnerContext c)
        {
            NullWrite(w, false);
            if (rawSequence)
            {
                RawSequenceWrite(w);
                return;
            }
            if (shape == ContiguousShape.ReadOnlySequence)
            {
                w.Line("int countPosition = writer.BeginCollection();");
                w.Line("int count = 0;");
                w.Line("var position = value.Start;");
                w.Line("while (value.TryGet(ref position, out var memory))");
                w.Open();
                if (element.Type == "string" && model.Supports("WriteCheckedStringSpan"))
                {
                    w.Line("var items = memory.Span;");
                    w.Line("writer.WriteCheckedStrings<TLuminProfile>(items);");
                    w.Line("count += items.Length;");
                }
                else
                {
                    w.Line("var items = memory.Span;");
                    w.Line("int length = items.Length;");
                    w.Line("if (length != 0)");
                    w.Open();
                    window?.Write(w, "writer", "items", "length", "continue;", segment: true);
                    w.Line("ref var current = ref " + MemoryMarshal + ".GetReference(items);");
                    w.Line("do");
                    w.Open();
                    w.Line("var item = current;");
                    w.Line("count++;");
                    FormatterElementEmitter.WriteCollectionElement(w, set, element, "item");
                    w.Line("if (--length == 0) break;");
                    w.Line("current = ref " + Unsafe + ".Add(ref current, 1);");
                    w.Close();
                    w.Line("while (true);");
                    w.Close();
                }
                w.Close();
                w.Line("writer.EndCollection(countPosition, count);");
                w.Line("writer.CheckBuffer();");
                return;
            }

            w.Line("global::System.ReadOnlySpan<" + element.Type + "> items = " + span + ";");
            if (raw)
            {
                w.Line("writer.Write<" + element.Type + ">(items, items.Length);");
                return;
            }
            if (nullableBlock != null)
            {
                nullableBlock.WriteCollection(w, "writer", "items");
                w.Line("writer.CheckBuffer();");
                return;
            }

            w.Line("writer.EnsureAdditionalCapacity(4);");
            w.Line("writer.WriteCollectionHeader(items.Length);");
            if (layout != null)
            {
                w.Line("writer.EnsureAdditionalCapacity(" + FormatterStorageEmitter.Width(layout, "items.Length") + ");");
                FormatterStorageEmitter.Payload(w, layout, Unsafe + ".AsRef(in " + MemoryMarshal + ".GetReference(items))", "items.Length", true);
            }
            else if (element.Type == "string")
                w.Line("writer.WriteStrings<TLuminProfile>(items);");
            else
            {
                w.Line("int length = items.Length;");
                w.Line("if (length != 0)");
                w.Open();
                window?.Write(w, "writer", "items", "length", "return;");
                bool unionWindow = localUnion && UnionEmitter.WriteFixedWindow(freshUnion!, w);
                bool localCases = localUnion && !unionWindow && model.Supports("BinaryObjectWindow");
                bool framed = localCases && UnionEmitter.HasFramedWriters(freshUnion!);
                var recordWindow = localCases && set.Options is { PointerCursor: false, SpanCursor: false } &&
                    UnionEmitter.CanWriteVariableCases(freshUnion!) ? freshUnion : reference ? variable : null;
                if (recordWindow != null)
                    VariableWindow(w, recordWindow);
                bool hasPrefix = unionWindow || recordWindow != null;
                if (hasPrefix)
                {
                    w.Line("WriteRemaining(ref writer, items);");
                    w.Line(w.MethodImpl("NoInlining"));
                    w.Line("static void WriteRemaining(scoped ref " + WriterType + " writer, scoped global::System.ReadOnlySpan<" + element.Type + "> items)");
                    w.Open();
                    w.Line("int length = items.Length;");
                }
                // Growth can release the caller's old storage before a later element throws.
                w.Line("ref var current = ref " + MemoryMarshal + ".GetReference(items);");
                w.Line("do");
                w.Open();
                if (framed)
                {
                    // The payload keeps its original writer state and growth checks. Only the tag is reserved here.
                    w.Line("if (writer.RecordRoom() < 4 || !WriteAvailable(ref writer, current))");
                    w.Indented(() => w.Line("WriteOther(ref writer, in current);"));
                }
                else
                    FormatterElementEmitter.Write(w, set, element, "current");
                w.Line("if (--length == 0) break;");
                w.Line("current = ref " + Unsafe + ".Add(ref current, 1);");
                w.Close();
                w.Line("while (true);");
                if (framed)
                {
                    UnionEmitter.WriteFramedCases(freshUnion!, w);
                    w.Line(w.MethodImpl("NoInlining"));
                    w.Line("static void WriteOther(scoped ref " + WriterType + " writer, scoped in " + element.Type + " current)");
                    w.Open();
                    FormatterElementEmitter.Write(w, set, element, "current");
                    w.Close();
                }
                if (hasPrefix)
                    w.Close();
                w.Close();
            }

            w.Line("writer.CheckBuffer();");
        }

        void VariableWindow(CodeWriter w, PayloadRenderModel record)
        {
            w.Line("int room = writer.RecordRoom();");
            w.Line("if (global::System.Runtime.CompilerServices.Unsafe.SizeOf<global::System.IntPtr>() == 8 && " + BinaryEmitter.Utf16RecordProfiles(w, "TLuminProfile") + " && room > 0)");
            w.Open();
            w.Line("ref byte cursor = ref writer.Cursor;");
            w.Line("ref byte limit = ref " + Unsafe + ".Add(ref cursor, room);");
            w.Line("ref var first = ref " + MemoryMarshal + ".GetReference(items);");
            w.Line("int index = 0;");
            w.Line("do");
            w.Open();
            w.Line("ref byte next = ref TryWriteRecord(ref writer, ref cursor, room, " + Unsafe + ".Add(ref first, (nint)(uint)index));");
            w.Line("if (" + Unsafe + ".IsNullRef(ref next)) break;");
            w.Line("cursor = ref next;");
            w.Line("room = (int)" + Unsafe + ".ByteOffset(ref cursor, ref limit);");
            w.Close();
            w.Line("while (++index < items.Length);");
            // Publish before a checked writer can grow, invoke a registered case or throw.
            w.Line("writer.Cursor = ref cursor;");
            w.Line("if (index == items.Length) return;");
            w.Line("items = items.Slice(index);");
            w.Close();
            BinaryObjectWindow.WriteVariableHelper(w, record, element.Type);
        }

        void RawSequenceWrite(CodeWriter w)
        {
            string t = element.Type;
            w.Line(WriterType + " operationState = default;");
            w.Line(WriterType + " operationStateFallback = default;");
            w.Line("writer.CopyTo(ref operationState);");
            w.Line("int count = checked((int)value.Length);");
            w.Line("operationState.EnsureAdditionalCapacity(4);");
            w.Line("operationState.Write(count);");
            w.Line("if (value.IsSingleSegment)");
            w.Open();
            w.Line("global::System.ReadOnlySpan<" + t + "> span = value.FirstSpan;");
            w.Line("if (!span.IsEmpty)");
            w.Open();
            w.Line("if (" + MemoryMarshal + ".AsBytes(span).Overlaps(operationState.Buffer))");
            w.Open();
            w.Line("operationState.CopyTo(ref operationStateFallback);");
            w.Line("WriteOverlappingSequenceSegment(ref operationStateFallback, span);");
            w.Line("operationStateFallback.CopyTo(ref operationState);");
            w.Close();
            w.Line("else");
            w.Open();
            w.Line("int bytes = checked(span.Length * " + Unsafe + ".SizeOf<" + t + ">());");
            w.Line("operationState.EnsureAdditionalCapacity(bytes);");
            w.Line("operationState.Write(ref " + Unsafe + ".As<" + t + ", byte>(ref " + MemoryMarshal + ".GetReference(span)), bytes);");
            w.Close();
            w.Close();
            w.Close();
            w.Line("else");
            w.Open();
            w.Line("operationState.CopyTo(ref operationStateFallback);");
            w.Line("WriteRawSequenceSegments(ref operationStateFallback, value);");
            w.Line("operationStateFallback.CopyTo(ref operationState);");
            w.Close();
            w.Line("operationState.CheckBuffer();");
            w.Line("operationState.CopyTo(ref writer);");
            w.Blank();
            // An overlapping source is written element by element, so a reallocation never reads released storage.
            w.Line("[global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]");
            w.Line("static void WriteOverlappingSequenceSegment(ref " + WriterType + " target, global::System.ReadOnlySpan<" + t + "> items)");
            w.Open();
            w.Line(WriterType + " state = default;");
            w.Line("target.CopyTo(ref state);");
            w.Line("long capacity = items.Length * ((long)" + Unsafe + ".SizeOf<" + t + ">());");
            w.Line("if (state.TryEnsureCapacity(capacity))");
            w.Open();
            w.Line("foreach (var item in items)");
            w.Open();
            w.Line("var copy = item;");
            w.Line("state.Write(in copy);");
            w.Close();
            w.Close();
            w.Line("else");
            w.Open();
            w.Line("foreach (var item in items)");
            w.Open();
            w.Line("state.CheckBuffer();");
            w.Line("var copy = item;");
            w.Line("state.Write(in copy);");
            w.Close();
            w.Close();
            w.Line("state.CopyTo(ref target);");
            w.Close();
            w.Blank();
            w.Line("[global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]");
            w.Line("static void WriteRawSequenceSegments(ref " + WriterType + " target, " + model.Type + " sequence)");
            w.Open();
            w.Line("foreach (var memory in sequence)");
            w.Open();
            w.Line("global::System.ReadOnlySpan<" + t + "> segment = memory.Span;");
            w.Line("if (segment.IsEmpty)");
            w.Line("    continue;");
            w.Line("if (" + MemoryMarshal + ".AsBytes(segment).Overlaps(target.Buffer))");
            w.Open();
            w.Line("WriteOverlappingSequenceSegment(ref target, segment);");
            w.Line("continue;");
            w.Close();
            w.Line("int segmentBytes = checked(segment.Length * " + Unsafe + ".SizeOf<" + t + ">());");
            w.Line("target.EnsureAdditionalCapacity(segmentBytes);");
            w.Line("target.Write(ref " + Unsafe + ".As<" + t + ", byte>(ref " + MemoryMarshal + ".GetReference(segment)), segmentBytes);");
            w.Close();
            w.Close();
        }

        void BinaryRead(CodeWriter w, SpecialOwnerContext c)
        {
            if (rawSequence)
            {
                string t = element.Type;
                w.Line("int length = reader.ReadLength(" + Unsafe + ".SizeOf<" + t + ">());");
                w.Line("if (length < 0)");
                w.Open();
                w.Line("value = default;");
                w.Line("return;");
                w.Close();
                w.Line("var array = " + Marshal + ".AllocateUninitializedArray<" + t + ">(length);");
                string firstElement = set.Options?.Net8 == true
                    ? MemoryMarshal + ".GetArrayDataReference(array)"
                    : Marshal + ".GetNotNullArrayReference(array)";
                w.Line("if (length != 0)");
                w.Line("    reader.Read(" + Marshal + ".CreateSpan(ref " + Unsafe + ".As<" + t +
                    ", byte>(ref " + firstElement + "), unchecked(length * " + Unsafe + ".SizeOf<" + t + ">())));");
                w.Line("value = new " + model.Type + "(array);");
                return;
            }
            string minimum = raw || scalarElements && element.NativeNullableElement
                ? Unsafe + ".SizeOf<" + element.Type + ">()"
                : layout != null || nullableBlock != null ? "0" : FormatterElementEmitter.Minimum(element);
            BinaryEmitter.UnionCaseRead[]? fixedUnionReads = null;
            if (shape == ContiguousShape.List && freshUnion != null)
            {
                fixedUnionReads = UnionEmitter.PlanFixedReads(freshUnion, w);
                // The original fresh Union loop: a new list reads into its fresh storage array and expands the dispatch per element.
                w.Line("var existingList = value;");
                w.Line("if (existingList is null)");
                w.Open();
                w.Line("int freshLength = reader.ReadLength(" + minimum + ");");
                w.Line("if (freshLength < 0)");
                w.Indented(() => w.Line("return;"));
                w.Line("var freshItems = reader.CreateFreshListArray<" + element.Type + ">(freshLength, out value);");
                // Keep the checked input window in locals through allocating fixed cases. Publish the
                // tag before construction and the payload cursor before storing each completed element.
                bool freshWindow = localUnion && !freshUnion.UnionReferenced &&
                    UnionEmitter.UseFixedSlotLoop(freshUnion, Array.TrueForAll(fixedUnionReads, static read => read.SharedBlock.HasValue));
                w.Line("if (freshLength != 0)");
                w.Open();
                if (freshWindow)
                {
                    w.Line(w.A("LuminPackReader") + " freshReader = default;");
                    w.Line("reader.CopyTo(ref freshReader);");
                }
                w.Line("ref var first = ref " + Marshal + ".GetNotNullArrayReference(freshItems);");
                w.Line("int i = 0;");
                w.Line("do");
                w.Open();
                w.Line(element.Type + " item = default!;");
                string listSlot = Unsafe + ".Add(ref first, (nint)(uint)i)";
                UnionEmitter.FreshElementRead(freshUnion, w, "item", "freshEnd", fixedReads: fixedUnionReads,
                    listSlot: listSlot, freshWindow: freshWindow);
                w.Line("freshEnd:");
                if (freshWindow)
                    w.Line("reader.Cursor = ref freshReader.Cursor;");
                w.Line(listSlot + " = item;");
                w.Close();
                w.Line("while (++i < freshLength);");
                w.Close();
                w.Line("return;");
                w.Close();
                w.Blank();
            }
            w.Line("int length = reader.ReadLength(" + minimum + ");");
            w.Line("if (length < 0)");
            w.Open();
            w.Line("value = " + empty + ";");
            w.Line("return;");
            w.Close();
            if (nullableBlock != null)
                nullableBlock.Validate(w, "reader", "length");
            else if (layout != null)
                FormatterStorageEmitter.Validate(w, layout, "length");
            bool directRawSlice = raw && element.Type != "bool" &&
                shape is ContiguousShape.Memory or ContiguousShape.ArraySegment;
            if (set.Options?.Net8 == true && shape == ContiguousShape.ImmutableArray && element.Type == "string")
                ReadImmutableStrings(w, json: false);
            // The fresh Union branch returned above. Keep its non-null list in a local across the length check.
            if (fixedUnionReads != null)
                w.Line("var items = " + Marshal + ".GetListSpan(existingList, length);");
            else
                Prepare(w, directRawSlice);

            // Array preparation has already selected exact storage. Keep the element call for
            // projected reads so the enclosing input policy can redirect it to its checked copy.
            if (shape == ContiguousShape.Array && checkedUnion == null &&
                freshUnion is { UnionReferenced: false, Rejection: null, TypeParameters.Length: 0 })
                fixedUnionReads = UnionEmitter.PlanFixedReads(freshUnion, w);
            if (raw)
            {
                // The exact slice or new array proves the destination; ReadLength has checked the complete byte width.
                string destination = directRawSlice
                    ? Unsafe + ".Add(ref " + Marshal + ".GetNotNullArrayReference(array!), (nint)(uint)start)"
                    : MemoryMarshal + ".GetReference(items)";
                string arithmetic = directRawSlice ? "unchecked" : "checked";
                string target = Unsafe + ".As<" + element.Type + ", byte>(ref " + destination + ")";
                string bytes = arithmetic + "(length * " + Unsafe + ".SizeOf<" + element.Type + ">())";
                w.Line("if (length != 0) reader.Read(" + Marshal + ".CreateSpan(ref " + target + ", " + bytes + "));");
                if (element.Type == "bool")
                    w.Line("global::LuminPack.Security.LuminPackInputPolicy.CheckBooleans(items);");
            }
            else if (nullableBlock != null)
                nullableBlock.ReadCollection(w, "reader", "items");
            else if (layout != null)
                FormatterStorageEmitter.Payload(w, layout, MemoryMarshal + ".GetReference(items)", "length", false);
            else if (element.Type == "string")
            {
                if (set.Options?.Net8 == true && shape is ContiguousShape.ReadOnlyMemory or ContiguousShape.ReadOnlySequence)
                    ReadReadOnlyStringPrefix(w);
                w.Line("reader.ReadStrings<TLuminProfile>(items);");
            }
            // Keep variable cases out of the loop body except for small switches calling separate class readers.
            // Each arm has two calls (exact-type probe and payload read) within a sixteen-call expansion budget.
            else if (checkedUnion == null && freshUnion is { UnionReferenced: false } && fixedUnionReads != null &&
                (Array.Exists(fixedUnionReads, static read => read.SharedBlock.HasValue) ||
                 (freshUnion.TypeParameters.Length == 0 && freshUnion.UnionCases.Length is > 0 and <= 8 &&
                  Array.TrueForAll(freshUnion.UnionCases, static item => item.OwnEntry && item.Model?.IsStruct == false))))
                UnionEmitter.ReadContiguousSlots(freshUnion, w, fixedUnionReads);
            else
            {
                ReadSlots(w, json: false);
            }

            if (directRawSlice)
                w.Line("if (!reused) value = new " + model.Type + "(array!);");
            else
                Publish(w);
        }

        void ReadSeededString(CodeWriter w, bool json, string target, string seed, bool suffix = false)
        {
            if (json)
            {
                w.Line("string? " + target + " = " + seed + ";");
                w.Line("reader.Read<TLuminProfile>();");
                if (suffix)
                {
                    w.Line("if (changed is not null)");
                    w.Open();
                    w.Line("int taken = reader.ReadExistingStringRun<TLuminProfile>(new global::System.Span<string>(changed, i, length - i));");
                    w.Line("if (taken != 0) { i += taken - 1; continue; }");
                    w.Close();
                }
                w.Line(FormatterElementEmitter.Owner(set, element) + ".Read<TLuminProfile>(ref reader, ref " + target + ");");
            }
            else
                w.Line("string? " + target + " = reader.Read<TLuminProfile>(" + seed + ");");
        }

        void ReadImmutableStrings(CodeWriter w, bool json)
        {
            // Equal immutable strings can keep the original storage. A replacement is never published until
            // the full payload has been validated, including the JSON closing token.
            const string options = "global::LuminPack.Option.";
            const string profile = "typeof(TLuminProfile)";
            w.Line("if (!value.IsDefault && value.Length == length &&");
            if (json)
            {
                const string trusted = "global::LuminPack.Core.LuminPackJsonReader.CanStageCollection<TLuminProfile>(includeTokens: true)";
                w.Line(model.Supports("StrictJsonTextCandidate")
                    ? "    (" + trusted + " || global::LuminPack.Core.LuminPackJsonReader.IsBuiltInStrictJson<TLuminProfile>()))"
                    : "    " + trusted + ")");
            }
            else
            {
                w.Line("    (" + profile + " == typeof(" + options + "LuminPackUtf16LengthOptions) ||");
                w.Line("     " + profile + " == typeof(" + options + "LuminPackDefaultOptions) ||");
                w.Line("     " + profile + " == typeof(" + options + "LuminPackUtf8LengthOptions) ||");
                w.Line("     " + profile + " == typeof(" + options + "LuminPackUtf8TokenOptions) ||");
                w.Line("     " + profile + " == typeof(" + options + "LuminPackUtf16TokenOptions) ||");
                w.Line("     " + profile + " == typeof(" + options + "LuminPackUtf8VarIntOptions) ||");
                w.Line("     " + profile + " == typeof(" + options + "LuminPackUtf16VarIntOptions) ||");
                w.Line("     " + profile + " == typeof(" + options + "LuminPackFixedOptions<" + options + "LuminPackUtf16LengthOptions>) ||");
                w.Line("     " + profile + " == typeof(" + options + "LuminPackFixedOptions<" + options + "LuminPackDefaultOptions>)))");
            }
            w.Open();
            w.Line("var prior = value.AsSpan();");
            w.Line("string[]? changed = null;");
            string start = json && model.Supports("MatchJsonStringArray") ? "matched" : "0";
            w.Line("for (int i = " + start + "; i < length; i++)");
            w.Open();
            w.Line("string? previous = prior[i];");
            ReadSeededString(w, json, "decoded", "previous", json && model.Supports("ReadExistingJsonStrings"));
            if (json)
            {
                w.Line("if (global::System.Object.ReferenceEquals(decoded, previous)) continue;");
                w.Line("changed ??= prior.ToArray();");
            }
            else
            {
                // Keep short suffixes in the existing loop. The UTF-16 length reader can fill
                // longer suffixes directly while retaining the original strings as candidates.
                w.Line("if (changed is null)");
                w.Open();
                w.Line("if (global::System.Object.ReferenceEquals(decoded, previous)) continue;");
                w.Line("if (length - i > 8 || (length - i > 4 && decoded is not null && decoded.Length > 16))");
                w.Open();
                if (model.Supports("ReadChangedUtf16LengthStrings"))
                {
                    w.Line("if (" + profile + " == typeof(" + options + "LuminPackUtf16LengthOptions) ||");
                    w.Line("    " + profile + " == typeof(" + options + "LuminPackDefaultOptions) ||");
                    w.Line("    " + profile + " == typeof(" + options + "LuminPackFixedOptions<" + options + "LuminPackUtf16LengthOptions>) ||");
                    w.Line("    " + profile + " == typeof(" + options + "LuminPackFixedOptions<" + options + "LuminPackDefaultOptions>))");
                    w.Open();
                    w.Line(ChangedStringsKernel);
                    w.Line("break;");
                    w.Close();
                }
                w.Line(ChangedStringsFallback);
                w.Line("break;");
                w.Close();
                w.Line("changed = new string[length];");
                w.Line("if (i != 0) prior.Slice(0, i).CopyTo(changed);");
                w.Close();
            }
            w.Line("changed[i] = decoded!;");
            w.Close();
            if (json)
                w.Line("reader.ConsumeArrayEnd<TLuminProfile>();");
            w.Line("if (changed is not null) value = global::System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(changed);");
            w.Line("return;");
            w.Close();
        }

        void ReadReadOnlyStringPrefix(CodeWriter w, bool json = false)
        {
            // A checked first read cheaply rejects changing inputs before populating the remaining fresh slots.
            const string options = "global::LuminPack.Option.";
            const string test = "typeof(TLuminProfile) == typeof(global::LuminPack.Option.";
            w.Line("bool probe = " + test + "LuminPackUtf8LengthOptions) || " + test + "LuminPackUtf8TokenOptions)" + (json ? ";" : " ||"));
            if (!json)
            {
                w.Line("    " + test + "LuminPackUtf16TokenOptions) || " + test + "LuminPackUtf8VarIntOptions) ||");
                w.Line("    " + test + "LuminPackUtf16VarIntOptions);");
            }
            w.Line("if (length != 0 && (probe || " + test + "LuminPackUtf16LengthOptions) || " + test + "LuminPackDefaultOptions) ||");
            if (json)
                w.Line("    " + test + "LuminPackUtf16TokenOptions)) &&");
            else
            {
                w.Line("    " + test + "LuminPackFixedOptions<" + options + "LuminPackUtf16LengthOptions>) ||");
                w.Line("    " + test + "LuminPackFixedOptions<" + options + "LuminPackDefaultOptions>)) &&");
            }
            if (shape == ContiguousShape.ReadOnlyMemory)
            {
                w.Line("    value.Length == length &&");
                w.Line("    !" + MemoryMarshal + ".TryGetMemoryManager<string, global::System.Buffers.MemoryManager<string>>(value, out _) && " +
                    MemoryMarshal + ".TryGetArray(value, out var previous))");
            }
            else
            {
                w.Line("    global::System.Runtime.InteropServices.SequenceMarshal.TryGetArray(value, out var previous) &&");
                w.Line("    previous.Count == length)");
            }
            w.Open();
            w.Line("string? firstPrevious = previous.Array![previous.Offset];");
            ReadSeededString(w, json, "firstValue", "firstPrevious");
            w.Line("items[0] = firstValue!;");
            w.Line("int consumed = 1;");
            w.Line("bool matched = global::System.Object.ReferenceEquals(firstValue, firstPrevious);");
            // A common first item alone can make comparison of a changing UTF-8 suffix expensive.
            w.Line("while (probe && matched && consumed < length && consumed < 16)");
            w.Open();
            w.Line("string? old = previous.Array![previous.Offset + consumed];");
            ReadSeededString(w, json, "decoded", "old");
            w.Line("items[consumed++] = decoded!;");
            w.Line("matched = global::System.Object.ReferenceEquals(decoded, old);");
            w.Close();
            w.Line("items = items.Slice(consumed);");
            w.Line("if (matched && consumed < length)");
            w.Indented(() => w.Line("new global::System.ReadOnlySpan<string>(previous.Array, previous.Offset + consumed, length - consumed).CopyTo(items);"));
            if (json)
                w.Line("length -= consumed;");
            w.Close();
        }

        void Prepare(CodeWriter w, bool directRawSlice = false)
        {
            switch (shape)
            {
                case ContiguousShape.Array:
                    w.Line("if (value is null || value.Length != length || value.GetType() != typeof(" + model.Type + ")) value = " + Marshal + ".AllocateUninitializedArray<" + element.Type + ">(length);");
                    w.Line("var items = " + Marshal + ".CreateSpan(ref " + Marshal + ".GetNotNullArrayReference(value), length);");
                    break;
                case ContiguousShape.List:
                    w.Line("value ??= new " + model.Type + "(length);");
                    w.Line("var items = " + Marshal + ".GetListSpan(value, length);");
                    break;
                case ContiguousShape.Memory:
                    w.Line("bool reused = " + Marshal + ".TryGetExactArray(value, out var array, out var start, out var storageLength) && storageLength == length;");
                    w.Line("if (!reused)");
                    w.Open();
                    w.Line("array = " + Marshal + ".AllocateUninitializedArray<" + element.Type + ">(length);");
                    w.Line("start = 0;");
                    w.Close();
                    if (!directRawSlice)
                        w.Line("var items = new global::System.Span<" + element.Type + ">(array, start, length);");
                    break;
                case ContiguousShape.ArraySegment:
                    w.Line("var array = value.Array;");
                    w.Line("bool reused = array is not null && array.GetType() == typeof(" + ArrayType(element.Type) + ") && value.Count == length;");
                    w.Line("int start = reused ? value.Offset : 0;");
                    w.Line("if (!reused) array = " + Marshal + ".AllocateUninitializedArray<" + element.Type + ">(length);");
                    if (!directRawSlice)
                        w.Line("var items = new global::System.Span<" + element.Type + ">(array, start, length);");
                    break;
                case ContiguousShape.ImmutableArray:
                    w.Line("var array = " + Marshal + ".AllocateUninitializedArray<" + element.Type + ">(length);");
                    if (element.Type == "string")
                        w.Line("if (!value.IsDefault) value.AsSpan().Slice(0, global::System.Math.Min(value.Length, length)).CopyTo(array);");
                    w.Line("var items = " + Marshal + ".CreateSpan(ref " + Marshal + ".GetNotNullArrayReference(array), length);");
                    break;
                default:
                    w.Line("var array = " + Marshal + ".AllocateUninitializedArray<" + element.Type + ">(length);");
                    w.Line("var items = " + Marshal + ".CreateSpan(ref " + Marshal + ".GetNotNullArrayReference(array), length);");
                    break;
            }
        }

        void Publish(CodeWriter w)
        {
            switch (shape)
            {
                case ContiguousShape.ImmutableArray:
                    w.Line("#if NET8_0_OR_GREATER");
                    w.Line("value = global::System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(array);");
                    w.Line("#else");
                    w.Line("value = global::System.Collections.Immutable.ImmutableArray.Create<" + element.Type + ">();");
                    w.Line(Marshal + ".As<" + model.Type + ", global::LuminPack.Code.ImmutableArrayView<" + element.Type + ">>(ref value).array = array;");
                    w.Line("#endif");
                    break;
                case ContiguousShape.Memory:
                case ContiguousShape.ArraySegment:
                    w.Line("if (!reused) value = new " + model.Type + "(array!, start, length);");
                    break;
                case ContiguousShape.ReadOnlyMemory:
                case ContiguousShape.ReadOnlySequence:
                    w.Line("value = new " + model.Type + "(array);");
                    break;
            }
        }

        void JsonWrite(CodeWriter w, SpecialOwnerContext c)
        {
            bool readBeforeSeparator = shape != ContiguousShape.Memory;
            NullWrite(w, true);
            w.Line("writer.WriteArrayStart<TLuminProfile>();");
            if (shape == ContiguousShape.ReadOnlySequence)
            {
                w.Line("var position = value.Start;");
                bool run = JsonNumberRunWriter.Supports(set, model.Type, element.Type);
                if (!run)
                    w.Line("bool first = true;");
                w.Line("while (value.TryGet(ref position, out var memory))");
                w.Open();
                if (!JsonNumberRunWriter.TryEmit(w, set, model.Type, element.Type, "memory.Span", readBeforeSeparator: true))
                    JsonElements("memory.Span");
                w.Close();
            }
            else if (shape == ContiguousShape.Array && element.Type == "string" && model.Supports("WriteJsonStringRun"))
                w.Line("writer.WriteStringRun<TLuminProfile>(" + span + ");");
            else if (!JsonNumberRunWriter.TryEmit(w, set, model.Type, element.Type, span, readBeforeSeparator))
            {
                w.Line("bool first = true;");
                JsonElements(span);
            }
            w.Line("writer.WriteArrayEnd<TLuminProfile>();");

            void JsonElements(string items)
            {
                w.Line("var items = " + items + ";");
                w.Line("int length = items.Length;");
                w.Line("if (length != 0)");
                w.Open();
                w.Line("ref var firstItem = ref " + MemoryMarshal + ".GetReference(items);");
                w.Line("int index = 0;");
                w.Line("do");
                w.Open();
                string load = "var item = " + Unsafe + ".Add(ref firstItem, (nint)(uint)index);";
                if (readBeforeSeparator && element.Type == "string" && model.Supports("JsonStringElement"))
                {
                    w.Line(load);
                    w.Line("writer.WriteEnumerationString<TLuminProfile>(item, !first);");
                    w.Line("first = false;");
                }
                else
                {
                    // Mutable Memory reads the slot after the separator can call the output owner.
                    if (readBeforeSeparator)
                        w.Line(load);
                    w.Line("if (!first) writer.WriteByteRaw<TLuminProfile>((byte)',');");
                    w.Line("first = false;");
                    w.Line("writer.SetFirstElement(true);");
                    if (!readBeforeSeparator)
                        w.Line(load);
                    w.Line(FormatterElementEmitter.Owner(set, element) + ".Write<TLuminProfile>(ref writer, in item);");
                }
                w.Close();
                w.Line("while (++index < length);");
                w.Close();
            }
        }

        void JsonRead(CodeWriter w, SpecialOwnerContext c)
        {
            w.Line("if (reader.IsNull())");
            w.Open();
            w.Line("value = " + empty + ";");
            w.Line("return;");
            w.Close();
            w.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
            JsonIntegerRunReader.Emit(w, set, model.Type, element.Type, shape);
            if (shape == ContiguousShape.List)
            {
                // The original list read streams its elements once: no lookahead count, existing elements are read in place and
                // the tail is trimmed.
                w.Line("if (value is null || value.GetType() != typeof(" + model.Type + "))");
                w.Open();
                w.Line("value = new " + model.Type + "(reader.GetArrayCapacityHint<TLuminProfile>(10));");
                w.Close();
                w.Blank();
                w.Line("int count = 0;");
                w.Line("while (reader.Read<TLuminProfile>())");
                w.Open();
                w.Line("if (reader.CurrentTokenType == LuminPackJsonReader.JsonTokenType.ArrayEnd)");
                w.Indented(() => w.Line("break;"));
                w.Line("if (reader.CurrentTokenType == LuminPackJsonReader.JsonTokenType.ObjectEnd)");
                w.Indented(() => w.Line("continue;"));
                if (element.Definition == FormatterDefinitions.Scalar)
                    JsonIntegerRunReader.RejectNestedNumber(w, element.Type);
                w.Line(element.Type + " item = count < value.Count ? value[count] : default!;");
                w.Line(FormatterElementEmitter.Owner(set, element) + ".Read<TLuminProfile>(ref reader, ref item);");
                w.Line("if (count < value.Count)");
                w.Indented(() => w.Line("value[count] = item;"));
                w.Line("else");
                w.Indented(() => w.Line("value.Add(item);"));
                w.Line("count++;");
                w.Close();
                w.Blank();
                w.Line("if (count < value.Count)");
                w.Indented(() => w.Line("value.RemoveRange(count, value.Count - count);"));
                return;
            }
            bool match = element.Type == "string" && model.Supports("MatchJsonStringArray");
            bool pooled = shape is ContiguousShape.Array or ContiguousShape.ImmutableArray;
            if (pooled)
            {
                // Existing strict arrays need lookahead before touching reusable slots. Only a proven
                // callback-free replacement may grow a private buffer while validating each element.
                bool seedStrings = shape == ContiguousShape.ImmutableArray && element.Type == "string";
                bool strict = shape == ContiguousShape.Array && model.Supports("StageStrictJsonArray") &&
                    (element.OrdinaryObject || element.Type == "string");
                string profiles = "global::LuminPack.Core.LuminPackJsonReader.CanStageCollection<TLuminProfile>(includeTokens: true)";
                if (strict)
                    profiles += " || (value is null && global::LuminPack.Core.LuminPackJsonReader.IsBuiltInStrictJson<TLuminProfile>())";
                w.Line("if (" + (seedStrings ? "value.IsDefault && " : "") + profiles + ")");
                w.Open();
                if (shape == ContiguousShape.Array)
                {
                    w.Line("if (value is not null && value.GetType() == typeof(" + model.Type + ") &&");
                    w.Line("    " + JsonStringRunReader.CountArray(match, "value") + " == value.Length)");
                    w.Open();
                    w.Line("int length = value.Length;");
                    w.Line("var items = " + Marshal + ".CreateSpan(ref " + Marshal + ".GetNotNullArrayReference(value), length);");
                    ReadSlots(w, json: true);
                    w.Line("reader.ConsumeArrayEnd<TLuminProfile>();");
                    w.Line("return;");
                    w.Close();
                }
                ReadPooledJsonArray(w, c);
                w.Line("return;");
                w.Close();
                w.Line("else");
                w.Open();
            }
            string prior = shape == ContiguousShape.ImmutableArray ? "value.AsSpan()" : "value";
            w.Line("int length = " + JsonStringRunReader.CountArray(match, prior) + ";");
            if (set.Options?.Net8 == true && shape == ContiguousShape.ImmutableArray && element.Type == "string")
                ReadImmutableStrings(w, json: true);
            Prepare(w);
            if (set.Options?.Net8 == true && element.Type == "string" &&
                shape is ContiguousShape.ReadOnlyMemory or ContiguousShape.ReadOnlySequence)
                ReadReadOnlyStringPrefix(w, json: true);
            ReadSlots(w, json: true);
            w.Line("reader.ConsumeArrayEnd<TLuminProfile>();");
            Publish(w);
            if (pooled)
                w.Close();
        }

        void ReadPooledJsonArray(CodeWriter w, SpecialOwnerContext c)
        {
            string arrayType = ArrayType(element.Type);
            string arrayEnd = c.JsonReader + ".JsonTokenType.ArrayEnd";
            string objectEnd = c.JsonReader + ".JsonTokenType.ObjectEnd";
            string unterminated = "global::LuminPack.Code.LuminPackExceptionHelper.ThrowFormatException(\"Unterminated JSON array\");";
            w.Line("int arrayDepth = reader.Depth - 1;");
            w.Line("if (!reader.Read<TLuminProfile>()) " + unterminated);
            w.Line("if (reader.CurrentTokenType == " + arrayEnd + ")");
            w.Open();
            w.Line("if (reader.Depth != arrayDepth) " + unterminated);
            w.Line(shape == ContiguousShape.Array ? "value = global::System.Array.Empty<" + element.Type + ">();" :
                "value = " + model.Type + ".Empty;");
            w.Line("return;");
            w.Close();
            w.Line(arrayType + " array;");
            w.Line("var pool = global::System.Buffers.ArrayPool<" + element.Type + ">.Shared;");
            w.Line("var buffer = pool.Rent(" + (shape == ContiguousShape.Array ? "4" : "16") + ");");
            w.Line("bool clear = global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + element.Type + ">();");
            w.Line("int count = 0;");
            w.Line("try");
            w.Open();
            w.Line("int capacity = buffer.Length;");
            w.Line("ref var first = ref " + Marshal + ".GetNotNullArrayReference(buffer);");
            w.Line("do");
            w.Open();
            w.Line("if (reader.CurrentTokenType == " + objectEnd + ") " + unterminated);
            if (element.Definition == FormatterDefinitions.Scalar)
                JsonIntegerRunReader.RejectNestedNumber(w, element.Type);
            w.Line("if (count == capacity)");
            w.Open();
            w.Line("var larger = pool.Rent(checked(capacity * 2));");
            w.Line("global::System.Array.Copy(buffer, larger, count);");
            w.Line("pool.Return(buffer, clear);");
            w.Line("buffer = larger;");
            w.Line("capacity = larger.Length;");
            w.Line("first = ref " + Marshal + ".GetNotNullArrayReference(larger);");
            w.Close();
            bool stringRun = element.Type == "string" && model.Supports("ReadJsonStringRun");
            if (stringRun)
            {
                w.Line("int taken = reader.ReadFreshStringRun<TLuminProfile>(new global::System.Span<string>(buffer, count, capacity - count));");
                w.Line("if (taken != 0) count += taken;");
                w.Line("else");
                w.Open();
            }
            w.Line(element.Type + " item = default!;");
            w.Line(FormatterElementEmitter.Owner(set, element) + ".Read<TLuminProfile>(ref reader, ref item);");
            w.Line(Unsafe + ".Add(ref first, (nint)(uint)count++) = item;");
            if (stringRun)
                w.Close();
            w.Line("if (!reader.Read<TLuminProfile>()) " + unterminated);
            w.Close();
            w.Line("while (reader.CurrentTokenType != " + arrayEnd + ");");
            w.Line("if (reader.Depth != arrayDepth) " + unterminated);
            w.Line("array = " + Marshal + ".CreateReadOnlySpan(ref first, count).ToArray();");
            w.Close();
            w.Line("finally");
            w.Open();
            w.Line("pool.Return(buffer, clear);");
            w.Close();
            if (shape == ContiguousShape.Array)
                w.Line("value = array;");
            else
                Publish(w);
        }

        void ReadSlots(CodeWriter w, bool json)
        {
            bool readLocal = !json && localRead;
            bool match = json && element.Type == "string" && model.Supports("MatchJsonStringArray");
            w.Line(match ? "if (length > matched)" : "if (length > 0)");
            w.Open();
            bool fixedPrefix = readLocal && BinaryObjectWindow.CanRead(set, model, element, slotRecord);
            w.Line("ref var firstItem = ref " + MemoryMarshal + ".GetReference(items);");
            w.Line(match ? "int index = matched;" : "int index = 0;");
            if (fixedPrefix)
            {
                // Arrays and lists have already published their storage. A complete prefix
                // changes only the cursor, so the fallback alone needs a full local reader.
                BinaryObjectWindow.ReadPrefix(w, slotRecord!);
                w.Line("if (index == length)");
                w.Open();
                w.Line("reader.Advance(consumed);");
                w.Line("return;");
                w.Close();
                // Keep the reader copy and failed-record replay out of the complete loop's stack frame.
                w.Line("ReadSuffix(ref reader, ref firstItem, length, index, consumed);");
                w.Line(w.MethodImpl("NoInlining"));
                w.Line("static void ReadSuffix(scoped ref global::LuminPack.Core.LuminPackReader reader, scoped ref " +
                    element.Type + " firstItem, int length, int index, int consumed)");
                w.Open();
            }
            if (readLocal)
                w.Line("var loopReader = reader;");
            if (fixedPrefix)
                w.Line("if (consumed != 0) loopReader.Advance(consumed);");
            w.Line("do");
            w.Open();
            const string slot = Unsafe + ".Add(ref firstItem, (nint)(uint)index)";
            if (json)
            {
                w.Line("reader.Read<TLuminProfile>();");
                if (shape is ContiguousShape.Array or ContiguousShape.ImmutableArray && element.Type == "string" && model.Supports("ReadExistingJsonStrings"))
                    JsonStringRunReader.ArraySlots(w, "items.Slice(index)");
                if (element.Definition == FormatterDefinitions.Scalar)
                    JsonIntegerRunReader.RejectNestedNumber(w, element.Type);
                if (shape == ContiguousShape.ArraySegment && element.Definition == FormatterDefinitions.Scalar &&
                    element.Underlying == null && GenericFormatterReuse.Real(element.Type) is "int" or "long")
                    w.Line(slot + " = reader.Read<" + element.Type + ", TLuminProfile>();");
                else
                    w.Line(FormatterElementEmitter.Owner(set, element) + ".Read<TLuminProfile>(ref reader, ref " + slot + ");");
            }
            else if (slotRecord != null && BinaryEmitter.CanReadStagedSlot(slotRecord))
            {
                // The object reader consumes the checked marker once and clears only a successfully read null.
                string profile = BinaryEmitter.HasReadProfile(slotRecord) ? "<TLuminProfile>" : "";
                w.Line("global::LuminPack.LuminPackSerializer.LuminRoots_" + slotRecord.Readable +
                    ".RootReadSlot" + profile + "(ref " + (readLocal ? "loopReader" : "reader") + ", ref " + slot + ");");
            }
            else
            {
                // These backing arrays are fresh, so ordinary object slots already hold the null seed.
                bool fresh = shape is ContiguousShape.ReadOnlyMemory or ContiguousShape.ReadOnlySequence or ContiguousShape.ImmutableArray;
                FormatterElementEmitter.ReadCollectionElement(w, set, element, slot, readLocal ? "loopReader" : "reader", fresh: fresh);
            }
            w.Close();
            w.Line("while (++index < length);");
            if (readLocal)
                w.Line("loopReader.CopyTo(ref reader);");
            if (fixedPrefix)
                w.Close();
            w.Close();
        }
    }

    /// <summary>Inserts the outer vector rank ahead of any array ranks in the element type.</summary>
    /// <param name = "element">The element used by this operation.</param>
    /// <returns>The generated source or selected source-ready name.</returns>
    internal static string ArrayType(string element) => WithRank(element, "[]");
    /// <summary>Inserts an outer array rank ahead of any ranks in its element.</summary>
    /// <param name = "element">The element used by this operation.</param>
    /// <param name = "rank">The rank used by this operation.</param>
    /// <returns>The generated source or selected source-ready name.</returns>
    internal static string WithRank(string element, string rank)
    {
        int depth = 0;
        for (int i = 0; i < element.Length; i++)
        {
            if (element[i] == '<')
                depth++;
            if (element[i] == '>')
                depth--;
            if (element[i] == '[' && depth == 0)
                return element.Insert(i, rank);
        }

        return element + rank;
    }
}
