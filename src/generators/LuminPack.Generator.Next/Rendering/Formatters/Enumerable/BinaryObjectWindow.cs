using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Reads and writes positional class slots within proven record bounds.</summary>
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
        => Create(set, container, element, out _);

    /// <summary>Checks whether a concrete vector or list can read complete fixed records without calling user code.</summary>
    /// <param name="set">The shared formatter facts.</param>
    /// <param name="container">The contiguous collection reader.</param>
    /// <param name="element">The concrete slot type before generic substitution.</param>
    /// <param name="rendered">The record when the caller already modeled its fields.</param>
    /// <returns>Whether the loop can use the checked input prefix.</returns>
    internal static bool CanRead(SharedFormatterSet set, FormatterModel container, FormatterModel element,
        PayloadRenderModel? rendered = null)
    {
        if (set.Options is not { Net8: true, Unity: false, PointerCursor: false, SpanCursor: false } ||
            container.Definition is not (FormatterDefinitions.Array or "System.Collections.Generic.List") ||
            !container.Supports("BinaryObjectWindow") ||
            element is not { OrdinaryObject: true, Definition: FormatterDefinitions.PayloadReference,
                Payload: RecordModel { ImplicitConstruction: true, Derived: false, FixedUnionCase: false } record } ||
            !record.Members.All(member => member is ScalarMember))
            return false;

        rendered ??= RenderModelFactory.Create(record, set.Options);
        return rendered is { Trusted: false } && BinaryEmitter.CanReadFixedSlot(rendered) &&
            rendered.Members.All(field => field.Size > 0);
    }

    /// <summary>Reads complete fixed slots and leaves the first unmatched record to its ordinary checked reader.</summary>
    /// <param name="w">The contiguous loop's source writer.</param>
    /// <param name="record">The implicit, callback-free record selected by <see cref="CanRead"/>.</param>
    internal static void ReadPrefix(CodeWriter w, PayloadRenderModel record)
    {
        var fields = record.Members;
        int bytes = fields.Sum(field => field.Size);
        string width = (bytes + 1).ToString(CultureInfo.InvariantCulture);
        // Keep the bounded loop independent of the full reader copy. Only complete slots
        // contribute to the single checked advance before the ordinary suffix reader.
        w.Line("int remaining = reader.Buffer.Length - reader.Position;");
        w.Line("int consumed = 0;");
        w.Line("if (remaining >= " + width + ")");
        w.Open();
        w.Line("reader.EnsureReadable(remaining);");
        w.Line("ref byte source = ref reader.Cursor;");
        w.Line("ref byte start = ref source;");
        // Every current position up to and including this one fits a complete non-null record.
        w.Line("ref byte lastStart = ref " + Memory + ".Add(ref source, remaining - " + width + ");");
        w.Line("do");
        w.Open();
        w.Line("ref var element = ref " + Memory + ".Add(ref firstItem, (nint)(uint)index);");
        w.Line("if (start == " + fields.Length.ToString(CultureInfo.InvariantCulture) + ")");
        w.Open();
        w.Line("var current = element;");
        w.Line("if (current is null)");
        w.Open();
        w.Line("current = " + PayloadEmitter.ParameterlessConstruction(record) + ";");
        w.Line("element = current;");
        w.Close();
        // Replay a malformed Boolean through the original batch or scalar read. It owns both
        // the failure cursor and the fields that become visible before the exception.
        int offset = 1;
        foreach (var field in fields)
        {
            if (field.IsBoolean)
                w.Line("if (" + Memory + ".Add(ref start, " + offset.ToString(CultureInfo.InvariantCulture) + ") > 1) break;");
            offset += field.Size;
        }
        w.Line("ref byte payload = ref " + Memory + ".Add(ref start, 1);");
        int last = fields.Length - 1;
        if (last > 0)
        {
            w.Line("if (" + BinaryEmitter.Proof(w, fields, 0, last, "current", readOnly: false, coreLayout: true) + ")");
            w.Indented(() => w.Line("global::LuminPack.Code.LuminPackMarshal.CopyBlockUnaligned(ref " +
                BinaryEmitter.Bytes(w, fields[0], "current", false) + ", ref payload, " + bytes.ToString(CultureInfo.InvariantCulture) + "u);"));
            w.Line("else");
            w.Open();
        }
        var loads = new List<string>();
        BinaryEmitter.ReadFixedFields(record, w, loads, 0, last, "current", "payload", plain: false);
        JsonEmitter.Lines(w, loads);
        if (last > 0)
            w.Close();
        w.Line("start = ref " + Memory + ".Add(ref start, " + width + ");");
        w.Close();
        w.Line("else if (start == global::LuminPack.Code.LuminPackCode.NullObject)");
        w.Open();
        w.Line("element = default!;");
        w.Line("start = ref " + Memory + ".Add(ref start, 1);");
        w.Close();
        w.Line("else break;");
        w.Line("index++;");
        w.Close();
        w.Line("while (index < length && !" + Memory + ".IsAddressGreaterThan(ref start, ref lastStart));");
        w.Line("consumed = (int)" + Memory + ".ByteOffset(ref source, ref start);");
        w.Close();
    }

    /// <summary>Renders a closed element once for both fixed and variable windows.</summary>
    /// <param name="set">The shared formatter facts.</param>
    /// <param name="container">The sequence that owns the loop.</param>
    /// <param name="element">The element whose concrete fields the writer may access.</param>
    /// <param name="variable">A record with a per-element bound for a concrete list, vector or verified set.</param>
    /// <returns>The fixed or nullable window, if available.</returns>
    internal static BinaryObjectWindow? Create(SharedFormatterSet set, FormatterModel? container, FormatterModel? element,
        out PayloadRenderModel? variable)
    {
        variable = null;
        // A closed array or list can bound a tracked definition and every shorter form.
        // Other containers keep the element writer and their own traversal checks.
        if (container?.Supports("BinaryObjectWindow") == true &&
            container.Definition is FormatterDefinitions.Array or "System.Collections.Generic.List" &&
            set.Options is { Net8: true, Unity: false, PointerCursor: false, SpanCursor: false } &&
            element is { Definition: FormatterDefinitions.PayloadReference,
                Payload: RecordModel { Policy.TrackReferences: true, Versioned: false, Derived: false,
                    FixedUnionCase: false, Recursive: false } tracked } &&
            tracked.Members.All(member => member is ScalarMember { Compressed: false }) &&
            RenderModelFactory.Create(tracked, set.Options) is { } payload &&
            CircleBinaryEmitter.CompactRecord(payload) && payload.Members.All(member => member.IsFixed && member.Size > 0))
            return new BinaryObjectWindow(payload, null);

        if (container?.Supports("BinaryObjectWindow") != true || set.Options is not { Net8: true, PointerCursor: false, SpanCursor: false } ||
            element is not { OrdinaryObject: true, Payload: RecordModel record } ||
            RenderModelFactory.Create(record, set.Options) is not { } rendered)
            return null;
        if (BinaryEmitter.CanReserveFixedObject(rendered))
            return new BinaryObjectWindow(rendered, null);
        if ((container.Definition is FormatterDefinitions.Array or "System.Collections.Generic.List" || container.Supports("HashSetTraversal")) &&
            BinaryEmitter.CanWriteVariableRecord(rendered))
        {
            variable = rendered;
            return null;
        }
        // On immutable chains the per-link nullable bound costs more than the existing field writer.
        if (rendered.DeclaredProfile != null || container.Definition is
            "System.Collections.Immutable.ImmutableQueue" or "System.Collections.Immutable.IImmutableQueue" or
            "System.Collections.Immutable.ImmutableStack" or "System.Collections.Immutable.IImmutableStack" ||
            !BinaryEmitter.CanReserveBoundedNullableObject(rendered))
            return null;
        string root = "global::LuminPack.LuminPackSerializer.LuminRoots_" + ReadableTypeName.Of(GeneratedNames.PayloadKey(element.Type));
        return new BinaryObjectWindow(rendered, root);
    }

    /// <summary>Emits a guarded record writer shared by contiguous and enumerated element loops.</summary>
    /// <param name="w">The current source writer.</param>
    /// <param name="record">The checked class or Union contract.</param>
    /// <param name="type">The concrete declared element.</param>
    internal static void WriteVariableHelper(CodeWriter w, PayloadRenderModel record, string type)
    {
        const string WriterType = "global::LuminPack.Core.LuminPackWriter";
        w.Line(w.MethodImpl("AggressiveInlining"));
        w.Line("static ref byte TryWriteRecord(scoped ref " + WriterType + " writer, ref byte start, int room, " + type + " item)");
        w.Open();
        w.Line("if (item is null)");
        w.Open();
        w.Line("if (room < " + (record.UnionRoot ? "4" : "1") + ") return ref " + Memory + ".NullRef<byte>();");
        string marker = record.UnionRoot ? "0u" : "(byte)255";
        w.Line("return ref " + WriterType + ".WriteReserved(ref start, " + marker + ");");
        w.Close();
        if (record.UnionRoot)
            UnionEmitter.WriteVariableCases(record, w);
        else
        {
            w.Line("var value = item;");
            BinaryEmitter.WriteVariableRecord(record, w, null);
        }
        w.Close();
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
        if (Record.TrackReferences)
        {
            WriteTracked(w, state, items, length);
            return;
        }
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

    /// <summary>Writes a nonempty array or list of direct tracked records in one bounded window.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="state">The binary writer.</param>
    /// <param name="items">The contiguous input span.</param>
    /// <param name="length">The positive element count, consumed only on success.</param>
    private void WriteTracked(CodeWriter w, string state, string items, string length)
    {
        string code = w.A("LuminPackCode");
        string writer = w.A("LuminPackWriter");
        // RecordRoom ends at the earlier of the physical end and the growth threshold.
        // Each item needs at most one marker and five id bytes before its positional record.
        w.Line("ref byte cursor = ref " + state + ".Cursor;");
        w.Line("if ((uint)" + state + ".Position <= (uint)" + state + ".Buffer.Length && " +
            state + ".RecordRoom(ref cursor) >= (long)" + length + " * checked(6 + " + Width + "))");
        w.Open();
        w.Line("global::LuminPack.Option.LuminPackWriterOptionalState? references = null;");
        w.Line("ref var slot = ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(" + items + ");");
        w.Line("do");
        w.Open();
        w.Line("var item = slot;");
        w.Line("if (item is null)");
        w.Open();
        w.Line("cursor = " + code + ".NullObject;");
        w.Line("cursor = ref " + Memory + ".Add(ref cursor, 1);");
        w.Close();
        w.Line("else");
        w.Open();
        // Do not bind a state for all-null input. The same table also owns earlier records outside this span.
        w.Line("int reference = (references ??= " + state + ".OptionState).TrackReference(item);");
        w.Line("if (reference < 0)");
        w.Open();
        w.Line("uint id = (uint)~reference;");
        w.Line("if (global::System.BitConverter.IsLittleEndian && id <= 127)");
        w.Line("    cursor = ref " + writer + ".WriteReserved(ref cursor, (ushort)(" + code + ".ReferenceId | (id << 8)));");
        w.Line("else");
        w.Open();
        w.Line("cursor = " + code + ".ReferenceId;");
        w.Line("cursor = ref " + writer + ".StoreVarInt(ref " + Memory + ".Add(ref cursor, 1), id);");
        w.Close();
        w.Close();
        w.Line("else");
        w.Open();
        var stores = new List<string>();
        BinaryEmitter.WriteFixedDefinition(Record, w, stores, "item");
        JsonEmitter.Lines(w, stores);
        w.Close();
        w.Close();
        // Publish the completed prefix before the next identity lookup, which can allocate.
        w.Line(state + ".Cursor = ref cursor;");
        w.Line("if (--" + length + " == 0) break;");
        w.Line("slot = ref " + Memory + ".Add(ref slot, 1);");
        w.Close();
        w.Line("while (true);");
        w.Line(state + ".CheckBuffer();");
        w.Line("return;");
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

    /// <summary>Writes a single enumeration, refreshing the local bound after any ordinary writer operation.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="window">The positional record proof, when available.</param>
    /// <param name="state">The binary writer.</param>
    /// <param name="source">The original enumeration expression.</param>
    /// <param name="write">The existing checked operation, including the item count.</param>
    internal static void Enumerate(CodeWriter w, BinaryObjectWindow? window, string state, string source, System.Action write)
    {
        if (window != null)
        {
            w.Line("ref byte cursor = ref " + state + ".Cursor;");
            w.Line("int remainingRoom = " + state + ".RecordRoom(ref cursor);");
        }
        w.Line("foreach (var item in " + source + ")");
        w.Open();
        if (window != null)
        {
            w.Line("if (remainingRoom >= " + window.Width + ")");
            w.Open();
            window.WriteItem(w);
            w.Line("remainingRoom -= " + window.Width + ";");
            w.Line("count++;");
            w.Line("continue;");
            w.Close();
            w.Line(state + ".Cursor = ref cursor;");
        }
        write();
        if (window != null)
        {
            w.Line("cursor = ref " + state + ".Cursor;");
            w.Line("remainingRoom = " + state + ".RecordRoom(ref cursor);");
        }
        w.Close();
        if (window != null)
            w.Line(state + ".Cursor = ref cursor;");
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
