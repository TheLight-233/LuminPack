using LuminPack.SourceGenerator.Next.Rendering.Emitters;
namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owner of one closed <c>FrozenDictionary&lt;TKey, TValue&gt;</c> of raw scalar or string entries.</summary>
/// <remarks>The write walks the key and value arrays and fails when the written count differs from the stored one. The read
/// returns the empty instance for an empty payload, otherwise adds each entry to a presized dictionary and freezes it. The JSON
/// read stages entries in a dictionary that is frozen after the last entry.</remarks>
internal static class FrozenDictionaryOwnerFile
{
    private static readonly PairedDictionarySpec Spec = CreateSpec(allowPrepared: true);

    /// <summary>Selects the individual string reads for an enclosing checked owner.</summary>
    /// <param name="allowPrepared">Whether a batch can read the strings directly.</param>
    /// <returns>The formatter specification for the requested input policy.</returns>
    private static PairedDictionarySpec CreateSpec(bool allowPrepared) =>
        new PairedDictionarySpec(Write, c => Read(c, allowPrepared), "staged.Add(key!, itemValue);",
            BeforeJson, AfterJson, capturesJsonPairs: true);

    /// <summary>Exposes individual string reads to the enclosing root's quota projection.</summary>
    /// <param name="set">The shared owner catalog.</param>
    /// <param name="fact">The closed frozen dictionary.</param>
    /// <returns>The projectable binary read body.</returns>
    internal static string RenderInputRead(SharedFormatterSet set, DictionaryOwnerFact fact) =>
        PairedDictionaryOwnerTemplate.Render(set, fact, GeneratedOperations.BinaryRead, CreateSpec(allowPrepared: false));

    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed dictionary owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, DictionaryOwnerFact fact, GeneratedOperations operations) =>
        PairedDictionaryOwnerTemplate.Render(set, fact, operations, Spec, allowFreshPayloadMap: true);

    /// <summary>Handles write for <c>FrozenDictionaryOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Write(PairedDictionaryContext c)
    {
        var w = c.W;
        if (c.RawPairStorage && c.Supports("FrozenRawPairs"))
        {
            w.Line("global::LuminPack.Utility.LuminFrozenConstruction.WritePairs<" + c.Key + ", " + c.Value + ">(ref operationState, value.Keys.AsSpan(), value.Values.AsSpan());");
            return;
        }
        w.Line("int count = value.Count;");
        w.Line("int countPosition = operationState.BeginCollection();");
        w.Line("var keys = value.Keys.AsSpan();");
        w.Line("var values = value.Values.AsSpan();");
        w.Line("int pairCount = keys.Length;");
        w.Line("if (pairCount != 0)");
        w.Open();
        w.Line("if (values.Length < pairCount)");
        w.Indented(() => w.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidConcurrrentCollectionOperation();"));
        if (c.UsesRawOrStringEntries && c.Key == "string" && c.Value == "string" && c.Supports("FrozenStringPairRuns"))
            w.Line("operationState.WriteStringPairRuns<TLuminProfile>(keys, values);");
        else
        {
            w.Line("ref var firstKey = ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(keys);");
            w.Line("ref var firstValue = ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(values);");
            ParallelDictionaryWrite.Emit(c, "pairCount");
        }
        w.Close();
        w.Line("operationState.EndCollection(countPosition, count);");
        w.Line("operationState.CheckBuffer();");
        w.Line("if (pairCount != count)");
        w.Indented(() => w.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidConcurrrentCollectionOperation();"));
    }

    /// <summary>Handles read for <c>FrozenDictionaryOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="allowPrepared">Whether to permit the batch reader for unrestricted strings.</param>
    private static void Read(PairedDictionaryContext c, bool allowPrepared)
    {
        var w = c.W;
        w.Line("if (length == 0)");
        w.Open();
        w.Line("value = " + c.Dictionary + ".Empty;");
        w.Line("goto operationComplete_RootRead;");
        w.Close();
        w.Blank();
        bool rented = c.Supports("RentFrozenDictionary");
        bool scalar = c.RawPairs && c.Supports("FrozenScalarPayload");
        if (scalar)
        {
            w.Line("if (LuminImmutablePayload.TryRead<" + c.Dictionary + ">(ref operationState, value, checked(length * (" +
                c.Memory + ".SizeOf<" + c.Key + ">() + " + c.Memory + ".SizeOf<" + c.Value + ">())), out var same))");
            w.Open();
            w.Line("value = same;");
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
        bool ordered = !c.RawPairs && c.UsesRawOrStringEntries && c.Supports("FrozenOrder");
        if (ordered)
            FrozenOrderEmitter.Start(w, c.Dictionary, json: false);
        w.Line(rented ? "var dict = " + (ordered ? "matching ? null : " : "") + "global::LuminPack.Utility.LuminFrozenConstruction.RentDictionary<" + c.Key + ", " + c.Value + ">(length);" :
            "var dict = new global::System.Collections.Generic.Dictionary<" + c.Key + ", " + c.Value + ">(length);");
        if (rented)
        {
            w.Line("try");
            w.Open();
        }
        // A duplicate key can throw before the stashed reader is published.
        bool bounded = c.UsesRawOrStringEntries && c.RawPairReadStorage && c.Supports("ReadBoundedRawDictionary");
        if (c.FreshPayloadMap)
        {
            w.Line("if (!global::LuminPack.Code.LuminPackMarshal.TryReadPreparedPayloadMap<" + c.Value + ", MapValueReader, TLuminProfile>(ref operationState, length, dict))");
            w.Open();
        }
        else if (bounded)
        {
            w.Line("if (!global::LuminPack.Utility.LuminFrozenConstruction.TryAddRawDictionaryPairs(ref operationState, dict, length))");
            w.Open();
        }
        bool prepared = allowPrepared && ordered && c.Key == "string" && c.Supports("ReadPreparedFrozenMap");
        if (prepared)
        {
            w.Line("if (!matching && length >= 8 && global::LuminPack.Code.LuminPackMarshal.TryReadPreparedStringMap<" + c.Value + ", TLuminProfile>(ref operationState, length, dict))");
            w.Line("    frozenIndex = length;");
            w.Line("else");
            w.Open();
        }
        w.Line("int remaining = length;");
        w.Line("do");
        w.Open();
        w.Line(c.Key + " key = " + (ordered && c.Key == "string" ? FrozenOrderEmitter.Seed("Keys") : "default !") + ";");
        w.Line(c.Value + " itemValue = " + (ordered && c.Value == "string" ? FrozenOrderEmitter.Seed("Values") : "default !") + ";");
        c.ReadMember(c.Key, "key");
        c.ReadMember(c.Value, "itemValue");
        if (ordered)
            FrozenOrderEmitter.Compare(w, c.Key, c.Value, "dict");
        w.Line((ordered ? "if (!matching) " : "") + "dict.Add(key!, itemValue);");
        w.Close();
        w.Line("while (--remaining != 0);");
        if (bounded || prepared || c.FreshPayloadMap)
            w.Close();
        if (ordered)
            FrozenOrderEmitter.Finish(w, "dict", c.Key, c.Value);
        else
            w.Line("value = global::System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(dict);");
        if (scalar)
            w.Line("LuminImmutablePayload.RecordMap(value, dict);");
        if (rented)
        {
            w.Close();
            w.Line("finally");
            w.Open();
            w.Line((ordered ? "if (dict is not null) " : "") + "global::LuminPack.Utility.LuminFrozenConstruction.ReturnDictionary(dict);");
            w.Close();
        }
    }

    /// <summary>Rents the JSON builder when the matching ownership API is available.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void BeforeJson(PairedDictionaryContext c)
    {
        bool ordered = c.UsesRawOrStringEntries && c.Supports("FrozenOrder");
        if (ordered)
            FrozenOrderEmitter.Start(c.W, c.Dictionary, json: true, strict: c.Supports("StrictJsonTextCandidate"));
        c.W.Line(c.Supports("RentFrozenDictionary") ?
            "var staged = " + (ordered ? "matching ? null! : " : "") + "global::LuminPack.Utility.LuminFrozenConstruction.RentDictionary<" + c.Key + ", " + c.Value + ">(0);" :
            "var staged = new global::System.Collections.Generic.Dictionary<" + c.Key + ", " + c.Value + ">();");
        if (c.Supports("RentFrozenDictionary"))
        {
            c.W.Line("try");
            c.W.Open();
        }
    }

    /// <summary>Freezes the staged entries and returns the builder on every exit.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void AfterJson(PairedDictionaryContext c)
    {
        if (c.UsesRawOrStringEntries && c.Supports("FrozenOrder"))
            FrozenOrderEmitter.Finish(c.W, "staged", c.Key, c.Value);
        else
            c.W.Line("value = global::System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(staged);");
        if (!c.Supports("RentFrozenDictionary"))
            return;
        c.W.Close();
        c.W.Line("finally");
        c.W.Open();
        c.W.Line((c.UsesRawOrStringEntries && c.Supports("FrozenOrder") ? "if (staged is not null) " : "") +
            "global::LuminPack.Utility.LuminFrozenConstruction.ReturnDictionary(staged);");
        c.W.Close();
    }
}
