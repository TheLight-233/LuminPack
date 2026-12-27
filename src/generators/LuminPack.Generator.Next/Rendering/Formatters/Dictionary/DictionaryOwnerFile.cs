using LuminPack.SourceGenerator.Next.Rendering.Emitters;
using System.Linq;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared binary and JSON formatter owner of one closed <c>Dictionary&lt;TKey, TValue&gt;</c>.</summary>
/// <remarks>The key and value are each a raw scalar or a string. The wire is the entry count followed by each key and its value;
/// two raw scalars store packed raw pairs. The binary write copies the dense entry storage when the runtime layout is the 64-bit
/// one and the dictionary has no removed entries. A sparse writer can skip removed entries after a separate runtime probe,
/// with enumeration as the fallback. The binary read reuses a non-null destination
/// through a staged refill, or builds a fresh dictionary directly in its entry storage and rebuilds its buckets, falling back to
/// <c>Add</c>. JSON string and fixed-width integer keys name object properties. Other keys use named entries.</remarks>
internal static class DictionaryOwnerFile
{
    // The sparse scalar template is used only for these native nullable payloads.
    /// <summary>Handles raw nullable for <c>DictionaryOwnerFile</c>.</summary>
    /// <param name="member">The member being analyzed or emitted.</param>
    /// <returns>Whether the input satisfies the raw nullable check.</returns>
    private static bool RawNullable(string member) => member.EndsWith("?", System.StringComparison.Ordinal) &&
        member.Substring(0, member.Length - 1) is "bool" or "byte" or "sbyte" or "short" or "ushort" or "char" or "int" or "uint" or "float";

    /// <summary>Selects sparse nullable entries, retained raw/string kernels or recursive value-owner operations.</summary>
    /// <param name="set">The shared formatter owners and publication options.</param>
    /// <param name="fact">The fact supplied to <c>RenderDefault</c>.</param>
    /// <param name="operations">The serialization operations selected for emission.</param>
    /// <returns>The generated C# source.</returns>
    internal static string RenderDefault(SharedFormatterSet set, DictionaryOwnerFact fact, GeneratedOperations operations)
    {
        var model = fact.Contract!;
        var key = model.Arguments[0];
        var value = model.Arguments[1];
        if (GenericIdentity.IsRaw(key.Type) && key.Type != "bool" && value.NativeNullableElement &&
            RawNullable(value.Arguments[0].Type + "?"))
            return Render(set, new DictionaryOwnerFact(fact.Family, model.Type, key.Type, value.Arguments[0].Type + "?"), operations);
        // A packable payload is a native entry only when its own formatter is a plain storage copy.
        bool Native(Model.FormatterModel side) => side.Raw && (side.Payload == null || side.RawStorage);
        bool direct = ((Native(key) || key.Type == "string") && (Native(value) || value.Type == "string") ||
            key.RawStorage && value.RawStorage) && key.Type != "bool" && value.Type != "bool";
        return direct ? Render(set, new DictionaryOwnerFact(fact.Family, model.Type, key.Type, value.Type), operations) :
            PayloadDictionaryOwnerFile.Render(set, fact, operations);
    }

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed dictionary owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, DictionaryOwnerFact fact, GeneratedOperations operations) =>
        Render(set, fact, operations, allowOrderedValues: true);

    /// <summary>Renders the scalar dictionary with explicit control of the optional key comparison loop.</summary>
    /// <param name="set">The shared formatter owner catalog.</param>
    /// <param name="fact">The closed dictionary owner.</param>
    /// <param name="operations">The requested operations.</param>
    /// <param name="allowOrderedValues">False for enclosing checked projections that redirect string reads.</param>
    /// <returns>The generated owner.</returns>
    internal static string Render(SharedFormatterSet set, DictionaryOwnerFact fact, GeneratedOperations operations, bool allowOrderedValues)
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
        string key = fact.Key, value = fact.Value;
        // A nullable raw value makes the entries sparse: it is stored with the core store of the whole nullable storage.
        bool sparse = value.EndsWith("?", System.StringComparison.Ordinal);
        bool rawKey = key != "string", rawValue = value != "string", pair = rawKey && rawValue && !sparse;
        bool CallbackFree(string item) => CallbackFreeType(GenericFormatterReuse.Real(item));
        bool CallbackFreeType(string item) => GenericIdentity.IsRaw(item) || FrameworkScalarBody.Contains(item) ||
            set.FindFormatter(item)?.Underlying != null || set.Scalars.Any(scalar => scalar.StartsWith(item + "=", System.StringComparison.Ordinal));
        bool observeRawLookup = pair && CallbackFree(key) && CallbackFree(value);
        string dictionary = fact.DeclaredType;
        var contractModel = set.FindFormatter(dictionary);
        bool rawPairWrite = pair && contractModel?.Supports("BinaryRawPairs") == true;
        bool smallDenseInt32Write = rawPairWrite && contractModel?.Supports("SmallDenseInt32Dictionary") == true;
        bool packedPairRead = pair && contractModel?.Supports("ReadPackedRawPairs") == true;
        bool expandPairs = pair && contractModel?.Supports("ExpandDenseRawPairs") == true;
        bool populatePairs = expandPairs && contractModel?.Supports("PopulateRawDictionary") == true;
        bool textPairWrite = !sparse && rawKey != rawValue && contractModel?.Supports("BinaryTextPair") == true;
        bool dense = set.Options?.DenseDictionaryView == true;
        bool stringPairCursor = dense && !rawKey && contractModel?.Supports("BinaryStringPairCursor") == true;
        bool utf16Values = dense && (rawKey || rawValue ? textPairWrite : stringPairCursor) &&
            contractModel?.Supports("DenseUtf16Values") == true;
        bool sparseWindow = dense && rawKey && (rawPairWrite || utf16Values) &&
            contractModel?.Supports("ActiveDictionaryEntries") == true;
        bool localRead = set.Options?.Net8 == true && !pair;
        bool directBuckets = localRead && dense && value == "string" && (key is "int" or "uint") &&
            contractModel?.Supports("IndexFreshIntegerKeys") == true;
        bool enumeratedStringKey = key == "string" && contractModel?.Supports("EnumeratedStringKey") == true;
        bool stableCommit = key == "string" && contractModel?.Supports("StableStringKeyCommit") == true;
        bool completeRawValue = enumeratedStringKey && rawValue && !sparse && CallbackFree(value);
        string rawWidth = memory + ".SizeOf<" + (rawKey ? key : value) + ">()";
        string keyWidth = memory + ".SizeOf<" + key + ">()";
        string pairWidth = "(" + keyWidth + " + " + memory + ".SizeOf<" + value + ">())";
        const string runtimeWriter = "global::LuminPack.Core.LuminPackWriter";
        string type = ReadableTypeName.Of(GeneratedNames.PayloadKey(dictionary));
        string roots = "LuminRoots_" + type;
        string owner = "Binary_" + extension + "_" + type;
        string keyOwner = "global::LuminPack." + GeneratedNames.Owner(extension, key);
        string valueOwner = "global::LuminPack." + GeneratedNames.Owner(extension,
            sparse ? "System.Nullable<" + value.Substring(0, value.Length - 1) + ">" : value);
        string entry = "global::System.Collections.Generic.KeyValuePair<" + key + ", " + value + ">";
        string minimum = (rawKey ? memory + ".SizeOf<" + key + ">()" : "1") + " + " + (rawValue && (!sparse || RawNullable(value)) ? memory + ".SizeOf<" + value + ">()" : "1");
        const string generic = "    where TLuminProfile : struct, ";

        return FormatterOwnerFile.Render(w, operations, "internal static partial class " + roots, "internal static partial class " + owner,
            null, EmitBinaryWrite, EmitBinaryRead, EmitJsonWrite, EmitJsonRead);

        // Writes one entry member to the isolated operation state.
        void WriteMember(string state, string member, string expression)
        {
            if (member.EndsWith("?", System.StringComparison.Ordinal))
            {
                if (contractModel?.Arguments[1] is { } nullable)
                    FormatterElementEmitter.WriteCollectionElement(w, set, nullable, expression, state);
                else
                    w.Line(valueOwner + ".Write<TLuminProfile>(ref " + state + ", " + expression + ");");
            }
            else if (!(member == "string"))
            {
                w.Line(state + ".CheckBuffer();");
                w.Line(state + ".EnsureAdditionalCapacity(" + memory + ".SizeOf<" + member + ">());");
                w.Line(state + ".Advance(global::LuminPack.Core.LuminPackWriter.Write(ref " + state + ".Cursor, in " + expression + "));");
            }
            else
                w.Line(state + ".Write<TLuminProfile>(" + expression + ");");
        }

        // Reads one entry member from the isolated operation state into an assignable location.
        void ReadMember(string state, string member, string destination, bool fresh = false)
        {
            if (member.EndsWith("?", System.StringComparison.Ordinal))
            {
                if (contractModel?.Arguments[1] is { } nullable)
                    FormatterElementEmitter.ReadCollectionElement(w, set, nullable, destination, state);
                else
                    w.Line(valueOwner + ".Read<TLuminProfile>(ref " + state + ", ref " + destination + ");");
            }
            // Fresh locals have no string to retain. Checked projections still rewrite
            // the by-reference reads to apply the enclosing key and value limits.
            else if (member == "string" && fresh && allowOrderedValues)
                w.Line(destination + " = " + state + ".Read<TLuminProfile>((string?)null)!;");
            else if (member == "string")
                w.Line(state + ".Read<TLuminProfile>(ref " + destination + ");");
            else
                w.Line(state + ".Read(ref " + memory + ".As<" + member + ", byte>(ref " + destination + "), " + memory + ".SizeOf<" + member + ">());");
        }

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
                    w.Line(smallDenseInt32Write ? inline : w.MethodImpl("NoInlining"));
                    w.Line("internal static void RootWrite<TLuminProfile>(");
                    w.Line("    scoped ref " + writer + " writer,");
                    w.Line("    " + dictionary + " input)");
                    w.Line(generic + options);
                    w.Open();
                    if (smallDenseInt32Write || utf16Values)
                    {
                        if (utf16Values)
                            EmitTextWindow();
                        else
                        {
                            w.Line("if (input is not null && global::LuminPack.Code.LuminPackMarshal.TryWriteSmallDenseInt32Dictionary(ref writer, input))");
                            w.Indented(() => w.Line("return;"));
                        }
                        w.Line("WriteFallback<TLuminProfile>(ref writer, input);");
                        w.Close();
                        w.Blank();
                        w.Line(w.MethodImpl("NoInlining"));
                        w.Line("private static void WriteFallback<TLuminProfile>(");
                        w.Line("    scoped ref " + writer + " writer,");
                        w.Line("    " + dictionary + " input)");
                        w.Line(generic + options);
                        w.Open();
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
                    w.Line("int count = value.Count;");
                    if (pair)
                        w.Line("operationState.EnsureAdditionalCapacity(checked(sizeof(int) + count * (" + memory + ".SizeOf<" + key + ">() + " +
                            memory + ".SizeOf<" + value + ">())));");
                    w.Line("int countPosition = operationState.BeginCollection();");
                    w.Line(dense ? "if (count != 0 && !WriteDense<TLuminProfile>(ref operationState, value, count))" : "if (count != 0)");
                    w.Indented(() => w.Line("WriteSparse<TLuminProfile>(ref operationState, value);"));
                    w.Line("operationState.EndCollection(countPosition, count);");
                    w.Line("operationState.CheckBuffer();");
                    w.Blank();
                    w.Line("operationComplete_RootWrite:");
                    w.Indented(() => w.Line(";"));
                    w.Line("operationState.CopyTo(ref writer);");
                    w.Close();
                    w.Blank();

                    if (utf16Values)
                        EmitTextWindowTail();
                    if (dense)
                    {
                        // The dense path models the 64-bit runtime layout; any other layout enumerates in the sparse path.
                        w.Line(preserve);
                        w.Line(w.MethodImpl("NoInlining"));
                        w.Line("private static bool WriteDense<TLuminProfile>(ref " + writer + " operationState, " + dictionary + " value, int count)");
                        w.Line(generic + options);
                        w.Open();
                        w.Line("if (!global::LuminPack.Code.LuminPackMarshal.TryGetDenseDictionaryView(value, out var dictionaryView))");
                        w.Indented(() => w.Line("return false;"));
                        w.Line("if (dictionaryView._count != count)");
                        w.Indented(() => w.Line(sparseWindow
                            ? "return WriteSparseWindow<TLuminProfile>(ref operationState, dictionaryView, count);"
                            : "return false;"));
                        w.Line("int version = dictionaryView._version;");
                        if (pair)
                            w.Line("global::LuminPack.Code.LuminPackMarshal.WriteDenseRawPairs(ref operationState, value, count);");
                        else
                        {
                            w.Line("ref var entryRef = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(dictionaryView._entries!);");
                            if (stringPairCursor)
                            {
                                w.Line("ref byte cursor = ref operationState.Cursor;");
                                w.Line("int room = operationState.RecordRoom(ref cursor);");
                            }
                            w.Line("int index = 0;");
                            w.Line("do");
                            w.Open();
                            w.Line("ref var entry = ref " + memory + ".Add(ref entryRef, (nint)(uint)index);");
                            if (stringPairCursor)
                                EmitDenseStringPair();
                            else if (textPairWrite)
                                w.Line("WriteTextPair<TLuminProfile>(ref operationState, in entry.Key, in entry.Value);");
                            else
                            {
                                WriteMember("operationState", key, "entry.Key");
                                WriteMember("operationState", value, "entry.Value");
                            }
                            w.Close();
                            w.Line("while (++index < count);");
                            if (stringPairCursor)
                                w.Line("operationState.CommitRecords(ref cursor);");
                        }
                        EmitDictionaryCheck();
                        w.Line("return true;");
                        w.Close();
                        w.Blank();
                    }
                    if (sparseWindow)
                        EmitSparseWindow();
                    w.Line(preserve);
                    w.Line(w.MethodImpl("NoInlining"));
                    w.Line("private static void WriteSparse<TLuminProfile>(ref " + writer + " operationState, " + dictionary + " source)");
                    w.Line(generic + options);
                    w.Open();
                    w.Line("foreach (var item in source)");
                    w.Open();
                    w.Line(key + " key = item.Key;");
                    if (rawPairWrite)
                    {
                        w.Line(value + " itemValue = item.Value;");
                        w.Line("if (operationState.RecordRoom() >= " + pairWidth + ")");
                        w.Open();
                        w.Line("ref byte record = ref operationState.Cursor;");
                        w.Line(runtimeWriter + ".Write(ref record, in key);");
                        w.Line(runtimeWriter + ".Write(ref " + memory + ".Add(ref record, " + keyWidth + "), in itemValue);");
                        w.Line("operationState.CompleteRun(" + pairWidth + ");");
                        w.Close();
                        w.Line("else");
                        w.Indented(() => w.Line("WriteSparsePair<TLuminProfile>(ref operationState, key, itemValue);"));
                    }
                    else if (textPairWrite)
                    {
                        w.Line("var itemValue = item.Value;");
                        w.Line("WriteTextPair<TLuminProfile>(ref operationState, in key, in itemValue);");
                    }
                    else
                    {
                        WriteMember("operationState", key, "key");
                        w.Line(value + " itemValue = item.Value;");
                        WriteMember("operationState", value, "itemValue");
                    }
                    w.Close();
                    w.Close();
                    w.Blank();
                    if (rawPairWrite)
                    {
                        w.Line(w.MethodImpl("NoInlining"));
                        w.Line("private static void WriteSparsePair<TLuminProfile>(ref " + writer + " operationState, " + key + " key, " + value + " itemValue)");
                        w.Line(generic + options);
                        w.Open();
                        WriteMember("operationState", key, "key");
                        WriteMember("operationState", value, "itemValue");
                        w.Close();
                        w.Blank();
                    }
                    if (textPairWrite)
                        EmitTextPair();
                    if (stringPairCursor && !textPairWrite)
                        EmitTextPairFallback();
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

        // A hole in the used prefix makes the ordinary dense window ineligible. Bound the scan by the
        // captured entry array and the stores by the live count, even when a writer grows during traversal.
        void EmitSparseWindow()
        {
            const string marshal = "global::LuminPack.Code.LuminPackMarshal";
            string view = marshal + ".DictionaryView<" + key + ", " + value + ">";
            w.Line(w.MethodImpl("NoInlining"));
            w.Line("private static bool WriteSparseWindow<TLuminProfile>(scoped ref " + writer + " operationState,");
            w.Line("    " + view + " dictionaryView, int count)");
            w.Line(generic + options);
            w.Open();
            if (pair)
                w.Line("if (operationState.RecordRoom() < (long)count * " + pairWidth + ") return false;");
            else
                w.Line("if (!(" + BinaryEmitter.Utf16RecordProfiles(w, "TLuminProfile") + ")) return false;");
            w.Line("if (!" + marshal + ".CanScanSparseDictionary()) return false;");
            w.Line("int version = dictionaryView._version;");
            w.Line("int used = dictionaryView._count;");
            w.Line("int holes = dictionaryView._freeCount;");
            w.Line("var entries = dictionaryView._entries;");
            w.Line("if (holes <= 0 || used <= count || used - count != holes || entries is null || used > entries.Length)");
            w.Indented(() => w.Line("return false;"));
            w.Line("ref byte cursor = ref operationState.Cursor;");
            if (!pair)
                w.Line("int room = operationState.RecordRoom(ref cursor);");
            w.Line("ref var entry = ref " + marshal + ".GetNotNullArrayReference(entries);");
            w.Line("int index = 0;");
            w.Line("int written = 0;");
            w.Line("int skipLimit = count <= used / 4 ? used - 4 : 0;");
            w.Line("while (true)");
            w.Open();
            w.Line("while (entry.Next < -1)");
            w.Open();
            // Only skip four holes if a fifth entry exists, so the next reference remains inside the array.
            w.Line("if (index < skipLimit && " + memory + ".Add(ref entry, 1).Next < -1 &&");
            w.Line("    " + memory + ".Add(ref entry, 2).Next < -1 && " + memory + ".Add(ref entry, 3).Next < -1)");
            w.Open();
            w.Line("index += 4;");
            w.Line("entry = ref " + memory + ".Add(ref entry, 4);");
            w.Close();
            w.Line("else");
            w.Open();
            w.Line("if (++index == used) goto endSparse;");
            w.Line("entry = ref " + memory + ".Add(ref entry, 1);");
            w.Close();
            w.Close();
            if (pair)
            {
                w.Line(writer + ".Write(ref cursor, in entry.Key);");
                w.Line(writer + ".Write(ref " + memory + ".Add(ref cursor, " + keyWidth + "), in entry.Value);");
                w.Line("cursor = ref " + memory + ".Add(ref cursor, " + pairWidth + ");");
            }
            else
                EmitTextEntry(retainedWindow: false);
            w.Line("if (++written == count || ++index == used) break;");
            w.Line("entry = ref " + memory + ".Add(ref entry, 1);");
            w.Close();
            w.Line("endSparse:");
            w.Line("if (written != count || dictionaryView._version != version || dictionaryView._count != used ||");
            w.Line("    dictionaryView._freeCount != holes || !global::System.Object.ReferenceEquals(entries, dictionaryView._entries))");
            w.Indented(() => w.Line(exception + ".ThrowCollectionModifiedDuringSerialization();"));
            w.Line(pair ? "operationState.CompleteRun(count * " + pairWidth + ");" : "operationState.CommitRecords(ref cursor);");
            w.Line("return true;");
            w.Close();
            w.Blank();
        }

        void EmitTextWindow()
        {
            // Keep the header and cursor unpublished while whole pairs fit. Only a refill needs
            // a separate writer to isolate capacity changes from the caller on failure.
            w.Line("if (" + BinaryEmitter.Utf16RecordProfiles(w, "TLuminProfile") + " && input is not null)");
            w.Open();
            w.Line("int count = input.Count;");
            w.Line("ref byte header = ref writer.Cursor;");
            w.Line("int room = writer.RecordRoom(ref header);");
            w.Line("nint offset = " + memory + ".ByteOffset(ref " + w.A("MemoryMarshal") + ".GetReference(writer.Buffer), ref header);");
            w.Line("if (count != 0 && room >= sizeof(int) && unchecked((nuint)offset) <= (nuint)writer.Buffer.Length &&");
            w.Line("    global::LuminPack.Code.LuminPackMarshal.TryGetDenseDictionaryView(input, out var dictionaryView) && dictionaryView._count == count)");
            w.Open();
            w.Line("int version = dictionaryView._version;");
            w.Line("ref var entryRef = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(dictionaryView._entries!);");
            w.Line("ref byte cursor = ref " + memory + ".Add(ref header, sizeof(int));");
            w.Line("room -= sizeof(int);");
            w.Line("int remaining = count;");
            EmitTextRun(retainedWindow: true);
            EmitDictionaryCheck();
            w.Line(writer + ".Write(ref header, count);");
            w.Line("writer.CommitRecords(ref cursor);");
            w.Line("writer.CheckBuffer();");
            w.Line("return;");
            w.Close();
            w.Close();
        }

        void EmitTextWindowTail()
        {
            w.Line(w.MethodImpl("NoInlining"));
            string view = "global::LuminPack.Code.LuminPackMarshal.DictionaryView<" + key + ", " + value + ">";
            w.Line("private static void WriteTextTail<TLuminProfile>(scoped ref " + writer + " writer, ref byte next,");
            w.Line("    " + view + " dictionaryView, ref " + view + ".Entry entryRef, int count, int version, int remaining)");
            w.Line(generic + options);
            w.Open();
            w.Line(writer + " operationState = default;");
            w.Line("writer.CopyTo(ref operationState);");
            w.Line("int countPosition = operationState.Position;");
            w.Line("operationState.CommitRecords(ref next);");
            // Zero room sends the first unfinished pair through the original checked writer.
            // Further pairs reuse the room it establishes, including after a relocation.
            w.Line("ref byte cursor = ref operationState.Cursor;");
            w.Line("int room = 0;");
            EmitTextRun(retainedWindow: false);
            w.Line("operationState.CommitRecords(ref cursor);");
            EmitDictionaryCheck();
            w.Line("operationState.EndCollection(countPosition, count);");
            w.Line("operationState.CheckBuffer();");
            w.Line("operationState.CopyTo(ref writer);");
            w.Close();
            w.Blank();
        }

        void EmitDictionaryCheck()
        {
            w.Line("if (dictionaryView._version != version || dictionaryView._count != count || dictionaryView._freeCount != 0)");
            w.Indented(() => w.Line(exception + ".ThrowCollectionModifiedDuringSerialization();"));
        }

        void EmitTextRun(bool retainedWindow)
        {
            w.Line("do");
            w.Open();
            w.Line("ref var entry = ref entryRef;");
            EmitTextEntry(retainedWindow);
            w.Line("entryRef = ref " + memory + ".Add(ref entryRef, 1);");
            w.Close();
            w.Line("while (--remaining != 0);");
        }

        void EmitTextEntry(bool retainedWindow)
        {
            // Capture each text reference exactly once. The bound covers the full pair, including both headers.
            if (!rawKey)
                w.Line("string key = entry.Key;");
            if (!rawValue)
                w.Line("string itemValue = entry.Value;");
            string keyWidth = rawKey ? rawWidth : "(4L + 2L * key.Length)";
            string valueWidth = rawValue ? rawWidth : "(4L + (itemValue is null ? 0L : 2L * itemValue.Length))";
            w.Line("if (" + (rawKey ? "" : "key is not null && ") + "room >= " + keyWidth + " + " + valueWidth + ")");
            w.Open();
            if (rawKey)
            {
                w.Line(writer + ".Write(ref cursor, in entry.Key);");
                w.Line("int width = " + rawWidth + ";");
            }
            else
                w.Line("int width = " + writer + ".WriteReservedUtf16Record(ref cursor, key);");
            if (rawValue)
            {
                w.Line(writer + ".Write(ref " + memory + ".Add(ref cursor, (nint)(uint)width), in entry.Value);");
                w.Line("width += " + rawWidth + ";");
            }
            else
                w.Line("width += " + writer + ".WriteReservedUtf16Record(ref " + memory + ".Add(ref cursor, (nint)(uint)width), itemValue);");
            w.Line("cursor = ref " + memory + ".Add(ref cursor, (nint)(uint)width);");
            w.Line("room -= width;");
            w.Close();
            w.Line("else");
            w.Open();
            if (retainedWindow)
            {
                w.Line("WriteTextTail<TLuminProfile>(ref writer, ref cursor, dictionaryView, ref entryRef, count, version, remaining);");
                w.Line("return;");
            }
            else
                EmitPairBoundary();
            w.Close();
        }

        void EmitDenseStringPair()
        {
            w.Line("string key = entry.Key;");
            w.Line(value + " itemValue = entry.Value;");
            ParallelDictionaryWrite.WriteStringKeyPairIfFits(w, memory, rawValue ? rawWidth : null);
            EmitPairBoundary();
        }

        void EmitPairBoundary()
        {
            w.Line("operationState.CommitRecords(ref cursor);");
            w.Line("WriteTextPairSlow<TLuminProfile>(ref operationState, in entry.Key, in entry.Value);");
            w.Line("cursor = ref operationState.Cursor;");
            w.Line("room = operationState.RecordRoom(ref cursor);");
        }

        void EmitTextPair()
        {
            string text = rawKey ? "itemValue" : "key";
            string scalar = rawKey ? "key" : "itemValue";
            w.Line(inline);
            w.Line("private static void WriteTextPair<TLuminProfile>(scoped ref " + writer + " operationState, in " + key + " key, in " + value + " itemValue)");
            w.Line(generic + options);
            w.Open();
            w.Line("string text;");
            w.Line("if ((long)operationState.RecordRoom() - " + rawWidth + " >= operationState.WindowRecordBound<TLuminProfile>(text = " + text + "))");
            w.Open();
            w.Line("ref byte cursor = ref operationState.Cursor;");
            if (rawKey)
            {
                w.Line(runtimeWriter + ".Write(ref cursor, in " + scalar + ");");
                w.Line("int written = operationState.WriteReservedRecordWidth<TLuminProfile>(ref " + memory + ".Add(ref cursor, " + rawWidth + "), text);");
            }
            else
            {
                w.Line("int written = operationState.WriteReservedRecordWidth<TLuminProfile>(ref cursor, text);");
                w.Line(runtimeWriter + ".Write(ref " + memory + ".Add(ref cursor, (nint)(uint)written), in " + scalar + ");");
            }
            w.Line("operationState.CompleteRun(written + " + rawWidth + ");");
            w.Line("return;");
            w.Close();
            w.Line("WriteTextPairSlow<TLuminProfile>(ref operationState, in key, in itemValue);");
            w.Close();
            w.Blank();
            EmitTextPairFallback();
        }

        void EmitTextPairFallback()
        {
            w.Line(w.MethodImpl("NoInlining"));
            w.Line("private static void WriteTextPairSlow<TLuminProfile>(scoped ref " + writer + " operationState, in " + key + " key, in " + value + " itemValue)");
            w.Line(generic + options);
            w.Open();
            WriteMember("operationState", key, "key");
            WriteMember("operationState", value, "itemValue");
            w.Close();
            w.Blank();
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
                    // Keep the reader state in the caller for raw integer pairs. Construction loops and
                    // rejection handling stay in Core or in the outlined helpers below.
                    w.Line(populatePairs ? inline : w.MethodImpl("NoInlining"));
                    w.Line("internal static void RootRead<TLuminProfile>(");
                    w.Line("    scoped ref " + reader + " reader,");
                    w.Line("    scoped ref " + dictionary + " value)");
                    w.Line(generic + options);
                    w.Open();
                    w.Line(reader + " operationState = default;");
                    w.Line("reader.CopyTo(ref operationState);");
                    // The original Dictionary, SortedDictionary and SortedList reads took TryReadCollectionHead: one byte per entry.
                        w.Line("int length = operationState.ReadLength(" + (minimum.Split('+').Any(part => part.Trim() != "0") && (dictionary.StartsWith("global::System.Collections.Generic.Dictionary<", System.StringComparison.Ordinal) ||
                            dictionary.StartsWith("global::System.Collections.Generic.SortedDictionary<", System.StringComparison.Ordinal) ||
                            dictionary.StartsWith("global::System.Collections.Generic.SortedList<", System.StringComparison.Ordinal)) ? "1" : minimum) + ");");
                    w.Line("if (length < 0)");
                    w.Open();
                    w.Line("value = null;");
                    w.Line("goto operationComplete_RootRead;");
                    w.Close();
                    w.Blank();
                    w.Line("if (length == 0)");
                    w.Open();
                    w.Line("value ??= new " + dictionary + "(0);");
                    w.Line("value.Clear();");
                    w.Line("goto operationComplete_RootRead;");
                    w.Close();
                    w.Blank();
                    w.Line("if (value is not null)");
                    w.Open();
                    if (pair && dense)
                    {
                        // Raw keys and values carry no identity and run no user code, so an empty default-comparer destination is refilled
                        // through the fresh bucket build and keeps its capacity and enumeration order.
                        w.Line("if (value.Count == 0 && global::LuminPack.Code.LuminPackMarshal.TryGetDenseDictionaryView(value, out var existingView) &&");
                        string comparer = "global::System.Object.ReferenceEquals(value.Comparer, global::System.Collections.Generic.EqualityComparer<" + key + ">.Default)";
                        w.Line(contractModel?.Supports("StoredDictionaryComparer") == true
                            ? "    (existingView._comparer is null || " + comparer + "))"
                            : "    " + comparer + ")");
                        w.Open();
                        ValidateRawPairs("refillSource", "refillBytes");
                        PreserveRefillSource();
                        w.Line("int refillVersion = existingView._version;");
                        w.Line("var refillView = global::LuminPack.Code.LuminPackMarshal.PrepareDictionaryRefill(value, length);");
                        if (populatePairs)
                        {
                            w.Line("if (" + RawPopulation("refillView", "refillSource", "refillBytes") + ")");
                            w.Indented(() => w.Line("refillView._version = unchecked(refillVersion + length + 1);"));
                            w.Line("else");
                            w.Indented(() => w.Line("BuildRawEntries(value, ref refillSource, refillBytes, length, true, refillVersion);"));
                        }
                        else
                        {
                            w.Line("ref var refillRef = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(refillView._entries!);");
                            FillRawEntries("refillView", "refillRef", "refillSource", "refillBytes", "refillEntry", "refillRemaining");
                            w.Line("if (!global::LuminPack.Code.LuminPackMarshal.TryRebuildFreshDictionaryBuckets(refillView, length))");
                            w.Indented(() => w.Line("ReplayRejectedRefill(value, ref refillRef, length);"));
                            w.Line("else");
                            w.Indented(() => w.Line("refillView._version = unchecked(refillVersion + length + 1);"));
                        }
                        w.Line("goto operationComplete_RootRead;");
                        w.Close();
                    }
                    if (set.FindFormatter(dictionary) is { } contract)
                        DictionarySlotReuseEmitter.Emit(w, set, contract, "operationState", "value", "length", pair);
                    if (allowOrderedValues && completeRawValue && stableCommit && contractModel?.Supports("OrderedDictionaryValues") == true)
                    {
                        w.Line("if (global::LuminPack.Code.LuminPackMarshal.TryReadOrderedDictionaryValues<" + value +
                            ", TLuminProfile>(ref operationState, value, length))");
                        w.Indented(() => w.Line("goto operationComplete_RootRead;"));
                    }
                    if (enumeratedStringKey)
                    {
                        // A comparer or a custom string codec can resize the dictionary while decoding a pair.
                        w.Line("if (!CanUseLiveStringKeyEnumerator<TLuminProfile>(ref operationState, value.Comparer))");
                        w.Indented(() => w.Line("ReadExistingFromSeedSnapshot<TLuminProfile>(ref operationState, value, length);"));
                        w.Line("else");
                        w.Indented(() => w.Line("ReadExisting<TLuminProfile>(ref operationState, value, length);"));
                    }
                    else
                        w.Line("ReadExisting<TLuminProfile>(ref operationState, value, length);");
                    w.Line("goto operationComplete_RootRead;");
                    w.Close();
                    w.Blank();
                    if (allowOrderedValues && key == "string" && !sparse && contractModel?.Supports("FreshStringMap") == true)
                    {
                        w.Line("if (global::LuminPack.Code.LuminPackMarshal.ReadFreshStringMap<" + value + ", TLuminProfile>(ref operationState, length) is { } fresh)");
                        w.Open();
                        w.Line("value = fresh;");
                        w.Line("goto operationComplete_RootRead;");
                        w.Close();
                        w.Blank();
                    }
                    w.Line("if (!global::LuminPack.Code.LuminPackMarshal.CanPopulateDictionaryEntries<" + key + ", " + value + ">())");
                    w.Open();
                    if (populatePairs)
                        w.Line("value = ReadViaAdd<TLuminProfile>(ref operationState, length);");
                    else
                    {
                        EmitPublicInsert();
                        w.Line("value = fallback;");
                    }
                    w.Line("goto operationComplete_RootRead;");
                    w.Close();
                    w.Blank();
                    if (pair)
                        ValidateRawPairs("source", "byteCount");
                    w.Line("var result = new " + dictionary + "(length);");
                    w.Line("var dictionaryView = global::LuminPack.Code.LuminPackMarshal.GetDictionaryView(result);");
                    if (populatePairs)
                    {
                        w.Line("value = " + RawPopulation("dictionaryView", "source", "byteCount") + " ? result :");
                        w.Indented(() => w.Line("BuildRawEntries(result, ref source, byteCount, length, false, 0);"));
                    }
                    else
                        EmitFreshDictionary();
                    w.Blank();
                    w.Line("operationComplete_RootRead:");
                    w.Indented(() => w.Line(";"));
                    w.Line("operationState.CopyTo(ref reader);");
                    w.Close();
                    w.Blank();

                    if (populatePairs)
                        EmitRawFallbacks();
                    if (pair)
                        EmitRejectedRefill();

                    EmitExistingRead("ReadExisting", snapshotKeys: key == "string" && !enumeratedStringKey);
                    if (enumeratedStringKey)
                        EmitExistingRead("ReadExistingFromSeedSnapshot", snapshotKeys: true);
                    if (completeRawValue && stableCommit)
                        EmitDenseSeedRead();

                    if (enumeratedStringKey)
                    {
                        w.Line(inline);
                        w.Line("private static bool CanUseLiveStringKeyEnumerator<TLuminProfile>(ref " + reader + " state,");
                        w.Line("    global::System.Collections.Generic.IEqualityComparer<string> comparer)");
                        w.Line(generic + options + " =>");
                        w.Line("    state.CanReuseEnumeratedStringKey<TLuminProfile>(global::System.Collections.Generic.EqualityComparer<string>.Default) &&");
                        w.Line("    (global::System.Object.ReferenceEquals(comparer, global::System.Collections.Generic.EqualityComparer<string>.Default) ||");
                        w.Line("     global::System.Object.ReferenceEquals(comparer, global::System.StringComparer.Ordinal) ||");
                        w.Line("     global::System.Object.ReferenceEquals(comparer, global::System.StringComparer.OrdinalIgnoreCase));");
                        w.Blank();
                    }

                    void EmitDenseSeedRead()
                    {
                        // The built-in decoder compares each entire key. The scalar reader overwrites the value,
                        // so default equality has no observable lookup. The caller still stages and commits all pairs.
                        w.Line(w.MethodImpl("NoInlining"));
                        w.Line("private static void ReadDenseValues<TLuminProfile>(ref " + reader + " operationState, " +
                            "global::LuminPack.Code.LuminPackMarshal.DictionaryView<string, " + value + "> view, " + entry + "[] items, int count)");
                        w.Line(generic + options);
                        w.Open();
                        w.Line("var entries = view._entries!;");
                        w.Line("int version = view._version;");
                        w.Line("ref var slot = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(items);");
                        w.Line("for (int index = 0; index < count; index++)");
                        w.Open();
                        w.Line("if (view._version != version)");
                        w.Indented(() => w.Line(exception + ".ThrowCollectionModifiedDuringSerialization();"));
                        w.Line("string key = entries[index].Key;");
                        ReadMember("operationState", key, "key");
                        w.Line(value + " item = default;");
                        ReadMember("operationState", value, "item");
                        w.Line("slot = new " + entry + "(key, item);");
                        w.Line("slot = ref " + memory + ".Add(ref slot, 1);");
                        w.Close();
                        w.Close();
                        w.Blank();
                    }

                    void EmitExistingRead(string name, bool snapshotKeys)
                    {
                        // An existing dictionary is replaced through a staged read, so a failed read leaves its entries unchanged.
                        w.Line(preserve);
                        w.Line(w.MethodImpl("NoInlining"));
                        w.Line("private static void " + name + "<TLuminProfile>(ref " + reader + (localRead ? " target, " : " operationState, ") + dictionary +
                            " destination, int count)");
                        w.Line(generic + options);
                        w.Open();
                        if (localRead)
                            w.Line("var operationState = target;");
                        w.Line("var items = global::System.Buffers.ArrayPool<" + entry + ">.Shared.Rent(count);");
                        w.Line("try");
                        w.Open();
                        if (key == "string")
                        {
                            w.Line("var previous = destination.GetEnumerator();");
                            if (snapshotKeys)
                            {
                                w.Line("int seedCount = 0;");
                                w.Line("while (seedCount < count && previous.MoveNext())");
                                w.Indented(() => w.Line("items[seedCount++] = new " + entry + "(previous.Current.Key, default!);"));
                            }
                            else if (enumeratedStringKey)
                                w.Line("bool useEnumeratedValue = operationState.CanReuseEnumeratedStringKey<TLuminProfile>(destination.Comparer);");
                        }
                        if (observeRawLookup)
                            w.Line("bool observeLookup = !global::System.Object.ReferenceEquals(destination.Comparer, global::System.Collections.Generic.EqualityComparer<" + key + ">.Default);");
                        w.Line("ref var firstPair = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(items);");
                        w.Line("ref var slot = ref firstPair;");
                        w.Line("int remaining = count;");
                        bool denseSeeds = completeRawValue && stableCommit && !snapshotKeys;
                        if (denseSeeds)
                        {
                            // Rent may run event listeners. Inspect the live storage only after acquiring the staging array.
                            w.Line("if (useEnumeratedValue && global::LuminPack.Code.LuminPackMarshal.TryGetDenseDictionaryView(destination, out var view) &&");
                            w.Line("    view._count == count && view._freeCount == 0)");
                            w.Indented(() => w.Line("ReadDenseValues<TLuminProfile>(ref operationState, view, items, count);"));
                            w.Line("else");
                            w.Open();
                        }
                        if (packedPairRead)
                        {
                            string observedLookup = observeRawLookup ? "observeLookup || " : "";
                            w.Line("if (" + observedLookup + "!global::LuminPack.Utility.LuminTreeStorage.TryReadPackedPairs(ref operationState, items, count))");
                            w.Open();
                        }
                        w.Line("do");
                        w.Open();
                        if (key == "string")
                            w.Line(snapshotKeys ? "var prior = count - remaining < seedCount ? slot : default;" :
                                "var prior = previous.MoveNext() ? previous.Current : default;");
                        w.Line(key == "string" ? "string key = prior.Key;" : key + " key = default!;");
                        ReadMember("operationState", key, "key");
                        if (pair)
                        {
                            if (observeRawLookup)
                                w.Line("if (observeLookup) destination.TryGetValue(key, out _);");
                            w.Line(value + " item = default!;");
                        }
                        else if (completeRawValue)
                        {
                            // The default string comparer has no observers and the read overwrites the entire scalar.
                            w.Line(value + " item = default;");
                            w.Line(snapshotKeys ? "if (key is not null) destination.TryGetValue(key, out item);" :
                                "if (!useEnumeratedValue && key is not null) destination.TryGetValue(key, out item);");
                        }
                        else
                            w.Line(value + " item = " + (enumeratedStringKey && !snapshotKeys ?
                                "useEnumeratedValue && global::System.Object.ReferenceEquals(key, prior.Key) ? prior.Value : " : "") +
                                // A non-nullable value key needs no null check before the lookup.
                                (key == "string" || key == "object" || key.EndsWith("?", System.StringComparison.Ordinal) ? "key is not null && " : "") +
                                "destination.TryGetValue(key, out var existing) ? existing : default!;");
                        ReadMember("operationState", value, "item");
                        w.Line("slot = new " + entry + "(key, item);");
                        w.Line("slot = ref " + memory + ".Add(ref slot, 1);");
                        w.Close();
                        w.Line("while (--remaining != 0);");
                        if (packedPairRead || denseSeeds)
                            w.Close();
                        if (key == "string")
                            DictionarySlotReuseEmitter.PreserveStringKeys(w, "destination", "items", "count");
                        if (stableCommit)
                        {
                            w.Line("if (!global::LuminPack.Code.LuminPackMarshal.TryCommitStableStringKeys(destination, items, count))");
                            w.Open();
                        }
                        w.Line("destination.Clear();");
                        w.Line("slot = ref firstPair;");
                        w.Line("remaining = count;");
                        w.Line("do");
                        w.Open();
                        w.Line("destination.Add(slot.Key, slot.Value);");
                        w.Line("slot = ref " + memory + ".Add(ref slot, 1);");
                        w.Close();
                        w.Line("while (--remaining != 0);");
                        if (stableCommit)
                            w.Close();
                        w.Close();
                        w.Line("finally");
                        w.Open();
                        w.Line("global::System.Buffers.ArrayPool<" + entry + ">.Shared.Return(items,");
                        w.Indented(() => w.Line("global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + entry + ">());"));
                        w.Close();
                        if (localRead)
                            w.Line("operationState.CopyTo(ref target);");
                        w.Close();
                        w.Blank();
                    }

                    if (key == "string")
                    {
                        DictionarySlotReuseEmitter.EmitStringKeyRetention(w, dictionary, entry,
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

        // Bound the full key/value block before loading an address-only field or mutating refill storage.
        void ValidateRawPairs(string input, string byteCount)
        {
            // An oversized claim cannot fit after the collection header, so Advance rejects the saturated width.
            w.Line("int " + byteCount + " = (int)global::System.Math.Min((long)length * " + pairWidth + ", int.MaxValue);");
            w.Line("ref byte " + input + " = ref operationState.Cursor;");
            w.Line("operationState.Advance(" + byteCount + ");");
        }

        // PrepareDictionaryRefill clears the buckets, then the expanded entries can overtake unread pairs.
        // Use byte offsets so even an array whose byte length exceeds Int32.MaxValue needs no byte span.
        void PreserveRefillSource()
        {
            const string marshal = "global::LuminPack.Code.LuminPackMarshal";
            w.Line("if (OverlapsRefill(existingView._entries!, ref refillSource, refillBytes) ||");
            w.Line("    OverlapsRefill(existingView._buckets!, ref refillSource, refillBytes))");
            w.Open();
            w.Line("var saved = " + marshal + ".CreateReadOnlySpan(ref refillSource, refillBytes).ToArray();");
            w.Line("refillSource = ref " + marshal + ".GetNotNullArrayReference(saved);");
            w.Close();
            w.Line("static bool OverlapsRefill<TStorage>(TStorage[] storage, ref byte input, int bytes)");
            w.Open();
            w.Line("if (storage is null || storage.Length == 0) return false;");
            w.Line("ref byte first = ref " + memory + ".As<TStorage, byte>(ref " + marshal + ".GetNotNullArrayReference(storage));");
            w.Line("long offset = " + memory + ".ByteOffset(ref input, ref first);");
            w.Line("return offset < bytes && offset > -(long)storage.Length * " + memory + ".SizeOf<TStorage>();");
            w.Close();
        }

        void EmitPublicInsert()
        {
            w.Line("var fallback = new " + dictionary + "(length);");
            w.Line("int fallbackRemaining = length;");
            w.Line("do");
            w.Open();
            w.Line(key + " key = default !;");
            w.Line(value + " itemValue = default !;");
            ReadMember("operationState", key, "key", fresh: true);
            ReadMember("operationState", value, "itemValue", fresh: true);
            w.Line("fallback.Add(key, itemValue);");
            w.Close();
            w.Line("while (--fallbackRemaining != 0);");
        }

        void EmitFreshDictionary()
        {
            w.Line("ref var firstEntry = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(dictionaryView._entries!);");
            if (pair)
                FillRawEntries("dictionaryView", "firstEntry", "source", "byteCount", "entry", "remaining");
            else
            {
                w.Line("ref var entry = ref firstEntry;");
                w.Line("int remaining = length;");
                if (directBuckets)
                {
                    w.Line("var buckets = dictionaryView._buckets;");
                    w.Line("bool indexed = true;");
                }
                w.Line("do");
                w.Open();
                // A fresh entry starts with default values; read into locals, then store.
                w.Line(key + " key = default !;");
                w.Line(value + " itemValue = default !;");
                if (directBuckets)
                    w.Line("operationState.Read(ref key);");
                else
                    ReadMember("operationState", key, "key", fresh: true);
                ReadMember("operationState", value, "itemValue", fresh: true);
                w.Line("entry.Key = key;");
                w.Line("entry.Value = itemValue;");
                if (directBuckets)
                {
                    // For a new default dictionary a low integer is its own hash and bucket index.
                    // Keep reading on collisions to preserve malformed-value and duplicate-key precedence.
                    w.Line("uint hash = unchecked((uint)key);");
                    w.Line("if (hash < (uint)buckets.Length)");
                    w.Open();
                    w.Line("indexed &= buckets[hash] == 0;");
                    w.Line("entry.HashCode = hash;");
                    w.Line("entry.Next = -1;");
                    w.Line("buckets[hash] = length - remaining + 1;");
                    w.Close();
                    w.Line("else");
                    w.Indented(() => w.Line("indexed = false;"));
                }
                w.Line("entry = ref " + memory + ".Add(ref entry, 1);");
                w.Close();
                w.Line("while (--remaining != 0);");
                if (directBuckets)
                {
                    w.Line("if (indexed)");
                    w.Open();
                    w.Line("dictionaryView._count = length;");
                    w.Line("dictionaryView._version = length;");
                    w.Line("value = result;");
                    w.Line("goto operationComplete_RootRead;");
                    w.Close();
                    // Rebuild every link from the populated entries if a bucket was shared or out of range.
                    w.Line("global::System.Array.Clear(buckets, 0, buckets.Length);");
                }
            }
            w.Blank();
            w.Line("if (!global::LuminPack.Code.LuminPackMarshal.TryRebuildFreshDictionaryBuckets(dictionaryView, length))");
            w.Open();
            EmitRebuiltDictionary();
            w.Close();
            w.Line("value = result;");
        }

        void EmitRebuiltDictionary()
        {
            w.Line("var rebuilt = new " + dictionary + "(length);");
            w.Line("int rebuildIndex = 0;");
            w.Line("do");
            w.Open();
            w.Line("ref var item = ref " + memory + ".Add(ref firstEntry, (nint)(uint)rebuildIndex);");
            w.Line("rebuilt.Add(item.Key, item.Value);");
            w.Close();
            w.Line("while (++rebuildIndex < length);");
            w.Line("result = rebuilt;");
        }

        static string RawPopulation(string view, string input, string byteCount)
        {
            const string marshal = "global::LuminPack.Code.LuminPackMarshal";
            return marshal + ".TryPopulateRawDictionary(" + marshal + ".CreateReadOnlySpan(ref " + input +
                ", " + byteCount + "), " + view + ", length)";
        }

        // A declined read leaves empty buckets and the checked input intact. Share expansion and
        // rebuild, keeping the original Add replay and version behavior for an existing destination.
        void EmitRawFallbacks()
        {
            const string marshal = "global::LuminPack.Code.LuminPackMarshal";
            w.Line(w.MethodImpl("NoInlining"));
            w.Line("private static " + dictionary + " ReadViaAdd<TLuminProfile>(scoped ref " + reader + " operationState, int length)");
            w.Line(generic + options);
            w.Open();
            EmitPublicInsert();
            w.Line("return fallback;");
            w.Close();
            w.Blank();
            w.Line(w.MethodImpl("NoInlining"));
            w.Line("private static " + dictionary + " BuildRawEntries(" + dictionary + " result, ref byte source, int byteCount,");
            w.Line("    int length, bool refill, int version)");
            w.Open();
            w.Line("var dictionaryView = " + marshal + ".GetDictionaryView(result);");
            w.Line("ref var firstEntry = ref " + marshal + ".GetNotNullArrayReference(dictionaryView._entries!);");
            FillRawEntries("dictionaryView", "firstEntry", "source", "byteCount", "entry", "remaining");
            w.Line("if (" + marshal + ".TryRebuildFreshDictionaryBuckets(dictionaryView, length))");
            w.Open();
            w.Line("if (refill) dictionaryView._version = unchecked(version + length + 1);");
            w.Close();
            w.Line("else if (refill)");
            w.Indented(() => w.Line("ReplayRejectedRefill(result, ref firstEntry, length);"));
            w.Line("else");
            w.Open();
            EmitRebuiltDictionary();
            w.Close();
            w.Line("return result;");
            w.Close();
            w.Blank();
        }

        // Both callers have established room for length entries and a complete source block.
        void FillRawEntries(string view, string first, string input, string byteCount, string entryCursor, string remaining)
        {
            const string read = "global::LuminPack.Core.LuminPackReader.Read";
            if (expandPairs)
            {
                const string marshal = "global::LuminPack.Code.LuminPackMarshal";
                w.Line("if (!" + marshal + ".TryExpandDenseRawPairs(" + marshal + ".CreateReadOnlySpan(ref " + input +
                    ", " + byteCount + "), " + view + ", length))");
                w.Open();
            }
            w.Line("ref var " + entryCursor + " = ref " + first + ";");
            w.Line("int " + remaining + " = length;");
            w.Line("do");
            w.Open();
            w.Line(read + "(ref " + input + ", out " + entryCursor + ".Key);");
            w.Line(read + "(ref " + memory + ".Add(ref " + input + ", " + keyWidth + "), out " + entryCursor + ".Value);");
            w.Line(entryCursor + " = ref " + memory + ".Add(ref " + entryCursor + ", 1);");
            w.Line(input + " = ref " + memory + ".Add(ref " + input + ", " + pairWidth + ");");
            w.Close();
            w.Line("while (--" + remaining + " != 0);");
            if (expandPairs)
                w.Close();
        }

        // Emit the cold refill replay through the original dictionary's public insertion path.
        void EmitRejectedRefill()
        {
            const string marshal = "global::LuminPack.Code.LuminPackMarshal";
            string pool = "global::System.Buffers.ArrayPool<" + entry + ">.Shared";
            string storage = marshal + ".DictionaryView<" + key + ", " + value + ">.Entry";
            w.Line(w.MethodImpl("NoInlining"));
            w.Line("private static void ReplayRejectedRefill(" + dictionary + " destination, ref " + storage + " firstEntry, int count)");
            w.Open();
            w.Line("var pairs = " + pool + ".Rent(count);");
            w.Line("try");
            w.Open();
            w.Line("for (int index = 0; index < count; index++)");
            w.Open();
            w.Line("ref var item = ref " + memory + ".Add(ref firstEntry, (nint)(uint)index);");
            w.Line("pairs[index] = new " + entry + "(item.Key, item.Value);");
            w.Close();
            w.Line("destination.Clear();");
            // A rejected rebuild leaves provisional buckets even when Clear sees zero published entries.
            w.Line("var buckets = " + marshal + ".GetDictionaryView(destination)._buckets;");
            w.Line("global::System.Array.Clear(buckets, 0, buckets.Length);");
            w.Line("for (int index = 0; index < count; index++)");
            w.Indented(() => w.Line("destination.Add(pairs[index].Key, pairs[index].Value);"));
            w.Close();
            w.Line("finally");
            w.Open();
            w.Line(pool + ".Return(pairs, global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + entry + ">());");
            w.Close();
            w.Close();
            w.Blank();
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
                    w.Line(preserve);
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
                    bool properties = DictionaryJsonPropertyReader.Supports(key);
                    w.Line(properties ? "writer.WriteObjectStart<TLuminProfile>();" : "writer.WriteArrayStart<TLuminProfile>();");
                    var pairWriter = new DictionaryJsonPairWriter(w, keyOwner, valueOwner, key, value,
                        pair && contractModel?.Supports("JsonIntegerPair") == true, capturedPair: true, properties: properties,
                        stringKeyProperty: contractModel?.Supports("JsonStringKeyProperty") == true,
                        integerKeyProperty: contractModel?.Supports("JsonIntegerKeyProperty") == true,
                        integerPropertyName: contractModel?.Supports("JsonIntegerPropertyName") == true);
                    if (properties && contractModel?.Supports("JsonDictionaryEntries") == true)
                        pairWriter.WriteDictionary("value", dictionary, known: false);
                    else
                    {
                        w.Line("foreach (var item in value)");
                        w.Open();
                        pairWriter.Write("item.Key", "item.Value");
                        w.Close();
                    }
                    w.Blank();
                    w.Line(properties ? "writer.WriteObjectEnd<TLuminProfile>();" : "writer.WriteArrayEnd<TLuminProfile>();");
                    w.Close();
                    w.Blank();
                    break;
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
                    w.Line(preserve);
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
                    w.Line("if (value is not null && value.GetType() != typeof(" + dictionary + "))");
                    w.Indented(() => w.Line("value = null;"));
                    if (key == "string" && contractModel?.Supports("JsonStringMapRefill") == true)
                        DictionaryJsonReuseEmitter.TryRefillStringMap(w, value);
                    DictionaryJsonReuseEmitter.Emit(w, key, value, keyOwner, valueOwner, "value[key] = itemValue;", jsonReader,
                        properties: DictionaryJsonPropertyReader.Supports(key),
                        compactIntegers: contractModel?.Supports("JsonCompactIntegerProperties") == true,
                        integerNames: contractModel?.Supports("JsonIntegerProperties") == true,
                        sharedKey: contractModel?.Supports("JsonDictionaryKey") == true,
                        populateIntegers: contractModel?.Supports("JsonPopulateIntegerKeys") == true,
                        stableIntegers: contractModel?.Supports("JsonStableIntegerKeys") == true,
                        orderedPairs: contractModel?.Supports("JsonPositionalPairs") == true,
                        stableKeys: key == "string" && contractModel?.Supports("JsonStableKeys") == true,
                        compactScalarLease: GenericIdentity.IsRaw(GenericFormatterReuse.Real(key)) &&
                            GenericIdentity.IsRaw(GenericFormatterReuse.Real(value)));
                    bool integerPrefix = contractModel?.Supports("JsonIntegerPrefix") == true;
                    if (integerPrefix)
                        w.Line("int propertyCapacity = 0;");
                    w.Line("if (value is null)");
                    if (integerPrefix)
                    {
                        w.Open();
                        w.Line("propertyCapacity = reader.GetObjectCapacityHint<TLuminProfile>(23);");
                        w.Line("value = new " + dictionary + "(propertyCapacity);");
                        w.Close();
                    }
                    else
                        w.Indented(() => w.Line("value = new " + dictionary + "(" +
                            (contractModel?.Supports("JsonObjectCapacity") == true ? "reader.GetObjectCapacityHint<TLuminProfile>(64)" : "") + ");"));
                    w.Line("else");
                    w.Indented(() => w.Line("value.Clear();"));
                    w.Blank();
                    if (DictionaryJsonPropertyReader.Supports(key))
                    {
                        w.Line("if (reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ObjectStart)");
                        w.Open();
                        if (key == "string" && contractModel?.Supports("PreparedJsonStringMap") == true)
                        {
                            w.Line("if (global::LuminPack.Code.LuminPackMarshal.TryReadPreparedJsonStringMap<" + value +
                                ", TLuminProfile>(ref reader, value, false))");
                            w.Indented(() => w.Line("return;"));
                        }
                        DictionaryJsonPropertyReader.Emit(w, keyOwner, valueOwner, value, jsonReader, "value[key] = itemValue;",
                            compact: contractModel?.Supports("JsonCompactProperties") == true, keyType: key,
                            integerPrefix: integerPrefix ? "value, false" : null,
                            compactIntegers: contractModel?.Supports("JsonCompactIntegerProperties") == true,
                            integerNames: contractModel?.Supports("JsonIntegerProperties") == true);
                        w.Line("return;");
                        w.Close();
                    }
                    w.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
                    DictionaryJsonArrayReader.Emit(w, keyOwner, valueOwner, key, value, jsonReader, "value[key] = itemValue;");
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
