using System.Collections.Generic;
using System.Globalization;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Writes positional class slots after proving room for the maximum width of every record.</summary>
internal sealed class BinaryObjectWindow
{
    private const string Memory = "global::System.Runtime.CompilerServices.Unsafe";
    private readonly string? _nullableOwner;

    /// <summary>The callback-free record whose storage contract supplies the bound.</summary>
    internal readonly PayloadRenderModel Record;

    /// <summary>Captures one positional class writer.</summary>
    /// <param name="record">The validated class contract.</param>
    /// <param name="nullableOwner">The bounded nullable writer, or null for entirely fixed fields.</param>
    private BinaryObjectWindow(PayloadRenderModel record, string? nullableOwner)
    {
        Record = record;
        _nullableOwner = nullableOwner;
    }

    /// <summary>Checks eligibility before sharing a loop across closed element types.</summary>
    /// <param name="set">The shared formatter publication facts.</param>
    /// <param name="container">The sequence carrying the optional writer capability.</param>
    /// <param name="element">The element whose fields could appear in the loop.</param>
    /// <returns>A writer when all fields support bounded output without observable callbacks.</returns>
    internal static BinaryObjectWindow? Create(SharedFormatterSet set, FormatterModel? container, FormatterModel? element)
    {
        if (container?.Supports("BinaryObjectWindow") != true || set.Options is not { Net8: true, PointerCursor: false, SpanCursor: false } ||
            element is not { OrdinaryObject: true, Payload: RecordModel record } ||
            RenderModelFactory.Create(record, set.Options) is not { } rendered)
            return null;
        if (BinaryEmitter.CanReserveFixedObject(rendered))
            return new BinaryObjectWindow(rendered, null);
        if (rendered.DeclaredProfile != null || !BinaryEmitter.CanReserveBoundedNullableObject(rendered))
            return null;
        string root = "global::LuminPack.LuminPackSerializer.LuminRoots_" + ReadableTypeName.Of(GeneratedNames.PayloadKey(element.Type));
        return new BinaryObjectWindow(rendered, root);
    }

    /// <summary>Emits a bounded loop and leaves a failed proof to the existing element writer.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="state">The binary writer.</param>
    /// <param name="items">The sequence to traverse once.</param>
    /// <param name="length">The stable number of available records.</param>
    /// <param name="success">The control transfer after publishing all records.</param>
    /// <param name="header">Whether the collection count still needs to be written.</param>
    /// <param name="afterItem">An optional version check after each record.</param>
    /// <param name="segment">Whether to add a completed segment to the sequence count.</param>
    internal void Write(CodeWriter w, string state, string items, string length, string? success,
        bool header = false, string? afterItem = null, bool segment = false)
    {
        if (!header)
            w.Line("ref byte cursor = ref " + state + ".Cursor;");
        string room = header ? ".RecordRoom()" : ".RecordRoom(ref cursor)";
        w.Line("if (" + state + room + " >= " + (header ? "sizeof(int) + " : "") + "(long)" + length + " * " + Width + ")");
        w.Open();
        if (header)
        {
            w.Line(state + ".WriteCollectionHeader(" + length + ");");
            w.Line("ref byte cursor = ref " + state + ".Cursor;");
        }
        w.Line("foreach (var item in " + items + ")");
        w.Open();
        WriteItem(w);
        if (afterItem != null)
            w.Line(afterItem);
        w.Close();
        w.Line(state + ".Cursor = ref cursor;");
        if (segment)
            w.Line("count += " + length + ";");
        else if (header || success != null && _nullableOwner != null)
            w.Line(state + ".CheckBuffer();");
        if (success != null)
            w.Line(success);
        w.Close();
    }

    /// <summary>Gets the worst-case width including the object marker.</summary>
    internal string Width => _nullableOwner == null ? BinaryEmitter.FixedObjectWidth(Record) : _nullableOwner + ".NullableRootBound()";

    /// <summary>Writes one local item to a caller-held cursor within a validated window.</summary>
    /// <param name="w">The source writer.</param>
    internal void WriteItem(CodeWriter w)
    {
        w.Line("if (item is null)");
        w.Open();
        w.Line("cursor = (byte)255;");
        w.Line("cursor = ref " + Memory + ".Add(ref cursor, 1);");
        w.Close();
        w.Line("else");
        w.Open();
        if (_nullableOwner != null)
            w.Line("cursor = ref " + Memory + ".Add(ref cursor, " + _nullableOwner + ".WriteBoundedNullableRoot(ref cursor, item));");
        else
        {
            var stores = new List<string>();
            BinaryEmitter.WriteFixedObject(Record, w, stores, "item", "cursor", Record.Members.Length.ToString(CultureInfo.InvariantCulture));
            JsonEmitter.Lines(w, stores);
        }
        w.Close();
    }

    /// <summary>Uses the concrete set enumerator and checks the available slot count before each write.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="source">The exact typed set.</param>
    internal void WriteSet(CodeWriter w, string source)
    {
        w.Line("int limit = " + source + ".Count;");
        w.Line("if (operationState.RecordRoom() >= sizeof(int) + (long)limit * " + Width + ")");
        w.Open();
        w.Line("int header = operationState.BeginCollection();");
        w.Line("int writtenCount = 0;");
        w.Line("ref byte cursor = ref operationState.Cursor;");
        w.Line("foreach (var item in " + source + ")");
        w.Open();
        w.Line("if (writtenCount == limit)");
        w.Indented(() => w.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowCollectionModifiedDuringSerialization();"));
        WriteItem(w);
        w.Line("writtenCount++;");
        w.Close();
        w.Line("operationState.Cursor = ref cursor;");
        w.Line("operationState.EndCollection(header, writtenCount);");
        w.Line("operationState.CheckBuffer();");
        w.Line("goto operationComplete_RootWrite;");
        w.Close();
    }
}
