using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace LuminPack.SourceGenerator.Next.Analysis;
/// <summary>Captures optional formatter APIs as immutable names after validating their actual public signatures.</summary>
internal static class FormatterCapabilities
{
    /// <summary>Captures capabilities for one closed family independently of its rendering template.</summary>
    /// <param name = "compilation">The consuming compilation and its runtime references.</param>
    /// <param name = "type">The declared type or its source-ready spelling.</param>
    /// <param name = "modern">The modern used by this operation.</param>
    /// <param name = "unity">The unity used by this operation.</param>
    /// <returns>The normalized result of the operation.</returns>
    internal static string[] Capture(Compilation compilation, ITypeSymbol type, bool modern, bool unity)
    {
        var result = new List<string>();
        FormatterBuiltinCapabilities.Capture(compilation, type, result);
        if (type is IArrayTypeSymbol array)
        {
            ContiguousCapabilities(compilation, array.ElementType, result);
            if (modern && !unity && array.IsSZArray && array.ElementType is IArrayTypeSymbol { IsSZArray: true } row &&
                row.ElementType.SpecialType is SpecialType.System_Single or SpecialType.System_Double &&
                FormatterRuntimeTraits.HasJsonFloatingPointRows(compilation))
                result.Add("ReadJsonFloatingPointRows");
            if (modern && !unity && array.IsSZArray && array.ElementType.SpecialType == SpecialType.System_String)
            {
                JsonStringArrayCapabilities(compilation, array.ElementType, result);
                if (FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackJsonWriter", "WriteStringRun", array.ElementType))
                    result.Add("WriteJsonStringRun");
            }
            if (modern && !unity && array.IsSZArray && array.ElementType.IsReferenceType &&
                FormatterRuntimeTraits.HasStrictJsonProfile(compilation) &&
                PlainJsonElement(array.ElementType, new Dictionary<ITypeSymbol, bool>(SymbolEqualityComparer.Default)))
                result.Add("StageStrictJsonArray");
            if (modern && !unity && array.Rank == 1 && array.ElementType.IsReferenceType &&
                array.ElementType.SpecialType != SpecialType.System_String && FormatterConcurrentTraits.HasObjectWindow(compilation, set: false))
                result.Add("BinaryObjectWindow");
            if (array.Rank == 1 && array.ElementType.SpecialType == SpecialType.System_String &&
                FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackWriter", "WriteStrings", array.ElementType))
                result.Add("WriteArrayStrings");
            if (array.Rank > 1 && array.ElementType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T })
            {
                if (FormatterRuntimeTraits.HasFramedNullableSpanWriter(compilation))
                    result.Add("WriteFramedNullableSpan");
                if (modern && !unity && FormatterRuntimeTraits.HasReusableTaggedRectangle(compilation))
                    result.Add("ReadReusableTagged");
            }
            if (array.Rank > 1 && modern && !unity && FormatterRuntimeTraits.HasFramedNullableInt32Reader(compilation, array.ElementType))
                result.Add("ReadFramedNullableInt32s");
        }
        if (type is not INamedTypeSymbol { IsGenericType: true } named)
            return result.ToArray();
        string definition = named.OriginalDefinition.ContainingNamespace.ToDisplayString() + "." + named.Name;
        if (modern && !unity && named.TypeArguments.Length == 1 && named.TypeArguments[0].SpecialType == SpecialType.System_String)
        {
            if (FormatterConcurrentTraits.HasJsonStringElement(compilation))
                result.Add("JsonStringElement");
            bool listInterface = SequenceInterface(definition);
            if (definition == "System.Collections.Generic.List" || listInterface)
            {
                if (listInterface && FormatterRuntimeTraits.HasJsonStringArrayPrefix(compilation))
                    result.Add("MatchJsonStringArray");
                var text = named.TypeArguments[0];
                var list = listInterface ? compilation.GetTypeByMetadataName("System.Collections.Generic.List`1")?.Construct(text) : named;
                if (FormatterRuntimeTraits.HasJsonStringRunReader(compilation, list))
                    result.Add("ReadJsonStringRun");
                if (FormatterRuntimeTraits.HasJsonStringRunReader(compilation, list, existing: true, indexed: true))
                    result.Add("ReadExistingJsonStrings");
                if (listInterface && FormatterRuntimeTraits.HasJsonStringRunReader(compilation,
                        compilation.GetTypeByMetadataName("System.Span`1")?.Construct(text), existing: true))
                    result.Add("ReadExistingJsonStringArray");
                if (!listInterface && FormatterRuntimeTraits.HasStrictJsonProfile(compilation) && FormatterRuntimeTraits.HasJsonWriterOwner(compilation) &&
                    FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackJsonWriter", "WriteStringRun", text))
                    result.Add("WriteJsonStringRun");
            }
            else if (definition is "System.Collections.ObjectModel.Collection" or "System.Collections.ObjectModel.ObservableCollection" or
                "System.Collections.ObjectModel.ReadOnlyCollection" or "System.Collections.ObjectModel.ReadOnlyObservableCollection" or
                "System.Runtime.CompilerServices.ReadOnlyCollectionBuilder" or "System.Collections.Generic.LinkedList" or
                "System.Collections.Concurrent.ConcurrentQueue" or "System.Collections.Concurrent.ConcurrentBag" or
                "System.Collections.Generic.HashSet" or "System.Collections.Generic.ISet" or "System.Collections.Generic.IReadOnlySet" or
                "System.Collections.Generic.Queue" or "System.Collections.Generic.SortedSet")
            {
                if (FormatterRuntimeTraits.HasJsonStringLiteral(compilation))
                    result.Add("ReadJsonStringLiteral");
                if (definition is "System.Collections.Generic.Queue" or "System.Collections.Concurrent.ConcurrentQueue")
                {
                    var span = compilation.GetTypeByMetadataName("System.Span`1")?.Construct(named.TypeArguments[0]);
                    bool existing = definition == "System.Collections.Generic.Queue";
                    if (FormatterRuntimeTraits.HasJsonStringRunReader(compilation, span, existing))
                        result.Add(existing ? "ReadExistingJsonStringArray" : "ReadFreshJsonStringArray");
                }
            }
        }
        if (modern && !unity && named.TypeArguments.Length == 1 && named.TypeArguments[0].IsReferenceType &&
            named.TypeArguments[0].SpecialType != SpecialType.System_String && ObjectWindowSequence(definition) &&
            FormatterConcurrentTraits.HasObjectWindow(compilation, definition is "System.Collections.Generic.ISet" or "System.Collections.Generic.IReadOnlySet"))
            result.Add("BinaryObjectWindow");
        if (modern && !unity && definition is "System.Tuple" or "System.ValueTuple" or "System.Collections.Generic.KeyValuePair" &&
            named.TypeArguments.Count(argument => argument.SpecialType == SpecialType.System_String) == 1 &&
            FormatterRuntimeTraits.HasTextFieldAllocation(compilation))
        {
            result.Add("AllocateTextField");
            if (FormatterConcurrentTraits.HasTextFieldWriter(compilation))
                result.Add("WriteTextField");
        }
        if (modern && !unity && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
            named.TypeArguments[0].IsUnmanagedType)
        {
            if (FormatterRuntimeTraits.HasNativeNullablePayloadReader(compilation))
                result.Add("ReadNativeNullablePayload");
            if (FormatterConcurrentTraits.HasObjectWindow(compilation, set: false))
                result.Add("NullableRecordWindow");
        }
        if (definition == "System.Collections.Concurrent.ConcurrentQueue" && modern && !unity &&
            FormatterRuntimeTraits.HasFramedNullableInt32Reader(compilation, named.TypeArguments[0]))
            result.Add("ReadFramedNullableInt32s");
        if ((SequenceInterface(definition) || definition.StartsWith("System.Collections.Immutable.", StringComparison.Ordinal) ||
            definition is "System.Collections.Generic.Stack" or "System.Collections.Generic.SortedSet" or "System.Collections.Generic.LinkedList" or
                "System.Collections.Concurrent.ConcurrentStack" or "System.Collections.Concurrent.ConcurrentBag" or "System.Collections.Frozen.FrozenSet") &&
            FormatterRuntimeTraits.HasStaging(compilation))
            result.Add("CollectionStaging");
        if (definition is "System.Collections.Generic.HashSet" or "System.Collections.Generic.ISet" or "System.Collections.Generic.IReadOnlySet" &&
            named.TypeArguments[0].IsReferenceType && named.TypeArguments[0].SpecialType != SpecialType.System_String &&
            FormatterOrderedCollectionTraits.HasHashSetTraversal(compilation))
            result.Add("HashSetTraversal");
        if (definition == "System.Collections.Generic.HashSet" && modern && !unity &&
            FormatterOrderedCollectionTraits.HasHashSetTraversal(compilation))
            result.Add("JsonHashSetTraversal");
        if (definition is "System.Collections.Generic.Queue" or "System.Collections.Generic.Stack")
            FormatterOrderedCollectionTraits.Capture(compilation, named, definition == "System.Collections.Generic.Stack", result);
        if (definition == "System.Collections.Generic.Queue" && FormatterRuntimeTraits.HasJsonArrayCapacityHint(compilation))
            result.Add("QueueJsonCapacity");
        if (definition == "System.Collections.Generic.Queue" && modern && !unity &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            FormatterRuntimeTraits.HasStringSpanReader(compilation, named.TypeArguments[0]))
            result.Add("ReadQueueStrings");
        if (definition is "System.Collections.Generic.HashSet" or "System.Collections.Generic.ISet" or "System.Collections.Generic.IReadOnlySet" &&
            modern && !unity && named.TypeArguments[0].SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_String &&
            FormatterRuntimeTraits.HasJsonArrayCapacityHint(compilation))
            result.Add("HashSetJsonCapacity");
        if (definition == "System.Collections.Generic.LinkedList")
        {
            var element = named.TypeArguments[0];
            if (element.IsUnmanagedType && FormatterConcurrentTraits.HasBinaryRawPairWriter(compilation))
                result.Add("LinkedListRawWindow");
            bool text = element.SpecialType == SpecialType.System_String;
            if (modern && !unity && (text || element.IsUnmanagedType) &&
                FormatterConcurrentTraits.HasLinkedListRingWriter(compilation, named, text))
                result.Add("LinkedListRingWriter");
            if (modern && !unity && element.IsUnmanagedType &&
                FormatterRuntimeTraits.HasCollectionTransfer(compilation, named, "LuminPack.Code.LuminPackCollectionAccess",
                    "TryReadLinkedListRaw", "LuminPackReader", SpecialType.System_Boolean, takesCount: true))
                result.Add("LinkedListRingReader");
            if (element.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 &&
                FormatterRuntimeTraits.HasCollectionTransfer(compilation, named, "LuminPack.Code.LuminPackCollectionAccess",
                    "TryWriteIntegerLinkedListJson", "LuminPackJsonWriter", SpecialType.System_Boolean, takesCount: false))
                result.Add("LinkedListIntegerJson");
        }
        if (definition is "System.Collections.ObjectModel.Collection" or "System.Collections.ObjectModel.ObservableCollection" or
            "System.Collections.ObjectModel.ReadOnlyCollection" or "System.Collections.ObjectModel.ReadOnlyObservableCollection" or
            "System.Runtime.CompilerServices.ReadOnlyCollectionBuilder")
        {
            var element = named.TypeArguments[0];
            if (modern && !unity)
                CaptureIntegerRunReader(compilation, element, result);
            if (modern && !unity && definition is ("System.Collections.ObjectModel.ReadOnlyCollection" or
                "System.Collections.ObjectModel.ReadOnlyObservableCollection") && element.SpecialType == SpecialType.System_String &&
                FormatterRuntimeTraits.HasStringSpanReader(compilation, element))
                result.Add("ReadOnlyWrapperStrings");
            if (modern && !unity && definition is ("System.Collections.ObjectModel.ObservableCollection" or
                "System.Collections.ObjectModel.ReadOnlyObservableCollection") && element.IsUnmanagedType &&
                compilation.GetTypeByMetadataName("System.Collections.Generic.List`1") is { } listType &&
                FormatterRuntimeTraits.HasCollectionTransfer(compilation, listType, "LuminPack.Code.LuminPackMarshal",
                    "TryReadInitialListBlock", "LuminPackReader", SpecialType.System_Boolean, takesCount: true))
                result.Add("ReadInitialListBlock");
            if (definition == "System.Collections.ObjectModel.Collection" && FormatterRuntimeTraits.HasFixedCollectionBacking(compilation, named))
                result.Add("FixedCollectionBacking");
            if (definition == "System.Collections.ObjectModel.ReadOnlyCollection" && modern && !unity &&
                element.SpecialType != SpecialType.System_Boolean &&
                FormatterRuntimeTraits.HasCollectionTransfer(compilation, named, "LuminPack.Code.LuminPackCollectionAccess",
                    "TryReadArrayBackedWrapper", "LuminPackReader", SpecialType.System_Boolean, takesCount: true))
                result.Add("ReadArrayBackedWrapper");
            if (FormatterRuntimeTraits.HasJsonArrayCapacityHint(compilation))
                result.Add("WrapperJsonCapacity");
            if (definition == "System.Runtime.CompilerServices.ReadOnlyCollectionBuilder" && FormatterRuntimeTraits.HasBuilderTraversal(compilation, named))
                result.Add("WrapperBuilderTraversal");
            if (definition != "System.Runtime.CompilerServices.ReadOnlyCollectionBuilder" &&
                FormatterRuntimeTraits.HasSequenceStorage(compilation))
            {
                result.Add("WrapperJsonStorage");
                if (definition == "System.Collections.ObjectModel.ReadOnlyCollection" && modern && !unity &&
                    element.SpecialType == SpecialType.System_String)
                    result.Add("ReadOnlyCollectionJsonStringSeed");
                if (FormatterConcurrentTraits.HasBinaryRawPairWriter(compilation))
                    result.Add("WrapperArrayWrite");
            }
            if (element.SpecialType == SpecialType.System_String && FormatterRuntimeTraits.HasWrappedStringWriter(compilation))
                result.Add("WriteWrappedStrings");
            if (compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1") is { } enumerable)
            {
                if (element.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 &&
                    FormatterRuntimeTraits.HasCollectionTransfer(compilation, enumerable, "LuminPack.Code.LuminPackCollectionAccess",
                        "TryWriteWrappedIntegers", "LuminPackJsonWriter", SpecialType.System_Boolean, takesCount: false))
                    result.Add("WriteWrappedIntegers");
            }
        }
        if (definition is "System.Collections.ObjectModel.ObservableCollection" or "System.Collections.ObjectModel.ReadOnlyObservableCollection")
        {
            if (FormatterRuntimeTraits.HasObservableAppend(compilation))
                result.Add("AppendObservable");
        }
        if (definition == "System.Collections.ObjectModel.ObservableCollection" && FormatterRuntimeTraits.HasUnobservedObservableList(compilation))
            result.Add("UnobservedObservableList");
        if (modern && !unity && definition == "System.Collections.ObjectModel.ObservableCollection" &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            FormatterRuntimeTraits.HasStringSpanReader(compilation, named.TypeArguments[0]))
            result.Add("ReadObservableStrings");
        if (modern && !unity && definition == "System.Runtime.CompilerServices.ReadOnlyCollectionBuilder" &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            FormatterRuntimeTraits.HasStringSpanReader(compilation, named.TypeArguments[0]))
            result.Add("ReadBuilderStrings");
        if (modern && !unity && named.TypeArguments.Length == 1 && named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            (definition == "System.Collections.ObjectModel.ObservableCollection" && result.Contains("UnobservedObservableList") &&
                    FormatterRuntimeTraits.HasStaging(compilation) ||
                definition == "System.Collections.ObjectModel.Collection" && result.Contains("WrapperJsonStorage") ||
                definition == "System.Runtime.CompilerServices.ReadOnlyCollectionBuilder"))
            result.Add("MutableWrapperStrings");
        if (definition == "System.Collections.ObjectModel.ReadOnlyDictionary" && modern && !unity &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            named.TypeArguments[1].SpecialType is SpecialType.System_Int32 or SpecialType.System_String &&
            FormatterRuntimeTraits.HasStableReadOnlyDictionaryRead(compilation, named))
            result.Add("StableReadOnlyDictionaryRead");
        if (definition == "System.Collections.ObjectModel.ReadOnlyDictionary" && modern && !unity &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            (named.TypeArguments[1].IsReferenceType || named.TypeArguments[1].IsUnmanagedType) &&
            FormatterRuntimeTraits.HasReadOnlyStringDictionaryStorage(compilation, named) &&
            FormatterConcurrentTraits.HasBinaryTextPairWriter(compilation))
            result.Add("ReadOnlyStringDictionaryStorage");
        if (definition == "System.Collections.ObjectModel.ReadOnlyDictionary" && modern && !unity &&
            named.TypeArguments.Any(type => type.SpecialType == SpecialType.System_String) &&
            named.TypeArguments.All(type => type.SpecialType == SpecialType.System_String ||
                type.TypeKind != TypeKind.Enum && RawCallbackFreeSetElement(type)))
            result.Add("ReadOnlyJsonStrings");
        bool propertyMap = modern && !unity && definition is "System.Collections.Generic.Dictionary" or "System.Collections.Generic.IDictionary" or
            "System.Collections.Generic.IReadOnlyDictionary" or "System.Collections.ObjectModel.ReadOnlyDictionary" or
            "System.Collections.Generic.SortedDictionary" or "System.Collections.Generic.SortedList" or
            "System.Collections.Immutable.ImmutableDictionary" or "System.Collections.Immutable.ImmutableSortedDictionary" or
            "System.Collections.Immutable.IImmutableDictionary" or "System.Collections.Frozen.FrozenDictionary" or
            "System.Collections.Concurrent.ConcurrentDictionary";
        if (propertyMap && (named.TypeArguments[0].SpecialType == SpecialType.System_String || IsJsonInteger(named.TypeArguments[0])) &&
            definition is "System.Collections.Generic.Dictionary" or "System.Collections.Generic.IDictionary" or
                "System.Collections.Generic.IReadOnlyDictionary" or "System.Collections.ObjectModel.ReadOnlyDictionary" &&
            FormatterConcurrentTraits.HasJsonDictionaryEntries(compilation))
            result.Add("JsonDictionaryEntries");
        if (propertyMap && named.TypeArguments[0].SpecialType == SpecialType.System_String)
        {
            if (FormatterConcurrentTraits.HasJsonStringKeyProperty(compilation, named.TypeArguments[1]))
                result.Add("JsonStringKeyProperty");
            if (FormatterConcurrentTraits.HasJsonDictionaryProperty(compilation, pair: false))
                result.Add("JsonDictionaryKey");
            if (named.TypeArguments[1].SpecialType == SpecialType.System_String &&
                FormatterConcurrentTraits.HasJsonDictionaryProperty(compilation, pair: true))
                result.Add("JsonTextProperty");
        }
        if (propertyMap && IsJsonInteger(named.TypeArguments[0]))
        {
            if (FormatterRuntimeTraits.HasJsonIntegerProperty(compilation, compact: true))
                result.Add("JsonCompactIntegerProperties");
            if (FormatterRuntimeTraits.HasJsonIntegerProperty(compilation, compact: false))
                result.Add("JsonIntegerProperties");
            var value = named.TypeArguments[1];
            bool text = value.SpecialType == SpecialType.System_String;
            if ((text || IsJsonInteger(value)) && FormatterConcurrentTraits.HasJsonIntegerPropertyWriter(compilation, pair: true, text: text))
                result.Add("JsonIntegerKeyProperty");
            else if (FormatterConcurrentTraits.HasJsonIntegerPropertyWriter(compilation, pair: false))
                result.Add("JsonIntegerPropertyName");
            bool mutable = definition is "System.Collections.Generic.Dictionary" or "System.Collections.Generic.IDictionary" or
                "System.Collections.Generic.IReadOnlyDictionary";
            bool scalar = value.TypeKind != TypeKind.Enum && RawCallbackFreeSetElement(value) &&
                value.SpecialType is not (SpecialType.System_IntPtr or SpecialType.System_UIntPtr);
            if (scalar || value.SpecialType == SpecialType.System_String)
            {
                if ((mutable || definition is "System.Collections.ObjectModel.ReadOnlyDictionary" or "System.Collections.Generic.SortedList") &&
                    FormatterRuntimeTraits.HasJsonCapacityHint(compilation, "GetObjectCapacityHint"))
                    result.Add("JsonObjectCapacity");
                if ((mutable || definition == "System.Collections.ObjectModel.ReadOnlyDictionary") &&
                    result.Contains("JsonObjectCapacity") && result.Contains("JsonCompactIntegerProperties") &&
                    FormatterConcurrentTraits.HasJsonIntegerPrefix(compilation))
                    result.Add("JsonIntegerPrefix");
                if (mutable && FormatterRuntimeTraits.HasStrictJsonProfile(compilation) &&
                    compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2") is { } dictionaryType &&
                    (scalar || FormatterConcurrentTraits.HasDictionaryView(compilation, dictionaryType, "TryGetDenseDictionaryView")))
                {
                    if (FormatterConcurrentTraits.HasStagedKeyCommit(compilation, dictionaryType, "TryCommitStableIntegerKeys"))
                        result.Add("JsonStableIntegerKeys");
                    if (FormatterConcurrentTraits.HasStagedKeyCommit(compilation, dictionaryType, "TryPopulateJsonIntegerKeys"))
                        result.Add("JsonPopulateIntegerKeys");
                }
            }
        }
        if (modern && !unity && definition is "System.Collections.Generic.Dictionary" or "System.Collections.Generic.IDictionary" or
            "System.Collections.Generic.IReadOnlyDictionary" or "System.Collections.ObjectModel.ReadOnlyDictionary" or
            "System.Collections.Generic.SortedList" && named.TypeArguments[0].SpecialType == SpecialType.System_String)
        {
            var value = named.TypeArguments[1];
            bool flat = value.SpecialType == SpecialType.System_String || value.TypeKind != TypeKind.Enum && RawCallbackFreeSetElement(value);
            if (FormatterRuntimeTraits.HasCompactJsonProperty(compilation))
                result.Add("JsonCompactProperties");
            if (flat && FormatterRuntimeTraits.HasJsonCapacityHint(compilation, "GetObjectCapacityHint"))
                result.Add("JsonObjectCapacity");
            if (definition != "System.Collections.Generic.SortedList" &&
                compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2") is { } mutableMap)
            {
                bool direct = flat && value.SpecialType is not (SpecialType.System_IntPtr or SpecialType.System_UIntPtr);
                if (direct && FormatterConcurrentTraits.HasJsonStringMapReader(compilation, mutableMap, prepared: true))
                    result.Add("PreparedJsonStringMap");
                if (definition != "System.Collections.ObjectModel.ReadOnlyDictionary" &&
                    FormatterConcurrentTraits.HasStagedKeyCommit(compilation, mutableMap))
                {
                    result.Add("JsonStableKeys");
                    if (flat)
                        result.Add("JsonPositionalPairs");
                    if (direct && FormatterConcurrentTraits.HasJsonStringMapReader(compilation, mutableMap))
                        result.Add("JsonStringMapRefill");
                }
            }
        }
        if (definition == "System.Collections.Generic.PriorityQueue" && FormatterOrderedCollectionTraits.HasPriorityTraversal(compilation, named))
        {
            result.Add("PriorityQueueTraversal");
            if (named.TypeArguments[0].SpecialType == SpecialType.System_String && named.TypeArguments[1].SpecialType == SpecialType.System_Int32)
                result.Add("PriorityQueueStringReuse");
            if (modern && !unity && named.TypeArguments[0].SpecialType == SpecialType.System_String &&
                named.TypeArguments[1].SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 or
                    SpecialType.System_UInt32 or SpecialType.System_UInt64 or SpecialType.System_Single or SpecialType.System_Double &&
                FormatterOrderedCollectionTraits.HasPriorityStringRefill(compilation, named))
            {
                result.Add("PriorityStringSlots");
                if (FormatterOrderedCollectionTraits.HasPriorityStringTransfer(compilation, named, write: false))
                    result.Add("PriorityStringBuild");
            }
            if (result.Contains("PriorityStringSlots") &&
                FormatterOrderedCollectionTraits.HasPriorityStringTransfer(compilation, named, write: true))
                result.Add("PriorityUtf16Pair");
            if (FormatterOrderedCollectionTraits.HasPriorityReader(compilation, named))
                result.Add("ReadPriorityQueueStorage");
            if (FormatterOrderedCollectionTraits.HasPriorityWriter(compilation, named))
                result.Add("WritePriorityQueueStorage");
            if ((named.TypeArguments[0].SpecialType == SpecialType.System_String || named.TypeArguments[1].SpecialType == SpecialType.System_String) &&
                FormatterRuntimeTraits.HasJsonArrayCapacityHint(compilation))
                result.Add("PriorityJsonCapacity");
            if (FormatterConcurrentTraits.HasJsonIntegerPairs(compilation))
                result.Add("JsonIntegerPair");
        }
        if (definition is "System.Collections.Generic.List" or "System.Memory" or "System.ReadOnlyMemory" or
            "System.ArraySegment" or "System.Buffers.ReadOnlySequence" or "System.Collections.Immutable.ImmutableArray")
            ContiguousCapabilities(compilation, named.TypeArguments[0], result);
        if (definition == "System.Memory" && modern && !unity && FormatterRuntimeTraits.HasMemoryStorageInitializer(compilation))
            result.Add("InitializeMemoryStorage");
        if (definition == "System.Buffers.ReadOnlySequence" && named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackWriter", "WriteCheckedStrings", named.TypeArguments[0]))
            result.Add("WriteCheckedStringSpan");
        if (definition.StartsWith("System.Collections.Immutable.", StringComparison.Ordinal))
        {
            string concrete = named.Name.StartsWith("IImmutable", StringComparison.Ordinal) ? named.Name.Substring(1) : named.Name;
            if (modern && !unity && named.TypeArguments[0].SpecialType == SpecialType.System_String &&
                concrete is "ImmutableList" or "ImmutableStack" or "ImmutableQueue" or
                    "ImmutableHashSet" or "ImmutableSet" or "ImmutableSortedSet")
            {
                if (FormatterRuntimeTraits.HasJsonStringLiteral(compilation))
                    result.Add("ReadJsonStringLiteral");
                if (FormatterRuntimeTraits.HasStrictJsonProfile(compilation))
                    result.Add("StrictJsonTextCandidate");
                bool chain = concrete is "ImmutableStack" or "ImmutableQueue";
                if (FormatterRuntimeTraits.HasMatchingJsonStrings(compilation, chain))
                    result.Add(chain ? "MatchJsonStack" : "MatchJsonSpan");
                var span = compilation.GetTypeByMetadataName("System.Span`1")?.Construct(named.TypeArguments[0]);
                if (FormatterRuntimeTraits.HasJsonStringRunReader(compilation, span) &&
                    (chain || FormatterRuntimeTraits.HasJsonStringRunReader(compilation, span, existing: true)))
                    result.Add("ReadJsonTextSuffix");
                if (concrete == "ImmutableQueue" && FormatterImmutableTraits.HasTextQueueFactory(compilation))
                    result.Add("ImmutableTextQueueConstruction");
            }
            if (concrete == "ImmutableList" && modern && !unity &&
                named.TypeArguments[0].SpecialType == SpecialType.System_String &&
                FormatterRuntimeTraits.HasStringSpanReader(compilation, named.TypeArguments[0]))
                result.Add("ReadImmutableListStrings");
            if (concrete == "ImmutableArray" && modern && !unity && named.TypeArguments[0].SpecialType == SpecialType.System_String)
            {
                JsonStringArrayCapabilities(compilation, named.TypeArguments[0], result);
                if (FormatterRuntimeTraits.HasStrictJsonProfile(compilation))
                    result.Add("StrictJsonTextCandidate");
                if (FormatterImmutableTraits.HasChangedStrings(compilation))
                    result.Add("ReadChangedUtf16LengthStrings");
            }
            if (concrete == "ImmutableArray" && modern && !unity && named.TypeArguments[0].IsUnmanagedType &&
                named.TypeArguments[0].OriginalDefinition.SpecialType != SpecialType.System_Nullable_T &&
                FormatterImmutableTraits.HasRawArrayReader(compilation))
            {
                result.Add("ReadRawImmutableArray");
                if (FormatterImmutableTraits.HasRawArrayReader(compilation, reuse: true))
                    result.Add("ReuseRawImmutableArray");
            }
            if (concrete == "ImmutableSet")
                concrete = "ImmutableHashSet";
            if (modern && !unity && (concrete is "ImmutableList" or "ImmutableQueue" or "ImmutableStack" or "ImmutableHashSet" or
                "ImmutableSortedSet" or "ImmutableDictionary" or "ImmutableSortedDictionary") &&
                named.TypeArguments.All(argument => CanCompareImmutableBytes(compilation, argument)))
                result.Add("ImmutableScalarPayload");
            if (concrete is ("ImmutableQueue" or "ImmutableStack") && result.Contains("ImmutableScalarPayload") &&
                FormatterImmutableTraits.HasSpanFactory(compilation, concrete))
            {
                result.Add("ImmutableFrontConstruction");
                if (concrete == "ImmutableQueue" && FormatterImmutableTraits.HasQueueRewrap(compilation))
                    result.Add("ImmutableQueueRewrap");
            }
            if (definition == "System.Collections.Immutable.ImmutableSortedSet" && result.Contains("ImmutableScalarPayload") &&
                FormatterImmutableTraits.HasSetReplacement(compilation))
                result.Add("ImmutableSetReplacement");
            if (definition == "System.Collections.Immutable.ImmutableSortedSet" && result.Contains("ImmutableScalarPayload") &&
                named.TypeArguments[0].SpecialType is (SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Char or
                    SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or
                    SpecialType.System_Single) && FormatterImmutableTraits.HasSpanFactory(compilation, concrete))
                result.Add("ImmutableOrderedBlock");
            if (named.Arity == 1 && result.Contains("ImmutableScalarPayload"))
                CaptureIntegerRunReader(compilation, named.TypeArguments[0], result);
            if (modern && !unity && (concrete is "ImmutableDictionary" or "ImmutableSortedDictionary") &&
                named.TypeArguments.All(argument => argument.SpecialType == SpecialType.System_String ||
                    argument.TypeKind != TypeKind.Enum && RawCallbackFreeSetElement(argument) &&
                    argument.SpecialType is not (SpecialType.System_Single or SpecialType.System_Double)))
            {
                if (named.TypeArguments.Any(argument => argument.SpecialType == SpecialType.System_String))
                    result.Add("ImmutableTextPairs");
                if (concrete == "ImmutableDictionary" && named.TypeArguments[0].SpecialType == SpecialType.System_String &&
                    FormatterImmutableTraits.HasSeededDictionaryFactory(compilation))
                    result.Add("SeededImmutableDictionary");
                if (result.Contains("CollectionStaging") && FormatterImmutableTraits.HasStagedDictionaryFactory(compilation, concrete, json: true))
                {
                    result.Add("JsonImmutableMap");
                    if (concrete == "ImmutableDictionary" && named.TypeArguments[0].SpecialType == SpecialType.System_String &&
                        FormatterImmutableTraits.HasSeededDictionaryFactory(compilation, json: true))
                        result.Add("SeededJsonImmutableDictionary");
                }
            }
            if (modern && !unity && concrete == "ImmutableDictionary" && named.TypeArguments[0].SpecialType == SpecialType.System_String &&
                named.TypeArguments[1].IsReferenceType && named.TypeArguments[1].SpecialType != SpecialType.System_String &&
                FormatterImmutableTraits.HasStringDictionaryReader(compilation))
                result.Add("ImmutableStringDictionaryReader");
            if (definition == "System.Collections.Immutable.ImmutableDictionary" &&
                !FormatterImmutableTraits.HasStagedDictionaryFactory(compilation))
                result.Add("ImmutableDictionaryBuilderFallback");
            if (definition == "System.Collections.Immutable.IImmutableDictionary" &&
                (result.Contains("ImmutableScalarPayload") || result.Contains("ImmutableTextPairs")) &&
                FormatterImmutableTraits.HasStagedDictionaryFactory(compilation))
                result.Add("ImmutableDictionaryConstruction");
            if (concrete.StartsWith("Immutable", StringComparison.Ordinal) && FormatterImmutableTraits.Available(compilation, concrete.Substring(9), named.Arity))
                result.Add("ImmutableBuilder");
            if (concrete is "ImmutableQueue" or "ImmutableList" && FormatterRuntimeTraits.CanCreateImmutableSequenceFromSpan(compilation, concrete))
            {
                result.Add("ImmutableSpan");
                if (concrete == "ImmutableList" && modern && !unity && FormatterImmutableTraits.HasStagedFactory(compilation,
                    concrete, "CreateImmutableList"))
                    result.Add("ImmutableListConstruction");
                if (definition == "System.Collections.Immutable.ImmutableList" && result.Contains("ImmutableScalarPayload") &&
                    FormatterImmutableTraits.HasSpanFactory(compilation, concrete))
                    result.Add("ImmutableListSpanConstruction");
                if (definition is "System.Collections.Immutable.ImmutableList" or "System.Collections.Immutable.ImmutableQueue" &&
                    named.TypeArguments[0] is
                    { IsUnmanagedType: true, SpecialType: not (SpecialType.None or SpecialType.System_Boolean) } &&
                    FormatterImmutableTraits.HasSmallNativeSpanReader(compilation))
                    result.Add(concrete + "SmallNativeRead");
                if (concrete == "ImmutableQueue" && modern && !unity && FormatterImmutableTraits.HasStagedFactory(compilation,
                    concrete, "CreateImmutableQueue", "LuminPack.Code.LuminPackCollectionAccess"))
                    result.Add("ImmutableQueueConstruction");
            }
            if (concrete is "ImmutableStack" or "ImmutableQueue" && modern && !unity &&
                named.TypeArguments[0].SpecialType == SpecialType.System_String && FormatterImmutableTraits.HasStringStackWriter(compilation))
                result.Add("ImmutableStringStackCursor");
            if (concrete is "ImmutableStack" or "ImmutableQueue" && modern && !unity && FormatterImmutableTraits.HasStackItem(compilation))
                result.Add("ImmutableJsonStackItem");
            if (concrete == "ImmutableQueue" && FormatterImmutableTraits.HasQueueTraversal(compilation))
            {
                result.Add("ImmutableQueueTraversal");
                ContiguousCapabilities(compilation, named.TypeArguments[0], result);
                if (FormatterConcurrentTraits.HasBinaryRawPairWriter(compilation))
                    result.Add("ImmutableQueueRawWindow");
            }
            if (concrete is "ImmutableStack" or "ImmutableQueue" &&
                modern && !unity && named.TypeArguments[0].IsUnmanagedType && FormatterConcurrentTraits.HasRawCollectionWriter(compilation,
                    "WriteImmutableRawStack", "System.Collections.Immutable.ImmutableStack`1", SpecialType.System_Int32, checksCapacity: true))
            {
                result.Add("BoundedImmutableRawStack");
                if ((concrete == "ImmutableStack" || result.Contains("ImmutableQueueTraversal")) &&
                    compilation.GetTypeByMetadataName("System.Collections.Immutable.I" + concrete + "`1") is { } contract &&
                    FormatterRuntimeTraits.HasRawRecordWriter(compilation, contract, "TryAllocateImmutableRecord"))
                    result.Add("ImmutableRawRecord");
            }
            if (definition == "System.Collections.Immutable.ImmutableList" && FormatterImmutableTraits.HasRawListWriter(compilation))
                result.Add("ImmutableRawListWrite");
            if (concrete == "ImmutableList" && FormatterImmutableTraits.HasTreeCopy(compilation, concrete, 1))
            {
                result.Add("CopyImmutableListTree");
                ContiguousCapabilities(compilation, named.TypeArguments[0], result);
                if (FormatterImmutableTraits.HasRawListWriter(compilation))
                    result.Add("WriteRawImmutableList");
            }
            if (definition is "System.Collections.Immutable.IImmutableSet" or "System.Collections.Immutable.ImmutableHashSet" or
                "System.Collections.Immutable.ImmutableSortedSet" or "System.Collections.Immutable.IImmutableDictionary" or
                "System.Collections.Immutable.ImmutableDictionary" or "System.Collections.Immutable.ImmutableSortedDictionary")
            {
                string hash = named.Arity == 1 ? "ImmutableHashSet" : "ImmutableDictionary";
                string sorted = named.Arity == 1 ? "ImmutableSortedSet" : "ImmutableSortedDictionary";
                if ((concrete == hash || named.Name.StartsWith("IImmutable", StringComparison.Ordinal)) &&
                    FormatterImmutableTraits.HasTreeCopy(compilation, hash, named.Arity))
                    result.Add("CopyImmutableHashTree");
                if ((concrete == sorted || named.Name.StartsWith("IImmutable", StringComparison.Ordinal)) &&
                    FormatterImmutableTraits.HasTreeCopy(compilation, sorted, named.Arity))
                    result.Add("CopyImmutableSortedTree");
                if (named.Arity == 2 && modern && !unity &&
                    named.TypeArguments.All(argument => argument.SpecialType == SpecialType.System_String) &&
                    FormatterImmutableTraits.HasBinaryStringPairPrefix(compilation))
                    result.Add("BinaryStringPairPrefix");
                if (named.Arity == 1)
                {
                    if (concrete == "ImmutableHashSet" && named.TypeArguments[0].SpecialType == SpecialType.System_String &&
                        FormatterRuntimeTraits.HasStringSpanReader(compilation, named.TypeArguments[0]))
                        result.Add("ReadSetStringTail");
                    if (concrete == "ImmutableSortedSet" && named.TypeArguments[0].IsUnmanagedType && FormatterImmutableTraits.HasRawSetMatch(compilation, named))
                        result.Add("MatchRawSet");
                    ContiguousCapabilities(compilation, named.TypeArguments[0], result);
                    foreach (string family in new[] { hash, sorted })
                        if (compilation.GetTypeByMetadataName("System.Collections.Immutable." + family + "`1") is { } tree &&
                            FormatterImmutableTraits.HasRawTreeWriter(compilation, tree))
                            result.Add("WriteRaw" + family);
                }
            }
            var element = named.TypeArguments[0];
            bool frameworkElement = SymbolEqualityComparer.Default.Equals(element.ContainingAssembly,
                compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly) &&
                (element.SpecialType == SpecialType.System_String || CallbackFree(element));
            if (frameworkElement && (concrete is "ImmutableHashSet" or "ImmutableSortedSet"))
            {
                if (concrete == "ImmutableHashSet" &&
                    FormatterImmutableTraits.HasStagedFactory(compilation, concrete, "CreateFrameworkImmutableHashSet"))
                {
                    result.Add("BuildFrameworkImmutableHashSet");
                    if (modern && !unity && element.SpecialType == SpecialType.System_String &&
                        FormatterImmutableTraits.HasStringSetReader(compilation))
                        result.Add("ImmutableStringSetReader");
                }
                if (concrete == "ImmutableSortedSet" &&
                    FormatterImmutableTraits.HasStagedFactory(compilation, concrete, "CreateOrderedSetIfSupported"))
                    result.Add("BuildOrderedImmutableSortedSet");
            }
            if (definition == "System.Collections.Immutable.ImmutableSortedSet" &&
                FormatterImmutableTraits.HasStagedFactory(compilation, concrete, "CreateImmutableSortedSet"))
                result.Add("BuildBinaryImmutableSortedSet");
            if (definition == "System.Collections.Immutable.ImmutableHashSet" &&
                FormatterImmutableTraits.HasStagedFactory(compilation, concrete, "CreateImmutableHashSet"))
                result.Add("BuildBinaryImmutableHashSet");
            if (modern && !unity && concrete == "ImmutableHashSet" &&
                FormatterImmutableTraits.IsIdentityHashElement(compilation, element) &&
                FormatterImmutableTraits.HasIdentityHashSetFactory(compilation))
                result.Add("BuildIdentityImmutableHashSet");
            if (element.SpecialType == SpecialType.System_String &&
                FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackWriter", "WriteStrings", element))
                result.Add("ImmutableStringRun");
        }

        if (definition == "System.Collections.Immutable.ImmutableDictionary" &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String && named.TypeArguments[1].SpecialType == SpecialType.System_Int32 &&
            FormatterImmutableTraits.HasTreeCopy(compilation, "ImmutableDictionary", 2) &&
            FormatterRuntimeTraits.HasEnumeratedStringKeyCheck(compilation))
            result.Add("SeedImmutableStringKeys");
        if (definition == "System.Collections.Generic.Dictionary" && named.TypeArguments[0].SpecialType == SpecialType.System_String)
        {
            if (FormatterRuntimeTraits.HasEnumeratedStringKeyCheck(compilation))
                result.Add("EnumeratedStringKey");
            if (modern && !unity && FormatterConcurrentTraits.HasStagedKeyCommit(compilation, named.OriginalDefinition) &&
                FormatterConcurrentTraits.HasDictionaryView(compilation, named.OriginalDefinition, "TryGetDenseDictionaryView"))
                result.Add("StableStringKeyCommit");
            if (result.Contains("StableStringKeyCommit") && CanCompareImmutableBytes(compilation, named.TypeArguments[1]) &&
                FormatterConcurrentTraits.HasOrderedDictionaryReader(compilation, named.OriginalDefinition))
                result.Add("OrderedDictionaryValues");
            if (modern && !unity && (named.TypeArguments[1].SpecialType == SpecialType.System_String ||
                CanCompareImmutableBytes(compilation, named.TypeArguments[1])) &&
                FormatterConcurrentTraits.HasStringMapReader(compilation, named.OriginalDefinition))
                result.Add("FreshStringMap");
            if (modern && !unity && named.TypeArguments[1] is INamedTypeSymbol { IsSealed: true, TypeKind: TypeKind.Class } record &&
                TypeModelFactory.IsPackable(record) && !TypeModelFactory.TracksReferences(record))
            {
                if (FormatterConcurrentTraits.HasPayloadMapReader(compilation, named.OriginalDefinition))
                    result.Add("FreshPayloadMap");
                if (FormatterConcurrentTraits.HasPayloadMapReader(compilation, named.OriginalDefinition, json: true))
                    result.Add("FreshJsonPayloadMap");
            }
        }
        if (definition == "System.Collections.Generic.Dictionary" && modern && !unity && CallbackFree(named.TypeArguments[0]))
        {
            if (FormatterConcurrentTraits.HasDictionaryComparer(compilation))
                result.Add("StoredDictionaryComparer");
            ITypeSymbol value = named.TypeArguments[1];
            if (value.SpecialType == SpecialType.System_String || CallbackFree(value))
                result.Add("DictionaryScalarSlots");
            else if (Leaf(value, compilation))
            {
                result.Add("DictionaryLeafSlots");
                if (SupportsDensePrefix(compilation, named.OriginalDefinition))
                    result.Add("DenseLeafPrefix");
            }
            else if (value is INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: true, IsGenericType: false } root)
            {
                // As the original slot plan, an abstract class Union root refills its existing exact fixed cases in place; the
                // slot emitter selects those cases and every other value takes the staged continuation.
                var cases = root.GetAttributes().Where(attribute => attribute.AttributeClass?.ToDisplayString() == "LuminPack.Attribute.LuminPackUnionAttribute").ToArray();
                if (cases.Any(attribute => attribute.ConstructorArguments.Length >= 2 && attribute.ConstructorArguments[0].Value is ushort id && id < 250 && attribute.ConstructorArguments[1].Value is INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false, IsGenericType: false }))
                {
                    result.Add("DictionaryUnionSlots");
                    if (SupportsDensePrefix(compilation, named.OriginalDefinition))
                        result.Add("DenseUnionPrefix");
                }
            }
        }

        if (SequenceInterface(definition) || definition is "System.Collections.Generic.Queue" or "System.Collections.Generic.Stack" or
            "System.Collections.Generic.LinkedList" or "System.Collections.Generic.HashSet" or "System.Collections.Generic.ISet" or
            "System.Collections.Generic.IReadOnlySet" or "System.Collections.Concurrent.ConcurrentBag" or
            "System.Collections.Concurrent.ConcurrentQueue" or "System.Collections.Concurrent.ConcurrentStack" or
            "System.Collections.Concurrent.BlockingCollection")
            CaptureIntegerRunReader(compilation, named.TypeArguments[0], result);
        if (modern && !unity && (definition == "System.Collections.Generic.List" || SequenceInterface(definition)) &&
            (result.Contains("ReadJsonIntegerRun") || result.Contains("ReadJsonPrimitiveRun") || result.Contains("ReadJsonFloatingPointRun")) &&
            FormatterRuntimeTraits.HasJsonListCommit(compilation))
            result.Add("JsonListCommit");
        if (SequenceInterface(definition))
        {
            if (FormatterRuntimeTraits.HasJsonArrayCapacityHint(compilation))
                result.Add("InterfaceJsonCapacity");
            ITypeSymbol element = named.TypeArguments[0];
            if (element.SpecialType == SpecialType.System_String)
            {
                if (FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackWriter", "WriteStrings", element))
                    result.Add("WriteInterfaceStrings");
                if (FormatterRuntimeTraits.HasStringSpanReader(compilation, element))
                    result.Add("ReadInterfaceStrings");
                if (FormatterRuntimeTraits.HasWrappedStringWriter(compilation))
                    result.Add("WriteWrappedStrings");
            }
            if (FormatterRuntimeTraits.HasSequenceStorage(compilation))
                result.Add("InterfaceWrapperStorage");
            bool ordinary = element is INamedTypeSymbol { TypeKind: TypeKind.Class } payload && TypeModelFactory.IsPackable(payload) &&
                TypeModelFactory.GenerationMode(payload) == TypeModelFactory.PayloadGeneration.Default &&
                !payload.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == "LuminPack.Attribute.LuminPackUnionAttribute");
            if (element.SpecialType == SpecialType.System_String || element.IsUnmanagedType && (element.SpecialType != SpecialType.None || Rendering.Formatters.FrameworkScalarBody.Contains(element.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))) || ordinary)
                result.Add("InterfaceTargetReuse");
        }
        if (definition is "System.Linq.IGrouping" or "System.Linq.ILookup" && FormatterRuntimeTraits.HasStaging(compilation) &&
            compilation.GetTypeByMetadataName("System.Linq.IGrouping`2") is { } grouping &&
            FormatterRuntimeTraits.HasFrameworkGroupingCopy(compilation, grouping) &&
            (named.TypeArguments[1].SpecialType != SpecialType.System_String ||
                FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackWriter", "WriteStrings", named.TypeArguments[1])))
        {
            result.Add("CopyFrameworkGrouping");
            // An implicit grouping synthesized for a lookup inherits the lookup capabilities.
            if (modern && !unity && FormatterRuntimeTraits.HasFrameworkTraversal(compilation, grouping, lookup: false))
            {
                result.Add("FrameworkGroupingSpan");
                var element = named.TypeArguments[1];
                if (element.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 &&
                    FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackJsonWriter", "WriteIntegerRun", element, withCaptureOrder: true))
                    result.Add("JsonIntegerRun");
            }
        }
        if (definition == "System.Linq.ILookup" &&
            (!named.TypeArguments[0].IsValueType || named.TypeArguments[0] is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T }) &&
            FormatterRuntimeTraits.CanCreateLookupWithNullKey(compilation))
            result.Add("CreateLookupWithNullKey");
        if (definition is "System.Linq.IGrouping" or "System.Linq.ILookup" && FormatterRuntimeTraits.HasDirectGroupingStorage(compilation))
            result.Add("DirectGroupingStorage");
        if (definition == "System.Linq.ILookup" && FormatterRuntimeTraits.CanEnumerateLookupEntries(compilation))
            result.Add("EnumerateLookupEntries");
        if (definition == "System.Linq.ILookup" && modern && !unity &&
            FormatterRuntimeTraits.HasFrameworkTraversal(compilation, named, lookup: true))
            result.Add("FrameworkLookupEntries");
        if (definition == "System.Linq.ILookup" && FormatterRuntimeTraits.CanCreateEmptyLookup(compilation))
            result.Add("CreateEmptyLookup");

        if (definition == "System.Collections.Generic.HashSet")
        {
            var element = named.TypeArguments[0];
            if (FormatterRuntimeTraits.CanGroupSmallHashSetWrites(element, compilation))
                result.Add("SmallHashSetWrite");
            if (modern && !unity && RawCallbackFreeSetElement(element) && FormatterRuntimeTraits.HasCollectionTransfer(compilation, named,
                    "LuminPack.Code.LuminPackMarshal", "ReadRawHashSet", "LuminPackReader", SpecialType.System_Void, takesCount: true))
                result.Add("ReadRawHashSet");
        }
        else if (definition is "System.Collections.Generic.ISet" or "System.Collections.Generic.IReadOnlySet" && modern && !unity &&
            RawCallbackFreeSetElement(named.TypeArguments[0]) &&
            compilation.GetTypeByMetadataName("System.Collections.Generic.HashSet`1") is { } setStorage &&
            FormatterRuntimeTraits.HasCollectionTransfer(compilation, setStorage.Construct(named.TypeArguments[0]),
                "LuminPack.Code.LuminPackMarshal", "ReadRawHashSet", "LuminPackReader", SpecialType.System_Void, takesCount: true))
            result.Add("ReadRawHashSet");
        if (result.Contains("ReadRawHashSet") && named.TypeArguments[0].SpecialType is SpecialType.System_Int32 or SpecialType.System_UInt32 &&
            compilation.GetTypeByMetadataName("System.Collections.Generic.HashSet`1") is { } integerSet &&
            FormatterRuntimeTraits.HasCollectionTransfer(compilation, integerSet.Construct(named.TypeArguments[0]),
                "LuminPack.Code.LuminPackMarshal", "TryRetainIntegerSet", "LuminPackReader", SpecialType.System_Boolean, takesCount: true))
            result.Add("RetainIntegerSet");
        if (definition is "System.Collections.Generic.HashSet" or "System.Collections.Generic.ISet" or "System.Collections.Generic.IReadOnlySet" &&
            named.TypeArguments[0] is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable &&
            nullable.TypeArguments[0].IsUnmanagedType && compilation.GetTypeByMetadataName("System.Collections.Generic.HashSet`1") is { } nullableSet)
        {
            var storage = nullableSet.Construct(nullable);
            if (FormatterRuntimeTraits.HasCollectionTransfer(compilation, storage,
                "LuminPack.Code.LuminPackMarshal", "WriteNullableHashSetRaw", "LuminPackWriter", SpecialType.System_Void,
                takesCount: false, nullableElement: true))
                result.Add("WriteNullableHashSetRaw");
            if (modern && !unity && RawCallbackFreeSetElement(nullable.TypeArguments[0]) &&
                FormatterRuntimeTraits.HasCollectionTransfer(compilation, storage,
                    "LuminPack.Code.LuminPackMarshal", "ReadNullableHashSetRaw", "LuminPackReader", SpecialType.System_Void,
                    takesCount: true, nullableElement: true))
                result.Add("ReadNullableHashSetRaw");
        }
        if (definition is "System.Collections.Generic.SortedSet" or "System.Collections.Generic.SortedDictionary" &&
            modern && !unity && (CallbackFree(named.TypeArguments[0]) || named.TypeArguments[0].SpecialType == SpecialType.System_String) &&
            FormatterOrderedCollectionTraits.HasSortedRefill(compilation, named))
            result.Add("RetainSortedNodes");
        if (definition is "System.Collections.Generic.SortedDictionary" or "System.Collections.Generic.SortedList" &&
            modern && !unity && named.TypeArguments.All(type => type.SpecialType == SpecialType.System_String ||
                type.TypeKind != TypeKind.Enum && RawCallbackFreeSetElement(type) &&
                type.SpecialType is not (SpecialType.System_Single or SpecialType.System_Double)) &&
            FormatterRuntimeTraits.HasJsonArrayCapacityHint(compilation))
        {
            result.Add("JsonOrderedPairs");
            if (definition == "System.Collections.Generic.SortedDictionary" && result.Contains("RetainSortedNodes") &&
                FormatterRuntimeTraits.HasStaging(compilation))
                result.Add("JsonSortedConstruction");
        }
        if (modern && !unity && (definition == "System.Collections.Generic.SortedDictionary" ||
            definition == "System.Collections.Generic.SortedSet" && named.TypeArguments[0].IsReferenceType) &&
            FormatterRuntimeTraits.HasSortedTraversal(compilation, named))
            result.Add("JsonSortedTraversal");
        if (definition == "System.Collections.Generic.SortedSet")
        {
            var element = named.TypeArguments[0];
            if (FormatterRuntimeTraits.CanBuildSortedSet(element, compilation))
                result.Add("BuildSortedSet");
            if (FormatterRuntimeTraits.CanRebuildSortedSet(element, compilation))
                result.Add("RebuildSortedSet");
            if (element.SpecialType == SpecialType.System_String && result.Contains("RetainSortedNodes") && result.Contains("RebuildSortedSet") &&
                result.Contains("CollectionStaging") && FormatterRuntimeTraits.HasJsonArrayCapacityHint(compilation))
                result.Add("JsonStringTreeRefill");
            if (element.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 && modern && !unity &&
                FormatterRuntimeTraits.HasCollectionTransfer(compilation, named, "LuminPack.Utility.LuminTreeStorage",
                    "TryReadRetainedIntegerSetJson", "LuminPackJsonReader", SpecialType.System_Boolean, takesCount: false))
                result.Add("JsonIntegerSetRefill");
            if (element.SpecialType == SpecialType.System_String &&
                FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackWriter", "WriteCheckedStrings", element))
                result.Add("WriteCheckedStringSpan");
            if (element.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64)
            {
                if (FormatterRuntimeTraits.HasCollectionTransfer(compilation, named, "LuminPack.Utility.LuminTreeStorage",
                        "TryWriteIntegerSortedSetJson", "LuminPackJsonWriter", SpecialType.System_Boolean, takesCount: false))
                    result.Add("SortedSetIntegerTraversal");
                if (FormatterRuntimeTraits.HasCollectionTransfer(compilation, named, "LuminPack.Utility.LuminTreeStorage",
                        "TryReadIntegerSortedSetJson", "LuminPackJsonReader", SpecialType.System_Boolean, takesCount: false))
                    result.Add("SortedSetIntegerConstruction");
            }
        }

        if (definition == "System.Collections.Generic.SortedList")
        {
            if (named.TypeArguments[0].SpecialType == SpecialType.System_String && FormatterRuntimeTraits.HasSortedListArrays(compilation, named))
                result.Add("SortedListArrays");
            if (FormatterRuntimeTraits.HasSortedListTraversal(compilation))
                result.Add("SortedListTraversal");
            if (FormatterRuntimeTraits.CanAppendSortedListOrdered(named.TypeArguments[0], compilation))
                result.Add("AppendSortedList");
            ITypeSymbol key = named.TypeArguments[0];
            if (modern && !unity && key.SpecialType == SpecialType.System_String &&
                named.TypeArguments[1].SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 &&
                FormatterRuntimeTraits.HasSeededSortedListKeys(compilation, named))
                result.Add("SeededSortedListKeys");
            if (key.SpecialType == SpecialType.System_String || key.TypeKind == TypeKind.Enum || key.IsUnmanagedType && (key.SpecialType != SpecialType.None || Rendering.Formatters.FrameworkScalarBody.Contains(key.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))))
                result.Add("MatchSortedListKey");
        }

        if (definition == "System.Collections.Concurrent.ConcurrentBag")
        {
            if (modern && !unity && FormatterConcurrentTraits.HasBagTransfer(compilation, named, write: true))
                result.Add("BagRetainedWrite");
            if (modern && !unity && FormatterConcurrentTraits.HasBagRecord(compilation, named))
                result.Add("BagRecord");
            if (modern && !unity && named.TypeArguments[0].IsUnmanagedType &&
                FormatterConcurrentTraits.HasRawConcurrentRead(compilation, "ConcurrentBag"))
                result.Add("ReadRawBag");
            if (modern && !unity && FormatterConcurrentTraits.HasBagTransfer(compilation, named, write: false))
                result.Add("BagStagedAppend");
            else if (modern && !unity && FormatterConcurrentTraits.HasBagFreshSizing(compilation, named))
                result.Add("BagFreshSizing");
            if (FormatterConcurrentTraits.HasBagSnapshot(compilation, false))
            {
                result.Add("BagSnapshot");
                if (modern && !unity && named.TypeArguments[0].IsReferenceType &&
                    FormatterConcurrentTraits.HasBagReferenceSnapshot(compilation, named))
                    result.Add("BagReferenceSnapshot");
                if (modern && !unity && named.TypeArguments[0].SpecialType == SpecialType.System_String)
                {
                    result.Add("BagStringRefill");
                    if (FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackJsonWriter", "WriteStringRun", named.TypeArguments[0]))
                        result.Add("WriteJsonStringRun");
                }
            }
            if (FormatterConcurrentTraits.HasBagSnapshot(compilation, true))
                result.Add("BagRawWrite");
        }

        // Wider framework values showed inconsistent results in tiered enumeration loops.
        if (definition == "System.Collections.Concurrent.BlockingCollection" && modern && !unity &&
            (RawCallbackFreeSetElement(named.TypeArguments[0]) || named.TypeArguments[0].SpecialType == SpecialType.System_Boolean) &&
            FormatterConcurrentTraits.HasScalarRecordWriter(compilation))
            result.Add("BlockingScalarRecord");
        if (definition is "System.Collections.Concurrent.BlockingCollection" or "System.Collections.Concurrent.ConcurrentQueue" && modern && !unity)
        {
            if (named.TypeArguments[0].SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 &&
                FormatterConcurrentTraits.HasJsonTraversalWriter(compilation, named, integerQueue: true))
                result.Add("IntegerQueueJson");
            else if (FormatterConcurrentTraits.Available(compilation, named.Name, 1, jsonQueue: true))
                result.Add("JsonQueueTraversal");
            string factory = "Create" + named.Name;
            if (FormatterConcurrentTraits.HasCountedQueueFactory(compilation, named, factory))
                result.Add(factory);
            if (named.TypeArguments[0].IsUnmanagedType && FormatterConcurrentTraits.HasRawConcurrentRead(compilation, "ConcurrentQueue"))
                result.Add("ReadRawQueue");
        }

        if (definition == "System.Collections.Concurrent.ConcurrentQueue" && modern && !unity &&
            FormatterConcurrentTraits.HasSizedConcurrentQueueClear(compilation, named))
            result.Add("ClearConcurrentQueue");
        if (definition is "System.Collections.Concurrent.BlockingCollection" or "System.Collections.Concurrent.ConcurrentQueue" &&
            modern && !unity && CallbackFree(named.TypeArguments[0]))
        {
            bool blocking = named.Name == "BlockingCollection";
            if (FormatterConcurrentTraits.HasQueueObservation(compilation, named, blocking))
            {
                result.Add(blocking ? "ObserveBlockingQueue" : "ObserveQueue");
                if (FormatterRuntimeTraits.HasRawRecordWriter(compilation, named,
                    blocking ? "TryAllocateBlockingRecord" : "TryAllocateQueueRecord"))
                    result.Add(blocking ? "BlockingRecord" : "QueueRecord");
            }
        }
        if (definition == "System.Collections.Concurrent.ConcurrentQueue" && modern && !unity &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String && FormatterRuntimeTraits.HasStaging(compilation) &&
            FormatterConcurrentTraits.HasQueueStringTransfer(compilation, named))
            result.Add("QueueStringTransfer");
        if (definition == "System.Collections.Concurrent.ConcurrentQueue" && FormatterConcurrentTraits.HasQueueDrain(compilation, named))
            result.Add("DrainConcurrentQueue");
        if (definition == "System.Collections.Concurrent.ConcurrentQueue" && named.TypeArguments[0].IsUnmanagedType &&
            FormatterConcurrentTraits.HasQueueRefill(compilation, named))
            result.Add("RefillConcurrentQueue");
        if (definition == "System.Collections.Concurrent.ConcurrentQueue" && named.TypeArguments[0].IsUnmanagedType &&
            FormatterConcurrentTraits.HasQueueRefill(compilation, named, "AppendConcurrentQueueValues"))
            result.Add("AppendConcurrentQueueValues");

        if (definition is "System.Collections.Concurrent.ConcurrentBag" or "System.Collections.Concurrent.ConcurrentStack" &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackWriter", "WriteCheckedStrings", named.TypeArguments[0]))
            result.Add("WriteCheckedStringSpan");

        if (definition == "System.Collections.Concurrent.ConcurrentStack" && FormatterConcurrentTraits.CanStageStack(compilation, named.TypeArguments[0]))
            result.Add("StageConcurrentStack");
        if (definition == "System.Collections.Concurrent.ConcurrentStack" && FormatterConcurrentTraits.HasStackRangePush(compilation, named))
            result.Add("PushConcurrentStackRange");
        if (definition == "System.Collections.Concurrent.ConcurrentStack" && modern && !unity &&
            named.TypeArguments[0].IsUnmanagedType && named.TypeArguments[0].SpecialType != SpecialType.System_Boolean &&
            FormatterConcurrentTraits.HasStackRangeRead(compilation, named))
            result.Add("ReadConcurrentStackRange");
        if (definition == "System.Collections.Concurrent.ConcurrentStack" && named.TypeArguments[0].IsUnmanagedType &&
            FormatterConcurrentTraits.HasStackRawWrite(compilation, named))
        {
            result.Add("WriteConcurrentStackTopFirst");
            if (modern && !unity && CallbackFree(named.TypeArguments[0]) &&
                FormatterRuntimeTraits.HasRawRecordWriter(compilation, named, "TryAllocateStackRecord"))
                result.Add("StackRecord");
        }
        if (definition is "System.Collections.Generic.ISet" or "System.Collections.Generic.IReadOnlySet" && modern)
        {
            var element = named.TypeArguments[0];
            bool raw = !unity && element.IsUnmanagedType && element.SpecialType != SpecialType.System_Boolean &&
                FormatterConcurrentTraits.HasBinaryRawPairWriter(compilation);
            bool text = !unity && element.SpecialType == SpecialType.System_String &&
                FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackWriter", "WriteStrings", element);
            if (raw && compilation.GetTypeByMetadataName("System.Collections.Generic.SortedSet`1") is { } sorted &&
                FormatterImmutableTraits.HasRawTreeWriter(compilation, sorted))
                result.Add("WriteSetInterfaceRawSorted");
            foreach (string family in new[] { "ImmutableHashSet", "ImmutableSortedSet" })
            {
                if (unity || compilation.GetTypeByMetadataName("System.Collections.Immutable." + family + "`1") is not { } tree ||
                    !FormatterImmutableTraits.CanEnumerateSet(tree, named))
                    continue;
                result.Add(family + "InterfaceTraversal");
                if (raw && FormatterImmutableTraits.HasRawTreeWriter(compilation, tree))
                    result.Add("WriteSetInterfaceRaw" + family);
                if (text && FormatterImmutableTraits.HasTreeCopy(compilation, family, 1))
                    result.Add("WriteSetInterfaceStrings" + family);
            }
            if (definition == "System.Collections.Generic.IReadOnlySet" &&
                compilation.GetTypeByMetadataName("System.Collections.Frozen.FrozenSet`1")?.Construct(element) is { } frozen &&
                frozen.AllInterfaces.Any(candidate => SymbolEqualityComparer.Default.Equals(candidate, named)))
            {
                result.Add("FrozenSetInterfaceTraversal");
                if (FormatterFrozenTraits.CanReadSetItems(compilation, frozen))
                {
                    if (raw)
                        result.Add("WriteSetInterfaceRawFrozen");
                    if (text)
                        result.Add("WriteSetInterfaceStringsFrozen");
                }
            }
        }
        if (definition is "System.Collections.Generic.HashSet" or "System.Collections.Generic.ISet" or "System.Collections.Generic.IReadOnlySet" &&
            modern && !unity && named.TypeArguments[0].SpecialType == SpecialType.System_String)
        {
            if (FormatterConcurrentTraits.HasStringSetWriter(compilation))
                result.Add("StringSetWriter");
            if (FormatterConcurrentTraits.HasStringSetReader(compilation, json: false))
            {
                result.Add("StringSetRefill");
                if (FormatterConcurrentTraits.HasStringSetReader(compilation, json: false, prepared: true))
                    result.Add("PreparedStringSet");
            }
            if (FormatterConcurrentTraits.HasStringSetReader(compilation, json: true))
                result.Add("JsonStringSetRefill");
        }
        if ((definition is "System.Collections.Concurrent.ConcurrentQueue" or "System.Collections.Concurrent.ConcurrentStack" or "System.Collections.Concurrent.ConcurrentBag"
            or "System.Collections.Immutable.ImmutableArray" or "System.Collections.Immutable.ImmutableList" or "System.Collections.Immutable.ImmutableQueue"
            or "System.Collections.Immutable.ImmutableStack" or "System.Collections.Immutable.ImmutableHashSet" or "System.Collections.Immutable.ImmutableSortedSet" ||
            SequenceInterface(definition) || definition is "System.Collections.Generic.ISet" or "System.Collections.Generic.IReadOnlySet" or
                "System.Collections.Generic.HashSet") &&
            FormatterConcurrentTraits.HasJsonIntegerElement(compilation, named.TypeArguments[0]))
            result.Add("JsonIntegerElement");
        if (definition is "System.Collections.Concurrent.ConcurrentDictionary" or "System.Collections.Immutable.ImmutableDictionary" or
            "System.Collections.Immutable.ImmutableSortedDictionary" or "System.Collections.Generic.IDictionary" or
            "System.Collections.Generic.IReadOnlyDictionary" or "System.Collections.Immutable.IImmutableDictionary" or
            "System.Collections.Generic.Dictionary" or "System.Collections.Generic.SortedDictionary" or "System.Collections.Generic.SortedList" &&
            FormatterConcurrentTraits.HasJsonIntegerPairs(compilation))
            result.Add("JsonIntegerPair");
        if (definition is "System.Collections.Generic.Dictionary" or "System.Collections.Generic.IDictionary" or "System.Collections.Generic.IReadOnlyDictionary" or
            "System.Collections.Generic.SortedList" or "System.Collections.Generic.SortedDictionary" or
            "System.Collections.Immutable.ImmutableDictionary" or "System.Collections.Immutable.ImmutableSortedDictionary" or
            "System.Collections.Immutable.IImmutableDictionary" &&
            FormatterConcurrentTraits.HasBinaryRawPairWriter(compilation))
            result.Add("BinaryRawPairs");
        if (definition is "System.Collections.Generic.Dictionary" or "System.Collections.Generic.IDictionary" or
            "System.Collections.Generic.IReadOnlyDictionary" or "System.Collections.ObjectModel.ReadOnlyDictionary" &&
            modern && !unity && named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            named.TypeArguments[1].IsReferenceType && named.TypeArguments[1].SpecialType != SpecialType.System_String &&
            compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2") is { } payloadDictionary &&
            FormatterConcurrentTraits.HasDictionaryView(compilation, payloadDictionary, "TryGetDenseDictionaryView") &&
            FormatterConcurrentTraits.HasObjectWindow(compilation, set: true) && FormatterConcurrentTraits.HasTextFieldWriter(compilation))
            result.Add("StringPayloadWindow");
        if (definition == "System.Collections.Generic.Dictionary" && modern && !unity &&
            named.TypeArguments[0].IsUnmanagedType && named.TypeArguments[0].SpecialType != SpecialType.System_Boolean &&
            named.TypeArguments[1].IsReferenceType && named.TypeArguments[1].SpecialType != SpecialType.System_String &&
            FormatterConcurrentTraits.HasObjectWindow(compilation, set: false))
            result.Add("BinaryObjectWindow");
        if (definition is "System.Collections.Generic.IDictionary" or "System.Collections.Generic.IReadOnlyDictionary" &&
            modern && !unity && FormatterConcurrentTraits.HasBoundedDenseRawPairs(compilation))
            result.Add("BoundedDenseRawPairs");
        if (definition == "System.Collections.Generic.Dictionary" && modern && !unity &&
            named.TypeArguments[0].IsUnmanagedType && named.TypeArguments[0].SpecialType != SpecialType.System_Boolean &&
            (named.TypeArguments[1].IsUnmanagedType || named.TypeArguments[1].SpecialType == SpecialType.System_String) &&
            FormatterConcurrentTraits.HasActiveDictionaryEntries(compilation))
            result.Add("ActiveDictionaryEntries");
        if (definition == "System.Collections.Generic.Dictionary" && modern && !unity &&
            named.TypeArguments.All(argument => argument.SpecialType == SpecialType.System_Int32) &&
            FormatterConcurrentTraits.HasSmallDenseInt32DictionaryWriter(compilation))
            result.Add("SmallDenseInt32Dictionary");
        // The interface itself permits implementations with null keys. Recognize only framework
        // implementations that are present and implement the requested closed interface.
        if (definition is "System.Collections.Generic.IDictionary" or "System.Collections.Generic.IReadOnlyDictionary" &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String)
        {
            foreach (string family in new[] { "System.Collections.Generic.SortedList", "System.Collections.Generic.SortedDictionary",
                "System.Collections.Concurrent.ConcurrentDictionary" })
            {
                if (compilation.GetTypeByMetadataName(family + "`2") is { DeclaredAccessibility: Accessibility.Public } map &&
                    map.Construct(named.TypeArguments[0], named.TypeArguments[1]).AllInterfaces.Any(candidate =>
                        SymbolEqualityComparer.Default.Equals(candidate, named)))
                    result.Add("JsonPropertyMap:" + family);
            }
        }
        if (definition is "System.Collections.Generic.IDictionary" or "System.Collections.Generic.IReadOnlyDictionary" && modern && !unity)
        {
            bool raw = named.TypeArguments.All(argument => argument.IsUnmanagedType);
            foreach (string family in new[] { "ImmutableDictionary", "ImmutableSortedDictionary" })
            {
                if (!FormatterImmutableTraits.CanEnumerateDictionary(compilation, named, family))
                    continue;
                result.Add(family + "Traversal");
                if (raw && FormatterImmutableTraits.HasTreeCopy(compilation, family, 2))
                    result.Add(family + "RawTraversal");
            }
            if (raw && FormatterConcurrentTraits.HasCapturedRawPairTransfer(compilation, interleave: false))
                result.Add("PackedTreeRawPairs");
        }
        if (definition == "System.Collections.Generic.Dictionary" && modern && !unity &&
            named.TypeArguments.All(argument => argument.IsUnmanagedType && argument.SpecialType != SpecialType.System_Boolean) &&
            FormatterConcurrentTraits.HasRawDictionaryExpansion(compilation))
        {
            result.Add("ExpandDenseRawPairs");
            if (named.TypeArguments[0].SpecialType is (SpecialType.System_Byte or SpecialType.System_SByte or
                    SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or
                    SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64) &&
                FormatterConcurrentTraits.HasRawDictionaryExpansion(compilation, "TryPopulateRawDictionary"))
                result.Add("PopulateRawDictionary");
        }
        if (definition is "System.Collections.ObjectModel.ReadOnlyDictionary" or "System.Collections.Generic.IDictionary" or
            "System.Collections.Generic.IReadOnlyDictionary" && modern && !unity &&
            FormatterConcurrentTraits.HasReadOnlyDictionaryRefill(compilation))
        {
            result.Add("ReadOnlyTypedDictionaryStorage");
            if (definition == "System.Collections.ObjectModel.ReadOnlyDictionary" &&
                named.TypeArguments.All(argument => argument.IsUnmanagedType) && FormatterConcurrentTraits.HasBoundedDenseRawPairs(compilation))
                result.Add("BoundedReadOnlyRawPairs");
        }
        if (definition == "System.Collections.Generic.SortedList" && modern && !unity &&
            named.TypeArguments.All(argument => argument.IsUnmanagedType))
        {
            if (FormatterConcurrentTraits.HasCapturedRawPairTransfer(compilation, interleave: true))
                result.Add("InterleavedRawPairs");
            if (named.TypeArguments.All(argument => argument.SpecialType != SpecialType.System_Boolean) &&
                FormatterConcurrentTraits.HasCapturedRawPairTransfer(compilation, interleave: true, read: true))
                result.Add("ReadInterleavedRawPairs");
        }
        if (definition is "System.Collections.Generic.SortedDictionary" or "System.Collections.Immutable.ImmutableDictionary" or
            "System.Collections.Immutable.ImmutableSortedDictionary" or "System.Collections.Immutable.IImmutableDictionary" &&
            modern && !unity && named.TypeArguments.All(argument => argument.IsUnmanagedType) &&
            FormatterConcurrentTraits.HasCapturedRawPairTransfer(compilation, interleave: false))
            result.Add("PackedTreeRawPairs");
        if (definition is "System.Collections.Generic.Dictionary" or "System.Collections.Generic.SortedDictionary" or
            "System.Collections.Immutable.ImmutableDictionary" or "System.Collections.Immutable.ImmutableSortedDictionary" or
            "System.Collections.Immutable.IImmutableDictionary" &&
            modern && !unity && named.TypeArguments.All(argument => argument.IsUnmanagedType && argument.SpecialType != SpecialType.System_Boolean) &&
            FormatterConcurrentTraits.HasCapturedRawPairTransfer(compilation, interleave: false, read: true))
            result.Add("ReadPackedRawPairs");
        if (definition is "System.Collections.Generic.SortedDictionary" or "System.Collections.Immutable.ImmutableSortedDictionary" &&
            modern && !unity && named.TypeArguments[0].SpecialType == SpecialType.System_String && named.TypeArguments[1].IsReferenceType &&
            FormatterConcurrentTraits.HasBinaryTextPairWriter(compilation))
            result.Add("SortedTreeBinaryBoundedKey");
        if (definition == "System.Collections.Generic.SortedDictionary" && modern && !unity &&
            named.TypeArguments.All(argument => argument.SpecialType == SpecialType.System_String) &&
            FormatterImmutableTraits.HasBinaryStringPairPrefix(compilation))
            result.Add("BinaryStringPairPrefix");
        if (definition == "System.Collections.Generic.SortedList" && modern && !unity &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            FormatterConcurrentTraits.HasBinaryTextPairWriter(compilation))
        {
            result.Add("SortedListBinaryBoundedKey");
            if (StringKeyScalar(named.TypeArguments[1]) && FormatterOrderedCollectionTraits.HasStringKeyRuns(compilation))
                result.Add("SortedListStringKeyRuns");
        }
        if (definition == "System.Collections.Concurrent.ConcurrentDictionary" && modern && !unity &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            (named.TypeArguments[1].IsReferenceType || named.TypeArguments[1].IsUnmanagedType) &&
            FormatterConcurrentTraits.HasConcurrentDictionaryKeyRefill(compilation, named, out bool jsonPrefix))
        {
            result.Add("ConcurrentDictionaryKeyRefill");
            // One unmanaged formatter can serve several closed scalar types. Core checks the actual TValue.
            if (jsonPrefix)
                result.Add("ConcurrentJsonPrefix");
        }
        if (definition == "System.Collections.Concurrent.ConcurrentDictionary" && modern && !unity &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            FormatterConcurrentTraits.HasJsonConcurrentDictionaryFactory(compilation, named))
            result.Add("JsonConcurrentDictionaryFactory");
        if (definition == "System.Collections.Concurrent.ConcurrentDictionary" && modern && !unity &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            FormatterConcurrentTraits.HasStagedStringPublication(compilation, named))
            result.Add("StagedStringPublication");
        if (definition == "System.Collections.Concurrent.ConcurrentDictionary" && modern && !unity &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String && named.TypeArguments[1].IsUnmanagedType &&
            FormatterConcurrentTraits.HasBinaryTextPairWriter(compilation))
        {
            result.Add("ConcurrentBinaryTextPair");
            if (StringKeyScalar(named.TypeArguments[1]) && FormatterConcurrentTraits.HasStringKeyWriter(compilation, named))
                result.Add("ConcurrentStringKeyRuns");
        }
        if (definition == "System.Collections.Concurrent.ConcurrentDictionary" && modern && !unity &&
            named.TypeArguments.All(argument => argument.IsUnmanagedType) &&
            FormatterConcurrentTraits.HasRawCollectionWriter(compilation,
                "WriteConcurrentRawPairs", "System.Collections.Concurrent.ConcurrentDictionary`2", SpecialType.System_Int32))
            result.Add("ConcurrentRawPairs");
        if (definition is "System.Collections.Concurrent.ConcurrentDictionary" or "System.Collections.Frozen.FrozenDictionary" &&
            modern && !unity && named.TypeArguments.All(argument => argument.IsUnmanagedType && argument.SpecialType != SpecialType.System_Boolean) &&
            FormatterConcurrentTraits.HasRawDictionaryReader(compilation, concurrent: definition == "System.Collections.Concurrent.ConcurrentDictionary"))
            result.Add("ReadBoundedRawDictionary");
        if ((definition is "System.Collections.Generic.Dictionary" or "System.Collections.Generic.IDictionary" or
             "System.Collections.Generic.IReadOnlyDictionary" or "System.Collections.Generic.SortedList" or
             "System.Collections.Generic.SortedDictionary" or "System.Collections.Immutable.ImmutableDictionary" or
             "System.Collections.Immutable.ImmutableSortedDictionary" or "System.Collections.Immutable.IImmutableDictionary" or
             "System.Collections.Frozen.FrozenDictionary" or "System.Collections.Generic.PriorityQueue" or
             "System.Collections.ObjectModel.ReadOnlyDictionary") && modern && !unity &&
            (definition != "System.Collections.ObjectModel.ReadOnlyDictionary" ||
                named.TypeArguments.All(argument => argument.SpecialType != SpecialType.System_Boolean)) &&
            ((named.TypeArguments[0].SpecialType == SpecialType.System_String && named.TypeArguments[1].IsUnmanagedType) ||
             (named.TypeArguments[1].SpecialType == SpecialType.System_String && named.TypeArguments[0].IsUnmanagedType) ||
             ((definition is "System.Collections.Generic.IDictionary" or "System.Collections.Generic.IReadOnlyDictionary") &&
              named.TypeArguments[0].SpecialType == SpecialType.System_String && named.TypeArguments[1].SpecialType == SpecialType.System_String)) &&
            FormatterConcurrentTraits.HasBinaryTextPairWriter(compilation))
            result.Add("BinaryTextPair");
        if (definition is "System.Collections.Generic.IDictionary" or "System.Collections.Generic.IReadOnlyDictionary" &&
            modern && !unity && (named.TypeArguments[0].SpecialType == SpecialType.System_String ||
                named.TypeArguments[0].IsUnmanagedType && named.TypeArguments[1].SpecialType == SpecialType.System_String) &&
            compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2") is { } dictionary &&
            FormatterConcurrentTraits.HasDictionaryView(compilation, dictionary, "TryGetDenseDictionaryView"))
        {
            result.Add("DenseDictionaryView");
            if ((named.TypeArguments[0].SpecialType == SpecialType.System_String ? named.TypeArguments[1] : named.TypeArguments[0]).IsUnmanagedType &&
                FormatterConcurrentTraits.HasBinaryTextPairCursor(compilation))
            {
                result.Add("DenseMixedPairCursor");
                if (FormatterConcurrentTraits.HasTextFieldWriter(compilation))
                    result.Add("DenseUtf16Values");
            }
        }
        if (definition == "System.Collections.Generic.Dictionary" && modern && !unity &&
            named.TypeArguments[0].SpecialType is SpecialType.System_Int32 or SpecialType.System_UInt32 &&
            named.TypeArguments[1].SpecialType == SpecialType.System_String && FormatterConcurrentTraits.HasWritableIntegerBuckets(compilation))
            result.Add("IndexFreshIntegerKeys");
        if (definition == "System.Collections.Generic.Dictionary" && modern && !unity &&
            (named.TypeArguments[0].SpecialType == SpecialType.System_String &&
             (named.TypeArguments[1].IsUnmanagedType || named.TypeArguments[1].SpecialType == SpecialType.System_String) ||
             named.TypeArguments[0].IsUnmanagedType && named.TypeArguments[1].SpecialType == SpecialType.System_String) &&
            FormatterConcurrentTraits.HasBinaryTextPairCursor(compilation) && FormatterConcurrentTraits.HasTextFieldWriter(compilation))
            result.Add("DenseUtf16Values");
        if (definition is "System.Collections.Generic.Dictionary" or "System.Collections.Generic.IDictionary" or
            "System.Collections.Generic.IReadOnlyDictionary" or "System.Collections.Concurrent.ConcurrentDictionary" && modern && !unity &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String &&
            (named.TypeArguments[1].SpecialType == SpecialType.System_String ||
             definition != "System.Collections.Concurrent.ConcurrentDictionary" && named.TypeArguments[1].SpecialType == SpecialType.System_Int32) &&
            FormatterConcurrentTraits.HasBinaryTextPairCursor(compilation))
            result.Add("BinaryStringPairCursor");
        if (definition == "System.Collections.Concurrent.ConcurrentDictionary" && modern && !unity &&
            named.TypeArguments[1].SpecialType == SpecialType.System_String &&
            named.TypeArguments[0].SpecialType is SpecialType.System_Int32 or SpecialType.System_UInt32 or
                SpecialType.System_Int64 or SpecialType.System_UInt64 &&
            FormatterConcurrentTraits.HasBinaryTextPairCursor(compilation))
            result.Add("BinaryStringPairCursor");
        if (definition.StartsWith("System.Collections.Concurrent.Concurrent", StringComparison.Ordinal) && FormatterConcurrentTraits.Available(compilation, named.Name, named.Arity))
            result.Add("ConcurrentTraversal");
        if (modern && !unity && definition == "System.Collections.Concurrent.ConcurrentStack" &&
            named.TypeArguments[0].SpecialType == SpecialType.System_String && result.Contains("StageConcurrentStack"))
        {
            var span = compilation.GetTypeByMetadataName("System.Span`1")?.Construct(named.TypeArguments[0]);
            if (FormatterRuntimeTraits.HasJsonStringRunReader(compilation, span))
                result.Add("ReadFreshJsonStringArray");
            if (result.Contains("ConcurrentTraversal") && FormatterConcurrentTraits.HasJsonStackTail(compilation, named))
                result.Add("ReadConcurrentStackTail");
        }
        if (modern && !unity && result.Contains("ConcurrentTraversal") &&
            (definition == "System.Collections.Concurrent.ConcurrentDictionary" && result.Contains("JsonStringKeyProperty") ||
             definition == "System.Collections.Concurrent.ConcurrentStack" &&
                (result.Contains("JsonIntegerElement") || result.Contains("JsonStringElement"))) &&
            FormatterConcurrentTraits.HasJsonTraversalWriter(compilation, named))
            result.Add("JsonConcurrentWriter");
        if (definition == "System.Collections.Frozen.FrozenSet")
        {
            var element = named.TypeArguments[0];
            ContiguousCapabilities(compilation, element, result);
            if (element.SpecialType == SpecialType.System_String &&
                FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackWriter", "WriteStrings", element))
                result.Add("WriteFrozenStrings");
            if (modern && !unity && element.SpecialType == SpecialType.System_String &&
                FormatterConcurrentTraits.HasStringSetReader(compilation, json: false, prepared: true))
                result.Add("ReadPreparedFrozenStrings");
            if (FormatterFrozenTraits.Available(compilation, "Set", 1))
                result.Add("RentFrozenSet");
            if (RawCallbackFreeSetElement(element) && compilation.GetTypeByMetadataName("System.Collections.Generic.HashSet`1") is { } hashSet &&
                FormatterRuntimeTraits.HasCollectionTransfer(compilation, hashSet, "LuminPack.Utility.LuminFrozenConstruction",
                    "AddRawSetItems", "LuminPackReader", SpecialType.System_Void, takesCount: true))
            {
                result.Add("ReadFrozenRawSetItems");
                if (modern && !unity && FormatterFrozenTraits.CanReturnRawSet(compilation, hashSet))
                    result.Add("ReturnRawFrozenSet");
                if (modern && !unity && FormatterFrozenTraits.CanReadRawSetReuse(compilation, named))
                    result.Add("ReadRawFrozenSetReuse");
            }
        }
        if (definition == "System.Collections.Frozen.FrozenDictionary")
        {
            if (FormatterFrozenTraits.Available(compilation, "Dictionary", 2))
                result.Add("RentFrozenDictionary");
        }
        if (modern && !unity && (definition == "System.Collections.Frozen.FrozenSet" && result.Contains("RentFrozenSet") &&
            FormatterFrozenTraits.Available(compilation, "Dictionary", 2) ||
            definition == "System.Collections.Frozen.FrozenDictionary" && result.Contains("RentFrozenDictionary")))
        {
            if (named.TypeArguments.All(t => t.SpecialType == SpecialType.System_String ||
                t.TypeKind != TypeKind.Enum && RawCallbackFreeSetElement(t) &&
                t.SpecialType is not (SpecialType.System_Single or SpecialType.System_Double)))
                result.Add("FrozenOrder");
            if (result.Contains("FrozenOrder") && FormatterRuntimeTraits.HasStrictJsonProfile(compilation))
                result.Add("StrictJsonTextCandidate");
            if (definition == "System.Collections.Frozen.FrozenSet" && result.Contains("FrozenOrder") &&
                named.TypeArguments[0].SpecialType == SpecialType.System_String && FormatterRuntimeTraits.HasJsonStringLiteral(compilation))
                result.Add("ReadJsonStringLiteral");
            if (definition == "System.Collections.Frozen.FrozenDictionary" && result.Contains("FrozenOrder") &&
                named.TypeArguments[0].SpecialType == SpecialType.System_String &&
                compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2") is { } frozenBuilder)
            {
                if (FormatterConcurrentTraits.HasStringMapReader(compilation, frozenBuilder, prepared: true))
                    result.Add("ReadPreparedFrozenMap");
                if (named.TypeArguments[1].SpecialType is not (SpecialType.System_IntPtr or SpecialType.System_UIntPtr) &&
                    FormatterConcurrentTraits.HasJsonStringMapReader(compilation, frozenBuilder, frozen: true))
                    result.Add("PreparedFrozenJsonMap");
            }
            if (definition == "System.Collections.Frozen.FrozenDictionary" && named.TypeArguments[0].SpecialType == SpecialType.System_String &&
                named.TypeArguments[1] is INamedTypeSymbol { IsSealed: true, TypeKind: TypeKind.Class } frozenRecord &&
                TypeModelFactory.IsPackable(frozenRecord) && !TypeModelFactory.TracksReferences(frozenRecord) &&
                compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2") is { } payloadBuilder)
            {
                if (FormatterConcurrentTraits.HasPayloadMapReader(compilation, payloadBuilder, prepared: true))
                    result.Add("ReadPreparedFrozenPayload");
                if (FormatterConcurrentTraits.HasPayloadMapReader(compilation, payloadBuilder, prepared: true, json: true))
                    result.Add("ReadPreparedFrozenJsonPayload");
            }
            if (definition == "System.Collections.Frozen.FrozenDictionary" &&
                named.TypeArguments.All(t => CanCompareImmutableBytes(compilation, t)))
                result.Add("FrozenScalarPayload");
        }
        bool concreteFrozenDictionary = definition == "System.Collections.Frozen.FrozenDictionary";
        if (concreteFrozenDictionary || ((definition is "System.Collections.Generic.IDictionary" or "System.Collections.Generic.IReadOnlyDictionary") &&
            modern && !unity && compilation.GetTypeByMetadataName("System.Collections.Frozen.FrozenDictionary`2") is { } frozenDictionary &&
            frozenDictionary.Construct(named.TypeArguments[0], named.TypeArguments[1]).AllInterfaces.Any(candidate =>
                SymbolEqualityComparer.Default.Equals(candidate, named))))
        {
            if (!concreteFrozenDictionary)
                result.Add("FrozenDictionaryTraversal");
            if (named.TypeArguments.All(argument => argument.IsUnmanagedType) && FormatterFrozenTraits.CanWritePairs(compilation) &&
                (concreteFrozenDictionary || FormatterConcurrentTraits.HasBinaryRawPairWriter(compilation)))
                result.Add("FrozenRawPairs");
            if (modern && !unity && named.TypeArguments.All(argument => argument.SpecialType == SpecialType.System_String) &&
                FormatterFrozenTraits.CanWriteStringPairRuns(compilation))
                result.Add("FrozenStringPairRuns");
        }

        return result.ToArray();
    }

    /// <summary>Identifies native values supported by the string-key pair writers.</summary>
    /// <param name="value">The dictionary value type.</param>
    /// <returns>Whether the value uses a direct scalar store of at most eight bytes.</returns>
    private static bool StringKeyScalar(ITypeSymbol value) => value.SpecialType is SpecialType.System_SByte or SpecialType.System_Byte or
        SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Char or
        SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Single or
        SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Double;

    /// <summary>Identifies sequences with bounded positional element loops.</summary>
    /// <param name="definition">The open framework name.</param>
    /// <returns>Whether the family publishes a binary object window.</returns>
    private static bool ObjectWindowSequence(string definition) => SequenceInterface(definition) || definition is
        "System.Collections.Generic.List" or "System.Collections.Generic.Queue" or "System.Collections.Generic.Stack" or
        "System.Collections.Generic.ISet" or "System.Collections.Generic.IReadOnlySet" or "System.Collections.Generic.HashSet" or
        "System.Collections.Generic.LinkedList" or "System.Collections.Generic.SortedSet" or "System.Collections.Immutable.ImmutableArray" or
        "System.Collections.Immutable.ImmutableHashSet" or "System.Collections.Immutable.ImmutableSortedSet" or
        "System.Collections.Immutable.ImmutableList" or "System.Collections.Immutable.ImmutableQueue" or "System.Collections.Immutable.ImmutableStack" or
        "System.Collections.Immutable.IImmutableList" or "System.Collections.Immutable.IImmutableQueue" or
        "System.Collections.Immutable.IImmutableSet" or "System.Collections.Immutable.IImmutableStack" or "System.Collections.Frozen.FrozenSet" or
        "System.Collections.Concurrent.ConcurrentQueue" or "System.Collections.Concurrent.ConcurrentStack" or
        "System.Collections.Concurrent.BlockingCollection" or "System.Collections.Concurrent.ConcurrentBag" or "System.Collections.ObjectModel.ReadOnlyCollection" or
        "System.Collections.ObjectModel.Collection" or "System.Collections.ObjectModel.ObservableCollection" or
        "System.Collections.ObjectModel.ReadOnlyObservableCollection" or "System.Runtime.CompilerServices.ReadOnlyCollectionBuilder" or
        "System.Memory" or "System.ReadOnlyMemory" or "System.ArraySegment" or "System.Buffers.ReadOnlySequence";

    /// <summary>Identifies the five sequence interfaces whose exact list and array lanes share traversal.</summary>
    /// <param name="definition">The open framework definition name.</param>
    /// <returns>Whether this is a sequence interface that can hold a list or array.</returns>
    internal static bool SequenceInterface(string definition) => definition is "System.Collections.Generic.IEnumerable" or
        "System.Collections.Generic.ICollection" or "System.Collections.Generic.IReadOnlyCollection" or
        "System.Collections.Generic.IList" or "System.Collections.Generic.IReadOnlyList";

    /// <summary>Captures independent runtime operations for exact mutable or immutable text storage.</summary>
    /// <param name="compilation">The consumer's runtime references.</param>
    /// <param name="element">The string element type.</param>
    /// <param name="result">The closed formatter's capabilities.</param>
    private static void JsonStringArrayCapabilities(Compilation compilation, ITypeSymbol element, List<string> result)
    {
        var span = compilation.GetTypeByMetadataName("System.Span`1")?.Construct(element);
        if (FormatterRuntimeTraits.HasJsonStringArrayPrefix(compilation))
            result.Add("MatchJsonStringArray");
        if (FormatterRuntimeTraits.HasJsonStringRunReader(compilation, span))
            result.Add("ReadJsonStringRun");
        if (FormatterRuntimeTraits.HasJsonStringRunReader(compilation, span, existing: true))
            result.Add("ReadExistingJsonStrings");
    }

    /// <summary>Captures optional kernels for the exact element types of contiguous sequences.</summary>
    /// <param name="compilation">The actual consumer metadata.</param>
    /// <param name="element">The sequence element.</param>
    /// <param name="result">The resulting capabilities.</param>
    private static void ContiguousCapabilities(Compilation compilation, ITypeSymbol element, List<string> result)
    {
        if (element.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 &&
            FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackJsonWriter", "WriteIntegerRun", element, withCaptureOrder: true))
            result.Add("JsonIntegerRun");
        if (element.SpecialType is SpecialType.System_Single or SpecialType.System_Double &&
            FormatterRuntimeTraits.HasReadOnlySpanWriter(compilation, "LuminPackJsonWriter", "WriteFloatingPointRun", element, withCaptureOrder: true))
            result.Add("JsonFloatingPointRun");
        CaptureIntegerRunReader(compilation, element, result);
        if (element.SpecialType is SpecialType.System_Single or SpecialType.System_Double &&
            FormatterRuntimeTraits.HasJsonIntegerRunReader(compilation, "TryRentFloatingPointArray"))
        {
            result.Add("ReadJsonFloatingPointRun");
            if (FormatterRuntimeTraits.HasJsonIntegerRunReader(compilation, "TryReadFreshFloatingPointArray", withCount: false))
                result.Add("ReadJsonFreshFloatingPointArray");
        }
        if ((element.SpecialType == SpecialType.System_Boolean ||
            element is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } optional &&
            optional.TypeArguments[0].SpecialType is SpecialType.System_Boolean or SpecialType.System_Int32 or
                SpecialType.System_Int64 or SpecialType.System_UInt32 or SpecialType.System_UInt64 or SpecialType.System_Int16 or
                SpecialType.System_UInt16 or SpecialType.System_Byte or SpecialType.System_SByte) &&
            FormatterRuntimeTraits.HasJsonIntegerRunReader(compilation, "TryRentPrimitiveArray"))
            result.Add("ReadJsonPrimitiveRun");
    }

    /// <summary>Identifies the exact fixed-width integer types with canonical JSON number syntax.</summary>
    /// <param name="type">The element or property key type.</param>
    /// <returns>Whether the JSON integer readers support the type.</returns>
    private static bool IsJsonInteger(ITypeSymbol type) =>
        type.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_UInt32 or
            SpecialType.System_UInt64 or SpecialType.System_Int16 or SpecialType.System_UInt16 or
            SpecialType.System_Byte or SpecialType.System_SByte;

    /// <summary>Checks the scalar input contract before enabling a complete integer array read.</summary>
    /// <param name="compilation">The consumer metadata.</param>
    /// <param name="element">The element symbol.</param>
    /// <param name="result">The detected operations.</param>
    private static void CaptureIntegerRunReader(Compilation compilation, ITypeSymbol element, List<string> result)
    {
        if (IsJsonInteger(element) && FormatterRuntimeTraits.HasJsonIntegerRunReader(compilation))
        {
            result.Add("ReadJsonIntegerRun");
            if (FormatterRuntimeTraits.HasJsonLocalIntegerRun(compilation))
                result.Add("ReadJsonLocalIntegers");
        }
    }

    /// <summary>Recognizes a callback-free fixed framework key or a raw enum.</summary>
    /// <param name = "type">The declared type or its source-ready spelling.</param>
    /// <returns>Whether the requested contract or capability is available.</returns>
    private static bool CallbackFree(ITypeSymbol type) => type is INamedTypeSymbol { IsValueType: true, IsGenericType: false } && (type.TypeKind == TypeKind.Enum || type.IsUnmanagedType && (type.SpecialType != SpecialType.None || Rendering.Formatters.FrameworkScalarBody.Contains(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))));

    /// <summary>Excludes user callbacks, nonraw fields and scalars with separate input domain checks.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="type">A collection element, key or value.</param>
    /// <returns>Whether byte identity proves the complete framework scalar value.</returns>
    private static bool CanCompareImmutableBytes(Compilation compilation, ITypeSymbol type) =>
        type.IsUnmanagedType && type.TypeKind != TypeKind.Enum &&
        SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly) &&
        (RawCallbackFreeSetElement(type) || type.SpecialType is SpecialType.System_Decimal or SpecialType.System_DateTime ||
            SymbolEqualityComparer.Default.Equals(type, compilation.GetTypeByMetadataName("System.Guid")));

    // These element moves preserve every wire byte and the default hash cannot invoke application code.
    // Boolean retains canonical validation. The caller separately selects the raw wire representation.
    /// <summary>Handles raw callback free set element for <c>FormatterCapabilities</c>.</summary>
    /// <param name="type">The type being analyzed or emitted.</param>
    /// <returns>Whether the input satisfies the raw callback free set element check.</returns>
    private static bool RawCallbackFreeSetElement(ITypeSymbol type) =>
        type.TypeKind == TypeKind.Enum || type.SpecialType is SpecialType.System_Byte or SpecialType.System_SByte or
        SpecialType.System_Char or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or
        SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_IntPtr or
        SpecialType.System_UIntPtr or SpecialType.System_Single or SpecialType.System_Double;
    /// <summary>Requires both the verified dense entry view and a bounded, non-consuming key probe.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <param name="dictionary">The dictionary definition in the consuming compilation.</param>
    /// <returns>Whether the runtime exposes both operations with the expected signatures.</returns>
    private static bool SupportsDensePrefix(Compilation compilation, INamedTypeSymbol dictionary) =>
        FormatterConcurrentTraits.HasDictionaryView(compilation, dictionary, "TryGetDenseDictionaryView") &&
        compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader")?.GetMembers("PeekInput").OfType<IMethodSymbol>().Any(method =>
            method is { ReturnsByRef: true, IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0 } &&
            method.ReturnType.SpecialType == SpecialType.System_Byte &&
            method.Parameters.Length == 2 && method.Parameters[0] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 } &&
            method.Parameters[1] is { RefKind: RefKind.Out, Type.SpecialType: SpecialType.System_Boolean }) == true;

    /// <summary>Proves that a fresh array prefix cannot run user code before a later syntax error.</summary>
    /// <param name="type">The element or one of its fields.</param>
    /// <param name="known">Already checked source classes. A pending entry also rejects recursive shapes.</param>
    /// <returns>Whether the whole graph consists of built-in values, vectors and plain field records.</returns>
    private static bool PlainJsonElement(ITypeSymbol type, Dictionary<ITypeSymbol, bool> known)
    {
        while (type is IArrayTypeSymbol { IsSZArray: true } array)
            type = array.ElementType;
        if (type.SpecialType is SpecialType.System_String or SpecialType.System_Boolean || RawCallbackFreeSetElement(type))
            return true;
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: true, IsGenericType: false,
            BaseType.SpecialType: SpecialType.System_Object, Interfaces.Length: 0 } record || record.DeclaringSyntaxReferences.IsEmpty)
            return false;
        if (known.TryGetValue(type, out bool safe))
            return safe;
        if (known.Count >= 64 || !TypeModelFactory.IsPackable(record) ||
            TypeModelFactory.GenerationMode(record) != TypeModelFactory.PayloadGeneration.Default ||
            HasJsonPolicy(record, "LuminPackableAttribute"))
            return false;

        // Reject explicit constructors, callbacks, finalizers, static state, initializers and member policies.
        // The generating compilation sees the source declarations before adding its own generated methods.
        known.Add(type, false);
        foreach (var member in record.GetMembers())
        {
            if (member is IMethodSymbol { MethodKind: MethodKind.Constructor, IsImplicitlyDeclared: true, Parameters.Length: 0 })
                continue;
            // An unannotated static helper cannot be a lifecycle hook or a pool factory.
            if (member is IMethodSymbol { MethodKind: MethodKind.Ordinary, IsStatic: true } helper && helper.GetAttributes().IsEmpty)
                continue;
            if (member is not IFieldSymbol { IsStatic: false, IsImplicitlyDeclared: false, IsVolatile: false,
                IsReadOnly: false, DeclaredAccessibility: Accessibility.Public } field ||
                HasJsonPolicy(field, "LuminPackOrderAttribute") ||
                field.DeclaringSyntaxReferences.Any(reference =>
                    reference.GetSyntax() is not Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclaratorSyntax { Initializer: null }) ||
                !PlainJsonElement(field.Type, known))
                return false;
        }
        known[type] = true;
        return true;
    }

    /// <summary>Rejects unresolved annotations and all serialization policies except the given marker.</summary>
    /// <param name="symbol">A sealed type or an ordinary instance field.</param>
    /// <param name="marker">The only allowed LuminPack attribute.</param>
    /// <returns>Whether the annotation may change construction or reading.</returns>
    private static bool HasJsonPolicy(ISymbol symbol, string marker) =>
        symbol.GetAttributes().Any(attribute => attribute.AttributeConstructor == null ||
            attribute.AttributeClass is not { TypeKind: TypeKind.Class } type ||
            type.ContainingNamespace.ToDisplayString() == "LuminPack.Attribute" && type.MetadataName != marker);

    /// <summary>Certifies a nonnull sealed leaf whose read cannot invoke user code while a dictionary entry ref is retained.</summary>
    /// <param name = "type">The declared type or its source-ready spelling.</param>
    /// <param name = "compilation">The consuming compilation and its runtime references.</param>
    /// <returns>Whether the requested contract or capability is available.</returns>
    private static bool Leaf(ITypeSymbol type, Compilation compilation)
    {
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: true, IsGenericType: false } named || named.BaseType?.SpecialType != SpecialType.System_Object || !SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, compilation.Assembly))
            return false;
        var attributes = named.GetAttributes();
        if (!TypeModelFactory.IsPackable(named) || TypeModelFactory.TracksReferences(named) || TypeModelFactory.GenerationMode(named) is not
            (TypeModelFactory.PayloadGeneration.Default or TypeModelFactory.PayloadGeneration.Version) ||
            attributes.Any(attribute => attribute.AttributeClass?.ToDisplayString() == "LuminPack.Attribute.LuminPackUnionAttribute"))
            return false;
        var fields = named.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic && !field.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == "LuminPack.Attribute.LuminPackIgnoreAttribute")).ToArray();
        return fields.Length != 0 && fields.All(field => !field.IsImplicitlyDeclared && !field.IsVolatile && (field.Type.SpecialType == SpecialType.System_String || field.Type.IsUnmanagedType && field.Type.SpecialType != SpecialType.None) && !field.GetAttributes().Any(attribute => attribute.AttributeClass?.Name.IndexOf("Compress", StringComparison.Ordinal) >= 0)) && !named.GetMembers().OfType<IMethodSymbol>().Any(method => method.GetAttributes().Any(attribute => attribute.AttributeClass?.Name.StartsWith("LuminPackOn", StringComparison.Ordinal) == true && attribute.AttributeClass.ContainingNamespace.ToDisplayString() == "LuminPack.Attribute"));
    }
}
