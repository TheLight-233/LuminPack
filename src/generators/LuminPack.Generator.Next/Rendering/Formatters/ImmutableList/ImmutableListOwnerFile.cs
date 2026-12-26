using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared binary and JSON formatter owner of one closed <c>ImmutableList&lt;T&gt;</c> of raw scalars.</summary>
/// <remarks>The binary write uses the runtime tree writer when present. The read rebuilds the list from a verified native window or a pooled span.
/// The JSON roots transfer their elements through the shared scalar owner.</remarks>
internal static class ImmutableListOwnerFile
{
    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations)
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
        string marshal = w.A("MemoryMarshal");
        string preserve = w.Preserve;
        string inline = w.MethodImpl("AggressiveInlining");
        string extension = set.Extension!;
        string scalar = fact.Scalar!;
        string readable = ReadableTypeName.Of(scalar);
        string sequence = fact.DeclaredType;
        string roots = "LuminRoots_ImmutableListOf" + readable;
        string elementOwner = "global::LuminPack.Binary_" + extension + "_" + readable;
        string owner = "Binary_" + extension + "_ImmutableListOf" + readable;
        bool rawWriter = set.FindFormatter(sequence)?.Supports("ImmutableRawListWrite") == true;

        return FormatterOwnerFile.Render(w, operations, "internal static partial class " + roots, "internal static partial class " + owner,
            null, EmitBinaryWrite, EmitBinaryRead, EmitJsonWrite, EmitJsonRead);

        void EmitBinaryWrite(FormatterSection section)
        {
            switch (section)
            {
                case FormatterSection.Entries:
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void Serialize_ImmutableListOf" + readable + "(");
                    w.Line("    scoped ref " + writer + " writer,");
                    w.Line("    scoped in " + sequence + " input)");
                    w.Line("        => " + roots + ".RootWrite(ref writer, input);");
                    w.Blank();
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void Serialize_ImmutableListOf" + readable + "<TLuminProfile>(");
                    w.Line("    scoped ref " + writer + " writer,");
                    w.Line("    scoped in " + sequence + " input)");
                    w.Line("    where TLuminProfile : struct, " + options + " => " + roots + ".RootWrite(ref writer, input);");
                    w.Blank();
                    break;
                case FormatterSection.Roots:
                {
                    w.Line(preserve);
                    w.Line(rawWriter ? inline : w.MethodImpl("NoInlining"));
                    w.Line("internal static void RootWrite(");
                    w.Line("    scoped ref " + writer + " writer,");
                    w.Line("    " + sequence + " input)");
                    w.Open();
                    w.Line("var value = input;");
                    w.Line("if (value is null)");
                    w.Open();
                    w.Line("writer.EnsureAdditionalCapacity(4);");
                    w.Line(memory + ".WriteUnaligned(ref writer.Cursor, " + code + ".NullCollection);");
                    w.Line("writer.Advance(4);");
                    w.Line("return;");
                    w.Close();
                    w.Blank();
                    if (rawWriter)
                    {
                        w.Line("global::LuminPack.Utility.LuminTreeStorage.WriteRawList(ref writer, value);");
                        w.Close();
                        w.Blank();
                        break;
                    }
                    w.Line("int count = value.Count;");
                    w.Line("var items = count == 0 ? null : global::System.Buffers.ArrayPool<" + scalar + ">.Shared.Rent(count);");
                    w.Line("try");
                    w.Open();
                    w.Line("if (count != 0)");
                    w.Line("    value.CopyTo(items);");
                    w.Line("writer.Write<" + scalar + ">(new global::System.ReadOnlySpan<" + scalar + ">(items, 0, count), count);");
                    w.Close();
                    w.Line("finally");
                    w.Open();
                    w.Line("if (items is not null)");
                    w.Line("    global::System.Buffers.ArrayPool<" + scalar + ">.Shared.Return(items, false);");
                    w.Close();
                    w.Close();
                    w.Blank();
                    break;
                }
                case FormatterSection.Owner:
                    w.Line(inline);
                    w.Line("internal static void Write(");
                    w.Line("    this ref " + writer + " state,");
                    w.Line("    in " + sequence + " value)");
                    w.Line("        => " + serializer + "." + roots + ".RootWrite(ref state, value);");
                    w.Blank();
                    w.Line(inline);
                    w.Line("internal static void Write<TOptions>(");
                    w.Line("    this ref " + writer + " state,");
                    w.Line("    in " + sequence + " value)");
                    w.Line("    where TOptions : struct, " + options + " => " + serializer + "." + roots + ".RootWrite(ref state, value);");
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
                    w.Line("internal static void Deserialize_ImmutableListOf" + readable + "(");
                    w.Line("    scoped ref " + reader + " reader,");
                    w.Line("    scoped ref " + sequence + " value)");
                    w.Line("        => " + roots + ".RootRead(ref reader, ref value);");
                    w.Blank();
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void Deserialize_ImmutableListOf" + readable + "<TLuminProfile>(");
                    w.Line("    scoped ref " + reader + " reader,");
                    w.Line("    scoped ref " + sequence + " value)");
                    w.Line("    where TLuminProfile : struct, " + options + " => " + roots + ".RootRead(ref reader, ref value);");
                    w.Blank();
                    break;
                case FormatterSection.Roots:
                {
                    bool remember = set.FindFormatter(sequence)?.Supports("ImmutableScalarPayload") == true;
                    bool spanFactory = remember && GenericIdentity.IsRaw(scalar) &&
                        set.FindFormatter(sequence)?.Supports("ImmutableListSpanConstruction") == true;
                    ImmutableInterfaceOwnerFile.BeginTreeRead(w, sequence, scalar, remember);
                    if (spanFactory)
                    {
                        w.Line("if (" + memory + ".SizeOf<global::System.IntPtr>() == 8 && length >= LuminImmutablePayload.MinimumTreeCount)");
                        w.Open();
                        w.Line("int byteCount = checked(length * " + memory + ".SizeOf<" + scalar + ">());");
                        w.Line("int position = reader.Position;");
                        w.Line("reader.Advance(byteCount);");
                        w.Line("var window = LuminImmutablePayload.StageTreeMiss(reader.Buffer.Slice(position, byteCount),");
                        w.Indented(() => w.Line("length, value is not null, out var snapshot);"));
                        w.Line("var values = " + marshal + ".Cast<byte, " + scalar + ">(window);");
                        w.Line("var list = snapshot is not null &&");
                        w.Indented(() => w.Line("LuminImmutablePayload.TryEdit(snapshot, value, values, out var seed, out int change, out _) && seed.Count == length"));
                        w.Indented(() => w.Line("? seed.SetItem(change, values[change])"));
                        w.Indented(() => w.Line(": global::LuminPack.Utility.LuminTreeStorage.CreateImmutableList<" + scalar + ">(values);"));
                        w.Line("snapshot?.PublishSequence(list, byteCount);");
                        w.Line("value = list;");
                        w.Line("return;");
                        w.Close();
                    }
                    if (GenericIdentity.IsRaw(scalar) && set.FindFormatter(sequence)?.Supports("ImmutableListSmallNativeRead") == true)
                    {
                        string condition = remember ? "length < LuminImmutablePayload.MinimumTreeCount && " : "";
                        w.Line("if (" + condition + "reader.TryReadSmallNativeSpan<" + scalar + ">(length, out var borrowed))");
                        w.Open();
                        if (remember)
                        {
                            string create = spanFactory
                                ? "global::LuminPack.Utility.LuminTreeStorage.CreateImmutableList"
                                : "global::System.Collections.Immutable.ImmutableList.Create";
                            w.Line("var staged = LuminImmutablePayload.StageTreeMiss(" + marshal +
                                ".AsBytes(borrowed), length, value is not null, out var owned);");
                            w.Line("var result = " + create + "<" + scalar + ">(" + marshal + ".Cast<byte, " + scalar + ">(staged));");
                            w.Line("owned?.PublishSequence(result, staged.Length);");
                            w.Line("value = result;");
                        }
                        else
                            w.Line("value = global::System.Collections.Immutable.ImmutableList.Create(borrowed);");
                        w.Line("return;");
                        w.Close();
                    }
                    w.Line("var pooled = global::System.Buffers.ArrayPool<" + scalar + ">.Shared.Rent(length);");
                    w.Line("try");
                    w.Open();
                    w.Line("global::System.Span<" + scalar + "> items = " + marshal + ".CreateSpan<" + scalar + ">(ref " + memory +
                        ".As<byte, " + scalar + ">(ref reader.Cursor), 0);");
                    w.Line("items = pooled.AsSpan(0, length);");
                    w.Line("if (length != 0)");
                    w.Indented(() =>
                    {
                        w.Line("reader.Read(");
                        w.Indented(() =>
                        {
                            w.Line("ref " + memory + ".As<" + scalar + ", byte>(ref " + marshal + ".GetReference(items)),");
                            w.Line("unchecked(length * " + memory + ".SizeOf<" + scalar + ">()));");
                        });
                    });
                    w.Blank();
                    w.Line(set.FindFormatter(sequence)?.Supports("ImmutableListConstruction") == true ?
                        "value = global::LuminPack.Utility.LuminTreeStorage.CreateImmutableList(pooled, length);" :
                        set.FindFormatter(sequence)?.Supports("ImmutableSpan") == true ?
                        "value = global::System.Collections.Immutable.ImmutableList.Create(new global::System.ReadOnlySpan<" + scalar + ">(pooled, 0, length));" :
                        "value = global::System.Collections.Immutable.ImmutableList.CreateRange(length == pooled.Length ? " +
                        "(global::System.Collections.Generic.IEnumerable<" + scalar + ">)pooled : " +
                        "new global::System.ArraySegment<" + scalar + ">(pooled, 0, length));");
                    if (remember)
                        w.Line("LuminImmutablePayload.Record(value, pooled, length, tree: true);");
                    w.Close();
                    w.Line("finally");
                    w.Open();
                    w.Line("global::System.Buffers.ArrayPool<" + scalar + ">.Shared.Return(pooled, false);");
                    w.Close();
                    w.Close();
                    w.Blank();
                    break;
                }
                case FormatterSection.Owner:
                    w.Line(inline);
                    w.Line("internal static void Read(");
                    w.Line("    this ref " + reader + " state,");
                    w.Line("    ref " + sequence + " value)");
                    w.Line("        => " + serializer + "." + roots + ".RootRead(ref state, ref value);");
                    w.Blank();
                    w.Line(inline);
                    w.Line("internal static void Read<TOptions>(");
                    w.Line("    this ref " + reader + " state,");
                    w.Line("    ref " + sequence + " value)");
                    w.Line("    where TOptions : struct, " + options + " => " + serializer + "." + roots + ".RootRead(ref state, ref value);");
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
                    w.Line("internal static void SerializeJson_ImmutableListOf" + readable + "(");
                    w.Line("    scoped ref " + jsonWriter + " writer,");
                    w.Line("    scoped in " + sequence + " input)");
                    w.Line("        => " + roots + ".RootWriteJson<" + utf16 + ">(ref writer, input);");
                    w.Blank();
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void SerializeJson_ImmutableListOf" + readable + "<TLuminProfile>(");
                    w.Line("    scoped ref " + jsonWriter + " writer,");
                    w.Line("    scoped in " + sequence + " input)");
                    w.Line("    where TLuminProfile : struct, " + options + " => " + roots + ".RootWriteJson<TLuminProfile>(ref writer, input);");
                    w.Blank();
                    break;
                case FormatterSection.Roots:
                {
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void RootWriteJson<TLuminProfile>(");
                    w.Line("    scoped ref " + jsonWriter + " writer,");
                    w.Line("    " + sequence + " input)");
                    w.Line("    where TLuminProfile : struct, " + options);
                    w.Open();
                    w.Line("var value = input;");
                    w.Line("if (value == null)");
                    w.Open();
                    w.Line("writer.WriteNull<TLuminProfile>();");
                    w.Line("return;");
                    w.Close();
                    w.Blank();
                    w.Line("writer.WriteArrayStart<TLuminProfile>();");
                    w.Line("if (value.Count == 0)");
                    w.Open();
                    w.Line("writer.WriteArrayEnd<TLuminProfile>();");
                    w.Line("return;");
                    w.Close();
                    w.Blank();
                    w.Line("WriteKnownElements0(ref writer, value);");
                    w.Line(w.MethodImpl("NoInlining"));
                    w.Line("static void WriteKnownElements0(");
                    w.Line("    ref " + jsonWriter + " elementWriter,");
                    w.Line("    " + sequence + " source)");
                    w.Open();
                    w.Line("int count = source.Count;");
                    w.Line("if (count == 0)");
                    w.Line("    return;");
                    w.Line("var items = global::System.Buffers.ArrayPool<" + scalar + ">.Shared.Rent(count);");
                    w.Line("try");
                    w.Open();
                    w.Line("global::LuminPack.Utility.LuminTreeStorage.CopyTo(source, new global::System.Span<" + scalar +
                        ">(items, 0, count));");
                    w.Line("bool isFirst = true;");
                    w.Line("foreach (var item in new global::System.ReadOnlySpan<" + scalar + ">(items, 0, count))");
                    w.Open();
                    JsonSequenceElementWriter.Emit(w, set, sequence, scalar, elementOwner, writer: "elementWriter");
                    w.Close();
                    w.Close();
                    w.Line("finally");
                    w.Open();
                    w.Line("global::System.Buffers.ArrayPool<" + scalar + ">.Shared.Return(");
                    w.Indented(() =>
                    {
                        w.Line("items,");
                        w.Line("global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + scalar + ">());");
                    });
                    w.Close();
                    w.Close();
                    w.Blank();
                    w.Line("writer.WriteArrayEnd<TLuminProfile>();");
                    w.Close();
                    w.Blank();
                    break;
                }
                case FormatterSection.Owner:
                    w.Line(inline);
                    w.Line("internal static void Write(");
                    w.Line("    this ref " + jsonWriter + " state,");
                    w.Line("    in " + sequence + " value)");
                    w.Line("        => " + serializer + "." + roots + ".RootWriteJson<" + utf16 + ">(ref state, value);");
                    w.Blank();
                    w.Line(inline);
                    w.Line("internal static void Write<TOptions>(");
                    w.Line("    this ref " + jsonWriter + " state,");
                    w.Line("    in " + sequence + " value)");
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
                    w.Line("internal static void DeserializeJson_ImmutableListOf" + readable + "(");
                    w.Line("    scoped ref " + jsonReader + " reader,");
                    w.Line("    scoped ref " + sequence + " value)");
                    w.Line("        => " + roots + ".RootReadJson<" + utf16 + ">(ref reader, ref value);");
                    w.Blank();
                    w.Line(preserve);
                    w.Line(inline);
                    w.Line("internal static void DeserializeJson_ImmutableListOf" + readable + "<TLuminProfile>(");
                    w.Line("    scoped ref " + jsonReader + " reader,");
                    w.Line("    scoped ref " + sequence + " value)");
                    w.Line("    where TLuminProfile : struct, " + options + " => " + roots + ".RootReadJson<TLuminProfile>(ref reader, ref value);");
                    w.Blank();
                    break;
                case FormatterSection.Roots:
                {
                    w.Line(preserve);
                    w.Line(w.MethodImpl("NoInlining"));
                    w.Line("internal static void RootReadJson<TLuminProfile>(");
                    w.Line("    scoped ref " + jsonReader + " reader,");
                    w.Line("    scoped ref " + sequence + " value)");
                    w.Line("    where TLuminProfile : struct, " + options);
                    w.Open();
                    w.Line("if (reader.IsNull())");
                    w.Open();
                    w.Line("value = null;");
                    w.Line("return;");
                    w.Close();
                    w.Blank();
                    w.Line("reader.TryConsumeArrayStart<TLuminProfile>();");
                    JsonImmutableIntegerReader.Emit(set, w, sequence, scalar, "ImmutableList");
                    w.Line("if (!reader.Read<TLuminProfile>() || reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ArrayEnd)");
                    w.Open();
                    w.Line("value = " + sequence + ".Empty;");
                    w.Line("return;");
                    w.Close();
                    w.Blank();
                    w.Line("const int initialCapacity = 16;");
                    w.Line("var buffer = global::System.Buffers.ArrayPool<" + scalar + ">.Shared.Rent(initialCapacity);");
                    w.Line("var count = 0;");
                    w.Line("try");
                    w.Open();
                    w.Line("do");
                    w.Open();
                    w.Line("if (reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ArrayEnd)");
                    w.Line("    break;");
                    w.Line("if (reader.CurrentTokenType == " + jsonReader + ".JsonTokenType.ObjectEnd)");
                    w.Line("    continue;");
                    w.Line("if (count >= buffer.Length)");
                    w.Open();
                    w.Line("var newBuffer = global::System.Buffers.ArrayPool<" + scalar + ">.Shared.Rent(buffer.Length * 2);");
                    w.Line("global::System.Array.Copy(buffer, newBuffer, count);");
                    w.Line("global::System.Buffers.ArrayPool<" + scalar + ">.Shared.Return(buffer, clearArray: false);");
                    w.Line("buffer = newBuffer;");
                    w.Close();
                    w.Blank();
                    w.Line(scalar + " item = default !;");
                    w.Line(elementOwner + ".Read<TLuminProfile>(ref reader, ref item);");
                    w.Line("buffer[count++] = item;");
                    w.Close();
                    w.Line("while (reader.Read<TLuminProfile>());");
                    w.Line("if (count == 0)");
                    w.Open();
                    w.Line("value = " + sequence + ".Empty;");
                    w.Line("return;");
                    w.Close();
                    w.Blank();
                    w.Line(set.FindFormatter(sequence)?.Supports("ImmutableListConstruction") == true ?
                        "value = global::LuminPack.Utility.LuminTreeStorage.CreateImmutableList(buffer, count);" :
                        set.FindFormatter(sequence)?.Supports("ImmutableSpan") == true ?
                        "value = global::System.Collections.Immutable.ImmutableList.Create(new global::System.ReadOnlySpan<" + scalar + ">(buffer, 0, count));" :
                        "value = global::System.Collections.Immutable.ImmutableList.CreateRange(count == buffer.Length ? " +
                        "(global::System.Collections.Generic.IEnumerable<" + scalar + ">)buffer : " +
                        "new global::System.ArraySegment<" + scalar + ">(buffer, 0, count));");
                    w.Close();
                    w.Line("finally");
                    w.Open();
                    w.Line("global::System.Buffers.ArrayPool<" + scalar + ">.Shared.Return(buffer, clearArray: false);");
                    w.Close();
                    w.Close();
                    w.Blank();
                    break;
                }
                case FormatterSection.Owner:
                    w.Line(inline);
                    w.Line("internal static void Read(this ref " + jsonReader + " state, ref " + sequence + " value)");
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
                    w.Line("    ref " + sequence + " value)");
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
