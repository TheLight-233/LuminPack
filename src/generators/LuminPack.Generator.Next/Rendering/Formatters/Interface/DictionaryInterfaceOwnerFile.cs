using System.Linq;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owners of the closed dictionary interfaces of raw scalar or string entries.</summary>
/// <remarks>The write counts the enumeration of the value. The <c>IDictionary</c> and <c>IReadOnlyDictionary</c> reads forward to
/// the concrete dictionary owner, which an exact non-null destination of that type reuses. The immutable interface reads
/// the empty instance for an empty payload and preserves incremental duplicate checks for object values.</remarks>
internal static class DictionaryInterfaceOwnerFile
{
    private static readonly PairedDictionarySpec MutableSpec = new PairedDictionarySpec(WriteMutable, ReadMutable,
        "staged.Add(key!, itemValue);",
        c => c.W.Line("var staged = new global::System.Collections.Generic.Dictionary<" + c.Key + ", " + c.Value + ">(" +
            (c.Supports("JsonObjectCapacity") ? "reader.GetObjectCapacityHint<TLuminProfile>(1536)" : "") + ");"),
        c => c.W.Line("value = staged;"), readsHeader: true, outlineJson: true);

    private static readonly PairedDictionarySpec ImmutableSpec = new PairedDictionarySpec(WriteImmutable, ReadImmutable,
        "staged[key!] = itemValue;",
        c => ImmutableBuilderLifetime.Begin(c.W, "Dictionary", c.Key + ", " + c.Value, c.Supports("ImmutableBuilder"), "staged"),
        AfterImmutableJson, outlineJson: true);

    /// <summary>Renders an <c>IDictionary</c> or <c>IReadOnlyDictionary</c> owner.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed dictionary owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string RenderMutable(SharedFormatterSet set, DictionaryOwnerFact fact, GeneratedOperations operations) =>
        PairedDictionaryOwnerTemplate.Render(set, fact, operations, MutableSpec);

    /// <summary>Renders an <c>IImmutableDictionary</c> owner.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed dictionary owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string RenderImmutable(SharedFormatterSet set, DictionaryOwnerFact fact, GeneratedOperations operations) =>
        PairedDictionaryOwnerTemplate.Render(set, fact, operations, ImmutableSpec);

    /// <summary>Publishes the completed JSON dictionary and releases the optional builder lease.</summary>
    /// <param name="c">The dictionary owner's read context.</param>
    private static void AfterImmutableJson(PairedDictionaryContext c)
    {
        c.W.Line("value = staged.ToImmutable();");
        ImmutableBuilderLifetime.End(c.W, "Dictionary", c.Supports("ImmutableBuilder"), "staged");
    }

    /// <summary>Writes immutable.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void WriteImmutable(PairedDictionaryContext c)
    {
        Write("ImmutableDictionary", "CopyImmutableHashTree");
        Write("ImmutableSortedDictionary", "CopyImmutableSortedTree");
        c.W.Open();
        c.CountedWrite();
        c.W.Close();

        void Write(string family, string capability)
        {
            if (!c.Supports(capability))
                return;
            ImmutableTreeTraversal.Select(c.W, c.Dictionary, c.Key + ", " + c.Value, family, source =>
            {
                c.TreeWrite(source: source);
                c.W.Line("goto operationComplete_RootWrite;");
            });
        }
    }

    /// <summary>Writes through proven dense storage, the framework value enumerator or the interface enumerator.</summary>
    /// <param name="c">The dictionary owner's write context.</param>
    private static void WriteMutable(PairedDictionaryContext c)
    {
        var w = c.W;
        string concrete = "global::System.Collections.Generic.Dictionary<" + c.Key + ", " + c.Value + ">";
        string writer = w.A("LuminPackWriter");
        bool rawKernel = c.RawPairStorage && c.Supports("BinaryRawPairs");
        bool textKernel = c.UsesRawOrStringEntries && (c.Key == "string" || c.Value == "string") && c.Supports("BinaryTextPair");
        bool textPair = c.Key == "string" && c.Value == "string";
        bool denseMixed = textKernel && !textPair && c.Supports("DenseMixedPairCursor");
        bool denseText = textKernel && (textPair || denseMixed) && c.Supports("DenseDictionaryView");
        bool denseTextCursor = denseText && (denseMixed || c.Supports("BinaryStringPairCursor"));
        var compound = c.Key == "string" && c.Supports("DenseDictionaryView") ? c.DenseCompoundValue : null;
        bool denseCompound = compound != null;
        // A compound value that would inline here can make its reserved writes exceed the loop's inlining budget.
        bool outlineDenseValue = compound is { TrackReferences: false, Recursive: false, UnionRoot: false } &&
            compound.Members.Any(member => member.Kind == RenderMemberKind.Text) && DirectInlining.Write(compound, union: false, sizes: 0);
        bool dense = denseText || denseCompound;
        bool frozenTraversal = c.Supports("FrozenDictionaryTraversal");
        const string runtimeWriter = "global::LuminPack.Core.LuminPackWriter";
        const string marshal = "global::LuminPack.Code.LuminPackMarshal";
        const string textPairFits = "operationState.RecordRoom() >= operationState.WindowRecordBound<TLuminProfile>(key) + operationState.WindowRecordBound<TLuminProfile>(itemValue)";
        string keyWidth = c.Memory + ".SizeOf<" + c.Key + ">()";
        string width = keyWidth + " + " + c.Memory + ".SizeOf<" + c.Value + ">()";
        string rawWidth = c.Memory + ".SizeOf<" + (c.Key == "string" ? c.Value : c.Key) + ">()";
        string frozen = "global::System.Collections.Frozen.FrozenDictionary<" + c.Key + ", " + c.Value + ">";
        if (rawKernel && c.Supports("FrozenRawPairs"))
        {
            w.Line("if (value is " + frozen + " frozen &&");
            w.Line("    sizeof(int) + (long)frozen.Count * (" + width + ") <= operationState.RecordRoom())");
            w.Open();
            w.Line("global::LuminPack.Utility.LuminFrozenConstruction.WritePairs<" + c.Key + ", " + c.Value +
                ">(ref operationState, frozen.Keys.AsSpan(), frozen.Values.AsSpan());");
            w.Line("goto operationComplete_RootWrite;");
            w.Close();
        }
        if (c.UsesRawOrStringEntries && textPair && c.Supports("FrozenStringPairRuns"))
        {
            w.Line("if (value is " + frozen + " frozen)");
            w.Open();
            w.Line("var keys = frozen.Keys.AsSpan();");
            w.Line("var values = frozen.Values.AsSpan();");
            w.Line("if (keys.Length == values.Length && keys.Length == frozen.Count)");
            w.Open();
            w.Line("int header = operationState.BeginCollection();");
            w.Line("operationState.WriteStringPairRuns<TLuminProfile>(keys, values);");
            w.Line("operationState.EndCollection(header, keys.Length);");
            w.Line("operationState.CheckBuffer();");
            w.Line("goto operationComplete_RootWrite;");
            w.Close();
            w.Close();
        }
        bool denseWrapper = denseMixed && c.Supports("ReadOnlyTypedDictionaryStorage");
        string wrapper = "global::System.Collections.ObjectModel.ReadOnlyDictionary<" + c.Key + ", " + c.Value + ">";
        if (dense)
        {
            string other = denseWrapper
                ? "value is " + wrapper + " readOnly ? global::LuminPack.Code.LuminPackCollectionAccess.GetReadOnlyDictionaryStorage(readOnly) : null"
                : "null";
            w.Line("var dictionary = value.GetType() == typeof(" + concrete + ") ? " + c.Memory + ".As<" + concrete + ">(value) : " + other + ";");
            if (denseTextCursor && textPair)
                c.ForwardTextDictionary("dictionary");
            string profile = denseMixed ? "(typeof(TLuminProfile) == typeof(" + w.A("LuminPackUtf16LengthOptions") +
                ") || typeof(TLuminProfile) == typeof(global::LuminPack.Option.LuminPackDefaultOptions)) && " : string.Empty;
            w.Line("if (dictionary is not null && " + profile + "TryWriteDense(ref operationState, dictionary))");
            w.Indented(() => w.Line("goto operationComplete_RootWrite;"));
        }
        w.Line("int countPosition = operationState.BeginCollection();");
        w.Line(dense ? "int count = dictionary is not null" : "int count = value.GetType() == typeof(" + concrete + ")");
        w.Indented(() =>
        {
            w.Line("? WriteKnown(ref operationState, " + (dense ? "dictionary" : c.Memory + ".As<" + concrete + ">(value)") + ")");
            if (!denseWrapper && c.Supports("ReadOnlyTypedDictionaryStorage"))
            {
                w.Line(": value is " + wrapper + " readOnly && global::LuminPack.Code.LuminPackCollectionAccess.GetReadOnlyDictionaryStorage(readOnly) is { } backing");
                w.Line("? WriteKnown(ref operationState, backing)");
            }
            if (frozenTraversal)
            {
                w.Line(": value is " + frozen + " frozenItems");
                w.Line("? WriteFrozen(ref operationState, frozenItems)");
            }
            EmitImmutableDispatch("ImmutableDictionary", "immutableItems");
            EmitImmutableDispatch("ImmutableSortedDictionary", "immutableSortedItems");
            w.Line(": WriteInterface(ref operationState, value);");
        });
        w.Line("operationState.EndCollection(countPosition, count);");
        w.Line("operationState.CheckBuffer();");
        w.Blank();
        if (dense)
            EmitDense();
        EmitLoop("WriteKnown", concrete);
        if (frozenTraversal)
            EmitLoop("WriteFrozen", frozen);
        EmitImmutableLoop("ImmutableDictionary");
        EmitImmutableLoop("ImmutableSortedDictionary");
        EmitLoop("WriteInterface", c.Dictionary);
        if (rawKernel || textKernel)
        {
            w.Line(w.MethodImpl("NoInlining"));
            w.Line("static void WritePairSlow(scoped ref " + writer + " operationState, " + c.Key + " key, " + c.Value + " itemValue)");
            w.Open();
            c.WriteMember(c.Key, "key");
            c.WriteMember(c.Value, "itemValue");
            w.Close();
        }
        if (outlineDenseValue)
        {
            w.Line(w.MethodImpl("NoInlining"));
            w.Line("static void WriteDenseValue(scoped ref " + writer + " operationState, " + c.Value + " itemValue)");
            w.Open();
            c.WriteMember(c.Value, "itemValue");
            w.Close();
        }

        string ImmutableType(string family) => "global::System.Collections.Immutable." + family + "<" + c.Key + ", " + c.Value + ">";

        void EmitImmutableDispatch(string family, string local)
        {
            if (!c.Supports(family + "Traversal"))
                return;
            w.Line(": value is " + ImmutableType(family) + " " + local);
            w.Line("? Write" + family + "(ref operationState, " + local + ")");
        }

        void EmitImmutableLoop(string family)
        {
            if (c.Supports(family + "Traversal"))
                EmitLoop("Write" + family, ImmutableType(family), captureTree: rawKernel && c.Supports(family + "RawTraversal"));
        }

        void EmitDense()
        {
            w.Line(w.MethodImpl("NoInlining", c.OptimizeBinaryTraversal));
            w.Line("static bool TryWriteDense(scoped ref " + writer + " operationState, " + concrete + " items)");
            w.Open();
            w.Line("if (!" + marshal + ".TryGetDenseDictionaryView(items, out var view))");
            w.Indented(() => w.Line("return false;"));
            w.Line("int count = items.Count;");
            w.Line("if (view._count != count || view._freeCount != 0)");
            w.Indented(() => w.Line("return false;"));
            w.Line("var entries = view._entries;");
            w.Line("if (count != 0 && (entries is null || (uint)count > (uint)entries.Length))");
            w.Indented(() => w.Line("return false;"));
            if (denseCompound || denseMixed)
                w.Line("int header = operationState.BeginCollection();");
            else
            {
                w.Line("operationState.EnsureAdditionalCapacity(sizeof(int));");
                w.Line("operationState.WriteCollectionHeader(count);");
            }
            w.Line("if (count != 0)");
            w.Open();
            w.Line("int version = view._version;");
            w.Line("ref var entry = ref " + marshal + ".GetNotNullArrayReference(entries!);");
            if (denseTextCursor)
            {
                w.Line("ref byte cursor = ref operationState.Cursor;");
                w.Line("int room = operationState.RecordRoom(ref cursor);");
            }
            w.Line("for (int remaining = count; remaining != 0; entry = ref " + c.Memory + ".Add(ref entry, 1), remaining--)");
            w.Open();
            w.Line("var key = entry.Key;");
            if (denseCompound)
            {
                w.Line("var itemValue = entry.Value;");
                c.WriteMember(c.Key, "key");
                if (outlineDenseValue)
                    w.Line("WriteDenseValue(ref operationState, itemValue);");
                else
                    c.WriteMember(c.Value, "itemValue");
            }
            else if (denseTextCursor)
            {
                w.Line("var itemValue = entry.Value;");
                if (denseMixed && c.Supports("DenseUtf16Values"))
                {
                    bool textKey = c.Key == "string";
                    string bound = textKey ? "key.Length" : "(itemValue is null ? 0 : itemValue.Length)";
                    w.Line("if (" + (textKey ? "key is not null && " : "") + "room >= 4L + 2L * " + bound + " + " + rawWidth + ")");
                    w.Open();
                    if (textKey)
                    {
                        w.Line("int width = " + writer + ".WriteReservedUtf16Record(ref cursor, key);");
                        w.Line(writer + ".Write(ref " + c.Memory + ".Add(ref cursor, (nint)(uint)width), in itemValue);");
                    }
                    else
                    {
                        w.Line(writer + ".Write(ref cursor, in key);");
                        w.Line("int width = " + writer + ".WriteReservedUtf16Record(ref " + c.Memory + ".Add(ref cursor, " + rawWidth + "), itemValue);");
                    }
                    w.Line("width += " + rawWidth + ";");
                    w.Line("cursor = ref " + c.Memory + ".Add(ref cursor, (nint)(uint)width);");
                    w.Line("room -= width;");
                    w.Line("continue;");
                    w.Close();
                }
                else if (c.Key == "string")
                    ParallelDictionaryWrite.WriteStringKeyPairIfFits(w, c.Memory, textPair ? null : rawWidth);
                else
                    ParallelDictionaryWrite.WriteRawKeyPairIfFits(c);
                w.Line("operationState.CommitRecords(ref cursor);");
                w.Line("WritePairSlow(ref operationState, key, itemValue);");
                w.Line("cursor = ref operationState.Cursor;");
                w.Line("room = operationState.RecordRoom(ref cursor);");
            }
            else
            {
                w.Open();
                w.Line("var itemValue = entry.Value;");
                w.Line("if (" + textPairFits + ")");
                w.Open();
                EmitTextPairStores();
                w.Line("continue;");
                w.Close();
                w.Close();
                c.WriteMember(c.Key, "key");
                w.Line("var remainingValue = entry.Value;");
                c.WriteMember(c.Value, "remainingValue");
            }
            w.Close();
            if (denseTextCursor)
                w.Line("operationState.CommitRecords(ref cursor);");
            w.Line("if (view._version != version || view._count != count || view._freeCount != 0)");
            w.Indented(() => w.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();"));
            w.Close();
            if (denseCompound || denseMixed)
                w.Line("operationState.EndCollection(header, count);");
            w.Line("operationState.CheckBuffer();");
            w.Line("return true;");
            w.Close();
            w.Blank();
        }

        void EmitTextPairStores()
        {
            w.Line("ref byte record = ref operationState.Cursor;");
            w.Line("int written = operationState.WriteReservedRecordWidth<TLuminProfile>(ref record, key);");
            w.Line("written += operationState.WriteReservedRecordWidth<TLuminProfile>(ref " + c.Memory + ".Add(ref record, (nint)(uint)written), itemValue);");
            w.Line("operationState.CompleteRun(written);");
        }

        void EmitLoop(string method, string input, bool captureTree = false)
        {
            w.Line(w.MethodImpl("NoInlining", c.OptimizeBinaryTraversal));
            w.Line("static int " + method + "(scoped ref " + writer + " operationState, " + input + " items)");
            w.Open();
            if (rawKernel && method == "WriteKnown" && c.Supports("BoundedDenseRawPairs"))
            {
                w.Line("if (" + marshal + ".TryWriteBoundedDenseRawPairs(ref operationState, items, out int denseCount))");
                w.Indented(() => w.Line("return denseCount;"));
            }
            if (captureTree)
            {
                w.Line("if (items.Count >= 16 && (long)items.Count * (" + width + ") <= operationState.RecordRoom())");
                w.Open();
                c.TreeWrite(source: "items", writeHeader: false);
                w.Close();
            }
            w.Line("int observed = 0;");
            w.Line("foreach (var item in items)");
            w.Open();
            w.Line("observed++;");
            w.Line("var key = item.Key;");
            if (!rawKernel && !textKernel)
                c.WriteMember(c.Key, "key");
            w.Line("var itemValue = item.Value;");
            if (rawKernel)
            {
                w.Line("if (operationState.RecordRoom() >= " + width + ")");
                w.Open();
                w.Line("ref byte record = ref operationState.Cursor;");
                w.Line(runtimeWriter + ".Write(ref record, in key);");
                w.Line(runtimeWriter + ".Write(ref " + c.Memory + ".Add(ref record, " + keyWidth + "), in itemValue);");
                w.Line("operationState.CompleteRun(" + width + ");");
                w.Close();
                w.Line("else");
                w.Indented(() => w.Line("WritePairSlow(ref operationState, key, itemValue);"));
            }
            else if (textKernel && method != "WriteInterface" && method != "WriteFrozen")
            {
                string text = c.Key == "string" ? "key" : "itemValue";
                if (textPair)
                    w.Line("if (" + textPairFits + ")");
                else
                    w.Line("if ((long)operationState.RecordRoom() - " + rawWidth + " >= operationState.WindowRecordBound<TLuminProfile>(" + text + "))");
                w.Open();
                if (textPair)
                    EmitTextPairStores();
                else if (c.Key == "string")
                {
                    w.Line("ref byte record = ref operationState.Cursor;");
                    w.Line("int written = operationState.WriteReservedRecordWidth<TLuminProfile>(ref record, key);");
                    w.Line(runtimeWriter + ".Write(ref " + c.Memory + ".Add(ref record, (nint)(uint)written), in itemValue);");
                    w.Line("operationState.CompleteRun(written + " + rawWidth + ");");
                }
                else
                {
                    w.Line("ref byte record = ref operationState.Cursor;");
                    w.Line(runtimeWriter + ".Write(ref record, in key);");
                    w.Line("int written = operationState.WriteReservedRecordWidth<TLuminProfile>(ref " + c.Memory + ".Add(ref record, " + rawWidth + "), itemValue);");
                    w.Line("operationState.CompleteRun(written + " + rawWidth + ");");
                }
                w.Close();
                w.Line("else");
                w.Indented(() => w.Line("WritePairSlow(ref operationState, key, itemValue);"));
            }
            else if (textKernel)
                w.Line("WritePairSlow(ref operationState, key, itemValue);");
            else
                c.WriteMember(c.Value, "itemValue");
            w.Close();
            w.Line("return observed;");
            w.Close();
            w.Blank();
        }
    }

    /// <summary>Reads mutable.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void ReadMutable(PairedDictionaryContext c)
    {
        var w = c.W;
        string concrete = "global::System.Collections.Generic.Dictionary<" + c.Key + ", " + c.Value + ">";
        string owner = "global::LuminPack.Binary_" + c.Extension + "_" + ReadableTypeName.Of(GeneratedNames.PayloadKey(concrete));
        // An exact dictionary destination is reused by the concrete read.
        w.Line(concrete + "? dictionary = value is not null && value.GetType() == typeof(" + concrete + ") ? " + c.Memory + ".As<" + concrete + ">(value) : null;");
        w.Line(owner + ".Read<TLuminProfile>(ref operationState, ref dictionary);");
        w.Line("value = dictionary;");
    }

    /// <summary>Reads immutable.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void ReadImmutable(PairedDictionaryContext c)
    {
        var w = c.W;
        w.Line("if (length == 0)");
        w.Open();
        w.Line("value = global::System.Collections.Immutable.ImmutableDictionary<" + c.Key + ", " + c.Value + ">.Empty;");
        w.Line("goto operationComplete_RootRead;");
        w.Close();
        w.Blank();
        if (c.RawPairReadStorage && c.Supports("ImmutableDictionaryConstruction"))
        {
            ImmutableDictionaryOwnerFile.ReadScalarPairs(c, sorted: false);
            return;
        }
        if (c.Supports("ImmutableDictionaryConstruction") && ImmutableDictionaryTextRead.Supports(c, sorted: false))
            ImmutableDictionaryTextRead.Emit(c, sorted: false, throughInterface: true);
        if (c.Supports("ImmutableStringDictionaryReader"))
        {
            w.Line("value = global::LuminPack.Utility.LuminTreeStorage.ReadImmutableStringDictionary<" + c.Value +
                ", MapValueReader, TLuminProfile>(ref operationState, length, false);");
            return;
        }
        bool pooled = c.Supports("ImmutableBuilder");
        ImmutableBuilderLifetime.Begin(w, "Dictionary", c.Key + ", " + c.Value, pooled, "builder");
        w.Line("int index = 0;");
        w.Line("do");
        w.Open();
        w.Line(c.Key + " k = default !;");
        w.Line(c.Value + " v = default !;");
        c.ReadMember(c.Key, "k");
        c.ReadMember(c.Value, "v");
        w.Line("builder.Add(k!, v);");
        w.Close();
        w.Line("while (++index < length);");
        w.Line("value = builder.ToImmutable();");
        ImmutableBuilderLifetime.End(w, "Dictionary", pooled, "builder");
    }
}
