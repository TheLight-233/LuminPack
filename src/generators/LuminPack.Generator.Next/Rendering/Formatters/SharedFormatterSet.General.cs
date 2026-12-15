using System;
using System.Collections.Generic;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;
internal readonly partial struct SharedFormatterSet
{
    /// <summary>The default closed contracts reached through recursive static element operations.</summary>
    internal readonly FormatterModel[] GeneralOwners;
    /// <summary>Finds a concrete element contract after dependency collection.</summary>
    /// <param name = "type">The declared type or its source-ready spelling.</param>
    /// <returns>The normalized result of the operation.</returns>
    internal FormatterModel? FindFormatter(string type)
    {
        if (GenericFormatterReuse.FindPlaceholder(type) is { } placeholder)
            return placeholder;
        string key = GeneratedNames.PayloadKey(type);
        foreach (FormatterModel model in GeneralOwners ?? Array.Empty<FormatterModel>())
            if (GeneratedNames.PayloadKey(model.Type) == key)
                return model;
        return null;
    }

    /// <summary>Collects general formatter requirements from every member and nested payload.</summary>
    /// <param name = "model">The normalized formatter or storage contract.</param>
    /// <param name = "formatters">The formatters used by this operation.</param>
    /// <param name = "payloads">The payloads used by this operation.</param>
    private static void CollectGeneral(TypeModel model, Dictionary<string, FormatterModel> formatters, HashSet<string> payloads)
    {
        if (!payloads.Add(model.Identity.GlobalName))
            return;
        if (model is RecordModel { CollectionBase: { } collectionBase })
            CollectFormatter(collectionBase, formatters, payloads);
        foreach (MemberModel member in model.Members)
        {
            if (member is SpecialMember { Formatter: { } formatter })
                CollectFormatter(formatter, formatters, payloads);
            if (member is PayloadMember { Nested: { } nested })
                CollectGeneral(nested, formatters, payloads);
            if (member is CollectionMember { Nested: { } element })
                CollectGeneral(element, formatters, payloads);
            if (member is DictionaryMember { Nested: { } value })
                CollectGeneral(value, formatters, payloads);
        }

        if (model is UnionModel union)
            foreach (UnionCaseModel item in union.Cases)
            {
                if (item.Model != null)
                    CollectGeneral(item.Model, formatters, payloads);
                // A closed generic case publishes the closed owner whose Union entries its dispatch calls.
                if (item.Closed != null)
                    CollectFormatter(item.Closed, formatters, payloads);
            }
    }

    /// <summary>Collects the general contracts one serializer call root requires.</summary>
    /// <param name="member">The root member.</param>
    /// <param name="formatters">The formatters used by this operation.</param>
    /// <param name="payloads">The payloads used by this operation.</param>
    private static void CollectGeneralMember(MemberModel member, Dictionary<string, FormatterModel> formatters, HashSet<string> payloads)
    {
        if (member is SpecialMember { Formatter: { } formatter })
            CollectFormatter(formatter, formatters, payloads);
        if (member is PayloadMember { Nested: { } nested })
            CollectGeneral(nested, formatters, payloads);
        if (member is CollectionMember { Nested: { } element })
            CollectGeneral(element, formatters, payloads);
        if (member is DictionaryMember { Nested: { } value })
            CollectGeneral(value, formatters, payloads);
    }

    /// <summary>Lists the root identifiers whose <c>Serialize_</c>, <c>Deserialize_</c> and JSON roots this set publishes.</summary>
    /// <returns>The readable root names, derived exactly as the publisher names its owners.</returns>
    internal HashSet<string> PublishedRoots()
    {
        var roots = new HashSet<string>(System.StringComparer.Ordinal);
        if (IsEmpty)
            return roots;
        foreach (string owner in Owners ?? System.Array.Empty<string>())
            roots.Add(GeneratedNames.PayloadKey(owner));
        foreach (string scalar in Scalars ?? System.Array.Empty<string>())
            roots.Add(GeneratedNames.PayloadKey(scalar.Split('=')[0]));
        foreach (DictionaryOwnerFact fact in DictionaryOwners ?? System.Array.Empty<DictionaryOwnerFact>())
            roots.Add(GeneratedNames.PayloadKey(fact.DeclaredType));
        foreach (SequenceOwnerFact fact in SequenceOwners ?? System.Array.Empty<SequenceOwnerFact>())
            roots.Add(GeneratedNames.PayloadKey(fact.DeclaredType));
        foreach (FormatterModel model in GeneralOwners ?? System.Array.Empty<FormatterModel>())
            // A registered formatter has no generated owner, so it publishes no root.
            if (model.Definition != FormatterDefinitions.Registered &&
                (model.Definition != FormatterDefinitions.PayloadReference || model.Payload != null && model.PublishPayload))
                roots.Add(GeneratedNames.PayloadKey(model.Type));
        // Two payloads whose readable names coincide share one owner class name; neither binds statically.
        var readable = new Dictionary<string, int>(System.StringComparer.Ordinal);
        foreach (string key in roots)
        {
            string name = ReadableTypeName.Of(key);
            readable[name] = readable.TryGetValue(name, out int count) ? count + 1 : 1;
        }
        roots.RemoveWhere(key => readable[ReadableTypeName.Of(key)] > 1);
        return roots;
    }

    /// <summary>Visits each closed contract once, retaining a complete definition when a cycle previously contributed a reference.</summary>
    /// <param name = "model">The normalized formatter or storage contract.</param>
    /// <param name = "formatters">The formatters used by this operation.</param>
    /// <param name = "payloads">The payloads used by this operation.</param>
    private static void CollectFormatter(FormatterModel model, Dictionary<string, FormatterModel> formatters, HashSet<string> payloads)
    {
        if (formatters.TryGetValue(model.Type, out FormatterModel? prior))
        {
            // A grouping can request its element sequence before an explicitly bound IEnumerable<T> root.
            // Prefer the bound contract so the synthetic dependency cannot hide the reader's capabilities.
            bool boundSequence = prior.Definition == "System.Collections.Generic.IEnumerable" && model.Definition == prior.Definition &&
                prior.Capabilities.Length == 0 && model.Capabilities.Length != 0;
            bool completeUnion = prior.Definition == FormatterDefinitions.CompilerUnion && prior.Arguments.Length == 0 && model.Arguments.Length != 0;
            if (!boundSequence && !completeUnion && (prior.Payload != null || model.Payload == null))
                return;
        }
        formatters[model.Type] = model;
        foreach (FormatterModel argument in model.Arguments)
            CollectFormatter(argument, formatters, payloads);
        if (model.Payload != null)
            CollectGeneral(model.Payload, formatters, payloads);
        if (model.Definition == GenericIdentity.Grouping)
            CollectFormatter(new FormatterModel(GroupingOwnerFile.Sequence(model.Arguments[1].Type), "System.Collections.Generic.IEnumerable", new[] { model.Arguments[1] }), formatters, payloads);
        if (model.Definition == GenericIdentity.Lookup)
            CollectFormatter(new FormatterModel("global::System.Linq.IGrouping<" + model.Arguments[0].Type + ", " + model.Arguments[1].Type + ">",
                GenericIdentity.Grouping, model.Arguments, capabilities: model.Capabilities), formatters, payloads);
        if (model.Definition is "System.Collections.ObjectModel.ReadOnlyDictionary" or "System.Collections.Generic.IDictionary" or "System.Collections.Generic.IReadOnlyDictionary")
            CollectFormatter(new FormatterModel("global::System.Collections.Generic.Dictionary<" + model.Arguments[0].Type + ", " + model.Arguments[1].Type + ">", "System.Collections.Generic.Dictionary", model.Arguments), formatters, payloads);
    }
}
