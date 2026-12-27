using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;
/// <summary>Renders the existing dictionary slot refill and its staged continuation from normalized contracts.</summary>
internal static class DictionarySlotReuseEmitter
{
    /// <summary>Retains existing string key instances before a staged dictionary refill publishes its entries.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="destination">The destination whose comparer defines key equivalence.</param>
    /// <param name="items">The staged pair array.</param>
    /// <param name="length">The number of completed pairs in the array.</param>
    internal static void PreserveStringKeys(CodeWriter w, string destination, string items, string length)
    {
        w.Line("var keyComparer = " + destination + ".Comparer;");
        w.Line("if (!global::System.Object.ReferenceEquals(keyComparer, global::System.Collections.Generic.EqualityComparer<string>.Default) &&");
        w.Line("    !global::System.Object.ReferenceEquals(keyComparer, global::System.StringComparer.Ordinal) && " + destination + ".Count != 0)");
        w.Indented(() => w.Line("RetainExistingStringKeys(" + destination + ", " + items + ", " + length + ", keyComparer);"));
    }

    /// <summary>Emits the binary retained-key helper once for all profiles of the same dictionary.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="dictionary">The exact binary dictionary type.</param>
    /// <param name="pair">The type of a staged key and value pair.</param>
    /// <param name="alternateLookup">Whether the compiler accepts the .NET 9 alternate lookup's span type argument.</param>
    internal static void EmitStringKeyRetention(CodeWriter w, string dictionary, string pair, bool alternateLookup)
    {
        w.Line(w.MethodImpl("NoInlining"));
        w.Line("private static void RetainExistingStringKeys(" + dictionary + " existing, " + pair + "[] staged, int count,");
        w.Line("    global::System.Collections.Generic.IEqualityComparer<string> comparer)");
        w.Open();
        w.Line("int existingCount = existing.Count;");
        w.Line("if (existingCount == 1)");
        w.Open();
        w.Line("var previous = existing.GetEnumerator();");
        w.Line("previous.MoveNext();");
        w.Line("string previousKey = previous.Current.Key;");
        w.Line("for (int itemIndex = 0; itemIndex < count; itemIndex++)");
        w.Indented(() => w.Line("TryRetainKey(previousKey, ref staged[itemIndex], comparer);"));
        w.Line("return;");
        w.Close();
        w.Line("if (count == 1 && global::System.Object.ReferenceEquals(comparer, global::System.StringComparer.OrdinalIgnoreCase))");
        w.Open();
        w.Line("foreach (var prior in existing)");
        w.Indented(() => w.Line("if (TryRetainKey(prior.Key, ref staged[0], comparer)) return;"));
        w.Line("return;");
        w.Close();
        if (alternateLookup)
        {
            w.Line("#if NET9_0_OR_GREATER");
            w.Line("if ((global::System.Object.ReferenceEquals(comparer, global::System.StringComparer.OrdinalIgnoreCase) ||");
            w.Line("     global::System.StringComparer.IsWellKnownCultureAwareComparer(comparer, out _, out _)) &&");
            w.Line("    existing.TryGetAlternateLookup<global::System.ReadOnlySpan<char>>(out var lookup))");
            w.Open();
            w.Line("for (int keyIndex = 0; keyIndex < count; keyIndex++)");
            w.Open();
            w.Line("ref var stagedPair = ref staged[keyIndex];");
            w.Line("if (stagedPair.Key is not null &&");
            w.Line("    lookup.TryGetValue(global::System.MemoryExtensions.AsSpan(stagedPair.Key), out string existingKey, out _) &&");
            w.Line("    !global::System.Object.ReferenceEquals(stagedPair.Key, existingKey))");
            w.Indented(() => w.Line("stagedPair = new " + pair + "(existingKey, stagedPair.Value);"));
            w.Close();
            w.Line("return;");
            w.Close();
            w.Line("#endif");
        }
        // Read the keys before invoking an arbitrary comparer that could mutate its dictionary.
        w.Line("var rentedKeys = global::System.Buffers.ArrayPool<string>.Shared.Rent(existingCount);");
        w.Line("try");
        w.Open();
        // ArrayPool can notify a diagnostic listener before returning the lease.
        w.Line("existingCount = existing.Count;");
        w.Line("if (existingCount == 0) return;");
        w.Line("var oldKeys = existingCount <= rentedKeys.Length ? rentedKeys : new string[existingCount];");
        w.Line("existing.Keys.CopyTo(oldKeys, 0);");
        w.Line("if (count == 1)");
        w.Open();
        w.Line("for (int index = 0; index < existingCount; index++)");
        w.Indented(() => w.Line("if (TryRetainKey(oldKeys[index], ref staged[0], comparer)) return;"));
        w.Line("return;");
        w.Close();
        w.Line("var keys = new global::System.Collections.Generic.HashSet<string>(existingCount, comparer);");
        w.Line("for (int index = 0; index < existingCount; index++)");
        w.Indented(() => w.Line("keys.Add(oldKeys[index]);"));
        w.Line("for (int keyIndex = 0; keyIndex < count; keyIndex++)");
        w.Open();
        w.Line("ref var stagedPair = ref staged[keyIndex];");
        w.Line("if (stagedPair.Key is not null && keys.TryGetValue(stagedPair.Key, out string existingKey) &&");
        w.Line("    !global::System.Object.ReferenceEquals(stagedPair.Key, existingKey))");
        w.Indented(() => w.Line("stagedPair = new " + pair + "(existingKey, stagedPair.Value);"));
        w.Close();
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line("global::System.Buffers.ArrayPool<string>.Shared.Return(rentedKeys, clearArray: true);");
        w.Close();
        w.Blank();
        w.Line("static bool TryRetainKey(string previousKey, scoped ref " + pair + " item,");
        w.Line("    global::System.Collections.Generic.IEqualityComparer<string> comparer)");
        w.Open();
        w.Line("if (item.Key is null) return false;");
        w.Line("if (global::System.Object.ReferenceEquals(previousKey, item.Key)) return true;");
        w.Line("if (!comparer.Equals(previousKey, item.Key)) return false;");
        w.Line("item = new " + pair + "(previousKey, item.Value);");
        w.Line("return true;");
        w.Close();
        w.Close();
    }

    /// <summary>Emits a callback-free existing-target branch with the original dense prefix and cold continuation.</summary>
    /// <param name = "w">The generated source writer.</param>
    /// <param name = "set">The shared formatter publication facts.</param>
    /// <param name = "model">The normalized formatter or storage contract.</param>
    /// <param name = "state">The operation-state variable name.</param>
    /// <param name = "target">The target used by this operation.</param>
    /// <param name = "length">The length used by this operation.</param>
    /// <param name = "rawPair">The raw pair used by this operation.</param>
    /// <param name = "returnOnMatch">Whether the slot refill completes an outlined read directly.</param>
    internal static void Emit(CodeWriter w, SharedFormatterSet set, FormatterModel model, string state, string target, string length,
        bool rawPair, bool returnOnMatch = false)
    {
        bool scalar = model.Supports("DictionaryScalarSlots");
        bool leaf = model.Supports("DictionaryLeafSlots");
        UnionModel? union = model.Supports("DictionaryUnionSlots") ? model.Arguments[1].Payload as UnionModel : null;
        UnionCaseModel[] cases = union is { WideTags: false } ? union.Cases.Where(item => item.FixedCursor && item.Model is RecordModel { Constructor: null, Rent: null, Callbacks: null }).ToArray() : Array.Empty<UnionCaseModel>();
        if (!scalar && !leaf && cases.Length == 0)
            return;
        FormatterModel key = model.Arguments[0], value = model.Arguments[1];
        string keyStorage = GenericFormatterReuse.Real(key.Type);
        bool rawKey = key.Raw && keyStorage != "bool" && GenericIdentity.IsRaw(keyStorage);
        var leafRecord = rawKey && leaf && model.Supports("DenseLeafPrefix") && value.OrdinaryObject &&
            value.Payload is RecordModel { Constructor: null, Callbacks: null, Rent: null, Recursive: false, Versioned: false } record
            ? RenderModelFactory.Create(record, set.Options) : null;
        bool textSlot = leafRecord != null && BinaryEmitter.CanReadTextSlot(leafRecord);
        bool leafPrefix = leafRecord != null && (textSlot || BinaryEmitter.CanReserveFixedObject(leafRecord));
        string pair = "global::System.Collections.Generic.KeyValuePair<" + key.Type + ", " + value.Type + ">";
        string pool = "global::System.Buffers.ArrayPool<" + key.Type + ">.Shared";
        const string add = "global::System.Runtime.CompilerServices.Unsafe.Add";
        const string arrayReference = "global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference";
        bool rawPrefix = scalar && rawPair && set.Options.DenseDictionaryView;
        w.Line("#if NET8_0_OR_GREATER");
        string comparer = "global::System.Object.ReferenceEquals(" + target +
            ".Comparer, global::System.Collections.Generic.EqualityComparer<" + key.Type + ">.Default)";
        // A null comparer in the verified value-key layout denotes the built-in default. Keep the public
        // identity test for runtimes that store it explicitly and for every unrecognized layout.
        if (set.Options.DenseDictionaryView && model.Supports("StoredDictionaryComparer"))
        {
            w.Line("if ((global::LuminPack.Code.LuminPackMarshal.TryGetDenseDictionaryView(" + target +
                ", out var slotView) && slotView._comparer is null) ||");
            w.Line("    " + comparer + ")");
        }
        else
            w.Line("if (" + comparer + ")");
        w.Open();
        w.Line("ReadSlots(ref " + state + ", " + target + ", " + length + ");");
        w.Line(returnOnMatch ? "return;" : "goto operationComplete_RootRead;");
        w.Close();
        string parameters = "ref global::LuminPack.Core.LuminPackReader reader, " + model.Type + " destination, int count";
        w.Line(w.MethodImpl(rawPrefix ? "AggressiveInlining" : "NoInlining"));
        w.Line("static void ReadSlots(" + parameters + ")");
        w.Open();
        if (rawPrefix)
        {
            // The ordered raw prefix neither rents storage nor invokes callbacks. A mismatch leaves
            // the cursor at its key. Only the continuation needs the pooled keys and exception region.
            DensePrefix();
            w.Line("if (matched != count) ReadOtherSlots(ref reader, destination, count, matched);");
            w.Close();
            w.Line(w.MethodImpl("NoInlining"));
            w.Line("static void ReadOtherSlots(" + parameters + ", int matched)");
            w.Open();
        }
        w.Line(key.Type + "[]? seen = destination.Count == count ? null : " + pool + ".Rent(count);");
        w.Line("try");
        w.Open();
        if (!set.Options.DenseDictionaryView)
            w.Line("int matched = 0;");
        else if (rawPrefix)
            w.Line("if (matched > 0) seen = RecordPrefix(destination, count, matched);");
        else if (leafPrefix || scalar && !rawPair && value.Type == "string" && rawKey)
            DenseReferencePrefix();
        else if (model.Supports("DenseUnionPrefix") && cases.Length != 0 && rawKey)
            DenseUnionPrefix();
        else
            w.Line("int matched = 0;");
        w.Line("var order = destination.GetEnumerator();");
        w.Line("int index = matched;");
        w.Line("do");
        w.Open();
        w.Line(key.Type + " key = default;");
        FormatterElementEmitter.ReadCollectionElement(w, set, key, "key");
        w.Line("if (seen is null && (!order.MoveNext() || !global::System.Collections.Generic.EqualityComparer<" + key.Type + ">.Default.Equals(order.Current.Key, key))) seen = RecordPrefix(destination, count, index);");
        w.Line("if (seen is not null) " + add + "(ref " + arrayReference + "(seen), (nint)(uint)index) = key;");
        w.Line("ref var slot = ref global::System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrNullRef(destination, key);");
        w.Line("if (global::System.Runtime.CompilerServices.Unsafe.IsNullRef(ref slot)" + (scalar ? "" : " || slot is null") + ") goto remaining;");
        if (cases.Length != 0)
            UnionCases();
        else
        {
            FormatterElementEmitter.ReadCollectionElement(w, set, value, "slot");
            w.Line("continue;");
        }

        w.Line("remaining:");
        w.Line("if (seen is null)");
        w.Open();
        w.Line("seen = RecordPrefix(destination, count, index);");
        w.Line(add + "(ref " + arrayReference + "(seen), (nint)(uint)index) = key;");
        w.Close();
        w.Line("ReadRemaining(ref reader, destination, count, seen, index);");
        w.Line("return;");
        w.Close();
        w.Line("while (++index < count);");
        w.Line("if (seen is not null)");
        w.Open();
        w.Line("var keys = new global::System.Collections.Generic.HashSet<" + key.Type + ">(global::System.Math.Min(count, destination.Count));");
        w.Line("ref var firstSeen = ref " + arrayReference + "(seen);");
        w.Line("index = 0;");
        w.Line("do");
        w.Open();
        w.Line("var key = " + add + "(ref firstSeen, (nint)(uint)index);");
        w.Line("if (!keys.Add(key)) destination.Add(key, destination[key]);");
        w.Close();
        w.Line("while (++index < count);");
        // The modern Dictionary enumerator remains valid when Remove deletes its current entry.
        w.Line("foreach (var item in destination) if (!keys.Contains(item.Key)) destination.Remove(item.Key);");
        w.Close();
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line("if (seen is not null) " + pool + ".Return(seen);");
        w.Close();
        w.Close();
        RecordPrefix();
        Remaining();
        w.Line("#endif");
        void DensePrefix()
        {
            w.Line("int matched = 0;");
            w.Line("if (global::LuminPack.Code.LuminPackMarshal.TryGetDenseDictionaryView(destination, out var view))");
            w.Open();
            w.Line("if (view._freeCount == 0 && view._count == count)");
            w.Open();
            w.Line("int keyWidth = global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + key.Type + ">();");
            w.Line("int pairWidth = keyWidth + global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + value.Type + ">();");
            w.Line("long payloadWidth = (long)count * pairWidth;");
            // A short payload must take the checked element path so it can publish complete values before failing.
            w.Line("if (payloadWidth <= int.MaxValue)");
            w.Open();
            w.Line("ref byte cursor = ref reader.PeekInput((int)payloadWidth, out bool completePayload);");
            w.Line("if (completePayload)");
            w.Open();
            w.Line("ref var entry = ref " + arrayReference + "(view._entries!);");
            w.Line("while (true)");
            w.Open();
            w.Line(key.Type + " incoming = global::LuminPack.Core.LuminPackReader.Read<" + key.Type + ">(ref cursor);");
            w.Line("if (!global::System.Collections.Generic.EqualityComparer<" + key.Type + ">.Default.Equals(incoming, entry.Key)) break;");
            w.Line("entry.Value = global::LuminPack.Core.LuminPackReader.Read<" + value.Type + ">(ref " + add + "(ref cursor, keyWidth));");
            w.Line("cursor = ref " + add + "(ref cursor, pairWidth);");
            w.Line("if (++matched == count) break;");
            w.Line("entry = ref " + add + "(ref entry, 1);");
            w.Close();
            // The complete payload proof also covers the matched prefix.
            w.Line("reader.Cursor = ref cursor;");
            w.Close();
            w.Close();
            w.Close();
            w.Close();
        }

        void DenseReferencePrefix()
        {
            const string builtIn = "typeof(TLuminProfile) == typeof(global::LuminPack.Option.";
            w.Line("int matched = 0;");
            w.Line("if (seen is null &&");
            w.Line("    (" + builtIn + "LuminPackDefaultOptions) || " + builtIn + "LuminPackUtf16LengthOptions) ||");
            w.Line("     " + builtIn + "LuminPackUtf8LengthOptions) || " + builtIn + "LuminPackUtf16TokenOptions) ||");
            w.Line("     " + builtIn + "LuminPackUtf8TokenOptions)) &&");
            w.Line("    global::LuminPack.Code.LuminPackMarshal.TryGetDenseDictionaryView(destination, out var view) &&");
            w.Line("    view._freeCount == 0 && view._count == count)");
            w.Open();
            w.Line("int keyWidth = global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + key.Type + ">();");
            w.Line("ref var first = ref " + arrayReference + "(view._entries!);");
            w.Line("do");
            w.Open();
            w.Line("ref byte cursor = ref reader.PeekInput(keyWidth, out bool available);");
            w.Line("if (!available) break;");
            w.Line("ref var entry = ref " + add + "(ref first, (nint)(uint)matched);");
            w.Line(key.Type + " incoming = global::LuminPack.Core.LuminPackReader.Read<" + key.Type + ">(ref cursor);");
            w.Line("if (!global::System.Collections.Generic.EqualityComparer<" + key.Type + ">.Default.Equals(incoming, entry.Key)) break;");
            // Constructing a missing leaf can resize the dictionary. Leave its key for the staged continuation.
            if (leafPrefix)
                w.Line("if (entry.Value is null) break;");
            w.Line("reader.Cursor = ref " + add + "(ref cursor, keyWidth);");
            if (leafRecord != null && (textSlot || BinaryEmitter.CanReadFixedSlot(leafRecord)))
                w.Line("global::LuminPack.LuminPackSerializer.LuminRoots_" + leafRecord.Readable +
                    (textSlot ? ".RootReadSlot<TLuminProfile>" : ".RootReadSlot") + "(ref reader, ref entry.Value);");
            else
                FormatterElementEmitter.ReadCollectionElement(w, set, value, "entry.Value");
            w.Close();
            w.Line("while (++matched < count);");
            w.Close();
            FinishPrefix();
        }

        void DenseUnionPrefix()
        {
            w.Line("int matched = 0;");
            var blocks = new List<(UnionCaseModel Case, PayloadRenderModel Record, BinaryEmitter.CheckedUnionBlock Block)>();
            foreach (UnionCaseModel item in cases)
                if (RenderModelFactory.Create(item.Model!, set.Options) is { ManagedFixedUnionCase: true } record &&
                    BinaryEmitter.UnionReadBody(record, w).SharedBlock is { } block)
                    blocks.Add((item, record, block));
            if (blocks.Count == 0)
                return;
            w.Line("if (seen is null && global::LuminPack.Code.LuminPackMarshal.TryGetDenseDictionaryView(destination, out var view) &&");
            w.Line("    view._freeCount == 0 && view._count == count)");
            w.Open();
            w.Line("int keyWidth = global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + key.Type + ">();");
            w.Line("ref var first = ref " + arrayReference + "(view._entries!);");
            w.Line("do");
            w.Open();
            // A miss must leave the reader at the key for the existing slot refill.
            w.Line("ref byte cursor = ref reader.PeekInput(keyWidth + sizeof(uint), out bool available);");
            w.Line("if (!available) break;");
            w.Line("ref var entry = ref " + add + "(ref first, (nint)(uint)matched);");
            w.Line("var incoming = global::LuminPack.Core.LuminPackReader.Read<" + key.Type + ">(ref cursor);");
            w.Line("if (!global::System.Collections.Generic.EqualityComparer<" + key.Type + ">.Default.Equals(incoming, entry.Key)) break;");
            w.Line("var item = entry.Value;");
            w.Line("if (item is null) break;");
            w.Line("ref byte target = ref global::System.Runtime.CompilerServices.Unsafe.NullRef<byte>();");
            w.Line("switch (global::LuminPack.Core.LuminPackReader.Read<uint>(ref " + add + "(ref cursor, keyWidth)))");
            w.Open();
            var widths = new List<string>();
            foreach (var (item, record, block) in blocks)
            {
                int width = widths.IndexOf(block.Width);
                if (width < 0)
                {
                    width = widths.Count;
                    widths.Add(block.Width);
                }
                w.Line("case " + item.NameHash.ToString(CultureInfo.InvariantCulture) + "u:");
                w.Open();
                w.Line("if (item.GetType() != typeof(" + item.Type.GlobalName + ")) goto endPrefix;");
                w.Line("var member = global::System.Runtime.CompilerServices.Unsafe.As<" + item.Type.GlobalName + ">(item);");
                w.Line("if (!(" + BinaryEmitter.Proof(w, record.Members, 0, record.Members.Length - 1, "member", readOnly: false, coreLayout: true) + ")) goto endPrefix;");
                w.Line("target = ref " + BinaryEmitter.Bytes(w, block.First, "member", readOnly: false, plain: true) + ";");
                w.Line("goto readBlock" + width.ToString(CultureInfo.InvariantCulture) + ";");
                w.Close();
            }
            w.Line("default: goto endPrefix;");
            w.Close();
            for (int index = 0; index < widths.Count; index++)
            {
                w.Line("readBlock" + index.ToString(CultureInfo.InvariantCulture) + ":");
                w.Line("reader.Cursor = ref " + add + "(ref cursor, keyWidth + sizeof(uint));");
                w.Line("reader.Read(ref target, " + widths[index] + ");");
                w.Line("continue;");
            }
            w.Close();
            w.Line("while (++matched < count);");
            w.Close();
            w.Line("endPrefix:");
            FinishPrefix();
        }

        void FinishPrefix()
        {
            w.Line("if (matched == count) return;");
            w.Line("if (matched > 0) seen = RecordPrefix(destination, count, matched);");
        }

        void UnionCases()
        {
            w.Line("reader.EnsureReadable(4);");
            w.Line("var item = slot;");
            w.Line("switch (global::LuminPack.Core.LuminPackReader.Read<uint>(ref reader.Cursor))");
            w.Open();
            foreach (UnionCaseModel item in cases)
            {
                w.Line("case " + item.NameHash.ToString(System.Globalization.CultureInfo.InvariantCulture) + "u:");
                w.Open();
                w.Line("if (item.GetType() != typeof(" + item.Type.GlobalName + ")) goto remaining;");
                w.Line("reader.Advance(4);");
                w.Line("var member = global::System.Runtime.CompilerServices.Unsafe.As<" + item.Type.GlobalName + ">(item);");
                w.Line("global::LuminPack.LuminPackSerializer.DeserializeUnion" + (set.Options.Interceptors ? "_" + item.Readable : "") + "<TLuminProfile>(ref reader, ref member);");
                w.Line("continue;");
                w.Close();
            }

            w.Close();
        }

        void RecordPrefix()
        {
            w.Line("static " + key.Type + "[] RecordPrefix(" + model.Type + " destination, int count, int prefix)");
            w.Open();
            w.Line("var keys = " + pool + ".Rent(count);");
            w.Line("ref var first = ref " + arrayReference + "(keys);");
            w.Line("int position = 0;");
            w.Line("foreach (var item in destination)");
            w.Open();
            w.Line("if (position == prefix) break;");
            w.Line(add + "(ref first, (nint)(uint)position++) = item.Key;");
            w.Close();
            w.Line("return keys;");
            w.Close();
        }

        void Remaining()
        {
            w.Line("[global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]");
            w.Line("static void ReadRemaining(ref global::LuminPack.Core.LuminPackReader reader, " + model.Type + " destination, int count, " + key.Type + "[] seen, int parsed)");
            w.Open();
            w.Line("var items = global::System.Buffers.ArrayPool<" + pair + ">.Shared.Rent(count);");
            w.Line("try");
            w.Open();
            w.Line("ref var firstItem = ref " + arrayReference + "(items);");
            w.Line("ref var firstSeen = ref " + arrayReference + "(seen);");
            w.Line("int index = 0;");
            w.Line("if (parsed != 0)");
            w.Open();
            w.Line("do");
            w.Open();
            w.Line("var key = " + add + "(ref firstSeen, (nint)(uint)index);");
            w.Line(add + "(ref firstItem, (nint)(uint)index) = new " + pair + "(key, destination[key]);");
            w.Close();
            w.Line("while (++index < parsed);");
            w.Close();
            w.Line("do");
            w.Open();
            w.Line(key.Type + " key = default;");
            w.Line("if (index != parsed)");
            w.Open();
            FormatterElementEmitter.ReadCollectionElement(w, set, key, "key");
            w.Close();
            w.Line("else");
            w.Indented(() => w.Line("key = " + add + "(ref firstSeen, (nint)(uint)index);"));
            w.Line(value.Type + " item = destination.TryGetValue(key, out var existing) ? existing : default!;");
            FormatterElementEmitter.ReadCollectionElement(w, set, value, "item");
            w.Line(add + "(ref firstItem, (nint)(uint)index) = new " + pair + "(key, item);");
            w.Close();
            w.Line("while (++index < count);");
            w.Line("destination.Clear();");
            w.Line("index = 0;");
            w.Line("do");
            w.Open();
            w.Line("ref var item = ref " + add + "(ref firstItem, (nint)(uint)index);");
            w.Line("destination.Add(item.Key, item.Value);");
            w.Close();
            w.Line("while (++index < count);");
            w.Close();
            w.Line("finally");
            w.Open();
            w.Line("global::System.Buffers.ArrayPool<" + pair + ">.Shared.Return(items, global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + pair + ">());");
            w.Close();
            w.Close();
        }
    }
}
