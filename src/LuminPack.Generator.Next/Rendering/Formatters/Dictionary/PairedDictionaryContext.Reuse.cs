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
             (model?.Arguments[1].Payload ?? _set.FindFormatter(GenericFormatterReuse.Real(Value))?.Payload) is RecordModel
                { Callbacks: { ReadBefore.Length: > 0 } or { ReadAfter.Length: > 0 } });
        bool useEnumeratedValue = Key == "string" && !snapshotKeys && Supports("EnumeratedStringKey");
        W.Line("var pairs = global::System.Buffers.ArrayPool<" + Pair + ">.Shared.Rent(length);");
        W.Line("try");
        W.Open();
        if (snapshotKeys)
        {
            // A value callback may resize the dictionary. Seed keys in the existing lease before invoking any formatter.
            W.Line("int seedCount = 0;");
            W.Line("foreach (var priorPair in value)");
            W.Open();
            W.Line("pairs[seedCount++] = new " + Pair + "(priorPair.Key, default!);");
            W.Line("if (seedCount == length) break;");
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
        W.Line(Value + " item = " + (useEnumeratedValue ? "useEnumeratedValue && key is not null && global::System.Object.ReferenceEquals(key, prior.Key) ? prior.Value : " : "") + (ValueKey ? "" : "key is not null && ") + "value.TryGetValue(key, out var existing) ? existing : default!;");
        ReadMember(Value, "item");
        W.Line(Memory + ".Add(ref firstPair, (nint)(uint)index) = new " + Pair + "(key!, item);");
        W.Close();
        W.Line("while (++index < length);");
        if (Key == "string")
            DictionarySlotReuseEmitter.PreserveStringKeys(W, "value", "pairs", "length");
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
}
