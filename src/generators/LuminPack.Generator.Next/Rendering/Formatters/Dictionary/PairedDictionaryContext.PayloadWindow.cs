using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

internal sealed partial class PairedDictionaryContext
{
    /// <summary>Checks the string key, positional value and cursor APIs before sharing a generic writer.</summary>
    /// <param name="set">The shared contracts and target runtime.</param>
    /// <param name="model">The closed dictionary contract.</param>
    /// <returns>The value whose fields can be written directly, or null for ordinary entry dispatch.</returns>
    internal static PayloadRenderModel? StringPayloadWindow(SharedFormatterSet set, FormatterModel? model)
    {
        if (model?.Supports("StringPayloadWindow") != true || set.Options is not
            { Net8: true, DenseDictionaryView: true, PointerCursor: false, SpanCursor: false } ||
            model.Arguments[0].Definition != FormatterRegistry.String ||
            model.Arguments[1] is not { OrdinaryObject: true, Payload: RecordModel record } ||
            model.Definition == "System.Collections.ObjectModel.ReadOnlyDictionary" && !model.Supports("ReadOnlyTypedDictionaryStorage"))
            return null;
        var value = RenderModelFactory.Create(record, set.Options);
        return value != null && BinaryEmitter.CanWriteVariableRecord(value) ? value : null;
    }

    /// <summary>Attempts complete pairs for an exact dictionary before falling through to the declared owner.</summary>
    internal void WriteStringPayloadWindow()
    {
        var model = _contract ?? _set.FindFormatter(Dictionary);
        if (Key != "string" || StringPayloadWindow(_set, model) is not { } record)
            return;

        string concrete = "global::System.Collections.Generic.Dictionary<string, " + Value + ">";
        const string unwrap = "global::LuminPack.Code.LuminPackCollectionAccess.GetReadOnlyDictionaryStorage";
        string source = model!.Definition switch
        {
            "System.Collections.Generic.Dictionary" => "value.GetType() == typeof(" + concrete + ") ? value : null",
            "System.Collections.ObjectModel.ReadOnlyDictionary" => unwrap + "(value)",
            _ => "value.GetType() == typeof(" + concrete + ") ? " + Memory + ".As<" + concrete + ">(value) : " +
                (model.Supports("ReadOnlyTypedDictionaryStorage") ?
                    "value is global::System.Collections.ObjectModel.ReadOnlyDictionary<string, " + Value + "> container ? " +
                    unwrap + "(container) : null" : "null"),
        };
        W.Line("if (" + BinaryEmitter.Utf16RecordProfiles(W, "TLuminProfile") + " && (" + source + ") is { } map &&");
        W.Line("    TryWritePayloadEntries(ref operationState, map))");
        W.Indented(() => W.Line("goto operationComplete_RootWrite;"));
        W.Blank();

        const string marshal = "global::LuminPack.Code.LuminPackMarshal";
        const string writer = "global::LuminPack.Core.LuminPackWriter";
        W.Line(W.MethodImpl("NoInlining", OptimizeBinaryTraversal));
        W.Line("static bool TryWritePayloadEntries(scoped ref " + writer + " operationState, " + concrete + " items)");
        W.Open();
        W.Line("if (!" + marshal + ".TryGetDenseDictionaryView(items, out var view))");
        W.Indented(() => W.Line("return false;"));
        W.Line("int count = items.Count, used = view._count, free = view._freeCount;");
        W.Line("var entries = view._entries;");
        W.Line("if (count <= 0 || free < 0 || used < count || used - count != free || entries is null || used > entries.Length)");
        W.Indented(() => W.Line("return false;"));
        W.Line("int version = view._version;");
        W.Line("operationState.EnsureAdditionalCapacity(sizeof(int));");
        W.Line("operationState.WriteCollectionHeader(count);");
        W.Line("ref var entry = ref " + marshal + ".GetNotNullArrayReference(entries);");
        W.Line("int holes = free;");
        W.Line("for (int remaining = used; remaining != 0; entry = ref " + Memory + ".Add(ref entry, 1), remaining--)");
        W.Open();
        // String keys cannot be null. Count cleared slots without relying on a particular free-list encoding.
        W.Line("var key = entry.Key;");
        W.Line("if (key is null)");
        W.Open();
        W.Line("int start = remaining;");
        W.Line("while (remaining > 1 && " + Memory + ".Add(ref entry, 1).Key is null)");
        W.Open();
        W.Line("entry = ref " + Memory + ".Add(ref entry, 1);");
        W.Line("remaining--;");
        W.Close();
        W.Line("holes -= start - remaining + 1;");
        W.Line("continue;");
        W.Close();

        W.Line("var itemValue = entry.Value;");
        W.Line("int room = operationState.RecordRoom();");
        W.Line("if (room >= 4L + 2L * key.Length)");
        W.Open();
        W.Line("ref byte cursor = ref operationState.Cursor;");
        W.Line("int width = " + writer + ".WriteReservedUtf16Record(ref cursor, key);");
        W.Line("ref byte afterKey = ref " + Memory + ".Add(ref cursor, (nint)(uint)width);");
        W.Line("ref byte next = ref TryWriteRecord(ref operationState, ref afterKey, room - width, itemValue);");
        W.Line("if (!" + Memory + ".IsNullRef(ref next))");
        W.Open();
        W.Line("operationState.Cursor = ref next;");
        W.Line("continue;");
        W.Close();
        // Only the value failed its bound. Resume at the first incomplete part of this pair.
        W.Line("operationState.Cursor = ref afterKey;");
        W.Line("key = null;");
        W.Close();
        W.Line("WriteAtBoundary(ref operationState, key, itemValue);");
        W.Close();
        W.Line("if (holes != 0 || view._version != version || view._count != used || view._freeCount != free ||");
        W.Line("    !global::System.Object.ReferenceEquals(view._entries, entries))");
        W.Indented(() => W.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();"));
        W.Line("operationState.CheckBuffer();");
        W.Line("return true;");
        W.Close();
        W.Blank();

        BinaryObjectWindow.WriteVariableHelper(W, record, Value);
        W.Blank();
        W.Line(W.MethodImpl("NoInlining"));
        W.Line("static void WriteAtBoundary(scoped ref " + writer + " operationState, string? key, " + Value + " itemValue)");
        W.Open();
        W.Line("if (key is not null)");
        W.Open();
        WriteMember(Key, "key");
        W.Close();
        // A null record uses the unchecked single-byte marker store instead of reserving a body.
        W.Line("if (itemValue is null)");
        W.Indented(() => W.Line("operationState.EnsureAdditionalCapacity(1);"));
        WriteMember(Value, "itemValue");
        W.Close();
        W.Blank();
    }
}
