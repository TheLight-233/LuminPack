using System;
using System.Linq;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;
/// <summary>Renders generic framework contracts using the static formatter of each argument.</summary>
internal static class ClosedGenericOwnerFile
{
    /// <summary>Identifies compounds that reuse the existing string component when reading binary.</summary>
    /// <param name="definition">The open formatter identity.</param>
    /// <returns>Whether string components can be reused.</returns>
    internal static bool ReusesStringComponents(string definition) =>
        definition is GenericIdentity.KeyValuePair or GenericIdentity.Tuple or GenericIdentity.ValueTuple;

    /// <summary>Recognizes a fixed compound with one string and no field-level callbacks or layout conversions.</summary>
    /// <param name="model">The closed formatter model.</param>
    /// <returns>Whether an exact text allocation can include all surrounding fixed fields.</returns>
    internal static bool CanAllocateTextField(FormatterModel model) => model.Supports("AllocateTextField") &&
        ReusesStringComponents(model.Definition) && model.Layout == null && !model.Raw &&
        model.Arguments.Count(argument => argument.Type == "string") == 1 &&
        model.Arguments.All(argument => argument.Type == "string" ||
            argument.Raw && argument.RawStorage && argument.Payload == null && argument.Layout == null);

    /// <summary>Renders the shared string reader once per consuming assembly.</summary>
    /// <param name="set">The shared formatter publication facts.</param>
    /// <returns>The source for the reusable string operation.</returns>
    internal static string RenderStringReader(SharedFormatterSet set)
    {
        using var w = new CodeWriter(set.AvailableAliases);
        w.Line("namespace LuminPack");
        w.Open();
        w.Line("public static partial class LuminPackSerializer");
        w.Open();
        w.Line(w.MethodImpl("AggressiveInlining"));
        w.Line("internal static string ReadCompoundString<TLuminProfile>(ref " + w.A("LuminPackReader") + " reader, string value)");
        w.Line("    where TLuminProfile : struct, " + w.A("ILuminPackOptions") + " => reader.Read<TLuminProfile>(value)!;");
        w.Close();
        w.Close();
        return w.Complete(json: false);
    }

    /// <summary>Renders all requested operations of a closed pair, nullable, lazy value or tuple.</summary>
    /// <param name = "set">The shared formatter publication facts.</param>
    /// <param name = "model">The normalized formatter or storage contract.</param>
    /// <param name = "operations">The binary and JSON operations to publish.</param>
    /// <param name = "allowFreshStruct">Whether the enclosing policy can use the ordinary fresh struct reader.</param>
    /// <returns>The generated source or selected source-ready name.</returns>
    internal static string Render(SharedFormatterSet set, FormatterModel model, GeneratedOperations operations, bool allowFreshStruct = true)
    {
        string suffix = ReadableTypeName.Of(GeneratedNames.PayloadKey(model.Type));
        bool tuple = model.Definition is GenericIdentity.Tuple or GenericIdentity.ValueTuple;
        bool reference = model.Definition is GenericIdentity.Tuple or GenericIdentity.Lazy;
        bool nullable = model.Definition == GenericIdentity.Nullable;
        bool lazy = model.Definition == GenericIdentity.Lazy;
        bool fixedCompound = !nullable && model.Layout == null && model.Arguments.All(argument =>
            (!lazy && argument.Type == "string") ||
            argument.Raw && argument.RawStorage && argument.Payload == null && argument.Layout == null);
        string absent = nullable ? "!value.HasValue" : "value is null";
        string[] names = tuple ? Enumerable.Range(0, model.Arguments.Length).Select(i => i == 7 ? "Rest" : "Item" + (i + 1)).ToArray() : model.Definition == GenericIdentity.KeyValuePair ? new[]
        {
            "Key",
            "Value"
        }

        : new[]
        {
            "Value"
        };
        return SpecialOwnerFile.Render(set, operations, suffix, model.Type, reference, (w, c) => BinaryWrite(w, c, exact: false), BinaryRead, JsonWrite, JsonRead, w =>
        {
            if (model.Layout != null)
                FormatterStorageEmitter.Support(w, model.Layout);
        }, binaryWriteEntries: fixedCompound ? DirectEntries : null);

        static string Width(string type) => "global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + type + ">()";

        void AllocateStringCompound(CodeWriter w)
        {
            w.Line(w.Preserve);
            w.Line(w.MethodImpl("AggressiveInlining"));
            w.Line("internal static byte[] AllocateCompound_" + suffix + "(scoped in " + model.Type + " value)");
            w.Open();
            if (reference)
                w.Line("if (value is null) return new byte[] { global::LuminPack.Code.LuminPackCode.NullObject };");
            int text = Array.FindIndex(model.Arguments, argument => argument.Type == "string");
            string before = reference ? "1" : "0";
            string after = "0";
            for (int i = 0; i < model.Arguments.Length; i++)
            {
                w.Line("var item" + i + " = value." + names[i] + ";");
                if (i < text)
                    before += " + " + Width(model.Arguments[i].Type);
                else if (i > text)
                    after += " + " + Width(model.Arguments[i].Type);
            }
            w.Line("int trailing = " + after + ";");
            w.Line("byte[] record = global::LuminPack.Core.LuminPackWriter.AllocateUtf16Field(item" + text + ", " + before + ", trailing);");
            w.Line("ref byte first = ref global::System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(record);");
            if (reference)
                w.Line("first = " + model.Arguments.Length + ";");
            string offset = reference ? "1" : "0";
            for (int i = 0; i < model.Arguments.Length; i++)
            {
                if (i == text)
                {
                    offset = "record.Length - trailing";
                    continue;
                }
                w.Line("global::LuminPack.Core.LuminPackWriter.Write(ref global::System.Runtime.CompilerServices.Unsafe.Add(ref first, " +
                    offset + "), in item" + i + ");");
                offset += " + " + Width(model.Arguments[i].Type);
            }
            w.Line("return record;");
            w.Close();
            w.Blank();
        }

        void DirectEntries(CodeWriter w)
        {
            if (CanAllocateTextField(model))
                AllocateStringCompound(w);
            w.Line(w.Preserve);
            w.Line(w.MethodImpl("AggressiveInlining"));
            w.Line("internal static void MeasureRecord_" + suffix + "<TLuminProfile>(scoped ref global::LuminPack.Core.LuminPackEvaluator evaluator, scoped ref " + model.Type + " value)");
            w.Line("    where TLuminProfile : struct, " + w.A("ILuminPackOptions"));
            w.Open();
            if (reference)
            {
                w.Line("if (value is null)");
                w.Open();
                w.Line("evaluator.Add(1);");
                w.Line("return;");
                w.Close();
            }
            string width = model.Raw ? Width(model.Type) : "checked(" + (reference ? "1" : "0");
            if (!model.Raw)
            {
                for (int i = 0; i < model.Arguments.Length; i++)
                {
                    FormatterModel argument = model.Arguments[i];
                    if (argument.Type == "string")
                    {
                        string name = "item" + i;
                        w.Line("string? " + name + " = value." + names[i] + ";");
                        width += " + evaluator.GetStringLength<TLuminProfile>(ref " + name + ")";
                    }
                    else
                        width += " + " + Width(argument.Type);
                }
                width += ")";
            }
            // A fixed Lazy value contributes its width without evaluating Value during measurement.
            w.Line("evaluator.Add(" + width + ");");
            w.Close();
            w.Blank();

            w.Line(w.Preserve);
            w.Line(w.MethodImpl("AggressiveInlining"));
            w.Line("internal static void WriteExact_" + suffix + "(scoped ref LuminPackWriter writer, scoped in " + model.Type + " value)");
            w.Open();
            BinaryWrite(w, new SpecialOwnerContext(w.A("LuminPackUtf16LengthOptions"), "", ""), exact: true);
            w.Close();
            w.Blank();
        }

        void WriteStringCompound(CodeWriter w, SpecialOwnerContext c)
        {
            int text = Array.FindIndex(model.Arguments, argument => argument.Type == "string");
            string fixedWidth = "0";
            string before = "0";
            for (int i = 0; i < model.Arguments.Length; i++)
            {
                if (i == text)
                    before = fixedWidth;
                else
                    fixedWidth += " + " + Width(model.Arguments[i].Type);
            }
            const string add = "global::System.Runtime.CompilerServices.Unsafe.Add";
            w.Line("if (typeof(" + c.Profile + ") == typeof(" + w.A("LuminPackUtf16LengthOptions") + "))");
            w.Open();
            w.Line("string? text = value." + names[text] + ";");
            w.Line("if ((long)writer.RecordRoom() - (" + fixedWidth + ") >= sizeof(int) + (long)(text?.Length ?? 0) * sizeof(char))");
            w.Open();
            w.Line("ref byte start = ref writer.Cursor;");
            string offset = "0";
            for (int i = 0; i < model.Arguments.Length; i++)
            {
                if (i == text)
                {
                    w.Line("int written = global::LuminPack.Core.LuminPackWriter.WriteReservedUtf16Record(ref " + add + "(ref start, " + before + "), text);");
                    offset += " + written";
                    continue;
                }
                w.Line("var field" + i + " = value." + names[i] + ";");
                w.Line("global::LuminPack.Core.LuminPackWriter.Write(ref " + add + "(ref start, " + offset + "), in field" + i + ");");
                offset += " + " + Width(model.Arguments[i].Type);
            }
            w.Line("writer.CompleteRun(" + offset + ");");
            w.Line("return;");
            w.Close();
            w.Close();
        }

        void BinaryWrite(CodeWriter w, SpecialOwnerContext c, bool exact)
        {
            if (model.Definition == GenericIdentity.ValueTuple && model.Layout != null)
            {
                FormatterStorageEmitter.Value(w, model.Layout, "value", write: true);
                return;
            }

            if (model.Raw)
            {
                if (!exact)
                    w.Line("writer.EnsureAdditionalCapacity(global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + model.Type + ">());");
                w.Line("writer.Write(in value);");
                return;
            }

            if (model.NativeNullablePayload is { } nativePayload)
            {
                w.Line("writer.WriteNullable<" + nativePayload + ">(value);");
                return;
            }

            if (reference || nullable)
            {
                if (!exact)
                    w.Line("writer.EnsureAdditionalCapacity(1);");
                w.Line("if (" + absent + ")");
                w.Open();
                w.Line("writer.WriteNullObjectHeader();");
                w.Line("return;");
                w.Close();
                w.Line("writer.WriteObjectHeader(" + (tuple ? model.Arguments.Length : 0) + ");");
            }

            if (!exact && model.Supports("WriteTextField") && CanAllocateTextField(model))
                WriteStringCompound(w, c);

            for (int i = 0; i < model.Arguments.Length; i++)
            {
                FormatterModel argument = model.Arguments[i];
                w.Line(argument.Type + " item" + i + " = value." + names[i] + ";");
                // A compact UTF-16 string still uses its bounded writer because the exact array covers its encoded width only.
                if (exact)
                    w.Line(argument.Type == "string" ? "writer.Write<" + c.Profile + ">(item" + i + ");" : "writer.Write(in item" + i + ");");
                else
                    FormatterElementEmitter.Write(w, set, argument, "item" + i);
            }
        }

        void BinaryRead(CodeWriter w, SpecialOwnerContext c)
        {
            if (model.Definition == GenericIdentity.ValueTuple && model.Layout != null)
            {
                FormatterStorageEmitter.Value(w, model.Layout, "value", write: false);
                return;
            }

            if (model.Raw)
            {
                w.Line("reader.Read(ref value);");
                return;
            }

            if (nullable)
            {
                w.Line("byte marker = reader.Read<byte>();");
                w.Line("if (marker != 0)");
                w.Open();
                w.Line("if (marker != byte.MaxValue) global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidDataException(\"Invalid nullable element marker.\");");
                w.Line("value = default;");
                w.Line("return;");
                w.Close();
            }
            else if (reference)
            {
                w.Line("if (!reader.TryReadObjectHead())");
                w.Open();
                w.Line("value = default!;");
                w.Line("return;");
                w.Close();
            }

            if (nullable)
            {
                FormatterModel argument = model.Arguments[0];
                if (allowFreshStruct && !model.UnmanagedNullablePayload &&
                    argument.Payload is StructModel { Storage: StructStorage.ManagedRecord } managed &&
                    set.Options != null && RenderModelFactory.Create(managed, set.Options) is { } render &&
                    BinaryEmitter.CanReturnFreshStruct(render))
                {
                    // The nullable starts with a default payload. Keep the reader isolation of the ordinary struct state entry.
                    w.Line(w.A("LuminPackReader") + " isolated = default;");
                    w.Line("reader.CopyTo(ref isolated);");
                    w.Line("isolated.EnsureReadable(1);");
                    w.Line("isolated.Cursor = ref " + w.A("Unsafe") + ".Add(ref isolated.Cursor, 1);");
                    w.Line("var item0 = " + w.A("LuminPackSerializer") + ".LuminRoots_" + render.Readable +
                        ".RootReadFresh<TLuminProfile>(ref isolated);");
                    // The flat scalar and string payload only advances the cursor in the captured window.
                    w.Line("reader.Cursor = ref isolated.Cursor;");
                    w.Line("value = item0;");
                    return;
                }
                bool direct = model.UnmanagedNullablePayload && argument.Raw && argument.Type != "bool" &&
                    (argument.Payload == null || argument.RawStorage);
                bool staged = model.UnmanagedNullablePayload && !direct;
                // Native reads validate the payload before their single store.
                if (direct)
                {
                    w.Line("#if NET8_0_OR_GREATER");
                    w.Line(model.Supports("ReadNativeNullablePayload")
                        ? "reader.ReadNativeNullablePayload<" + argument.Type + ">(ref value);"
                        : "value = reader.Read<" + argument.Type + ">();");
                    w.Line("return;");
                    w.Line("#endif");
                }
                else if (staged)
                {
                    // Compound reads publish the temporary nullable only after the payload reader succeeds.
                    w.Line("#if NET8_0_OR_GREATER");
                    w.Line(model.Type + " staged = default;");
                    GenericOwnerFile.NullablePayload(w, argument.Type, "staged");
                    FormatterElementEmitter.Read(w, set, argument, "payload", fresh: true);
                    GenericOwnerFile.PublishNullable(w, argument.Type, "staged");
                    w.Line("value = staged;");
                    w.Line("#else");
                }

                w.Line(argument.Type + " item0 = default!;");
                FormatterElementEmitter.Read(w, set, argument, "item0", fresh: true);
                w.Line("value = item0;");
                if (staged)
                    w.Line("#endif");
                return;
            }

            // As in the original compound read, a string component starts from the existing component and keeps it when the text is equal.
            bool reuseText = ReusesStringComponents(model.Definition);
            for (int i = 0; i < model.Arguments.Length; i++)
            {
                FormatterModel argument = model.Arguments[i];
                bool text = reuseText && argument.Type == "string";
                string seed = text ? (reference ? "value is null ? default! : value." + names[i] : "value." + names[i]) : "default!";
                w.Line(argument.Type + " item" + i + " = " + seed + ";");
                if (text)
                    w.Line("item" + i + " = ReadCompoundString<TLuminProfile>(ref reader, item" + i + ");");
                else
                    FormatterElementEmitter.Read(w, set, argument, "item" + i, fresh: true);
            }

            Assign(w);
        }

        void JsonWrite(CodeWriter w, SpecialOwnerContext c)
        {
            if (reference || nullable)
            {
                w.Line("if (" + absent + ")");
                w.Open();
                w.Line("writer.WriteNull<TLuminProfile>();");
                w.Line("return;");
                w.Close();
            }

            if (lazy)
            {
                LazyJson(w, c, writing: true);
                return;
            }
            if (!nullable)
                w.Line("writer.WriteObjectStart<TLuminProfile>();");
            for (int i = 0; i < model.Arguments.Length; i++)
            {
                if (i != 0)
                    w.Line("writer.SetFirstElement(false);");
                if (!nullable)
                    w.Line("writer.WritePropertyName<TLuminProfile>(\"" + names[i] + "\");");
                w.Line(model.Arguments[i].Type + " item" + i + " = value." + names[i] + ";");
                w.Line(FormatterElementEmitter.Owner(set, model.Arguments[i]) + ".Write<TLuminProfile>(ref writer, in item" + i + ");");
            }

            if (!nullable)
                w.Line("writer.WriteObjectEnd<TLuminProfile>();");
        }

        void JsonRead(CodeWriter w, SpecialOwnerContext c)
        {
            if (reference || nullable)
            {
                w.Line("if (reader.IsNull())");
                w.Open();
                w.Line("value = default!;");
                w.Line("return;");
                w.Close();
            }

            if (lazy)
            {
                LazyJson(w, c, writing: false);
                return;
            }

            // Present managed records can refill their existing members through the ordinary JSON read.
            bool reuseNullable = nullable && !model.UnmanagedNullablePayload &&
                model.Arguments[0].Payload is StructModel { Storage: StructStorage.ManagedRecord };
            for (int i = 0; i < model.Arguments.Length; i++)
                w.Line(model.Arguments[i].Type + " item" + i + " = " + (reuseNullable ? "value.GetValueOrDefault()" : "default!") + ";");
            if (nullable)
                w.Line(FormatterElementEmitter.Owner(set, model.Arguments[0]) + ".Read<TLuminProfile>(ref reader, ref item0);");
            else
                JsonNamedFields.Read(w, c.JsonReader, names, i =>
                    w.Line(FormatterElementEmitter.Owner(set, model.Arguments[i]) + ".Read<TLuminProfile>(ref reader, ref item" + i + ");"),
                    ordered: c.NamedJsonFields);

            Assign(w);
        }

        // A marker must be outside the leaf's JSON domain. An object can itself have a single
        // Value property, so use a string for structured leaves and an object for scalars.
        void LazyJson(CodeWriter w, SpecialOwnerContext c, bool writing)
        {
            var layers = new System.Collections.Generic.List<FormatterModel>();
            var leaf = model;
            while (leaf.Definition == GenericIdentity.Lazy)
            {
                layers.Add(leaf);
                leaf = leaf.Arguments[0];
            }
            var payload = leaf.Definition == GenericIdentity.Nullable ? leaf.Arguments[0] : leaf;
            bool scalar = payload.Definition is FormatterDefinitions.Scalar or FormatterRegistry.String or
                FormatterRegistry.CultureInfo or "System.Uri" or "System.Version" or "System.Text.StringBuilder" or
                "System.TimeZoneInfo" or "System.Type" or "System.Numerics.BigInteger" ||
                payload.Definition == FormatterDefinitions.FrameworkScalar && !payload.Type.StartsWith("global::System.Numerics.", StringComparison.Ordinal);
            bool singleScalar = scalar && layers.Count == 1;
            // Some value-type collections also represent an absent backing store with JSON null.
            string? absentStorage = leaf.Definition switch
            {
                GenericIdentity.ArraySegment => ".Array is null",
                "System.Collections.Immutable.ImmutableArray" => ".IsDefault",
                _ => null
            };
            bool nullableLeaf = absentStorage != null || leaf.Definition == GenericIdentity.Nullable || !(leaf.Raw || leaf.RawCollection ||
                leaf.Definition is GenericIdentity.KeyValuePair or GenericIdentity.ValueTuple || leaf.Payload is StructModel);
            string owner = FormatterElementEmitter.Owner(set, leaf);
            if (writing)
            {
                for (int i = 0; i < layers.Count; ++i)
                {
                    string local = "item" + i;
                    w.Line("var " + local + " = " + (i == 0 ? "value" : "item" + (i - 1)) + ".Value;");
                    if (i == layers.Count - 1 && !nullableLeaf)
                        break;
                    if (singleScalar)
                    {
                        GenericOwnerFile.WriteLazyNull(w, local);
                        continue;
                    }
                    w.Line("if (" + (i + 1 == layers.Count && absentStorage != null
                        ? local + absentStorage : "(object?)" + local + " is null") + ")");
                    w.Open();
                    if (scalar)
                    {
                        w.Line("writer.WriteObjectStart<TLuminProfile>();");
                        w.Line("writer.WritePropertyName<TLuminProfile>(\"$lazyNull\");");
                        w.Line("writer.Write<TLuminProfile>(" + (i + 1) + ");");
                        w.Line("writer.WriteObjectEnd<TLuminProfile>();");
                    }
                    else
                        w.Line("writer.Write<TLuminProfile>(\"$lazy:null:" + (i + 1) + "\");");
                    w.Line("return;");
                    w.Close();
                }
                w.Line(owner + ".Write<TLuminProfile>(ref writer, in item" + (layers.Count - 1) + ");");
                return;
            }

            w.Line(leaf.Type + " item = default!;");
            void ReadItem() => w.Line(owner + ".Read<TLuminProfile>(ref reader, ref item);");
            if (!nullableLeaf && layers.Count == 1 && !scalar)
                ReadItem();
            else if (singleScalar)
                GenericOwnerFile.ReadLazyScalar(w, c.JsonReader, ReadItem);
            else
            {
                w.Line("if (reader.CurrentTokenType == " + c.JsonReader + ".JsonTokenType." + (scalar ? "ObjectStart" : "String") + ")");
                w.Open();
                if (scalar)
                {
                    w.Line("int depth = 0;");
                    JsonNamedFields.Read(w, c.JsonReader, new[] { "$lazyNull" }, _ => w.Line("depth = reader.Read<int, TLuminProfile>();"));
                }
                else
                    w.Line("string depth = reader.Read<string, TLuminProfile>();");
                for (int i = 0; i < layers.Count - (nullableLeaf ? 0 : 1); ++i)
                {
                    w.Line("if (depth == " + (scalar ? (i + 1).ToString() : "\"$lazy:null:" + (i + 1) + "\"") + ")");
                    w.Open();
                    Construct(i, "default(" + layers[i].Arguments[0].Type + ")!");
                    w.Line("return;");
                    w.Close();
                }
                w.Line("global::LuminPack.Code.LuminPackExceptionHelper.ThrowFormatException(\"Invalid Lazy null depth.\");");
                w.Close();
                ReadItem();
            }
            Construct(layers.Count - 1, "item!");

            void Construct(int index, string expression)
            {
                for (; index >= 0; --index)
                    expression = "new " + layers[index].Type + "(" + expression + ")";
                w.Line("value = " + expression + ";");
            }
        }

        void Assign(CodeWriter w)
        {
            string values = string.Join(", ", Enumerable.Range(0, model.Arguments.Length).Select(i => "item" + i + "!"));
            w.Line(nullable ? "value = item0;" : "value = new " + model.Type + "(" + values + ");");
        }
    }
}
