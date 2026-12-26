using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;
using LuminPack.SourceGenerator.Next.Rendering.Facade;
using LuminPack.SourceGenerator.Next.Rendering.Formatters;

namespace LuminPack.SourceGenerator.Next.Pipeline;

internal static partial class NextPipeline
{
    /// <summary>Binds the already selected concrete operations to typed registration delegates.</summary>
    /// <param name="sources">The raw contributions before state forwarding is compacted.</param>
    /// <param name="payloads">The modeled declarations and Custom registrations.</param>
    /// <param name="calls">The closed serializer uses.</param>
    /// <param name="formatters">The closed shared formatter owners.</param>
    /// <param name="shared">The shared owners with unambiguous published root names.</param>
    /// <param name="plan">The operations retained by each owner and declaration.</param>
    /// <param name="options">The consuming assembly settings.</param>
    /// <param name="policy">The consuming assembly policy.</param>
    /// <param name="checkedFrameworkReads">The framework owners with a checked binary root.</param>
    private static void AddFormatterRegistration(List<GeneratedSource> sources, ImmutableArray<ModeledPayload> payloads,
        ImmutableArray<SerializerCallModel> calls, SharedFormatterSet formatters, HashSet<string> shared, OperationPlan plan,
        GeneratorOptions options, WirePolicy policy, HashSet<string>? checkedFrameworkReads)
    {
        var custom = new List<string>();
        var generated = new SortedDictionary<string, (string Type, string BinarySuffix, string JsonSuffix, string Arguments, GeneratedOperations Operations, bool CheckedFrameworkRead, bool StructPayload)>(StringComparer.Ordinal);
        int structPayloads = 0;
        Dictionary<string, GeneratedOperations>? entries = null;
        var openUnionTags = new List<(string Definition, string Tags)>();
        var open = new Dictionary<string, TypeModel>(StringComparer.Ordinal);
        foreach (ModeledPayload payload in payloads)
        {
            if (payload.CustomRegistration != null)
                custom.Add(payload.CustomRegistration);
            if (!payload.Result.IsComplete || payload.Result.Model is not { } model)
                continue;
            string type = model.Identity.GlobalName;
            if (model.Identity.IsGeneric)
            {
                open[type] = model;
                if (model is UnionModel { Tier: not UnionDispatchTier.Virtual } genericUnion &&
                    !genericUnion.Referenced && genericUnion.Cases.Length != 0)
                {
                    string definition = Regex.Replace(type, "<[^<>]+>", match =>
                        "<" + new string(',', match.Value.Count(character => character == ',')) + ">");
                    string tags = UnionEmitter.ReservedTags(genericUnion.Cases.Select(item => (item.Tag, item.NameHash)));
                    openUnionTags.Add((definition, tags));
                }
                continue;
            }
            if (model is UnionModel && RenderModelFactory.Create(model, options) is { } union)
                custom.Add("global::LuminPack.Code.LuminPackUnionFormatter<" + type + ">.ReserveTags(new int[] { " +
                    UnionEmitter.ReservedTags(union.UnionCases.Select(item => (item.Id, item.NameHash))) + " });");
            AddPayload(model, type);
        }

        foreach (SerializerCallModel call in calls)
            if (call.Definition is { } definition && open.TryGetValue(definition, out TypeModel? model))
                AddPayload(model, call.Payload, arguments: call.TypeArguments + ", ");

        foreach (FormatterModel formatter in formatters.GeneralOwners ?? Array.Empty<FormatterModel>())
        {
            if (formatter.Definition == FormatterDefinitions.PayloadReference)
            {
                if (formatter.PublishPayload && formatter.Payload is { } closed)
                    AddPayload(closed, formatter.Type, plan.Owners.For(GeneratedNames.PayloadKey(formatter.Type)));
                continue;
            }
            if (formatter.Definition == FormatterDefinitions.GenericUnion && formatter.Underlying is { } unionBinding)
            {
                string[] parts = unionBinding.Split('|');
                Add(formatter.Type, "_" + parts[0], parts[1] + ", ", plan.Owners.For(GeneratedNames.PayloadKey(formatter.Type)));
            }
            else
                AddOwner(formatter.Type);
        }
        foreach (string owner in formatters.Owners ?? Array.Empty<string>())
            AddOwner(owner);
        foreach (string scalar in formatters.Scalars ?? Array.Empty<string>())
            AddOwner(scalar.Split('=')[0]);
        foreach (SequenceOwnerFact sequence in formatters.SequenceOwners ?? Array.Empty<SequenceOwnerFact>())
            AddOwner(sequence.DeclaredType);
        foreach (DictionaryOwnerFact dictionary in formatters.DictionaryOwners ?? Array.Empty<DictionaryOwnerFact>())
            AddOwner(dictionary.DeclaredType);

        sources.Add(new GeneratedSource("LuminPackGen.CustomFormatterRegistry.g.cs",
            CustomRegistrationSource.Render(custom, generated.Values, ProfileNames.Type(policy.Strings), ProfileNames.Type(policy.JsonInput),
                options.AssemblyName, options.KnownFormatters, openUnionTags, CheckedKnownFrameworkReads(),
                shareStructPayloads: structPayloads > 1, nativeTimestamp: options.NativeTimestamp, unity: options.Unity), GenerationKind.Formatter));

        IEnumerable<(string Type, string Readable)> CheckedKnownFrameworkReads()
        {
            if (!options.KnownFormatters || checkedFrameworkReads == null)
                yield break;
            foreach (string type in new[] { "bool", "string", "System.DateOnly", "System.TimeOnly" })
            {
                string readable = ReadableTypeName.Of(type);
                if (checkedFrameworkReads.Contains(readable))
                    yield return (type.IndexOf('.') < 0 ? type : "global::" + type, readable);
            }
        }

        void AddPayload(TypeModel model, string type, GeneratedOperations? selected = null, string arguments = "")
        {
            GeneratedOperations operations = selected ?? plan.For(model);
            if (operations == GeneratedOperations.None)
                return;
            string suffix = "_" + ReadableTypeName.Of(GeneratedNames.PayloadKey(model.Identity.GlobalName));
            bool named = options.Interceptors || model is UnionModel;
            if (model is StructModel { StoragePlan: not null })
            {
                // The binary storage owner uses a named entry even on the overload backend.
                Add(type, suffix, arguments, operations, named ? suffix : string.Empty, structPayload: true);
                return;
            }
            if (RenderModelFactory.Create(model, options) != null)
                Add(type, named ? suffix : string.Empty, arguments, operations, structPayload: model is StructModel);
        }

        void AddOwner(string type)
        {
            string key = GeneratedNames.PayloadKey(type);
            if (!shared.Contains(key) || options.KnownFormatters && IsKnown(key, options.PointerCursor || options.SpanCursor))
                return;
            string readable = ReadableTypeName.Of(key);
            string suffix = "_" + readable;
            entries ??= CollectNamedStateEntries(sources);
            if (!entries.TryGetValue(suffix, out GeneratedOperations emitted))
                return;
            string spelling = key.IndexOf('.') >= 0 && !type.StartsWith("global::", StringComparison.Ordinal) ? "global::" + type : type;
            Add(spelling, suffix, "", plan.Owners.For(key) & emitted, checkedFrameworkRead: checkedFrameworkReads?.Contains(readable) == true);
        }

        void Add(string type, string suffix, string arguments, GeneratedOperations operations, string? jsonSuffix = null,
            bool checkedFrameworkRead = false, bool structPayload = false)
        {
            if (operations == GeneratedOperations.None)
                return;
            string key = GeneratedNames.CanonicalKey(type);
            if (!generated.ContainsKey(key))
            {
                generated.Add(key, (type, suffix, jsonSuffix ?? suffix, arguments, operations, checkedFrameworkRead, structPayload));
                if (structPayload)
                    structPayloads++;
            }
        }
    }

    /// <summary>Finds the emitted operation names of generic state entry points.</summary>
    /// <param name="sources">The raw contributions before state forwarding is compacted.</param>
    /// <returns>The operation flags keyed by the exact emitted suffix.</returns>
    private static Dictionary<string, GeneratedOperations> CollectNamedStateEntries(List<GeneratedSource> sources)
    {
        const string declaration = "internal static void ";
        var entries = new Dictionary<string, GeneratedOperations>(StringComparer.Ordinal);
        foreach (GeneratedSource source in sources)
        {
            string text = source.Text;
            int position = 0;
            while ((position = text.IndexOf(declaration, position, StringComparison.Ordinal)) >= 0)
            {
                // Generated declarations start at a line boundary after spaces or tabs.
                int before = position - 1;
                position += declaration.Length;
                while (before >= 0 && text[before] is (' ' or '\t'))
                    before--;
                if (before >= 0 && text[before] != '\n')
                    continue;

                var name = text.AsSpan(position);
                GeneratedOperations operation;
                if (name.StartsWith("Serialize_".AsSpan(), StringComparison.Ordinal))
                    operation = GeneratedOperations.BinaryWrite;
                else if (name.StartsWith("Deserialize_".AsSpan(), StringComparison.Ordinal))
                    operation = GeneratedOperations.BinaryRead;
                else if (name.StartsWith("SerializeJson_".AsSpan(), StringComparison.Ordinal))
                    operation = GeneratedOperations.JsonWrite;
                else if (name.StartsWith("DeserializeJson_".AsSpan(), StringComparison.Ordinal))
                    operation = GeneratedOperations.JsonRead;
                else
                    continue;

                int start = position + name.IndexOf('_');
                int end = start + 1;
                while (end < text.Length && IsStateIdentifierCharacter(text[end]))
                    end++;
                if (end == start + 1 || end == text.Length || text[end] != '<')
                    continue;

                string suffix = text.Substring(start, end - start);
                entries.TryGetValue(suffix, out GeneratedOperations existing);
                entries[suffix] = existing | operation;
            }
        }
        return entries;
    }

    /// <summary>Recognizes the identifier characters used by the existing state entry pattern.</summary>
    /// <param name="character">The UTF-16 code unit in an emitted name.</param>
    /// <returns>Whether the name can include the code unit.</returns>
    private static bool IsStateIdentifierCharacter(char character)
    {
        if (character <= 127)
            return character is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_';
        // Match the Unicode categories accepted by the previous word-character pattern.
        return char.GetUnicodeCategory(character) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or
            UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or
            UnicodeCategory.NonSpacingMark or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.ConnectorPunctuation;
    }

    /// <summary>Matches the fixed scalar types registered by Core.</summary>
    /// <param name="type">The normalized type spelling.</param>
    /// <param name="portable">Whether Core is the netstandard2.1 asset.</param>
    /// <returns>Whether Core owns the registration.</returns>
    private static bool IsKnown(string type, bool portable)
    {
        if (type is "string" or "sbyte" or "byte" or "short" or "ushort" or "int" or "uint" or "long" or "ulong" or
            "float" or "double" or "decimal" or "bool" or "char" or "nint" or "nuint")
            return true;
        if (type is "System.Index" or "System.Range")
            return false;
        if (portable && type is ("System.Half" or "System.Int128" or "System.UInt128" or "System.DateOnly" or "System.TimeOnly" or "System.Text.Rune"))
            return false;
        return FrameworkScalarBody.Contains("global::" + type);
    }
}
