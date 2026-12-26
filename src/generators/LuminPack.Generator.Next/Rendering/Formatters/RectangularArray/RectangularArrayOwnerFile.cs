using System;
using System.Globalization;
using System.Linq;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;
using LuminPack.SourceGenerator.Next.Model;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders row-major rectangular arrays with their modeled binary storage and JSON shape.</summary>
internal static class RectangularArrayOwnerFile
{
    private const string Unsafe = "global::System.Runtime.CompilerServices.Unsafe";
    private const string Marshal = "global::System.Runtime.InteropServices.MemoryMarshal";
    private const string PackMarshal = "global::LuminPack.Code.LuminPackMarshal";
    private const string Error = "global::LuminPack.Code.LuminPackExceptionHelper";
    private const string Profile = "TLuminProfile";

    /// <summary>Whether a closed array publishes the nullable block reader for a standalone span.</summary>
    /// <param name="model">The closed array contract.</param>
    /// <param name="options">The consuming compilation's platform facts.</param>
    /// <returns>Whether the runtime and element have the fixed-storage transfer required for reuse.</returns>
    internal static bool CanReuseNullable(FormatterModel? model, GeneratorOptions options) =>
        options.Interceptors && options.Net8 && !options.Unity && model is { Definition: FormatterDefinitions.Array, Rank: > 1 } &&
        model.Arguments[0] is { NullableEncoding: > 0, NullableStorage.NullablePayload: not null };

    /// <summary>Renders the four independently selectable operations of a closed rectangular array.</summary>
    /// <param name="set">The shared publication context.</param>
    /// <param name="fact">The closed type, rank, element and optional reuse facts.</param>
    /// <param name="operations">The selected operations.</param>
    /// <returns>The generated owner source.</returns>
    internal static string Render(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations)
        => Render(set, fact.DeclaredType, fact.Scalar!, fact.ArrayRank, fact.ReuseArraySlots, operations);

    /// <summary>Renders a rectangular array using its general element and contiguous storage contracts.</summary>
    /// <param name="set">The shared formatter owners and publication options.</param>
    /// <param name="model">The normalized model for this contract.</param>
    /// <param name="operations">The serialization operations selected for emission.</param>
    /// <returns>The generated C# source.</returns>
    internal static string Render(SharedFormatterSet set, FormatterModel model, GeneratedOperations operations) =>
        Render(set, model.Type, model.Arguments[0].Type, model.Rank, model.ReuseArraySlots, operations, model.Arguments[0]);

    /// <summary>Renders the shared shape envelope with the analyzed element operations.</summary>
    /// <param name="set">The shared formatter owners and publication options.</param>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <param name="item">The current item.</param>
    /// <param name="rank">The rank supplied to <c>Render</c>.</param>
    /// <param name="reuseArraySlots">Whether to enable reuse array slots for this operation.</param>
    /// <param name="operations">The serialization operations selected for emission.</param>
    /// <param name="element">The collection element or its formatter contract.</param>
    /// <returns>The generated C# source.</returns>
    private static string Render(SharedFormatterSet set, string type, string item, int rank, bool reuseArraySlots,
        GeneratedOperations operations, FormatterModel? element = null)
    {
        FormatterModel? arrayContract = set.FindFormatter(type);
        FormatterModel? elementContract = element ?? arrayContract?.Arguments[0];
        bool text = item == "string";
        bool nullableElement = elementContract?.Definition == GenericIdentity.Nullable || GenericIdentity.NullableScalar(item) != null;
        bool raw = !nullableElement && (element?.RawCollection ?? !text);
        // The rectangular nullable plan owns the wrapper layout. Without it the element formatter owns its marker and payload.
        FormatterStorageModel? layout = nullableElement ? null : element?.Layout;
        string suffix = ReadableTypeName.Of(GeneratedNames.PayloadKey(type));
        string owner = "global::LuminPack." + GeneratedNames.Owner(set.Extension!, item);
        string? nullablePayload = arrayContract?.Supports("WriteFramedNullableSpan") == true
            ? (elementContract ?? set.FindFormatter(item))?.NativeNullablePayload : null;
        NullableCollectionEmitter? nullableBlock = NullableCollectionEmitter.For(elementContract);
        bool reuseNullableRoot = CanReuseNullable(arrayContract, set.Options);
        string[] axes = Enumerable.Range(0, rank).Select(index => index.ToString(CultureInfo.InvariantCulture)).ToArray();
        string[] dimensions = axes.Select(axis => "dimension" + axis).ToArray();
        string array = "new " + ContiguousOwnerFile.WithRank(item, "[" + string.Join(", ", dimensions) + "]");
        string width = Unsafe + ".SizeOf<" + item + ">()";

        return SpecialOwnerFile.Render(set, operations, suffix, type, referenceType: true,
            (w, _) => BinaryWrite(w), (w, _) => BinaryRead(w), (w, _) => JsonWrite(w),
            (w, context) => JsonRead(w, context.JsonReader),
            w =>
            {
                if (nullableBlock != null)
                {
                    nullableBlock.Support(w);
                    if ((operations & GeneratedOperations.BinaryRead) != 0)
                    {
                        if (reuseNullableRoot)
                        {
                            w.Line(w.MethodImpl("NoInlining"));
                            w.Line("internal static void ReadReusableRectangle<" + Profile + ">(scoped ref LuminPackReader reader, scoped ref " + type + " value)");
                            w.Line("    where " + Profile + " : struct, global::LuminPack.Option.ILuminPackOptions");
                            w.Open();
                            BinaryRead(w, reuseNullable: true);
                            w.Close();
                            w.Blank();
                            NullableReuseSupport(w);
                        }
                        NullableReadSupport(w);
                    }
                }
                else if (layout != null)
                    FormatterStorageEmitter.Support(w, layout);
            },
            outlineJson: true, outlineBinaryWrite: !raw && layout == null,
            outlineBinaryRead: !raw && layout == null);

        void BinaryWrite(CodeWriter w)
        {
            w.Line("if (value is null)");
            w.Open();
            w.Line("writer.EnsureAdditionalCapacity(1);");
            w.Line("writer.WriteNullObjectHeader();");
            w.Line("return;");
            w.Close();
            foreach (string axis in axes)
                w.Line("if (value.GetLowerBound(" + axis + ") != 0) " + Error +
                    ".ThrowNotSupportedException(\"Binary multidimensional arrays require zero lower bounds.\");");
            w.Line("writer.EnsureAdditionalCapacity(" + (5 + rank * 4).ToString(CultureInfo.InvariantCulture) + ");");
            w.Line("writer.WriteObjectHeader(0);");
            foreach (string axis in axes)
                w.Line("writer.Write(value.GetLength(" + axis + "));");
            w.Line("writer.WriteCollectionHeader(value.Length);");
            if (nullableBlock != null)
            {
                First(w, item);
                nullableBlock.WritePayload(w, "writer", Marshal + ".CreateReadOnlySpan(ref first, value.Length)");
                w.Line("writer.CheckBuffer();");
                return;
            }
            if (text)
            {
                First(w, item);
                w.Line("writer.WriteStrings<" + Profile + ">(" + Marshal + ".CreateReadOnlySpan(ref first, value.Length));");
            }
            else if (layout != null)
            {
                w.Line("writer.EnsureAdditionalCapacity(" + FormatterStorageEmitter.Width(layout, "value.Length") + ");");
                First(w, item);
                FormatterStorageEmitter.Payload(w, layout, "first", "value.Length", true);
            }
            else if (raw)
            {
                w.Line("int payloadBytes = checked(value.Length * " + width + ");");
                w.Line("writer.EnsureAdditionalCapacity(payloadBytes);");
                w.Line("writer.Write(ref " + PackMarshal + ".DangerousGetArrayDataReference<" + item + ">(value), payloadBytes);");
            }
            else
            {
                w.Line("int length = value.Length;");
                w.Line("if (length != 0)");
                w.Open();
                First(w, item);
                if (nullablePayload != null)
                {
                    // Rectangular nullable elements carry individual markers. The reserved run keeps those bytes as-is.
                    w.Line("if (!writer.TryWriteFramedNullableSpan<" + nullablePayload + ">(" + Marshal + ".CreateReadOnlySpan(ref first, length)))");
                    w.Open();
                }
                w.Line("int index = 0;");
                w.Line("do");
                w.Open();
                w.Line("writer.CheckBuffer();");
                w.Line(owner + ".Write<" + Profile + ">(ref writer, in " + Unsafe + ".Add(ref first, (nint)(uint)index));");
                w.Close();
                w.Line("while (++index < length);");
                if (nullablePayload != null)
                    w.Close();
                w.Close();
            }
            w.Line("writer.CheckBuffer();");
        }

        void BinaryRead(CodeWriter w, bool reuseNullable = false)
        {
            const string header = "1 + 3 * sizeof(int)";
            bool boundedReuse = rank == 2 && raw && layout == null && reuseArraySlots && set.Options.Net8 && !set.Options.Unity;
            if (boundedReuse)
            {
                // A matching destination proves the product and the exact payload width. An unavailable
                // complete window or a different shape keeps the original checked read and failure cursor.
                const string binaryReader = "global::LuminPack.Core.LuminPackReader";
                w.Line("#if NET8_0_OR_GREATER");
                w.Line("int copyBytes;");
                w.Line("ref byte payload = ref " + Unsafe + ".NullRef<byte>();");
                w.Line("var target = value;");
                w.Line("if (target is not null)");
                w.Open();
                w.Line("long recordBytes = " + header + " + (long)target.Length * " + width + ";");
                w.Line("ref byte record = ref reader.Cursor;");
                w.Line("if (reader.CanReadRectangularRecord(recordBytes) &&");
                w.Line("    record != global::LuminPack.Code.LuminPackCode.NullObject &&");
                w.Line("    " + binaryReader + ".Read<int>(ref " + Unsafe + ".Add(ref record, 1)) == target.GetLength(0) &&");
                w.Line("    " + binaryReader + ".Read<int>(ref " + Unsafe + ".Add(ref record, 1 + sizeof(int))) == target.GetLength(1) &&");
                w.Line("    " + binaryReader + ".Read<int>(ref " + Unsafe + ".Add(ref record, 1 + 2 * sizeof(int))) == target.Length &&");
                w.Line("    (target.GetLowerBound(0) | target.GetLowerBound(1)) == 0)");
                w.Open();
                w.Line("reader.Cursor = ref " + Unsafe + ".Add(ref record, (nint)(uint)recordBytes);");
                w.Line("payload = ref " + Unsafe + ".Add(ref record, " + header + ");");
                w.Line("copyBytes = (int)(recordBytes - (" + header + "));");
                w.Line("goto CopyRawPayload;");
                w.Close();
                w.Close();
                w.Line("#endif");
            }
            w.Line("if (!reader.TryReadObjectHead())");
            w.Open();
            w.Line("value = null;");
            w.Line("return;");
            w.Close();
            w.Line("ref byte dimensions = ref reader.Cursor;");
            w.Line("reader.Advance(" + (rank * 4).ToString(CultureInfo.InvariantCulture) + ");");
            for (int axis = 0; axis < rank; axis++)
            {
                string offset = (axis * 4).ToString(CultureInfo.InvariantCulture);
                w.Line("int " + dimensions[axis] + " = global::LuminPack.Core.LuminPackReader.Read<int>(ref " +
                    Unsafe + ".Add(ref dimensions, " + offset + "));");
            }
            w.Line("if (!reader.TryReadCollectionHead(out var length" + (layout != null || nullableBlock != null ? ", 0" : "") + ")) " +
                Error + ".ThrowInvalidCollection();");
            if (rank == 2)
            {
                // Two nonnegative Int32 dimensions fit in an Int64 product, even when either dimension is zero.
                foreach (string dimension in dimensions)
                    w.Line("if (" + dimension + " < 0) " + Error + ".ThrowNegativeMultiDimensionalArrayDimension();");
                w.Line("long expectedLength = (long)" + dimensions[0] + " * " + dimensions[1] + ";");
                w.Line("if (expectedLength != length)");
                w.Open();
                w.Line("if (expectedLength > int.MaxValue) " + Error + ".ThrowMultiDimensionalArrayDimensionsTooLarge();");
                w.Line(Error + ".ThrowMultiDimensionalArrayLengthMismatch();");
                w.Close();
            }
            else
            {
                w.Line("long expectedLength = " + string.Join(" || ", dimensions.Select(dimension => dimension + " == 0")) + " ? 0 : 1;");
                foreach (string dimension in dimensions)
                    AccumulateDimension(w, dimension);
                w.Line("if (expectedLength != length) " + Error + ".ThrowMultiDimensionalArrayLengthMismatch();");
            }
            if (nullableBlock != null)
            {
                if (reuseNullable)
                {
                    w.Line("var previous = value;");
                    w.Line("if (previous is not null && " + string.Join(" && ", axes.Select(axis =>
                        "previous.GetLength(" + axis + ") == dimension" + axis + " && previous.GetLowerBound(" + axis + ") == 0")) + " &&");
                    w.Line("    LuminRoots_" + suffix + ".TryReadIntoNullablePayload(ref reader, previous, length))");
                    w.Line("    return;");
                }
                w.Line("value = LuminRoots_" + suffix + ".ReadNullablePayload(ref reader, length, " +
                    string.Join(", ", dimensions) + ");");
                return;
            }
            if (layout != null)
                FormatterStorageEmitter.Validate(w, layout, "length");
            if (raw)
            {
                w.Line("int payloadBytes = checked(length * " + width + ");");
                w.Line("reader.EnsureCollectionPayload(reader.Position, payloadBytes);");
                if (reuseArraySlots)
                {
                    w.Line("if (value is null || " + string.Join(" || ", axes.Select(axis =>
                        "value.GetLength(" + axis + ") != dimension" + axis + " || value.GetLowerBound(" + axis + ") != 0")) + ")");
                    w.Line("    value = " + array + ";");
                }
                else
                    w.Line("value = " + array + ";");
                if (boundedReuse)
                {
                    w.Line("#if NET8_0_OR_GREATER");
                    w.Line("target = value;");
                    w.Line("payload = ref reader.Cursor;");
                    w.Line("reader.Advance(payloadBytes);");
                    w.Line("copyBytes = payloadBytes;");
                    w.Line("CopyRawPayload:");
                    w.Line(PackMarshal + ".CopyBlockUnaligned(ref " + PackMarshal + ".DangerousGetArrayDataReference<" + item +
                        ">(target), ref payload, (uint)copyBytes);");
                    w.Line("#else");
                }
                w.Line("reader.Read(ref " + PackMarshal + ".DangerousGetArrayDataReference<" + item + ">(value), payloadBytes);");
                if (boundedReuse)
                    w.Line("#endif");
                return;
            }

            if (text && rank == 2 && reuseArraySlots)
            {
                w.Line("if (reader.TryGetStringMatrixSlots<" + Profile + ">(value, dimension0, dimension1, out var slots))");
                w.Open();
                w.Line("reader.ReadStrings<" + Profile + ">(slots);");
                w.Line("return;");
                w.Close();
            }
            if (rank == 2 && reuseArraySlots && element is { OrdinaryObject: true })
            {
                // On a fresh, zeroed array the same positional reader sees an empty slot.
                // Publish a replacement only after the shared loop has consumed every element.
                bool shared = layout == null && FormatterElementEmitter.CanSkipEmptySlotPeek(element) &&
                    FormatterElementEmitter.FixedSlot(set, element).Reader == null;
                w.Line("var reusable = value is not null && value.GetType() == typeof(" + type + ") &&");
                w.Line("    value.GetLength(0) == dimension0 && value.GetLength(1) == dimension1 &&");
                w.Line("    (value.GetLowerBound(0) | value.GetLowerBound(1)) == 0 ? value : null;");
                if (shared)
                    w.Line("var target = reusable ?? " + array + ";");
                w.Line(shared ? "if (length != 0)" : "if (reusable is not null)");
                w.Open();
                if (!shared)
                    w.Line("if (length == 0) return;");
                w.Line("ref var firstSlot = ref " + Unsafe + ".As<byte, " + item + ">(ref " + PackMarshal +
                    ".DangerousGetArrayDataReference<" + item + ">(" + (shared ? "target" : "reusable") + "));");
                w.Line("int slotIndex = 0;");
                w.Line("do");
                w.Open();
                w.Line("ref var slot = ref " + Unsafe + ".Add(ref firstSlot, (nint)(uint)slotIndex);");
                FormatterElementEmitter.Read(w, set, element, "slot");
                w.Close();
                w.Line("while (++slotIndex < length);");
                if (!shared)
                    w.Line("return;");
                w.Close();
                if (shared)
                {
                    w.Line("if (reusable is null) value = target;");
                    return;
                }
                w.Blank();
            }
            w.Line("var replacement = " + array + ";");
            First(w, item, "replacement");
            if (layout != null)
                FormatterStorageEmitter.Payload(w, layout, "first", "length", false);
            else
            {
                w.Line("if (length != 0)");
                w.Open();
                if (arrayContract?.Supports("ReadFramedNullableInt32s") == true)
                    w.Line("reader.ReadFramedNullableInt32s(" + Marshal + ".CreateSpan(ref first, length));");
                else
                {
                    w.Line("int index = 0;");
                    w.Line("do");
                    w.Open();
                    w.Line(owner + ".Read<" + Profile + ">(ref reader, ref " + Unsafe + ".Add(ref first, (nint)(uint)index));");
                    w.Close();
                    w.Line("while (++index < length);");
                }
                w.Close();
            }
            w.Line("value = replacement;");
        }

        void NullableReadSupport(CodeWriter w)
        {
            // Checked reader copies invoke this closed helper after their own shape and count validation.
            w.Line(w.MethodImpl("AggressiveInlining"));
            w.Line("internal static " + type + " ReadNullablePayload(scoped ref LuminPackReader reader, int length, " +
                string.Join(", ", dimensions.Select(dimension => "int " + dimension)) + ")");
            w.Open();
            nullableBlock!.Validate(w, "reader", "length");
            w.Line("var replacement = " + array + ";");
            w.Line("if (length != 0)");
            w.Open();
            First(w, item, "replacement");
            nullableBlock.ReadPayload(w, "reader", Marshal + ".CreateSpan(ref first, length)");
            w.Close();
            w.Line("return replacement;");
            w.Close();
            w.Blank();
        }

        void NullableReuseSupport(CodeWriter w)
        {
            w.Line(w.MethodImpl("AggressiveInlining"));
            w.Line("internal static bool TryReadIntoNullablePayload(scoped ref LuminPackReader reader, " + type + " target, int length)");
            w.Open();
            w.Line("if (length == 0) return true;");
            w.Line("long localBytes = (long)length * " + width + ";");
            w.Line("if (localBytes > int.MaxValue) return false;");
            First(w, item, "target");
            w.Line("global::System.ReadOnlySpan<byte> targetBytes = " + Marshal + ".CreateReadOnlySpan(ref " +
                Unsafe + ".As<" + item + ", byte>(ref first), (int)localBytes);");
            // Protect the entire supplied span, including bytes after the consumed prefix.
            w.Line("if (global::System.MemoryExtensions.Overlaps(targetBytes, (global::System.ReadOnlySpan<byte>)reader.Buffer)) return false;");
            nullableBlock!.Validate(w, "reader", "length");
            w.Line("var slots = " + Marshal + ".CreateSpan(ref first, length);");
            bool tagged = elementContract!.NullableEncoding == 1;
            if (tagged && arrayContract?.Supports("ReadReusableTagged") == true)
                nullableBlock.ReadReusableTaggedPayload(w, "reader", "slots");
            else
            {
                if (tagged)
                    // Older runtimes expose only the transfer, so clear padding in case a conversion is needed.
                    w.Line("slots.Clear();");
                nullableBlock.ReadPayload(w, "reader", "slots");
            }
            w.Line("return true;");
            w.Close();
            w.Blank();
        }

        void JsonWrite(CodeWriter w)
        {
            w.Line("if (value is null)");
            w.Open();
            w.Line("writer.WriteNull<" + Profile + ">();");
            w.Line("return;");
            w.Close();
            w.Line("bool nested = " + string.Join(" && ", axes.Select(axis => "value.GetLowerBound(" + axis + ") == 0")) + ";");
            // An empty axis hides subsequent lengths. Even an empty last axis can need more
            // delimiters than fit in a UTF-16 document (for example 50000 x 50000 x 0).
            w.Line("if (nested && value.Length == 0)");
            w.Open();
            w.Line("long units = 2;");
            w.Line("for (int axis = " + axes[rank - 2] + "; axis >= 0; --axis)");
            w.Open();
            w.Line("int size = value.GetLength(axis);");
            w.Line("units = (units + 1) * size + 1;");
            w.Line("if (size == 0 || units > int.MaxValue / sizeof(char))");
            w.Open();
            w.Line("nested = false;");
            w.Line("break;");
            w.Close();
            w.Close();
            w.Close();
            w.Line("if (nested)");
            w.Open();
            FirstJson(w);
            w.Line("int offset = 0;");
            w.Line("int columns = value.GetLength(" + axes[rank - 1] + ");");
            WriteAxis(w, 0);
            w.Line("return;");
            w.Close();
            w.Open();
            w.Line("writer.WriteObjectStart<" + Profile + ">();");
            WriteShape(w, "Lengths", "GetLength");
            WriteShape(w, "LowerBounds", "GetLowerBound");
            w.Line("writer.WritePropertyName<" + Profile + ">(\"Values\");");
            w.Line("writer.WriteArrayStart<" + Profile + ">();");
            FirstJson(w);
            if (!JsonNumberRunWriter.TryEmit(w, set, type, item, Marshal + ".CreateReadOnlySpan(ref first, value.Length)", readBeforeSeparator: true))
            {
                w.Line("int length = value.Length;");
                w.Line("if (length != 0)");
                w.Open();
                w.Line("int index = 0;");
                w.Line("do");
                w.Open();
                w.Line("ref var item = ref " + Unsafe + ".Add(ref first, (nint)(uint)index);");
                w.Line(owner + ".Write<" + Profile + ">(ref writer, in item);");
                w.Close();
                w.Line("while (++index < length);");
                w.Close();
            }
            w.Line("writer.WriteArrayEnd<" + Profile + ">();");
            w.Line("writer.WriteObjectEnd<" + Profile + ">();");
            w.Close();
        }

        void WriteAxis(CodeWriter w, int axis)
        {
            w.Line("writer.WriteArrayStart<" + Profile + ">();");
            if (axis + 1 != rank)
            {
                string index = "row" + axes[axis];
                w.Line("for (int " + index + " = 0; " + index + " < value.GetLength(" + axes[axis] + "); ++" + index + ")");
                w.Open();
                WriteAxis(w, axis + 1);
                w.Close();
            }
            else if (JsonNumberRunWriter.TryEmit(w, set, type, item,
                Marshal + ".CreateReadOnlySpan(ref first, value.Length).Slice(offset, columns)", readBeforeSeparator: true))
                w.Line("offset += columns;");
            else
            {
                w.Line("for (int column = 0; column < columns; ++column)");
                w.Open();
                w.Line("ref var item = ref " + Unsafe + ".Add(ref first, (nint)(uint)offset++);");
                w.Line(owner + ".Write<" + Profile + ">(ref writer, in item);");
                w.Close();
            }
            w.Line("writer.WriteArrayEnd<" + Profile + ">();");
        }

        void WriteShape(CodeWriter w, string property, string accessor)
        {
            w.Line("writer.WritePropertyName<" + Profile + ">(\"" + property + "\");");
            w.Line("writer.WriteArrayStart<" + Profile + ">();");
            foreach (string axis in axes)
                w.Line("writer.Write<" + Profile + ">(value." + accessor + "(" + axis + "));");
            w.Line("writer.WriteArrayEnd<" + Profile + ">();");
        }

        void JsonRead(CodeWriter w, string reader)
        {
            w.Line("if (reader.IsNull())");
            w.Open();
            w.Line("value = null;");
            w.Line("return;");
            w.Close();
            string rankText = rank.ToString(CultureInfo.InvariantCulture);
            w.Line("global::System.Span<int> lengths = stackalloc int[" + rankText + "];");
            w.Line("global::System.Span<int> lowerBounds = stackalloc int[" + rankText + "];");
            string tokens = reader + ".JsonTokenType.";
            bool integerRun = JsonIntegerRunReader.Supports(set, type, item);
            w.Line("var items = global::System.Array.Empty<" + item + ">();");
            w.Line("int itemCount = 0;");
            string pool = "global::System.Buffers.ArrayPool<" + item + ">.Shared";
            string release = pool + ".Return(items, global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + item + ">());";
            w.Line("try");
            w.Open();
            w.Line("if (reader.CurrentTokenType == " + reader + ".JsonTokenType.ArrayStart)");
            w.Open();
            w.Line("lengths.Fill(-1);");
            w.Line("lowerBounds.Clear();");
            ReadAxis(0);
            w.Close();
            w.Line("else");
            w.Open();
            JsonNamedFields.Read(w, reader, new[] { "Lengths", "LowerBounds", "Values" }, property =>
            {
                w.Line("if (reader.CurrentTokenType != " + tokens + "ArrayStart) " + Error + ".ThrowFormatException(\"Expected an array.\");");
                if (property == 2)
                {
                    w.Line("itemCount = 0;");
                    ReadItems(flat: true);
                    return;
                }
                w.Line("var shape = " + (property == 0 ? "lengths" : "lowerBounds") + ";");
                w.Line("ref int firstDimension = ref " + Marshal + ".GetReference(shape);");
                w.Line("int index = 0;");
                w.Line("do");
                w.Open();
                w.Line("if (!reader.Read<" + Profile + ">() || reader.CurrentTokenType != " + tokens + "Number)");
                w.Indented(() => w.Line(Error + ".ThrowFormatException(\"Expected an integer dimension.\");"));
                w.Line(Unsafe + ".Add(ref firstDimension, (nint)(uint)index) = reader.Read<int, " + Profile + ">();");
                w.Close();
                w.Line("while (++index < shape.Length);");
                w.Line("reader.ConsumeArrayEnd<" + Profile + ">();");
            });
            w.Close();
            w.Line("long expectedLength = " + string.Join(" || ", axes.Select(axis => "lengths[" + axis + "] == 0")) + " ? 0 : 1;");
            w.Line("ref int firstLength = ref " + Marshal + ".GetReference(lengths);");
            w.Line("int lengthIndex = 0;");
            w.Line("do");
            w.Open();
            w.Line("int dimension = " + Unsafe + ".Add(ref firstLength, (nint)(uint)lengthIndex);");
            AccumulateDimension(w, "dimension");
            w.Close();
            w.Line("while (++lengthIndex < lengths.Length);");
            w.Line("if (expectedLength != itemCount) " + Error + ".ThrowMultiDimensionalArrayLengthMismatch();");
            w.Line("if (" + string.Join(" && ", axes.Select(axis => "lowerBounds[" + axis + "] == 0")) + ")");
            w.Open();
            for (int axis = 0; axis < rank; axis++)
                w.Line("int " + dimensions[axis] + " = lengths[" + axes[axis] + "];");
            w.Line("value = " + array + ";");
            w.Close();
            w.Line("else");
            w.Open();
            w.Line("#if NET9_0_OR_GREATER");
            w.Line("value = (" + type + ")global::System.Array.CreateInstanceFromArrayType(typeof(" + type + "), lengths.ToArray(), lowerBounds.ToArray());");
            w.Line("#else");
            w.Line("value = (" + type + ")global::System.Array.CreateInstance(typeof(" + item + "), lengths.ToArray(), lowerBounds.ToArray());");
            w.Line("#endif");
            w.Close();
            FirstJson(w);
            w.Line(PackMarshal + ".CreateReadOnlySpan(ref " + PackMarshal + ".GetNotNullArrayReference(items), itemCount).CopyTo(" +
                PackMarshal + ".CreateSpan(ref first, itemCount));");
            w.Close();
            w.Line("finally");
            w.Open();
            w.Line("if (items.Length != 0) " + release);
            w.Close();

            void ReadAxis(int axis)
            {
                string count = "count" + axes[axis];
                string length = "lengths[" + axes[axis] + "]";
                if (axis + 1 == rank)
                {
                    w.Line("int rowStart = itemCount;");
                    ReadItems(flat: false);
                    w.Line("int " + count + " = itemCount - rowStart;");
                }
                else
                {
                    w.Line("int " + count + " = 0;");
                    BeginItems();
                    w.Line("if (reader.CurrentTokenType != " + tokens + "ArrayStart) " + Error +
                        ".ThrowFormatException(\"Expected a nested JSON array.\");");
                    ReadAxis(axis + 1);
                    w.Line("++" + count + ";");
                    w.Close();
                }
                w.Line("if (" + length + " != -1 && " + length + " != " + count + ") " + Error + ".ThrowMultiDimensionalArrayLengthMismatch();");
                w.Line(length + " = " + count + ";");
                if (axis + 1 != rank)
                    w.Line("if (" + count + " == 0) lengths.Slice(" + axes[axis + 1] + ").Fill(0);");
            }

            void BeginItems()
            {
                w.Line("while (true)");
                w.Open();
                w.Line("if (!reader.Read<" + Profile + ">()) " + Error + ".ThrowFormatException(\"Unterminated JSON array.\");");
                w.Line("if (reader.CurrentTokenType == " + tokens + "ArrayEnd) break;");
            }

            // Both the flat Values field and each nested row can use the checked integer run.
            // Adopt the first lease, then append subsequent rows before returning their leases.
            void ReadItems(bool flat)
            {
                if (integerRun)
                {
                    w.Line("if (reader.TryRentIntegerArray<" + Profile + ", " + item + ">(out var staged, out int stagedCount))");
                    w.Open();
                    if (!flat)
                    {
                        w.Line("if (itemCount != 0)");
                        w.Open();
                        w.Line("try");
                        w.Open();
                        Grow("stagedCount");
                        w.Line("global::System.Array.Copy(staged, 0, items, itemCount, stagedCount);");
                        w.Line("itemCount += stagedCount;");
                        w.Close();
                        w.Line("finally");
                        w.Open();
                        w.Line(pool + ".Return(staged);");
                        w.Close();
                        w.Close();
                        w.Line("else");
                        w.Open();
                    }
                    w.Line("if (items.Length != 0) " + release);
                    w.Line("items = staged;");
                    w.Line("itemCount = stagedCount;");
                    if (!flat)
                        w.Close();
                    w.Close();
                    w.Line("else");
                    w.Open();
                }
                if (flat)
                {
                    w.Line("int counted = reader.CountArrayElements<" + Profile + ">();");
                    Grow("counted");
                }
                BeginItems();
                JsonIntegerRunReader.RejectNestedNumber(w, item);
                w.Line(item + " item = default!;");
                w.Line(owner + ".Read<" + Profile + ">(ref reader, ref item);");
                if (flat)
                    w.Line("if (itemCount == counted) " + Error + ".ThrowMultiDimensionalArrayLengthMismatch();");
                else
                    Grow("1");
                w.Line("items[itemCount++] = item;");
                w.Close();
                if (integerRun)
                    w.Close();
            }

            void Grow(string additional)
            {
                w.Line("if (" + additional + " > items.Length - itemCount)");
                w.Open();
                w.Line("var larger = " + pool + ".Rent(checked(itemCount + " + additional + "));");
                w.Line("global::System.Array.Copy(items, larger, itemCount);");
                w.Line("if (items.Length != 0) " + release);
                w.Line("items = larger;");
                w.Close();
            }
        }

        void FirstJson(CodeWriter w)
        {
            w.Line("#if NET8_0_OR_GREATER");
            w.Line("ref var first = ref " + Unsafe + ".As<byte, " + item + ">(ref " + Marshal + ".GetArrayDataReference((global::System.Array)value));");
            w.Line("#else");
            w.Line("ref var first = ref (value.Length == 0 ? ref " + Unsafe + ".NullRef<" + item + ">() : ref value[" +
                string.Join(", ", axes.Select(axis => "value.GetLowerBound(" + axis + ")")) + "]);");
            w.Line("#endif");
        }
    }

    /// <summary>Writes the first row-major element address after the caller validates the shape.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="item">The element type.</param>
    /// <param name="array">The row-major array that owns the element storage.</param>
    private static void First(CodeWriter w, string item, string array = "value") =>
        w.Line("ref var first = ref " + Unsafe + ".As<byte, " + item + ">(ref " + PackMarshal +
            ".DangerousGetArrayDataReference<" + item + ">(" + array + "));");

    /// <summary>Validates a dimension and accumulates its contribution to the element count.</summary>
    /// <param name="w">The source writer.</param>
    /// <param name="dimension">The dimension expression.</param>
    private static void AccumulateDimension(CodeWriter w, string dimension)
    {
        w.Line("if (" + dimension + " < 0) " + Error + ".ThrowNegativeMultiDimensionalArrayDimension();");
        w.Line("expectedLength *= " + dimension + ";");
        w.Line("if (expectedLength > int.MaxValue) " + Error + ".ThrowMultiDimensionalArrayDimensionsTooLarge();");
    }
}
