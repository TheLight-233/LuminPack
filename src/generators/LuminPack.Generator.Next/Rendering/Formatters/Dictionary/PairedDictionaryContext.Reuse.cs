using System.Collections.Generic;
using LuminPack.SourceGenerator.Next.Model;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;
internal sealed partial class PairedDictionaryContext
{
    /// <summary>Whether the key is a non-nullable value keyword, which needs no null check before the lookup.</summary>
    private bool ValueKey => Key != "string" && Key != "object" && !Key.EndsWith("?", System.StringComparison.Ordinal);

    /// <summary>Stages new entries while keeping the original dictionary and matching object values alive through decoding.</summary>
    internal void ReadExistingDictionary()
    {
        var model = _contract ?? _set.FindFormatter(Dictionary);
        if (model != null)
            DictionarySlotReuseEmitter.Emit(W, _set, model, "operationState", "value", "length", RawPairs, returnOnMatch: true);
        bool snapshotKeys = Key == "string" &&
            (Payload is { ReadBefore.Length: > 0 } or { ReadAfter.Length: > 0 } ||
             ReachesModeledReadCode(model?.Arguments[1]));
        bool stableCommit = Key == "string" && model?.Supports("StableStringKeyCommit") == true;
        bool useEnumeratedValue = Key == "string" && !snapshotKeys && Supports("EnumeratedStringKey");
        W.Line("var pairs = global::System.Buffers.ArrayPool<" + Pair + ">.Shared.Rent(length);");
        W.Line("try");
        W.Open();
        if (snapshotKeys)
        {
            // User read code can resize the dictionary. Seed keys in the existing lease before invoking any formatter.
            W.Line("int seedCount = 0;");
            if (stableCommit)
            {
                W.Line("var seedSource = value;");
                W.Line("bool useSlots = global::LuminPack.Code.LuminPackMarshal.TryGetDenseDictionaryView(seedSource, out var slots) &&");
                W.Line("    slots._count == length && slots._freeCount == 0 && seedSource.GetType() == typeof(" + Dictionary + ") &&");
                W.Line("    (global::System.Object.ReferenceEquals(seedSource.Comparer, global::System.Collections.Generic.EqualityComparer<string>.Default) ||");
                W.Line("     global::System.Object.ReferenceEquals(seedSource.Comparer, global::System.StringComparer.Ordinal));");
                W.Line("if (useSlots)");
                W.Open();
                W.Line("var entries = slots._entries;");
                W.Line("do");
                W.Open();
                W.Line("pairs[seedCount] = new " + Pair + "(entries[seedCount].Key, default!);");
                W.Close();
                W.Line("while (++seedCount < length);");
                W.Close();
                W.Line("else");
                W.Open();
            }
            W.Line("foreach (var priorPair in value)");
            W.Open();
            W.Line("pairs[seedCount++] = new " + Pair + "(priorPair.Key, default!);");
            W.Line("if (seedCount == length) break;");
            W.Close();
            if (stableCommit)
                W.Close();
        }
        else if (Key == "string")
        {
            W.Line("var previous = value.GetEnumerator();");
            if (useEnumeratedValue)
                W.Line("bool useEnumeratedValue = operationState.CanReuseEnumeratedStringKey<TLuminProfile>(value.Comparer);");
        }

        W.Line("ref var firstPair = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(pairs);");
        W.Line("int index = 0;");
        W.Line("do");
        W.Open();
        if (snapshotKeys)
            W.Line("string key = index < seedCount ? pairs[index].Key : default!;");
        else if (Key == "string")
        {
            W.Line("var prior = previous.MoveNext() ? previous.Current : default;");
            W.Line("string key = prior.Key;");
        }
        else
            W.Line(Key + " key = default!;");
        ReadMember(Key, "key");
        if (stableCommit && snapshotKeys)
        {
            // Reacquire the live entry after decoding each key. User code may replace the dictionary,
            // resize its storage, move a key to another slot or install a new value for that key.
            W.Line(Value + " item = useSlots && global::System.Object.ReferenceEquals(seedSource, value) && key is not null &&");
            W.Line("    slots._count == length && slots._freeCount == 0 && global::System.Object.ReferenceEquals(slots._entries[index].Key, key)");
            W.Line("    ? slots._entries[index].Value");
            W.Line("    : key is not null && value.TryGetValue(key, out var existing) ? existing : default!;");
        }
        else
            W.Line(Value + " item = " + (useEnumeratedValue ? "useEnumeratedValue && key is not null && global::System.Object.ReferenceEquals(key, prior.Key) ? prior.Value : " : "") + (ValueKey ? "" : "key is not null && ") + "value.TryGetValue(key, out var existing) ? existing : default!;");
        ReadMember(Value, "item");
        W.Line(Memory + ".Add(ref firstPair, (nint)(uint)index) = new " + Pair + "(key!, item);");
        W.Close();
        W.Line("while (++index < length);");
        if (Key == "string")
            DictionarySlotReuseEmitter.PreserveStringKeys(W, "value", "pairs", "length");
        if (stableCommit)
            W.Line("if (global::LuminPack.Code.LuminPackMarshal.TryCommitStableStringKeys(value, pairs, length)) return;");
        W.Line("value.Clear();");
        W.Line("index = 0;");
        W.Line("do");
        W.Open();
        W.Line("ref var pair = ref " + Memory + ".Add(ref firstPair, (nint)(uint)index);");
        W.Line("value.Add(pair.Key, pair.Value);");
        W.Close();
        W.Line("while (++index < length);");
        W.Close();
        W.Line("finally");
        W.Open();
        W.Line("global::System.Buffers.ArrayPool<" + Pair + ">.Shared.Return(pairs, global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + Pair + ">());");
        W.Close();
    }

    /// <summary>Checks modeled value reads for reachable callbacks and user construction.</summary>
    /// <param name="value">The concrete formatter for the staged value.</param>
    /// <returns>Whether the model can invoke user code while the dictionary is being reused.</returns>
    private bool ReachesModeledReadCode(FormatterModel? value)
    {
        if (value?.Payload == null)
            value = _set.FindFormatter(GenericFormatterReuse.Real(Value)) ?? value;
        if (value is null)
            return false;
        var visited = new HashSet<TypeIdentity>();
        return VisitFormatter(value);

        bool VisitFormatter(FormatterModel formatter)
        {
            if (formatter.Definition == FormatterDefinitions.Registered || VisitPayload(formatter.Payload) ||
                formatter.Definition == FormatterDefinitions.PayloadReference &&
                    VisitPayload(_set.FindFormatter(formatter.Type)?.Payload))
                return true;
            foreach (FormatterModel argument in formatter.Arguments)
                if (VisitFormatter(argument))
                    return true;
            return false;
        }

        bool VisitPayload(TypeModel? payload)
        {
            if (payload is null || !visited.Add(payload.Identity))
                return false;
            switch (payload)
            {
                case RecordModel record:
                    if (!record.ImplicitConstruction || HasReadCallbacks(record.Callbacks) ||
                        record.CollectionBase is { } collectionBase && VisitFormatter(collectionBase))
                        return true;
                    break;
                case StructModel valueType:
                    if ((valueType.Storage == StructStorage.ManagedRecord || valueType.Versioned) &&
                        (valueType.Rent || valueType.Construction != null || HasReadCallbacks(valueType.SerializationCallbacks)))
                        return true;
                    break;
                case UnionModel union:
                    foreach (UnionCaseModel item in union.Cases)
                        if (VisitPayload(item.Closed?.Payload ?? item.Model))
                            return true;
                    break;
            }
            foreach (MemberModel member in payload.Members)
                if (VisitMember(member))
                    return true;
            return false;
        }

        bool VisitNamed(string type, TypeModel? payload) => payload != null ? VisitPayload(payload) :
            _set.FindFormatter(type) is { } formatter && VisitFormatter(formatter);

        bool VisitMember(MemberModel member) => member switch
        {
            PayloadMember payload => VisitNamed(payload.Type.GlobalName, payload.Nested),
            CollectionMember collection => VisitNamed(collection.Element.GlobalName, collection.Nested) ||
                collection.ForwardedElement != null && VisitMember(collection.ForwardedElement),
            DictionaryMember dictionary => VisitNamed(dictionary.Key.GlobalName, null) ||
                VisitNamed(dictionary.Value.GlobalName, dictionary.Nested) ||
                dictionary.ForwardedValue != null && VisitMember(dictionary.ForwardedValue),
            SpecialMember { Formatter: { } formatter } => VisitFormatter(formatter),
            _ => false,
        };

        static bool HasReadCallbacks(CallbackModel? callbacks) =>
            callbacks is { ReadBefore.Length: > 0 } or { ReadAfter.Length: > 0 };
    }
}
