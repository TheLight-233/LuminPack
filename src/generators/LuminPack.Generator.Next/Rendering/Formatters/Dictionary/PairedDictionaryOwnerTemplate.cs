using System;
using System.Linq;
using System.Collections.Generic;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;
using LuminPack.SourceGenerator.Next.Model;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>The names and helpers one paired dictionary owner exposes to its family bodies.</summary>
internal sealed partial class PairedDictionaryContext
{
    /// <summary>The source writer of the owner file.</summary>
    internal CodeWriter W { get; }

    /// <summary>The closed declared dictionary spelling.</summary>
    internal string Dictionary { get; }

    /// <summary>The key keyword, or <c>string</c>.</summary>
    internal string Key { get; }

    /// <summary>The value keyword, or <c>string</c>.</summary>
    internal string Value { get; }

    /// <summary>The spelling of the unsafe memory helper.</summary>
    internal string Memory { get; }

    /// <summary>The closed key and value pair spelling.</summary>
    internal string Pair { get; }

    /// <summary>The assembly extension container the owners belong to.</summary>
    internal string Extension { get; }

    /// <summary>The expression that enumerates the entries of <c>value</c>.</summary>
    internal string Source { get; }

    /// <summary>The entry member that holds the key.</summary>
    internal string KeyMember { get; }

    /// <summary>The entry member that holds the value.</summary>
    internal string ValueMember { get; }

    /// <summary>The packable value's render model, or null when the value is a raw scalar or a string.</summary>
    internal PayloadRenderModel? Payload { get; }

    private readonly Dictionary<string, int> _writeNames = new Dictionary<string, int>(StringComparer.Ordinal) { ["value"] = 1, ["input"] = 1 };
    private readonly Dictionary<string, int> _readNames = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly bool _forwardedValue;
    private readonly FormatterModel? _contract;
    private readonly bool _nativeEntries;
    private readonly SharedFormatterSet _set;
    /// <summary>Checks the exact runtime API facts of this keyed family.</summary>
    /// <param name="capability">The capability supplied to <c>Supports</c>.</param>
    /// <returns>Whether the input satisfies the supports check.</returns>
    internal bool Supports(string capability) => _set.FindFormatter(Dictionary)?.Supports(capability) == true;

    /// <summary>Whether the compiled JSON reader supports fixed pair field heads.</summary>
    internal bool NamedJsonFields => _set.Options?.NamedJsonFields == true;

    /// <summary>Whether the binary entry traversal requests full optimization on the first call.</summary>
    internal bool OptimizeBinaryTraversal => _set.OptimizedRoots && (_checkedUnion != null || _nativeEntries ||
        !BinaryTraversalTiering.PreferPgo(Key, _contract is { Arguments.Length: 2 } ? _contract.Arguments[0] : null,
            Value, _contract is { Arguments.Length: 2 } ? _contract.Arguments[1] : null, Payload));

    /// <summary>Gets whether the referenced Core can fill a fresh concurrent dictionary while pairs are decoded.</summary>
    internal bool ConcurrentDictionaryBuilder => _set.Options?.ConcurrentDictionaryBuilder == true;

    /// <summary>Gets whether the referenced Core exposes the dictionary behind an existing read-only dictionary.</summary>
    internal bool ReadOnlyDictionaryRefill => _set.Options?.ReadOnlyDictionaryRefill == true;

    /// <summary>Gets whether the referenced Core can refill an existing concurrent dictionary in place.</summary>
    internal bool ConcurrentDictionaryRefill => _set.Options?.ConcurrentDictionaryRefill == true;

    /// <summary>Gets whether a failed concurrent dictionary refill can return its unpublished staging.</summary>
    internal bool ConcurrentDictionaryRefillCleanup => _set.Options?.ConcurrentDictionaryRefillCleanup == true;
    /// <summary>Whether both entry operations are raw unmanaged scalar stores.</summary>
    /// <summary>The Union root render model of the value, from the payload element or the closed contract, or null.</summary>
    internal PayloadRenderModel? UnionValue => _checkedUnion ?? (Payload is { UnionRoot: true } payload ? payload :
        _contract is { Arguments.Length: 2 } && _contract.Arguments[1].Definition != FormatterDefinitions.GenericUnion &&
        _contract.Arguments[1].Payload is UnionModel union && _set.Options != null &&
        RenderModelFactory.Create(union, _set.Options) is { UnionRoot: true } rendered ? rendered : null);
    private readonly PayloadRenderModel? _checkedUnion;

    /// <summary>Whether matching keys may seed a string or ordinary object value.</summary>
    internal bool ReferenceValue => Value == "string" || Payload != null || _contract?.Arguments[1].OrdinaryObject == true;

    /// <summary>Whether the value uses the ordinary generated object contract.</summary>
    internal bool OrdinaryObjectValue => !_nativeEntries && _contract?.Arguments[1].OrdinaryObject == true;

    /// <summary>Whether the fresh object dictionary can use the generated element reader in Core.</summary>
    internal bool FreshPayloadMap { get; }

    /// <summary>Whether the fresh JSON object dictionary may stream values with the generated reader.</summary>
    internal bool FreshJsonPayloadMap { get; }

    /// <summary>Whether the JSON object reader can fill the exclusive frozen dictionary builder.</summary>
    internal bool PreparedJsonPayloadMap { get; }

    /// <summary>The value that can run in a dense traversal without invoking user code.</summary>
    internal PayloadRenderModel? DenseCompoundValue =>
        FormatterElementEmitter.ReservableCollectionElement(_set, _contract?.Arguments[1] ?? _set.FindFormatter(Value));

    /// <summary>Whether the owner uses the direct scalar pair path.</summary>
    internal bool RawPairs => UsesRawOrStringEntries && Key != "string" && Value != "string";

    /// <summary>Whether both entries already write exactly their native unmanaged representations.</summary>
    internal bool RawPairStorage => RawPairs || _nativeEntries || _contract?.Arguments.All(IsRawEntry) == true;

    /// <summary>Whether a bulk read can preserve each original raw entry operation and its domain checks.</summary>
    internal bool RawPairReadStorage => RawPairStorage && Key != "bool" && Value != "bool" &&
        (_contract == null || _contract.Arguments.All(entry => entry.Layout == null &&
            entry.Payload is null or StructModel { Storage: StructStorage.RawUnmanaged, Versioned: false, Rejection: null }));

    /// <summary>Checks whether a forwarded entry uses the same complete storage copy as its scalar owner.</summary>
    /// <param name="entry">The entry's formatter contract.</param>
    /// <returns>Whether the entry is written as unmanaged storage.</returns>
    private static bool IsRawEntry(FormatterModel entry) => entry.Raw && (entry.Payload == null || entry.RawStorage);

    /// <summary>Whether both members use the direct scalar or string operations.</summary>
    internal bool UsesRawOrStringEntries => _contract == null && Payload == null && !_forwardedValue;
    private int _ends, _cursors, _spans, _readCursors, _readStrings, _readEnds;

    /// <summary>Processes the current formatter contract.</summary>
    /// <param name="writer">The source writer or operation writer.</param>
    /// <param name="dictionary">The dictionary used by this operation.</param>
    /// <param name="key">The key used by this operation.</param>
    /// <param name="value">The value used by this operation.</param>
    /// <param name="memory">The memory used by this operation.</param>
    /// <param name="extension">The extension used by this operation.</param>
    /// <param name="source">The source used by this operation.</param>
    /// <param name="keyMember">The key member used by this operation.</param>
    /// <param name="valueMember">The value member used by this operation.</param>
    /// <param name="payload">The payload used by this operation.</param>
    /// <param name="forwardedValue">The forwarded value used by this operation.</param>
    /// <param name="contract">The normalized closed formatter contract.</param>
    /// <param name="set">The shared formatter publication facts.</param>
    /// <param name="nativeEntries">The native entries used by this operation.</param>
    /// <param name="checkedUnion">The fresh Union value operation under the enclosing input policy.</param>
    /// <param name="allowFreshPayloadMap">Whether all input operations use their ordinary unrestricted profile.</param>
    internal PairedDictionaryContext(CodeWriter writer, string dictionary, string key, string value, string memory, string extension,
        string source = "value", string keyMember = "Key", string valueMember = "Value", PayloadRenderModel? payload = null,
        bool forwardedValue = false, FormatterModel? contract = null, SharedFormatterSet set = default, bool nativeEntries = false,
        PayloadRenderModel? checkedUnion = null, bool allowFreshPayloadMap = false)
    {
        _checkedUnion = checkedUnion;
        _nativeEntries = nativeEntries;
        _contract = contract;
        _set = set;
        Payload = payload;
        _forwardedValue = forwardedValue;
        FormatterModel? sourceModel = set.FindFormatter(dictionary);
        Source = source == "value" && sourceModel?.Supports("ConcurrentTraversal") == true ?
            "global::LuminPack.Code.LuminPackCollectionAccess.Enumerate" + sourceModel.Definition.Substring(sourceModel.Definition.LastIndexOf('.') + 1) + "(" + source + ")" : source;
        KeyMember = keyMember;
        ValueMember = valueMember;
        Extension = extension;
        W = writer;
        Dictionary = dictionary;
        Key = key;
        Value = value;
        Memory = memory;
        Pair = "global::System.Collections.Generic.KeyValuePair<" + key + ", " + value + ">";
        bool payloadMap = allowFreshPayloadMap && Key == "string" && OrdinaryObjectValue &&
            _contract?.Arguments[0].Definition == FormatterRegistry.String;
        FreshPayloadMap = payloadMap && (_contract?.Supports("FreshPayloadMap") == true || _contract?.Supports("ReadPreparedFrozenPayload") == true);
        FreshJsonPayloadMap = payloadMap && _contract?.Supports("FreshJsonPayloadMap") == true;
        PreparedJsonPayloadMap = payloadMap && _contract?.Supports("ReadPreparedFrozenJsonPayload") == true;
    }

    /// <summary>Writes one entry member to the isolated operation state.</summary>
    /// <param name="type">The member keyword or <c>string</c>.</param>
    /// <param name="expression">The member value expression.</param>
    /// <param name="checkBuffer">Whether the writer can still be beyond its growth threshold.</param>
    internal void WriteMember(string type, string expression, bool checkBuffer = true)
    {
        if (_nativeEntries)
        {
            W.Line("operationState.CheckBuffer();");
            W.Line("operationState.EnsureAdditionalCapacity(" + Memory + ".SizeOf<" + type + ">());");
            // A nullable entry is native storage: the by-value overload copies the complete struct, as the original raw pairs did,
            // where the in overload frames it.
            bool nullable = type.EndsWith("?", StringComparison.Ordinal) || type.StartsWith("global::System.Nullable<", StringComparison.Ordinal);
            W.Line("operationState.Advance(global::LuminPack.Core.LuminPackWriter.Write(ref operationState.Cursor, " + (nullable ? string.Empty : "in ") +
                expression + "));");
            return;
        }
        if (_contract != null)
        {
            FormatterElementEmitter.WriteCollectionElement(W, _set, _contract.Arguments[type == Key ? 0 : 1], expression, "operationState", checkBuffer: checkBuffer);
            return;
        }
        if (Payload != null && type == Payload.GlobalName)
        {
            // The value's record body is expanded in place; the expression is an addressable local.
            var body = new List<string>();
            string elementExit = "end" + _ends.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _ends++;
            body.Add("operationState.CheckBuffer();");
            BinaryEmitter.AddSequenceElementWrite(body, Payload, expression, elementExit, "operationState", 0, W, _writeNames, ref _ends,
                ref _cursors, ref _spans);
            foreach (string line in body)
                W.Line(line);
        }
        else if (_forwardedValue && type == Value)
        {
            W.Line("operationState.CheckBuffer();");
            W.Line(GenericOwnerFile.Owner(Extension, Value) + ".Write<TLuminProfile>(ref operationState, in " + expression + ");");
        }
        else if (type != "string")
        {
            W.Line("operationState.CheckBuffer();");
            W.Line("operationState.EnsureAdditionalCapacity(" + Memory + ".SizeOf<" + type + ">());");
            W.Line("operationState.Advance(global::LuminPack.Core.LuminPackWriter.Write(ref operationState.Cursor, in " + expression + "));");
        }
        else
            W.Line("operationState.Write<TLuminProfile>(" + expression + ");");
    }

    /// <summary>Reads one entry member from the isolated operation state into an assignable location.</summary>
    /// <param name="type">The member keyword or <c>string</c>.</param>
    /// <param name="destination">The assignable destination.</param>
    /// <param name="fresh">Whether the destination was initialized to its default value.</param>
    /// <param name="readInt32">Whether a proven intrinsic <c>int</c> should use the checked scalar reader.</param>
    internal void ReadMember(string type, string destination, bool fresh = false, bool readInt32 = false)
    {
        if (readInt32 && type == "int" && (UsesRawOrStringEntries || _nativeEntries ||
            _contract?.Arguments[type == Key ? 0 : 1] is { Raw: true, Layout: null, Payload: null }))
        {
            W.Line(destination + " = operationState.Read<int>();");
            return;
        }
        if (_nativeEntries)
        {
            if (type == "bool")
                W.Line(destination + " = global::LuminPack.Security.LuminPackInputPolicy.ReadBoolean(ref operationState);");
            else
                W.Line("operationState.Read(ref " + Memory + ".As<" + type + ", byte>(ref " + destination + "), " + Memory + ".SizeOf<" + type + ">());");
            return;
        }
        if (_contract != null)
        {
            FormatterElementEmitter.ReadCollectionElement(W, _set, _contract.Arguments[type == Key ? 0 : 1], destination, "operationState", fresh: fresh);
            return;
        }
        if (Payload != null && type == Payload.GlobalName)
        {
            // The value's record body is expanded in place on the caller's reader, which operationState aliases.
            W.Open();
            W.Line(type + " payloadItem = " + destination + ";");
            var body = new List<string>();
            BinaryEmitter.AddSequenceElementRead(body, Payload, "payloadItem", null, W, _readNames, ref _readCursors, ref _readStrings,
                ref _readEnds);
            foreach (string line in body)
                W.Line(line);
            W.Line(destination + " = payloadItem;");
            W.Close();
        }
        else if (_forwardedValue && type == Value)
            ForwardedElementRead.Emit(W, Value, "operationState", destination,
                GenericOwnerFile.Owner(Extension, Value) + ".Read<TLuminProfile>(ref operationState, ref " + destination + ");");
        else if (type == "string")
            W.Line("operationState.Read<TLuminProfile>(ref " + destination + ");");
        else
            W.Line("operationState.Read(ref " + Memory + ".As<" + type + ", byte>(ref " + destination + "), " + Memory + ".SizeOf<" + type + ">());");
    }

    /// <summary>Emits the staged read of <c>length</c> entries into a pooled pair array.</summary>
    /// <param name="consume">The statements that consume the pooled <c>pairs</c> and <c>length</c>.</param>
    /// <param name="knownNonEmpty">Whether the caller has proved the count is positive.</param>
    /// <param name="readInt32Value">Whether to use the checked scalar reader for an intrinsic <c>int</c> value.</param>
    /// <param name="seedStringKeys">Whether matching immutable dictionary keys can seed the staged string reads.</param>
    /// <param name="readPrefix">An optional prefix reader that advances index and supplies seedKeys for a string key.</param>
    /// <param name="useStaging">Whether an available bounded staging lease can serve this pair reader.</param>
    internal void ReadPairs(Action consume, bool knownNonEmpty = false, bool readInt32Value = false, bool seedStringKeys = false,
        Action? readPrefix = null, bool useStaging = false)
    {
        string pool = useStaging ? "global::LuminPack.Utility.LuminStaging<" + Pair + ">" :
            "global::System.Buffers.ArrayPool<" + Pair + ">.Shared";
        W.Line("var pairs = " + pool + ".Rent(length);");
        W.Line("try");
        W.Open();
        if (!knownNonEmpty)
        {
            W.Line("if (length != 0)");
            W.Open();
        }
        bool packed = RawPairReadStorage && Supports("ReadPackedRawPairs");
        if (packed)
        {
            W.Line("if (!global::LuminPack.Utility.LuminTreeStorage.TryReadPackedPairs(ref operationState, pairs, length))");
            W.Open();
        }
        // Rent guarantees at least length slots. Each field is still checked before storing its pair.
        W.Line("ref var first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(pairs);");
        if (seedStringKeys && readPrefix == null)
        {
            W.Line("var prior = value;");
            W.Line("bool seedKeys = prior is not null && prior.Count == length && operationState.CanReuseEnumeratedStringKey<TLuminProfile>(prior.KeyComparer);");
            W.Line("if (seedKeys)");
            W.Indented(() => W.Line("global::LuminPack.Utility.LuminTreeStorage.CopyTo(prior!, global::LuminPack.Code.LuminPackMarshal.CreateSpan(ref first, length));"));
        }
        W.Line("int index = 0;");
        if (readPrefix != null)
        {
            readPrefix();
            W.Line("if (index < length)");
            W.Open();
        }
        W.Line("do");
        W.Open();
        W.Line(seedStringKeys ? "string k = seedKeys ? " + Memory + ".Add(ref first, (nint)(uint)index).Key : default!;" : Key + " k = default !;");
        W.Line(Value + " v = default !;");
        ReadMember(Key, "k", fresh: !seedStringKeys);
        ReadMember(Value, "v", fresh: true, readInt32: readInt32Value);
        W.Line(Memory + ".Add(ref first, (nint)(uint)index) = new " + Pair + "(k!, v);");
        W.Close();
        W.Line("while (++index < length);");
        if (readPrefix != null)
            W.Close();
        if (packed)
            W.Close();
        if (!knownNonEmpty)
            W.Close();
        consume();
        W.Close();
        W.Line("finally");
        W.Open();
        W.Line(pool + ".Return(pairs, " + (useStaging ? "length" :
            "global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + Pair + ">()") + ");");
        W.Close();
    }

    /// <summary>Shares the concrete dictionary's checked pair loop under built-in UTF-16 length profiles.</summary>
    /// <param name="expression">The exact backing dictionary, or null on a failed storage proof.</param>
    internal void ForwardTextDictionary(string expression)
    {
        string concrete = "global::System.Collections.Generic.Dictionary<" + Key + ", " + Value + ">";
        string owner = "global::LuminPack.Binary_" + Extension + "_" + ReadableTypeName.Of(GeneratedNames.PayloadKey(concrete));
        W.Line("if (" + BinaryEmitter.Utf16RecordProfiles(W, "TLuminProfile") + " && " + expression + " is { } direct)");
        W.Open();
        W.Line(owner + ".Write<TLuminProfile>(ref operationState, in direct);");
        W.Line("goto operationComplete_RootWrite;");
        W.Close();
    }

    /// <summary>Emits the counted enumeration write of a nonnull dictionary named <c>value</c>.</summary>
    /// <param name="allowMixedPairs">Whether the exact wrapper can write a captured native and string pair in one reservation.</param>
    /// <param name="unwrapReferenceDictionary">Whether a typed wrapper backing can enumerate the same pairs.</param>
    /// <param name="unwrapRawDictionary">Whether the exact wrapper can write its raw backing dictionary.</param>
    /// <param name="unwrapTypedDictionary">Whether an exact wrapper can enumerate its typed dictionary backing.</param>
    internal void CountedWrite(bool allowMixedPairs = false, bool unwrapReferenceDictionary = false, bool unwrapRawDictionary = false,
        bool unwrapTypedDictionary = false)
    {
        bool mixed = allowMixedPairs && ParallelDictionaryWrite.SupportsMixed(this) && Key != "bool" && Value != "bool";
        bool existingStringBacking = unwrapReferenceDictionary && Key == "string";
        bool unwrapMixedDictionary = mixed && (unwrapTypedDictionary || unwrapReferenceDictionary && Key == "string");
        unwrapReferenceDictionary &= Value == "string" || _contract?.Arguments[1].OrdinaryObject == true;
        bool useTypedBacking = unwrapTypedDictionary || unwrapReferenceDictionary || unwrapMixedDictionary;
        unwrapRawDictionary &= RawPairStorage;
        bool outlineKey = allowMixedPairs && Key == "string" && Value == "string";
        W.Line("int countPosition = operationState.BeginCollection();");
        W.Line("int count = 0;");

        if (unwrapRawDictionary)
        {
            W.Line("if (global::LuminPack.Code.LuminPackCollectionAccess.GetReadOnlyDictionaryStorage(value) is { } rawBacking)");
            W.Open();
            W.Line("if (!global::LuminPack.Code.LuminPackMarshal.TryWriteBoundedDenseRawPairs(ref operationState, rawBacking, out count))");
            W.Open();
            W.Line("count = 0;");
            Entries("rawBacking");
            W.Close();
            W.Close();
            W.Line("else");
            W.Open();
        }
        else if (useTypedBacking)
        {
            string typeGuard = unwrapMixedDictionary && existingStringBacking ? "value.GetType() == typeof(" + Dictionary + ") && " : "";
            string accessor = unwrapTypedDictionary ? "GetReadOnlyDictionaryStorage" : "GetReadOnlyStringDictionaryStorage";
            string match = existingStringBacking ? " is { Count: > 0 } stored)" : " is { } stored)";
            W.Line("if (" + typeGuard + "global::LuminPack.Code.LuminPackCollectionAccess." + accessor + "(value)" + match);
            W.Open();
            Entries("stored", combineText: unwrapReferenceDictionary || unwrapMixedDictionary);
            W.Close();
            W.Line("else");
            W.Open();
        }
        Entries(Source);
        if (useTypedBacking || unwrapRawDictionary)
            W.Close();
        W.Line("operationState.EndCollection(countPosition, count);");
        W.Line("operationState.CheckBuffer();");
        if (outlineKey)
        {
            W.Line(W.MethodImpl("NoInlining"));
            W.Line("static void WriteKey(scoped ref global::LuminPack.Core.LuminPackWriter operationState, string key)");
            W.Open();
            WriteMember(Key, "key");
            W.Close();
        }

        if (unwrapMixedDictionary)
        {
            W.Line(W.MethodImpl("NoInlining"));
            W.Line("static void WriteMixedPairSlow(scoped ref global::LuminPack.Core.LuminPackWriter operationState, " + Key + " key, " + Value + " itemValue)");
            W.Open();
            WriteMember(Key, "key");
            WriteMember(Value, "itemValue");
            W.Close();
        }

        if (unwrapReferenceDictionary && Value != "string")
        {
            W.Line(W.MethodImpl("NoInlining"));
            W.Line("static void WriteKeyThenCheck(scoped ref global::LuminPack.Core.LuminPackWriter operationState, string key)");
            W.Open();
            WriteMember(Key, "key");
            W.Line("operationState.CheckBuffer();");
            W.Close();
        }

        void Entries(string source, bool combineText = false)
        {
            W.Line("foreach (var item in " + source + ")");
            W.Open();
            W.Line("count++;");
            W.Line(Key + " key = item." + KeyMember + ";");
            if (combineText && unwrapMixedDictionary)
            {
                ParallelDictionaryWrite.WriteMixedIfFits(this, "key", "item." + ValueMember, byRef: false);
                W.Line("WriteMixedPairSlow(ref operationState, key, item." + ValueMember + ");");
                W.Close();
                return;
            }
            if (combineText && Value != "string")
            {
                W.Line("if (operationState.RecordRoom() >= operationState.WindowRecordBound<TLuminProfile>(key))");
                W.Open();
                W.Line("ref byte record = ref operationState.Cursor;");
                W.Line("operationState.CompleteRun(operationState.WriteReservedRecordWidth<TLuminProfile>(ref record, key));");
                W.Close();
                W.Line("else");
                W.Open();
                W.Line("WriteKeyThenCheck(ref operationState, key);");
                W.Close();
                W.Line(Value + " itemValue = item." + ValueMember + ";");
                WriteMember(Value, "itemValue", checkBuffer: false);
                W.Close();
                return;
            }
            if (combineText)
            {
                W.Open();
                W.Line("string trailing = item." + ValueMember + ";");
                W.Line("if ((long)operationState.RecordRoom() >= operationState.WindowRecordBound<TLuminProfile>(key) + operationState.WindowRecordBound<TLuminProfile>(trailing))");
                W.Open();
                W.Line("ref byte record = ref operationState.Cursor;");
                W.Line("int keyBytes = operationState.WriteReservedRecordWidth<TLuminProfile>(ref record, key);");
                W.Line("int valueBytes = operationState.WriteReservedRecordWidth<TLuminProfile>(ref " + Memory +
                    ".Add(ref record, (nint)(uint)keyBytes), trailing);");
                W.Line("operationState.CompleteRun(keyBytes + valueBytes);");
                W.Line("continue;");
                W.Close();
                W.Close();
            }
            if (mixed)
                ParallelDictionaryWrite.WriteMixedIfFits(this, "key", "item." + ValueMember, byRef: false);
            if (outlineKey)
                W.Line("WriteKey(ref operationState, key);");
            else
                WriteMember(Key, "key");
            W.Line(Value + " itemValue = item." + ValueMember + ";");
            WriteMember(Value, "itemValue");
            W.Close();
        }
    }

    private bool UsesDenseView => _set.Options.DenseDictionaryView && Source == "value" &&
        Dictionary.StartsWith("global::System.Collections.Generic.Dictionary<", StringComparison.Ordinal);

    private bool RawKey => _contract != null && _contract.Arguments[0] is { Raw: true, Payload: null } && Key != "bool";

    private bool BoundedKey => RawKey && Key != Value && _contract!.Arguments[1] is { Raw: false } &&
        Value != "string" && Supports("BinaryRawPairs");

    /// <summary>Checks that a dictionary key already writes its complete native storage as a single value.</summary>
    /// <param name="key">The key's own formatter contract.</param>
    /// <returns>Whether a reserved store preserves the original key format.</returns>
    private static bool WindowKey(FormatterModel key) => key.Type != "bool" && key.Layout == null && IsRawEntry(key) &&
        key.Payload is null or StructModel { Storage: StructStorage.RawUnmanaged, Versioned: false, Rejection: null };

    /// <summary>Checks the closed key and record before a dictionary is considered for generic sharing.</summary>
    /// <param name="set">The shared formatter publication facts.</param>
    /// <param name="model">The concrete dictionary contract.</param>
    /// <returns>The positional value writer when both halves support a single capacity proof.</returns>
    internal static BinaryObjectWindow? ObjectWindow(SharedFormatterSet set, FormatterModel model) =>
        set.Options.DenseDictionaryView && model.Supports("BinaryRawPairs") && WindowKey(model.Arguments[0])
            ? BinaryObjectWindow.Create(set, model, model.Arguments[1]) : null;

    /// <summary>Emits a bounded dictionary write with only the entry and output cursors in the hot loop.</summary>
    /// <returns>Whether the concrete dictionary owns its root write, including null and fallback handling.</returns>
    internal bool TryWriteBoundedDictionary()
    {
        if (!UsesDenseView || _checkedUnion != null || _contract is not { Arguments.Length: 2 } ||
            !WindowKey(_contract.Arguments[0]) || !Supports("BinaryRawPairs"))
            return false;
        var window = ObjectWindow(_set, _contract);
        var root = UnionValue;
        if (window == null && (root == null || !UnionEmitter.HasFixedWriters(root)))
            return false;

        const string marshal = "global::LuminPack.Code.LuminPackMarshal";
        const string writer = "global::LuminPack.Core.LuminPackWriter";
        string view = marshal + ".DictionaryView<" + Key + ", " + Value + ">";
        W.Line("int count = input is null ? 0 : input.Count;");
        W.Line("if (count == 0 || !" + marshal + ".TryGetDenseDictionaryView(input, out var dictionaryView) || dictionaryView._count != count)");
        W.Open();
        W.Line("WriteOther(ref writer, input, count);");
        W.Line("return;");
        W.Close();
        W.Line("int version = dictionaryView._version;");
        W.Line("ref var entryRef = ref " + marshal + ".GetNotNullArrayReference(dictionaryView._entries!);");
        W.Line("ref byte cursor = ref writer.Cursor;");
        W.Line("int remaining = count;");
        if (window != null)
            WriteObjectEntries(window);
        else
            UnionEmitter.WriteDictionaryWindow(root!, W, Key);
        W.Line("if (remaining != 0)");
        W.Open();
        W.Line("WriteRemaining(ref writer, ref cursor, ref entryRef, count - remaining, count, dictionaryView, version);");
        W.Line("return;");
        W.Close();
        CheckDenseVersion();
        W.Line("writer.CommitRecords(ref cursor);");
        W.Blank();

        // Keep the full operation state off the fixed loop's stack. Only these paths can grow or invoke user code.
        W.Line(W.MethodImpl("NoInlining"));
        W.Line("static void WriteRemaining(scoped ref " + writer + " writer, ref byte cursor, ref " + view +
            ".Entry entryRef, int index, int count, " + view + " dictionaryView, int version)");
        W.Open();
        W.Line(writer + " operationState = default;");
        W.Line("writer.CopyTo(ref operationState);");
        W.Line("if (" + Memory + ".AreSame(ref cursor, ref writer.Cursor))");
        W.Indented(() => W.Line("operationState.WriteCollectionHeader(count);"));
        W.Line("else");
        W.Indented(() => W.Line("operationState.CommitRecords(ref cursor);"));
        WriteDenseEntries();
        W.Line("operationState.CheckBuffer();");
        W.Line("operationState.CopyTo(ref writer);");
        W.Close();
        W.Blank();

        W.Line(W.MethodImpl("NoInlining"));
        W.Line("static void WriteOther(scoped ref " + writer + " writer, " + Dictionary + " input, int count)");
        W.Open();
        W.Line(writer + " operationState = default;");
        W.Line("writer.CopyTo(ref operationState);");
        W.Line("if (input is null)");
        W.Open();
        W.Line("operationState.EnsureAdditionalCapacity(4);");
        W.Line("operationState.WriteNullCollectionHeader();");
        W.Close();
        W.Line("else");
        W.Open();
        W.Line("operationState.WriteCollectionHeader(count);");
        W.Line("if (count != 0) WriteSparseDictionary(ref operationState, input, count);");
        W.Line("operationState.CheckBuffer();");
        W.Close();
        W.Line("operationState.CopyTo(ref writer);");
        W.Close();
        WriteDenseHelpers();
        return true;
    }

    /// <summary>Writes dense entries only after proving room for the header, keys and widest non-null values.</summary>
    /// <param name="window">The same positional record writer used by contiguous collections.</param>
    private void WriteObjectEntries(BinaryObjectWindow window)
    {
        const string writer = "global::LuminPack.Core.LuminPackWriter";
        W.Line("if (writer.RecordRoom() >= 4L + (long)count * (" + Memory + ".SizeOf<" + Key + ">() + (long)" + window.Width + "))");
        W.Open();
        W.Line("cursor = ref " + writer + ".WriteReserved<int>(ref cursor, in count);");
        W.Line("do");
        W.Open();
        W.Line("cursor = ref " + writer + ".WriteReserved<" + Key + ">(ref cursor, in entryRef.Key);");
        W.Line("var item = entryRef.Value;");
        window.WriteItem(W);
        W.Line("entryRef = ref " + Memory + ".Add(ref entryRef, 1);");
        W.Close();
        W.Line("while (--remaining != 0);");
        W.Close();
    }

    /// <summary>Emits a concrete dictionary traversal in storage order, falling back to enumeration for sparse or unsupported storage.</summary>
    internal void DenseWrite()
    {
        if (!UsesDenseView)
        {
            CountedWrite();
            return;
        }
        const string marshal = "global::LuminPack.Code.LuminPackMarshal";
        W.Line("int count = value.Count;");
        W.Line("operationState.WriteCollectionHeader(count);");
        W.Line("if (count != 0)");
        W.Open();
        W.Line("if (!" + marshal + ".TryGetDenseDictionaryView(value, out var dictionaryView) || dictionaryView._count != count)");
        W.Indented(() => W.Line("WriteSparseDictionary(ref operationState, value, count);"));
        W.Line("else");
        W.Open();
        W.Line("int version = dictionaryView._version;");
        W.Line("ref var entryRef = ref " + marshal + ".GetNotNullArrayReference(dictionaryView._entries!);");
        W.Line("int index = 0;");
        WriteDenseEntries();
        W.Close();
        W.Close();
        W.Line("operationState.CheckBuffer();");
        WriteDenseHelpers();
    }

    /// <summary>Continues from the first unwritten key, including the value that requires registration dispatch.</summary>
    private void WriteDenseEntries()
    {
        const string marshal = "global::LuminPack.Code.LuminPackMarshal";
        string width = Memory + ".SizeOf<" + Key + ">()";
        W.Line("do");
        W.Open();
        W.Line("ref var entry = ref entryRef;");
        if (BoundedKey)
        {
            W.Line(Value + " itemValue;");
            W.Line("if (operationState.RecordRoom() >= " + width + ")");
            W.Open();
            W.Line("operationState.CompleteRun(global::LuminPack.Core.LuminPackWriter.Write(ref operationState.Cursor, in entry.Key));");
            W.Line("itemValue = entry.Value;");
            W.Close();
            W.Line("else");
            W.Indented(() => W.Line("itemValue = WriteKeyAtBoundary(ref operationState, in entry.Key, in entry.Value);"));
            WriteMember(Value, "itemValue", checkBuffer: false);
        }
        else
        {
            W.Line("operationState.CheckBuffer();");
            if (RawKey)
            {
                W.Line(marshal + ".CopyBlockUnaligned(ref operationState.Cursor, ref " + Memory + ".As<" + Key + ", byte>(ref entry.Key), (uint)" +
                    width + ");");
                W.Line("operationState.Advance(" + width + ");");
            }
            else
            {
                W.Line(Key + " key = entry.Key;");
                WriteMember(Key, "key");
            }
            W.Line(Value + " itemValue = entry.Value;");
            WriteMember(Value, "itemValue");
        }
        W.Line("entryRef = ref " + Memory + ".Add(ref entryRef, 1);");
        W.Close();
        W.Line("while (++index < count);");
        CheckDenseVersion();
    }

    /// <summary>Rejects mutations, including removals that leave a free entry without changing the version.</summary>
    private void CheckDenseVersion()
    {
        W.Line("if (dictionaryView._version != version || dictionaryView._count != count || dictionaryView._freeCount != 0)");
        W.Indented(() => W.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();"));
    }

    /// <summary>Outlines key growth and sparse enumeration for either dense traversal.</summary>
    private void WriteDenseHelpers()
    {
        W.Blank();
        if (BoundedKey)
        {
            string width = Memory + ".SizeOf<" + Key + ">()";
            W.Line(W.MethodImpl("NoInlining"));
            W.Line("static " + Value + " WriteKeyAtBoundary(ref global::LuminPack.Core.LuminPackWriter state, in " + Key + " key, in " + Value + " value)");
            W.Open();
            W.Line("state.CheckBuffer();");
            W.Line("state.EnsureAdditionalCapacity(" + width + ");");
            W.Line("state.Write(in key);");
            W.Line(Value + " item = value;");
            W.Line("state.CheckBuffer();");
            W.Line("return item;");
            W.Close();
            W.Blank();
        }
        W.Line("[global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]");
        W.Line("static void WriteSparseDictionary(ref global::LuminPack.Core.LuminPackWriter operationState, " + Dictionary + " source, int expectedCount)");
        W.Open();
        W.Line("foreach (var item in source)");
        W.Open();
        W.Line(Key + " key = item.Key;");
        WriteMember(Key, "key");
        W.Line(Value + " itemValue = item.Value;");
        WriteMember(Value, "itemValue");
        W.Close();
        // Remove and Clear can leave the enumerator valid even though the written header is stale.
        W.Line("if (source.Count != expectedCount)");
        W.Indented(() => W.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();"));
        W.Line("operationState.CheckBuffer();");
        W.Close();
    }

    /// <summary>Emits the write that copies a tree-backed dictionary's pairs once before writing them in order.</summary>
    /// <param name="source">The exact concrete tree expression.</param>
    /// <param name="writeHeader">Whether to write the count or leave it to the caller's counted frame.</param>
    internal void TreeWrite(string source = "value", bool writeHeader = true)
    {
        W.Line("int count = " + source + ".Count;");
        if (writeHeader)
        {
            W.Line("operationState.EnsureAdditionalCapacity(sizeof(int));");
            W.Line("operationState.WriteCollectionHeader(count);");
        }
        W.Line("if (count != 0)");
        W.Open();
        W.Line("var pairs = global::System.Buffers.ArrayPool<" + Pair + ">.Shared.Rent(count);");
        W.Line("try");
        W.Open();
        const string marshal = "global::LuminPack.Code.LuminPackMarshal";
        W.Line("ref var firstPair = ref " + marshal + ".GetNotNullArrayReference(pairs);");
        W.Line("global::LuminPack.Utility.LuminTreeStorage.CopyTo(" + source + ", " + marshal + ".CreateSpan(ref firstPair, count));");
        bool packed = RawPairStorage && Supports("PackedTreeRawPairs");
        if (packed)
        {
            W.Line("if (!global::LuminPack.Utility.LuminTreeStorage.TryWritePackedPairs(ref operationState, pairs, count))");
            W.Open();
        }
        bool fused = BeginRawRun("pair.Key", "pair.Value",
            "ref var pair = ref " + Memory + ".Add(ref firstPair, (nint)(uint)index);");
        bool mixed = ParallelDictionaryWrite.SupportsMixed(this);
        bool stringPairs = UsesRawOrStringEntries && Key == "string" && Value == "string" && Supports("BinaryStringPairPrefix");
        bool boundedKey = Key == "string" && OrdinaryObjectValue && Supports("SortedTreeBinaryBoundedKey");
        W.Line("int index = 0;");
        W.Line("do");
        W.Open();
        W.Line("ref var pair = ref " + Memory + ".Add(ref firstPair, (nint)(uint)index);");
        if (mixed)
            ParallelDictionaryWrite.WriteMixedIfFits(this, "pair.Key", "pair.Value", byRef: false);
        if (stringPairs)
        {
            W.Line("index += operationState.WriteStringPairPrefix<TLuminProfile>(" + marshal + ".CreateSpan(ref pair, count - index));");
            W.Line("if (index == count) break;");
            W.Line("pair = ref " + Memory + ".Add(ref firstPair, (nint)(uint)index);");
        }
        W.Line(Key + " key = pair.Key;");
        if (boundedKey)
            ParallelDictionaryWrite.WriteBoundedKey(this);
        else
            WriteMember(Key, "key");
        W.Line(Value + " itemValue = pair.Value;");
        WriteMember(Value, "itemValue");
        W.Close();
        W.Line("while (++index < count);");
        if (fused)
            W.Close();
        if (packed)
            W.Close();
        W.Close();
        W.Line("finally");
        W.Open();
        W.Line("global::System.Buffers.ArrayPool<" + Pair + ">.Shared.Return(pairs,");
        W.Indented(() => W.Line("global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + Pair + ">());"));
        W.Close();
        W.Close();
        W.Line(writeHeader ? "operationState.CheckBuffer();" : "return count;");
        if (boundedKey)
            ParallelDictionaryWrite.WriteBoundedKeyFallback(this);
    }

    /// <summary>Writes a bounded raw run and opens the original checked fallback block when supported.</summary>
    /// <param name="key">The current key expression.</param>
    /// <param name="value">The current value expression.</param>
    /// <returns>Whether the checked fallback block was opened.</returns>
    /// <param name="setup">The optional statement selecting the current record.</param>
    internal bool BeginRawRun(string key, string value, string? setup = null)
    {
        if (!RawPairStorage || !Supports("BinaryRawPairs"))
            return false;
        string keyWidth = Memory + ".SizeOf<" + Key + ">()";
        string pairWidth = "(" + keyWidth + " + " + Memory + ".SizeOf<" + Value + ">())";
        const string writer = "global::LuminPack.Core.LuminPackWriter";
        W.Line("long byteCount = (long)count * " + pairWidth + ";");
        W.Line("if (operationState.RecordRoom() >= byteCount)");
        W.Open();
        W.Line("ref byte record = ref operationState.Cursor;");
        W.Line("int index = 0;");
        W.Line("do");
        W.Open();
        if (setup != null)
            W.Line(setup);
        W.Line(writer + ".Write(ref record, " + key + ");");
        W.Line(writer + ".Write(ref " + Memory + ".Add(ref record, " + keyWidth + "), " + value + ");");
        W.Line("record = ref " + Memory + ".Add(ref record, " + pairWidth + ");");
        W.Close();
        W.Line("while (++index < count);");
        W.Line("operationState.CompleteRun((int)byteCount);");
        W.Close();
        W.Line("else");
        W.Open();
        return true;
    }
}

/// <summary>Describes how one paired dictionary family differs from the shared owner template.</summary>
internal sealed class PairedDictionarySpec
{
    /// <summary>Emits the binary write of a nonnull dictionary named <c>value</c> on <c>operationState</c>.</summary>
    internal Action<PairedDictionaryContext> WriteBody { get; }

    /// <summary>Emits the binary read after a non-negative <c>length</c>, or the whole read when it owns the header.</summary>
    internal Action<PairedDictionaryContext> ReadBody { get; }

    /// <summary>The statement that stores the staged JSON entry <c>key</c> and <c>itemValue</c>.</summary>
    internal string JsonAdd { get; }

    /// <summary>Emits the JSON destination preparation in place of the default create-or-clear.</summary>
    internal Action<PairedDictionaryContext>? JsonBefore { get; }

    /// <summary>Emits the statements that publish the staged JSON entries.</summary>
    internal Action<PairedDictionaryContext>? JsonAfter { get; }

    /// <summary>Whether the binary read reads the count header itself.</summary>
    internal bool ReadsHeader { get; }

    /// <summary>Whether the JSON roots are kept out of their callers.</summary>
    internal bool OutlineJson { get; }

    /// <summary>Whether the JSON traversal captures both entry members before output.</summary>
    internal bool CapturesJsonPairs { get; }

    /// <summary>Whether JSON key seeding bounds concurrent traversal by the initial count.</summary>
    internal bool BoundedJsonSnapshot { get; }

    /// <summary>The expression that enumerates the entries of <c>value</c>.</summary>
    internal string Source { get; }

    /// <summary>The entry member that holds the key.</summary>
    internal string KeyMember { get; }

    /// <summary>The entry member that holds the value.</summary>
    internal string ValueMember { get; }

    /// <summary>Describes the dictionary family's framing, traversal and insertion operations.</summary>
    /// <param name="writeBody">The binary entry writer.</param>
    /// <param name="readBody">The binary entry reader.</param>
    /// <param name="jsonAdd">The JSON insertion statement.</param>
    /// <param name="jsonBefore">The optional JSON destination preparation.</param>
    /// <param name="jsonAfter">The optional publication of staged JSON entries.</param>
    /// <param name="readsHeader">Whether the binary reader owns its count header.</param>
    /// <param name="source">The expression that enumerates the entries.</param>
    /// <param name="keyMember">The member exposing each key.</param>
    /// <param name="valueMember">The member exposing each value.</param>
    /// <param name="outlineJson">Whether to keep the JSON roots out of their callers.</param>
    /// <param name="capturesJsonPairs">Whether all JSON traversals capture an entry before output.</param>
    /// <param name="boundedJsonSnapshot">Whether JSON key seeding bounds concurrent traversal by the initial count.</param>
    internal PairedDictionarySpec(Action<PairedDictionaryContext> writeBody, Action<PairedDictionaryContext> readBody, string jsonAdd,
        Action<PairedDictionaryContext>? jsonBefore = null, Action<PairedDictionaryContext>? jsonAfter = null, bool readsHeader = false,
        string source = "value", string keyMember = "Key", string valueMember = "Value", bool outlineJson = false, bool capturesJsonPairs = false,
        bool boundedJsonSnapshot = false)
    {
        Source = source;
        KeyMember = keyMember;
        ValueMember = valueMember;
        WriteBody = writeBody;
        ReadBody = readBody;
        JsonAdd = jsonAdd;
        JsonBefore = jsonBefore;
        JsonAfter = jsonAfter;
        ReadsHeader = readsHeader;
        OutlineJson = outlineJson;
        CapturesJsonPairs = capturesJsonPairs;
        BoundedJsonSnapshot = boundedJsonSnapshot;
    }
}

/// <summary>Renders the shared binary and JSON formatter owner of a closed dictionary of raw scalar or string entries.</summary>
/// <remarks>The binary wire contains the count followed by each key and its value. JSON maps can use string keys as property names.
/// The binary algorithms and the JSON destination handling are supplied by the family through
/// <see cref="PairedDictionarySpec"/>.</remarks>
internal static class PairedDictionaryOwnerTemplate
{
    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed dictionary owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <param name="spec">The family algorithms.</param>
    /// <param name="checkedUnion">The fresh Union value operation under the enclosing input policy.</param>
    /// <param name="allowFreshPayloadMap">Whether the generated map reader can consume unrestricted keys and values.</param>
    /// <param name="retainStringKeys">Whether the binary read preserves existing equivalent key instances.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, DictionaryOwnerFact fact, GeneratedOperations operations, PairedDictionarySpec spec,
        PayloadRenderModel? checkedUnion = null, bool retainStringKeys = false, bool allowFreshPayloadMap = false)
    {
        using var w = new CodeWriter(set.AvailableAliases);
        string serializer = w.A("LuminPackSerializer");
        const string writer = "LuminPackWriter";
        const string reader = "LuminPackReader";
        string jsonWriter = w.A("LuminPackJsonWriter");
        string jsonReader = w.A("LuminPackJsonReader");
        string exception = w.A("LuminPackExceptionHelper");
        string options = w.A("ILuminPackOptions");
        string utf16 = w.A("LuminPackUtf16LengthOptions");
        string code = w.A("LuminPackCode");
        string memory = w.A("Unsafe");
        string preserve = w.Preserve;
        string inline = w.MethodImpl("AggressiveInlining");
        string extension = set.Extension!;
        string key = fact.Key, value = fact.Value, dictionary = fact.DeclaredType;
        string type = ReadableTypeName.Of(GeneratedNames.PayloadKey(dictionary));
        string roots = "LuminRoots_" + type;
        string owner = "Binary_" + extension + "_" + type;
        string keyOwner = "global::LuminPack." + GeneratedNames.Owner(extension, key);
        string valueOwner = fact.Element != null ? "global::LuminPack." + fact.Element.Owner : "global::LuminPack." + GeneratedNames.Owner(extension, value);
        bool nativeEntries = fact.Family.NativeEntries && fact.Contract?.Arguments.All(argument => argument.RawStorage) == true;
        string minimum = nativeEntries ? memory + ".SizeOf<" + key + ">() + " + memory + ".SizeOf<" + value + ">()" : fact.Contract != null ? FormatterElementEmitter.CollectionMinimum(fact.Contract.Arguments[0]) + " + " +
            FormatterElementEmitter.CollectionMinimum(fact.Contract.Arguments[1]) : (key != "string" ? memory + ".SizeOf<" + key + ">()" : "1") + " + " +
            (value != "string" && fact.Element == null && !fact.ForwardedValue ? memory + ".SizeOf<" + value + ">()" : "1");
        const string generic = "    where TLuminProfile : struct, ";
        bool propertyKeys = fact.Family.IsMap && DictionaryJsonPropertyReader.Supports(key);
        var context = new PairedDictionaryContext(w, dictionary, key, value, memory, extension, spec.Source, spec.KeyMember, spec.ValueMember,
            fact.Element, fact.ForwardedValue, fact.Contract, set, nativeEntries, checkedUnion, allowFreshPayloadMap);
        bool optimizeTreeWrite = context.OptimizeBinaryTraversal &&
            (context.Supports("CopyImmutableHashTree") || context.Supports("CopyImmutableSortedTree"));
        bool localReader = fact.Element == null && !fact.ForwardedValue && fact.Contract == null;

        return FormatterOwnerFile.Render(w, operations, "internal static partial class " + roots, "internal static partial class " + owner,
            null, EmitBinaryWrite, EmitBinaryRead, EmitJsonWrite, EmitJsonRead);

        void EmitBinaryWrite(FormatterSection section)
        {
            switch (section)
            {
                case FormatterSection.Entries:
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void Serialize_" + type + "(");
                    w.Line("    scoped ref " + writer + " writer,");
                    w.Line("    scoped in " + dictionary + " input)");
                    w.Line("        => " + roots + ".RootWrite<" + utf16 + ">(ref writer, input);");
                    w.Blank();
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void Serialize_" + type + "<TLuminProfile>(");
                    w.Line("    scoped ref " + writer + " writer,");
                    w.Line("    scoped in " + dictionary + " input)");
                    w.Line(generic + options + " => " + roots + ".RootWrite<TLuminProfile>(ref writer, input);");
                    w.Blank();
                    break;
                case FormatterSection.Roots:
                    w.Line(preserve);
                    w.Line(w.MethodImpl("NoInlining", optimizeTreeWrite));
                    w.Line("internal static void RootWrite<TLuminProfile>(");
                    w.Line("    scoped ref " + writer + " writer,");
                    w.Line("    " + dictionary + " input)");
                    w.Line(generic + options);
                    w.Open();
                    if (context.TryWriteBoundedDictionary())
                    {
                        w.Close();
                        w.Blank();
                        break;
                    }
                    w.Line(writer + " operationState = default;");
                    w.Line("writer.CopyTo(ref operationState);");
                    w.Line("var value = input;");
                    w.Line("if (value is null)");
                    w.Open();
                    w.Line("operationState.EnsureAdditionalCapacity(4);");
                    w.Line(memory + ".WriteUnaligned(ref operationState.Cursor, " + code + ".NullCollection);");
                    w.Line("operationState.Advance(4);");
                    w.Line("goto operationComplete_RootWrite;");
                    w.Close();
                    w.Blank();
                    context.WriteStringPayloadWindow();
                    spec.WriteBody(context);
                    w.Blank();
                    w.Line("operationComplete_RootWrite:");
                    w.Indented(() => w.Line(";"));
                    w.Line("operationState.CopyTo(ref writer);");
                    w.Close();
                    w.Blank();
                    break;
                case FormatterSection.Owner:
                    w.Line(inline);
                    w.Line("internal static void Write(");
                    w.Line("    this ref " + writer + " state,");
                    w.Line("    in " + dictionary + " value)");
                    w.Line("        => " + serializer + "." + roots + ".RootWrite<" + utf16 + ">(ref state, value);");
                    w.Blank();
                    w.Line(inline);
                    w.Line("internal static void Write<TOptions>(");
                    w.Line("    this ref " + writer + " state,");
                    w.Line("    in " + dictionary + " value)");
                    w.Line("    where TOptions : struct, " + options + " => " + serializer + "." + roots + ".RootWrite<TOptions>(ref state, value);");
                    w.Blank();
                    break;
            }
        }

        void EmitBinaryRead(FormatterSection section)
        {
            switch (section)
            {
                case FormatterSection.Entries:
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void Deserialize_" + type + "(");
                    w.Line("    scoped ref " + reader + " reader,");
                    w.Line("    scoped ref " + dictionary + " value)");
                    w.Line("        => " + roots + ".RootRead<" + utf16 + ">(ref reader, ref value);");
                    w.Blank();
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void Deserialize_" + type + "<TLuminProfile>(");
                    w.Line("    scoped ref " + reader + " reader,");
                    w.Line("    scoped ref " + dictionary + " value)");
                    w.Line(generic + options + " => " + roots + ".RootRead<TLuminProfile>(ref reader, ref value);");
                    w.Blank();
                    break;
                case FormatterSection.Roots:
                    w.Line(preserve);
                    w.Line(w.MethodImpl("NoInlining"));
                    w.Line("internal static void RootRead<TLuminProfile>(");
                    w.Line("    scoped ref " + reader + " reader,");
                    w.Line("    scoped ref " + dictionary + " value)");
                    w.Line(generic + options);
                    w.Open();
                    if (localReader)
                    {
                        w.Line(reader + " operationState = default;");
                        w.Line("reader.CopyTo(ref operationState);");
                    }
                    else
                        w.Line("ref var operationState = ref reader;");
                    if (!spec.ReadsHeader)
                    {
                        // The original Dictionary, SortedDictionary and SortedList reads took TryReadCollectionHead: one byte per entry.
                        w.Line("int length = operationState.ReadLength(" + (context.UnionValue == null && minimum.Split('+').Any(part => part.Trim() != "0") && (dictionary.StartsWith("global::System.Collections.Generic.Dictionary<", System.StringComparison.Ordinal) ||
                            dictionary.StartsWith("global::System.Collections.Generic.SortedDictionary<", System.StringComparison.Ordinal) ||
                            dictionary.StartsWith("global::System.Collections.Generic.SortedList<", System.StringComparison.Ordinal)) ? "1" : minimum) + ");");
                        w.Line("if (length < 0)");
                        w.Open();
                        w.Line("value = null;");
                        w.Line("goto operationComplete_RootRead;");
                        w.Close();
                        w.Blank();
                    }
                    spec.ReadBody(context);
                    w.Blank();
                    w.Line("operationComplete_RootRead:");
                    w.Indented(() => w.Line(";"));
                    if (localReader)
                        w.Line("operationState.CopyTo(ref reader);");
                    w.Close();
                    w.Blank();
                    // This stateless reader preserves the closed element strategy even for a shared generic owner.
                    if (context.Supports("ImmutableStringDictionaryReader") || context.FreshPayloadMap)
                    {
                        w.Line("private readonly struct MapValueReader : global::LuminPack.Code.ILuminPackReader<" + context.Value + ">");
                        w.Open();
                        w.Line(inline);
                        w.Line("public void Read<TLuminProfile>(scoped ref " + reader + " operationState, scoped ref " + context.Value + " item)");
                        w.Line(generic + options);
                        w.Open();
                        if (context.FreshPayloadMap)
                        {
                            // The payload map always supplies an empty slot. Let the JIT see that
                            // initial value when it inlines the concrete element strategy.
                            w.Line(context.Value + " fresh = default!;");
                            context.ReadMember(context.Value, "fresh", fresh: true);
                            w.Line("item = fresh;");
                        }
                        else
                            context.ReadMember(context.Value, "item", fresh: true);
                        w.Close();
                        w.Close();
                    }
                    if (retainStringKeys && key == "string")
                    {
                        DictionarySlotReuseEmitter.EmitStringKeyRetention(w, dictionary, context.Pair,
                            alternateLookup: set.Options?.CSharpVersion >= 1300);
                        w.Blank();
                    }
                    break;
                case FormatterSection.Owner:
                    w.Line(inline);
                    w.Line("internal static void Read(");
                    w.Line("    this ref " + reader + " state,");
                    w.Line("    ref " + dictionary + " value)");
                    w.Line("        => " + serializer + "." + roots + ".RootRead<" + utf16 + ">(ref state, ref value);");
                    w.Blank();
                    w.Line(inline);
                    w.Line("internal static void Read<TOptions>(");
                    w.Line("    this ref " + reader + " state,");
                    w.Line("    ref " + dictionary + " value)");
                    w.Line("    where TOptions : struct, " + options + " => " + serializer + "." + roots + ".RootRead<TOptions>(ref state, ref value);");
                    w.Blank();
                    break;
            }
        }

        void EmitJsonWrite(FormatterSection section)
        {
            switch (section)
            {
                case FormatterSection.Entries:
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void SerializeJson_" + type + "(");
                    w.Line("    scoped ref " + jsonWriter + " writer,");
                    w.Line("    scoped in " + dictionary + " input)");
                    w.Line("        => " + roots + ".RootWriteJson<" + utf16 + ">(ref writer, input);");
                    w.Blank();
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void SerializeJson_" + type + "<TLuminProfile>(");
                    w.Line("    scoped ref " + jsonWriter + " writer,");
                    w.Line("    scoped in " + dictionary + " input)");
                    w.Line(generic + options + " => " + roots + ".RootWriteJson<TLuminProfile>(ref writer, input);");
                    w.Blank();
                    break;
                case FormatterSection.Roots:
                {
                    w.Line(preserve);
                    if (spec.OutlineJson)
                        w.Line(w.MethodImpl("NoInlining"));
                    w.Line("internal static void RootWriteJson<TLuminProfile>(");
                    w.Line("    scoped ref " + jsonWriter + " writer,");
                    w.Line("    " + dictionary + " input)");
                    w.Line(generic + options);
                    w.Open();
                    w.Line("var value = input;");
                    w.Line("if (value == null)");
                    w.Open();
                    w.Line("writer.WriteNull<TLuminProfile>();");
                    w.Line("return;");
                    w.Close();
                    w.Blank();
                    bool readOnlyWrapper = dictionary.StartsWith("global::System.Collections.ObjectModel.ReadOnlyDictionary<", StringComparison.Ordinal);
                    bool properties = propertyKeys && (key != "string" || !readOnlyWrapper || context.Supports("ReadOnlyTypedDictionaryStorage"));
                    // An arbitrary interface implementation or wrapper can enumerate a null key, which requires pair framing.
                    if (properties && key == "string" && fact.Family.ForwardsToDictionary)
                    {
                        if (readOnlyWrapper)
                            w.Line("var backing = global::LuminPack.Code.LuminPackCollectionAccess.GetReadOnlyDictionaryStorage(value);");
                        string known = readOnlyWrapper
                            ? "backing is not null"
                            : "value.GetType() == typeof(global::System.Collections.Generic.Dictionary<string, " + value + ">)";
                        if (!readOnlyWrapper && set.FindFormatter(dictionary) is { } map)
                        {
                            const string prefix = "JsonPropertyMap:";
                            foreach (string capability in map.Capabilities)
                                if (capability.StartsWith(prefix, StringComparison.Ordinal))
                                    known += " || value.GetType() == typeof(global::" + capability.Substring(prefix.Length) + "<string, " + value + ">)";
                            foreach (string family in new[] { "ImmutableDictionary", "ImmutableSortedDictionary" })
                                if (map.Supports(family + "Traversal"))
                                    known += " || value is global::System.Collections.Immutable." + family + "<string, " + value + ">";
                            if (map.Supports("FrozenDictionaryTraversal"))
                                known += " || value is global::System.Collections.Frozen.FrozenDictionary<string, " + value + ">";
                            if (map.Supports("ReadOnlyTypedDictionaryStorage"))
                                known += " || (value is global::System.Collections.ObjectModel.ReadOnlyDictionary<string, " + value +
                                    "> wrapper && global::LuminPack.Code.LuminPackCollectionAccess.GetReadOnlyDictionaryStorage(wrapper) is not null)";
                        }
                        EmitUnknownMap(known);
                    }
                    else if (properties && key == "string" && dictionary.StartsWith("global::System.Collections.Immutable.IImmutableDictionary<", StringComparison.Ordinal))
                    {
                        EmitUnknownMap("value is global::System.Collections.Immutable.ImmutableDictionary<string, " + value +
                            "> || value is global::System.Collections.Immutable.ImmutableSortedDictionary<string, " + value + ">");
                    }
                    w.Line(properties ? "writer.WriteObjectStart<TLuminProfile>();" : "writer.WriteArrayStart<TLuminProfile>();");
                    var pairWriter = new DictionaryJsonPairWriter(w, keyOwner, valueOwner, key, value,
                        context.Supports("JsonIntegerPair") && context.RawPairs, utf8Only: context.Supports("PriorityQueueTraversal"),
                        capturedPair: spec.CapturesJsonPairs, properties: properties, keyName: spec.KeyMember, valueName: spec.ValueMember,
                        stringKeyProperty: context.Supports("JsonStringKeyProperty"),
                        integerKeyProperty: context.Supports("JsonIntegerKeyProperty"),
                        integerPropertyName: context.Supports("JsonIntegerPropertyName"));
                    bool hashTree = EmitTree("ImmutableDictionary", "CopyImmutableHashTree");
                    bool sortedTree = EmitTree("ImmutableSortedDictionary", "CopyImmutableSortedTree");
                    if ((hashTree || sortedTree) && !dictionary.StartsWith("global::System.Collections.Immutable.IImmutableDictionary<", StringComparison.Ordinal))
                    {
                        w.Close();
                        w.Blank();
                        break;
                    }
                    if (properties && key == "string" && context.Supports("JsonConcurrentWriter"))
                    {
                        const string access = "global::LuminPack.Code.LuminPackCollectionAccess.";
                        w.Line("if (!" + access + "TryWriteConcurrentDictionaryJson<TLuminProfile, " + value + ">(ref writer, value))");
                        w.Indented(() => w.Line("WriteEnumerated(ref writer, value);"));
                        EmitLocalLoop("WriteEnumerated", dictionary, access + "EnumerateConcurrentDictionary(items)");
                    }
                    else if (context.Supports("JsonSortedTraversal"))
                    {
                        w.Line("if (global::LuminPack.Utility.LuminTreeStorage.TryGetSortedTraversal(value, out var traversal))");
                        w.Open();
                        w.Line("while (traversal.TryTake(out var item))");
                        w.Open();
                        pairWriter.Write("item.Key", "item.Value");
                        w.Close();
                        w.Close();
                        w.Line("else");
                        w.Indented(() => w.Line("WriteEnumerated(ref writer, value);"));
                        EmitLocalLoop("WriteEnumerated", dictionary);
                    }
                    else if (context.Supports("SortedListTraversal"))
                    {
                        w.Line("if (value.GetType() == typeof(" + dictionary + ") &&");
                        w.Line("    global::LuminPack.Code.LuminPackCollectionAccess.TryGetSortedListTraversal(value, out var keys, out var values, out int version))");
                        w.Open();
                        w.Line("if (!keys.IsEmpty)");
                        w.Open();
                        w.Line("ref var firstKey = ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(keys);");
                        w.Line("ref var firstValue = ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(values);");
                        w.Line("int index = 0;");
                        w.Line("do");
                        w.Open();
                        w.Line("global::LuminPack.Code.LuminPackCollectionAccess.CheckSortedListTraversalVersion(value, version);");
                        w.Line("var currentKey = " + memory + ".Add(ref firstKey, (nint)(uint)index);");
                        w.Line("var currentValue = " + memory + ".Add(ref firstValue, (nint)(uint)index);");
                        pairWriter.Write("currentKey", "currentValue");
                        w.Close();
                        w.Line("while (++index < keys.Length);");
                        w.Close();
                        w.Line("global::LuminPack.Code.LuminPackCollectionAccess.CheckSortedListTraversalVersion(value, version);");
                        w.Close();
                        w.Line("else");
                        w.Indented(() => w.Line("WriteEnumerated(ref writer, value);"));
                        EmitLocalLoop("WriteEnumerated", dictionary);
                    }
                    else if (context.Supports("PriorityQueueTraversal"))
                    {
                        const string access = "global::LuminPack.Code.LuminPackCollectionAccess.";
                        w.Line("if (value.GetType() == typeof(" + dictionary + ") &&");
                        w.Line("    " + access + "TryGetPriorityQueueTraversal(value, out var nodes, out int version))");
                        w.Open();
                        w.Line("foreach (var node in nodes)");
                        w.Open();
                        w.Line(access + "CheckPriorityQueueTraversalVersion(value, version);");
                        pairWriter.Write("node.Element", "node.Priority");
                        w.Close();
                        w.Line(access + "CheckPriorityQueueTraversalVersion(value, version);");
                        w.Close();
                        w.Line("else");
                        w.Indented(() => w.Line("WriteEnumerated(ref writer, value);"));
                        EmitLocalLoop("WriteEnumerated", dictionary, "items.UnorderedItems");
                    }
                    else if (fact.Family.ForwardsToDictionary)
                    {
                        string concrete = "global::System.Collections.Generic.Dictionary<" + key + ", " + value + ">";
                        if (properties && key == "string" && readOnlyWrapper)
                        {
                            w.Line("WriteKnown(ref writer, backing);");
                            EmitLocalLoop("WriteKnown", concrete);
                        }
                        else
                        {
                            if (!readOnlyWrapper || !properties || !context.Supports("ReadOnlyTypedDictionaryStorage"))
                            {
                                w.Line("if (value.GetType() == typeof(" + concrete + "))");
                                w.Indented(() => w.Line("WriteKnown(ref writer, " + memory + ".As<" + concrete + ">(value));"));
                            }
                            if (properties && context.Supports("ReadOnlyTypedDictionaryStorage"))
                            {
                                w.Line((readOnlyWrapper ? "if (" : "else if (") + "value is global::System.Collections.ObjectModel.ReadOnlyDictionary<" + key + ", " + value + "> readOnly &&");
                                w.Line("    global::LuminPack.Code.LuminPackCollectionAccess.GetReadOnlyDictionaryStorage(readOnly) is { } backing)");
                                w.Indented(() => w.Line("WriteKnown(ref writer, backing);"));
                            }
                            w.Line("else");
                            w.Indented(() => w.Line("WriteInterface(ref writer, value);"));
                            EmitLocalLoop("WriteKnown", concrete);
                            EmitLocalLoop("WriteInterface", dictionary);
                        }
                    }
                    else if (properties && context.Supports("JsonDictionaryEntries"))
                    {
                        pairWriter.WriteDictionary("value", dictionary, known: false);
                    }
                    else
                    {
                        if (hashTree || sortedTree)
                            w.Open();
                        EmitLoop(context.Source);
                        if (hashTree || sortedTree)
                            w.Close();
                    }
                    w.Blank();
                    w.Line(properties ? "writer.WriteObjectEnd<TLuminProfile>();" : "writer.WriteArrayEnd<TLuminProfile>();");
                    w.Close();
                    w.Blank();
                    break;

                    void EmitUnknownMap(string known)
                    {
                        w.Line("if (!(" + known + "))");
                        w.Open();
                        w.Line("writer.WriteArrayStart<TLuminProfile>();");
                        var entries = new DictionaryJsonPairWriter(w, keyOwner, valueOwner, key, value, integer: false,
                            capturedPair: spec.CapturesJsonPairs);
                        w.Line("foreach (var item in value)");
                        w.Open();
                        entries.Write("item.Key", "item.Value");
                        w.Close();
                        w.Line("writer.WriteArrayEnd<TLuminProfile>();");
                        w.Line("return;");
                        w.Close();
                    }

                    void EmitLocalLoop(string method, string input, string source = "items")
                    {
                        w.Blank();
                        w.Line(w.MethodImpl("NoInlining"));
                        w.Line("static void " + method + "(scoped ref " + jsonWriter + " writer, " + input + " items)");
                        w.Open();
                        if (method == "WriteKnown" && properties && context.Supports("JsonDictionaryEntries"))
                            pairWriter.WriteDictionary("items", input, known: true);
                        else
                            EmitLoop(source);
                        w.Close();
                    }

                    bool EmitTree(string family, string capability)
                    {
                        if (!context.Supports(capability))
                            return false;
                        ImmutableTreeTraversal.Select(w, dictionary, key + ", " + value, family, source =>
                        {
                            w.Open();
                            ImmutableTreeTraversal.Lease(w, source, context.Pair, context.Supports("CollectionStaging"), () =>
                            {
                                ImmutableTreeTraversal.Items(w, () =>
                                    pairWriter.Write("item.Key", "item.Value"));
                            });
                            w.Line(properties ? "writer.WriteObjectEnd<TLuminProfile>();" : "writer.WriteArrayEnd<TLuminProfile>();");
                            w.Line("return;");
                            w.Close();
                        });
                        return true;
                    }

                    void EmitLoop(string source)
                    {
                        w.Line("foreach (var item in " + source + ")");
                        w.Open();
                        pairWriter.Write("item." + spec.KeyMember, "item." + spec.ValueMember);
                        w.Close();
                    }
                }
                case FormatterSection.Owner:
                    w.Line(inline);
                    w.Line("internal static void Write(");
                    w.Line("    this ref " + jsonWriter + " state,");
                    w.Line("    in " + dictionary + " value)");
                    w.Line("        => " + serializer + "." + roots + ".RootWriteJson<" + utf16 + ">(ref state, value);");
                    w.Blank();
                    w.Line(inline);
                    w.Line("internal static void Write<TOptions>(");
                    w.Line("    this ref " + jsonWriter + " state,");
                    w.Line("    in " + dictionary + " value)");
                    w.Line("    where TOptions : struct, " + options + " => " + serializer + "." + roots + ".RootWriteJson<TOptions>(ref state, value);");
                    w.Blank();
                    break;
            }

        }

        void EmitJsonRead(FormatterSection section)
        {
            switch (section)
            {
                case FormatterSection.Entries:
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void DeserializeJson_" + type + "(");
                    w.Line("    scoped ref " + jsonReader + " reader,");
                    w.Line("    scoped ref " + dictionary + " value)");
                    w.Line("        => " + roots + ".RootReadJson<" + utf16 + ">(ref reader, ref value);");
                    w.Blank();
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void DeserializeJson_" + type + "<TLuminProfile>(");
                    w.Line("    scoped ref " + jsonReader + " reader,");
                    w.Line("    scoped ref " + dictionary + " value)");
                    w.Line(generic + options + " => " + roots + ".RootReadJson<TLuminProfile>(ref reader, ref value);");
                    w.Blank();
                    break;
                case FormatterSection.Roots:
                    if (context.FreshJsonPayloadMap || context.PreparedJsonPayloadMap)
                    {
                        w.Line("private readonly struct JsonMapValueReader : global::LuminPack.Code.ILuminPackJsonReader<" + value + ">");
                        w.Open();
                        w.Line(inline);
                        w.Line("public void Read<TLuminProfile>(scoped ref " + jsonReader + " reader, scoped ref " + value + " item)");
                        w.Line(generic + options);
                        w.Indented(() => w.Line("=> ReadJsonItem<TLuminProfile>(ref reader, ref item);"));
                        // Keep the call under a static JSON operation so publication selects the JSON state reader.
                        w.Line(inline);
                        w.Line("private static void ReadJsonItem<TLuminProfile>(scoped ref " + jsonReader + " reader, scoped ref " + value + " item)");
                        w.Line(generic + options);
                        w.Open();
                        w.Line(valueOwner + ".Read<TLuminProfile>(ref reader, ref item);");
                        w.Close();
                        w.Close();
                    }
                    w.Line(preserve);
                    if (spec.OutlineJson)
                        w.Line(w.MethodImpl("NoInlining"));
                    w.Line("internal static void RootReadJson<TLuminProfile>(");
                    w.Line("    scoped ref " + jsonReader + " reader,");
                    w.Line("    scoped ref " + dictionary + " value)");
                    w.Line(generic + options);
                    w.Open();
                    w.Line("if (reader.IsNull())");
                    w.Open();
                    w.Line("value = null;");
                    w.Line("return;");
                    w.Close();
                    w.Blank();
                    // As the original concrete dictionary read, a derived destination is replaced rather than refilled.
                    if (fact.Family.JsonReuseStore != null && dictionary.StartsWith("global::System.Collections.Generic.Dictionary<", StringComparison.Ordinal))
                    {
                        w.Line("if (value is not null && value.GetType() != typeof(" + dictionary + "))");
                        w.Indented(() => w.Line("value = null;"));
                    }
                    if (fact.Family.JsonReuseStore != null)
                        DictionaryJsonReuseEmitter.Emit(w, key, value, keyOwner, valueOwner, fact.Family.JsonReuseStore, jsonReader,
                            context.Supports("SortedListTraversal") ? dictionary : null,
                            context.Supports("ConcurrentTraversal") ? (dictionary, context.Source) : null,
                            boundedSnapshot: spec.BoundedJsonSnapshot,
                            compactIntegers: context.Supports("JsonCompactIntegerProperties"),
                            integerNames: context.Supports("JsonIntegerProperties"),
                            sharedKey: context.Supports("JsonDictionaryKey"),
                            properties: propertyKeys,
                            stagedConcurrent: context.Supports("StagedStringPublication"),
                            concurrentPrefix: context.Supports("ConcurrentJsonPrefix"),
                            matchScalars: context.UsesRawOrStringEntries && context.Supports("ConcurrentDictionaryKeyRefill"),
                            sortedTree: context.Supports("RetainSortedNodes") ? dictionary : null,
                            stableKeys: key == "string" && context.Supports("JsonStableKeys"),
                            orderedPairs: context.UsesRawOrStringEntries && (context.Supports("JsonOrderedPairs") || context.Supports("JsonPositionalPairs")),
                            appendSorted: context.Supports("AppendSortedList"));
                    else if (dictionary.StartsWith("global::System.Collections.Generic.IDictionary<", StringComparison.Ordinal) ||
                        dictionary.StartsWith("global::System.Collections.Generic.IReadOnlyDictionary<", StringComparison.Ordinal))
                    {
                        // As the original interface read, an existing Dictionary of the exact type keeps its matching values.
                        string concrete = "global::System.Collections.Generic.Dictionary<" + key + ", " + value + ">";
                        w.Line("if (value is " + concrete + " existingDictionary && existingDictionary.GetType() == typeof(" + concrete + "))");
                        w.Open();
                        w.Line("ReadExistingDictionary(ref reader, existingDictionary);");
                        w.Line("return;");
                        w.Close();
                        w.Blank();
                        w.Line("[global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]");
                        w.Line("static void ReadExistingDictionary(ref " + jsonReader + " reader, " + concrete + " value)");
                        w.Open();
                        if (key == "string" && context.UsesRawOrStringEntries && context.Supports("JsonStringMapRefill"))
                            DictionaryJsonReuseEmitter.TryRefillStringMap(w, value);
                        DictionaryJsonReuseEmitter.Emit(w, key, value, keyOwner, valueOwner, "value[key] = itemValue;", jsonReader,
                            compactIntegers: context.Supports("JsonCompactIntegerProperties"),
                            integerNames: context.Supports("JsonIntegerProperties"),
                            sharedKey: context.Supports("JsonDictionaryKey"),
                            properties: propertyKeys, stableKeys: key == "string" && context.Supports("JsonStableKeys"),
                            populateIntegers: context.UsesRawOrStringEntries && context.Supports("JsonPopulateIntegerKeys"),
                            stableIntegers: context.UsesRawOrStringEntries && context.Supports("JsonStableIntegerKeys"),
                            orderedPairs: context.UsesRawOrStringEntries && context.Supports("JsonPositionalPairs"));
                        w.Close();
                        w.Blank();
                    }
                    if (context.UsesRawOrStringEntries && context.Supports("PriorityStringSlots") && key == "string")
                        PriorityQueueOwnerFile.ReadExistingJsonStrings(context, keyOwner, valueOwner, jsonReader);
                    if (context.UsesRawOrStringEntries && context.ReadOnlyDictionaryRefill && context.Supports("ReadOnlyJsonStrings"))
                        ReadOnlyDictionaryOwnerFile.ReadJsonStrings(context, keyOwner, valueOwner, jsonReader);
                    if (context.UsesRawOrStringEntries && context.Supports("JsonSortedConstruction"))
                        SortedDictionaryOwnerFile.ReadFreshJson(context, keyOwner, valueOwner, jsonReader);
                    if (context.Supports("JsonImmutableMap"))
                        ImmutableDictionaryJsonRead.Emit(context, keyOwner, valueOwner, jsonReader);
                    if (context.FreshJsonPayloadMap)
                    {
                        w.Line("if (value is null && global::LuminPack.Code.LuminPackMarshal.TryReadFreshJsonPayloadMap<" + value +
                            ", JsonMapValueReader, TLuminProfile>(ref reader, ref value))");
                        w.Indented(() => w.Line("return;"));
                    }
                    if (spec.JsonBefore != null)
                        spec.JsonBefore(context);
                    else if (context.Supports("PriorityJsonCapacity"))
                    {
                        w.Line("bool fresh = value is null;");
                        w.Line("if (fresh)");
                        w.Indented(() => w.Line("value = new " + dictionary + "();"));
                        w.Line("else");
                        w.Indented(() => w.Line("value.Clear();"));
                    }
                    else
                    {
                        w.Line("if (value is null)");
                        bool records = value != "string" && (context.OrdinaryObjectValue || context.Payload != null);
                        if (key == "string" && (records || context.UsesRawOrStringEntries) && context.Supports("JsonConcurrentDictionaryFactory"))
                            w.Indented(() => w.Line("value = global::LuminPack.Code.LuminPackCollectionAccess.CreateJsonConcurrentDictionary<" +
                                value + ", TLuminProfile>(ref reader, " + (records ? "true" : "false") + ");"));
                        else
                            w.Indented(() => w.Line("value = new " + dictionary + "();"));
                        w.Line("else");
                        w.Indented(() => w.Line("value.Clear();"));
                    }
                    w.Blank();
                    bool ordered = context.UsesRawOrStringEntries && context.Supports("FrozenOrder");
                    string store = ordered ? "if (!matching) " + spec.JsonAdd : spec.JsonAdd;
                    string? seedValue = ordered && value == "string" ? "itemValue = " + FrozenOrderEmitter.Seed("Values") + ";" : null;
                    System.Action<CodeWriter>? match = ordered ? output => FrozenOrderEmitter.Compare(output, key, value) : null;
                    if (propertyKeys)
                    {
                        w.Line("if (reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ObjectStart)");
                        w.Open();
                        bool prepared = key == "string" && context.UsesRawOrStringEntries &&
                            context.Supports(ordered ? "PreparedFrozenJsonMap" : "PreparedJsonStringMap");
                        if (context.PreparedJsonPayloadMap)
                        {
                            // A short document cannot amortize preparing the object reader and the private key index.
                            w.Line("if (reader.Buffer.Length - reader.Position < 1024 ||");
                            w.Line("    !global::LuminPack.Code.LuminPackMarshal.TryReadPreparedJsonPayloadMap<" + value +
                                ", JsonMapValueReader, TLuminProfile>(ref reader, staged))");
                            w.Open();
                        }
                        else if (prepared)
                        {
                            if (ordered)
                            {
                                w.Line("if (!matching && global::LuminPack.Code.LuminPackMarshal.TryReadPreparedFrozenJsonMap<" +
                                    value + ", TLuminProfile>(ref reader, staged))");
                                w.Indented(() => w.Line("frozenIndex = staged.Count;"));
                                w.Line("else");
                            }
                            else
                                w.Line("if (!global::LuminPack.Code.LuminPackMarshal.TryReadPreparedJsonStringMap<" + value +
                                    ", TLuminProfile>(ref reader, staged, true))");
                            w.Open();
                        }
                        DictionaryJsonPropertyReader.Emit(w, keyOwner, valueOwner, value, jsonReader, store,
                            ordered ? FrozenOrderEmitter.Seed("Keys") : null, seedValue, match,
                            compact: !ordered && context.Supports("JsonCompactProperties"), keyType: key,
                            integerPrefix: context.Supports("JsonIntegerPrefix") ? "staged, true" : null,
                            compactIntegers: context.Supports("JsonCompactIntegerProperties"),
                            integerNames: context.Supports("JsonIntegerProperties"),
                            sharedKey: context.Supports("JsonDictionaryKey"),
                            priorText: value == "string" && context.UsesRawOrStringEntries && context.Supports("JsonTextProperty")
                                ? ordered ? FrozenOrderEmitter.Seed("Values") : "null"
                                : null);
                        if (prepared || context.PreparedJsonPayloadMap)
                            w.Close();
                        w.Close();
                        w.Line("else");
                        w.Open();
                    }
                    w.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
                    if (spec.JsonBefore == null && context.Supports("PriorityJsonCapacity"))
                    {
                        w.Line("if (fresh)");
                        w.Open();
                        w.Line("int capacity = reader.GetArrayCapacityHint<TLuminProfile>(8192);");
                        w.Line("if (capacity >= 1024) value.EnsureCapacity(capacity);");
                        w.Close();
                    }
                    DictionaryJsonArrayReader.Emit(w, keyOwner, valueOwner, key, value, jsonReader, store, seedValue, match,
                        keyName: spec.KeyMember, valueName: spec.ValueMember, ordered: !propertyKeys && context.NamedJsonFields);
                    if (propertyKeys)
                        w.Close();
                    spec.JsonAfter?.Invoke(context);
                    w.Close();
                    w.Blank();
                    break;
                case FormatterSection.Owner:
                    w.Line(inline);
                    w.Line("internal static void Read(this ref " + jsonReader + " state, ref " + dictionary + " value)");
                    w.Open();
                    w.Line("if (state.CurrentTokenType == " + jsonReader + ".JsonTokenType.None && !state.Read<" + utf16 + ">())");
                    w.Line("    " + exception + ".ThrowFormatException(\"JSON input does not contain a value.\");");
                    w.Line(serializer + "." + roots + ".RootReadJson<" + utf16 + ">(ref state, ref value);");
                    w.Line("state.CompleteValue();");
                    w.Close();
                    w.Blank();
                    w.Line(inline);
                    w.Line("internal static void Read<TOptions>(");
                    w.Line("    this ref " + jsonReader + " state,");
                    w.Line("    ref " + dictionary + " value)");
                    w.Line("    where TOptions : struct, " + options);
                    w.Open();
                    w.Line("if (state.CurrentTokenType == " + jsonReader + ".JsonTokenType.None && !state.Read<TOptions>())");
                    w.Line("    " + exception + ".ThrowFormatException(\"JSON input does not contain a value.\");");
                    w.Line(serializer + "." + roots + ".RootReadJson<TOptions>(ref state, ref value);");
                    w.Line("state.CompleteValue();");
                    w.Close();
                    w.Blank();
                    break;
            }
        }
    }
}
