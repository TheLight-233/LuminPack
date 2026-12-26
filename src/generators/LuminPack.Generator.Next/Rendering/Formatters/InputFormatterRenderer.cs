using System;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders existing inline-element owners with the checked root's immutable element policy.</summary>
internal static class InputFormatterRenderer
{
    /// <summary>Reuses the original family renderer when a shared owner expands payload elements in place.</summary>
    /// <param name="set">The original shared owner catalog.</param>
    /// <param name="target">The requested readable owner name.</param>
    /// <param name="redirect">The requesting root's frozen input policy.</param>
    /// <returns>The read-only owner source, or null when this owner uses its published read body.</returns>
    internal static string? Render(SharedFormatterSet set, string target, InputRedirect redirect)
    {
        if (redirect.Limits.String != int.MaxValue && Matches("System.TimeZoneInfo", target))
            return TimeZoneInfoOwnerFile.RenderInputRead(set);
        if ((set.Options.CheckCultureInfo || redirect.Limits.String != int.MaxValue) && Matches(FormatterRegistry.CultureInfo, target))
            return CultureInfoOwnerFile.Render(set, GeneratedOperations.BinaryRead, checkInput: set.Options.CheckCultureInfo,
                allowCachedRecord: redirect.Limits.String == int.MaxValue);
        // General contracts take precedence over family specializations in the original publisher. Preserve that choice.
        foreach (FormatterModel owner in set.GeneralOwners ?? Array.Empty<FormatterModel>())
            if (owner.Definition != FormatterDefinitions.PayloadReference && Matches(owner.Type, target))
            {
                // Keep the element owner call so the enclosing policy can redirect it to its checked payload.
                if (owner.Definition == GenericIdentity.Nullable)
                    return ClosedGenericOwnerFile.Render(set, owner, GeneratedOperations.BinaryRead, allowFreshStruct: false);
                if (redirect.Limits.String != int.MaxValue && owner.Supports("ImmutableStringSetReader") &&
                    FormatterRegistry.FindSequence(owner.Definition) is { } immutableSet)
                    return ImmutableInterfaceOwnerFile.RenderInputRead(set, SequenceOwnerFact.ForScalar(immutableSet, owner.Type, "string"));
                if (redirect.Limits.String != int.MaxValue && owner.Supports("ReadPreparedFrozenStrings") &&
                    FormatterRegistry.FindSequence(owner.Definition) is { } frozenSet)
                    return FrozenSetOwnerFile.RenderInputRead(set, SequenceOwnerFact.ForScalar(frozenSet, owner.Type, "string"));
                if (owner.Supports("ReadPreparedFrozenPayload") && owner.Arguments[1].OrdinaryObject &&
                    FormatterRegistry.FindDictionary(owner.Type) is { } objectMap)
                {
                    var fact = new DictionaryOwnerFact(objectMap, owner.Type, owner.Arguments[0].Type, owner.Arguments[1].Type, contract: owner);
                    return FrozenDictionaryOwnerFile.RenderInputRead(set, fact);
                }
                if (redirect.Limits.String != int.MaxValue && owner.Supports("ReadPreparedFrozenMap") &&
                    FormatterRegistry.FindDictionary(owner.Type) is { } frozenMap)
                {
                    var fact = new DictionaryOwnerFact(frozenMap, owner.Type, owner.Arguments[0].Type, owner.Arguments[1].Type);
                    return FrozenDictionaryOwnerFile.RenderInputRead(set, fact);
                }
                if (redirect.Limits.String != int.MaxValue && owner.Supports("StringSetRefill") &&
                    FormatterRegistry.FindSequence(owner.Definition) is { } stringSet)
                    return CheckedSet(SequenceOwnerFact.ForScalar(stringSet, owner.Type, "string"));
                if (owner.Supports("PriorityStringBuild") && FormatterRegistry.FindDictionary(owner.Type) is { } queue)
                {
                    var fact = new DictionaryOwnerFact(queue, owner.Type, owner.Arguments[0].Type, owner.Arguments[1].Type);
                    return PriorityQueueOwnerFile.RenderInputRead(set, fact);
                }
                if ((owner.Supports("OrderedDictionaryValues") || owner.Supports("FreshStringMap")) &&
                    FormatterRegistry.FindDictionary(owner.Type) is { } rawMap)
                {
                    var fact = new DictionaryOwnerFact(rawMap, owner.Type, owner.Arguments[0].Type, owner.Arguments[1].Type);
                    return DictionaryOwnerFile.Render(set, fact, GeneratedOperations.BinaryRead, allowOrderedValues: false);
                }
                if (owner.Definition == "System.Collections.ObjectModel.ReadOnlyDictionary" &&
                    owner.Supports("StableReadOnlyDictionaryRead") && FormatterRegistry.FindDictionary(owner.Type) is { } wrapper)
                {
                    var fact = new DictionaryOwnerFact(wrapper, owner.Type, owner.Arguments[0].Type, owner.Arguments[1].Type);
                    return ReadOnlyDictionaryOwnerFile.RenderInputRead(set, fact);
                }
                if (owner.Definition == "System.Collections.Generic.SortedList" && owner.Supports("SeededSortedListKeys") &&
                    FormatterRegistry.FindDictionary(owner.Type) is { } sortedList)
                {
                    var fact = new DictionaryOwnerFact(sortedList, owner.Type, owner.Arguments[0].Type, owner.Arguments[1].Type);
                    return SortedListOwnerFile.RenderInputRead(set, fact);
                }
                if (set.Options.Net8 && owner.Definition == FormatterDefinitions.Array && owner.Rank == 1 &&
                    CheckedUnion(owner.Arguments[0]) is { } arrayItem)
                    return ContiguousOwnerFile.Render(set, owner, GeneratedOperations.BinaryRead, ContiguousShape.Array, arrayItem);
                if (set.Options.Net8 && owner.Definition == "System.Collections.Generic.List" &&
                    CheckedUnion(owner.Arguments[0]) is { } listItem)
                    return ContiguousOwnerFile.Render(set, owner, GeneratedOperations.BinaryRead, ContiguousShape.List, listItem);
                if (owner.Supports("FreshPayloadMap") && owner.Arguments[1].OrdinaryObject &&
                    FormatterRegistry.FindDictionary(owner.Type) is { } payloadMap)
                {
                    var fact = new DictionaryOwnerFact(payloadMap, owner.Type, owner.Arguments[0].Type,
                        owner.Arguments[1].Type, contract: owner);
                    return PayloadDictionaryOwnerFile.Render(set, fact, GeneratedOperations.BinaryRead, checkedUnion: null);
                }
                if (owner.Definition == "System.Collections.Generic.Dictionary" && CheckedUnion(owner.Arguments[1]) is { } value &&
                    FormatterRegistry.FindDictionary(owner.Type) is { } family)
                {
                    var fact = new DictionaryOwnerFact(family, owner.Type, owner.Arguments[0].Type,
                        owner.Arguments[1].Type, contract: owner);
                    return PayloadDictionaryOwnerFile.Render(set, fact, GeneratedOperations.BinaryRead, value);
                }
                return null;
            }
        foreach (SequenceOwnerFact fact in set.SequenceOwners ?? Array.Empty<SequenceOwnerFact>())
            if (Matches(fact.DeclaredType, target))
            {
                if (redirect.Limits.String != int.MaxValue && set.FindFormatter(fact.DeclaredType) is { } sequence)
                {
                    if (sequence.Supports("ImmutableStringSetReader"))
                        return ImmutableInterfaceOwnerFile.RenderInputRead(set, fact);
                    if (sequence.Supports("ReadPreparedFrozenStrings"))
                        return FrozenSetOwnerFile.RenderInputRead(set, fact);
                    if (sequence.Supports("StringSetRefill"))
                        return CheckedSet(fact);
                }
                if (fact.Element != null && fact.Family.Payload != null)
                    return fact.Family.Payload(set, fact.WithInput(redirect), GeneratedOperations.BinaryRead);
            }
        foreach (DictionaryOwnerFact fact in set.DictionaryOwners ?? Array.Empty<DictionaryOwnerFact>())
            if (Matches(fact.DeclaredType, target))
            {
                if (redirect.Limits.String != int.MaxValue && set.FindFormatter(fact.DeclaredType)?.Supports("ReadPreparedFrozenMap") == true)
                    return FrozenDictionaryOwnerFile.RenderInputRead(set, fact);
                if (set.FindFormatter(fact.DeclaredType)?.Supports("PriorityStringBuild") == true)
                    return PriorityQueueOwnerFile.RenderInputRead(set, fact);
                if (set.FindFormatter(fact.DeclaredType) is { } map &&
                    (map.Supports("OrderedDictionaryValues") || map.Supports("FreshStringMap")))
                    return DictionaryOwnerFile.Render(set, fact, GeneratedOperations.BinaryRead, allowOrderedValues: false);
                if (set.FindFormatter(fact.DeclaredType)?.Supports("StableReadOnlyDictionaryRead") == true)
                    return ReadOnlyDictionaryOwnerFile.RenderInputRead(set, fact);
                if (set.FindFormatter(fact.DeclaredType)?.Supports("SeededSortedListKeys") == true)
                    return SortedListOwnerFile.RenderInputRead(set, fact);
                if (fact.Element != null)
                {
                    var element = fact.Element.WithInput(redirect.Limits, fact.Element.Recursive, redirect);
                    var checkedFact = new DictionaryOwnerFact(fact.Family, fact.DeclaredType, fact.Key, fact.Value, element,
                        fact.ForwardedValue, fact.Contract);
                    return (fact.Family.Payload ?? fact.Family.Entries)(set, checkedFact, GeneratedOperations.BinaryRead);
                }
            }
        return null;

        string CheckedSet(SequenceOwnerFact fact) => fact.Family.Kind == CollectionKind.HashSet
            ? HashSetOwnerFile.RenderInputRead(set, fact)
            : InterfaceOwnerFile.RenderInputRead(set, fact);

        PayloadRenderModel? CheckedUnion(FormatterModel argument) =>
            argument.Definition != FormatterDefinitions.GenericUnion &&
            argument.Payload is UnionModel { Rejection: null } union && !union.Identity.IsGeneric &&
            RenderModelFactory.Create(union, set.Options, checkedUnionCopy: true) is { } model
                ? model.WithInput(redirect.Limits, recursive: false, redirect) : null;
    }

    /// <summary>Matches a catalog type using the publisher's exact readable owner identity.</summary>
    /// <param name="type">The original declared type spelling.</param>
    /// <param name="target">The requested owner identity.</param>
    /// <returns>Whether this fact publishes the requested owner.</returns>
    private static bool Matches(string type, string target) => ReadableTypeName.Of(GeneratedNames.PayloadKey(type)) == target;
}
