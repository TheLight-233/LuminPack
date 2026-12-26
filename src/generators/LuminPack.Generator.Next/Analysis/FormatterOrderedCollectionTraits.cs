using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace LuminPack.SourceGenerator.Next.Analysis;

/// <summary>Identifies optional ordered collection kernels exposed by the referenced Core.</summary>
internal static class FormatterOrderedCollectionTraits
{
    /// <summary>Checks both halves of a retained sorted tree refill and its typed snapshot operation.</summary>
    /// <param name="compilation">The current consumer metadata.</param>
    /// <param name="collection">The closed set or dictionary type.</param>
    /// <returns>Whether the complete storage contract is present.</returns>
    internal static bool HasSortedRefill(Compilation compilation, INamedTypeSymbol collection)
    {
        bool dictionary = collection.Arity == 2;
        var tree = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var refill = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage+SortedRefill");
        var pair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        var span = compilation.GetTypeByMetadataName("System.Span`1");
        if (tree is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } ||
            refill is not { IsRefLikeType: true, Arity: 0, DeclaredAccessibility: Accessibility.Public } || dictionary && pair is null)
            return false;
        return tree.GetMembers(dictionary ? "ClearSortedDictionary" : "ClearSortedSet").OfType<IMethodSymbol>()
                .Any(m => Matches(m, 2) && Same(m.ReturnType, refill) && m.Parameters[1].Type.SpecialType == SpecialType.System_Int32) &&
            tree.GetMembers(dictionary ? "RefillSortedDictionary" : "TryRefillSortedSet").OfType<IMethodSymbol>()
                .Any(m => Matches(m, 4) && m.ReturnType.SpecialType == (dictionary ? SpecialType.System_Void : SpecialType.System_Boolean) &&
                    m.Parameters[1].Type is IArrayTypeSymbol { IsSZArray: true } array &&
                    Same(array.ElementType, dictionary ? pair!.Construct(m.TypeParameters[0], m.TypeParameters[1]) : m.TypeParameters[0]) &&
                    m.Parameters[2].Type.SpecialType == SpecialType.System_Int32 && Same(m.Parameters[3].Type, refill)) &&
            (!dictionary || span != null && tree.GetMembers("CopyTo").OfType<IMethodSymbol>()
                .Any(m => Matches(m, 2) && m.ReturnsVoid &&
                    Same(m.Parameters[1].Type, span.Construct(pair!.Construct(m.TypeParameters[0], m.TypeParameters[1]))))) &&
            refill.GetMembers("TryCopyTo").OfType<IMethodSymbol>().Any(m =>
                m is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 1, RefKind: RefKind.None,
                    ReturnType.SpecialType: SpecialType.System_Boolean, Parameters.Length: 2 } && Open(m.TypeParameters[0], false) &&
                m.Parameters[0].RefKind == RefKind.None && m.Parameters[0].Type is IArrayTypeSymbol { IsSZArray: true } copy &&
                Same(copy.ElementType, m.TypeParameters[0]) && m.Parameters[1].RefKind == RefKind.None &&
                m.Parameters[1].Type.SpecialType == SpecialType.System_Int32);

        bool Matches(IMethodSymbol method, int length) =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None } &&
            method.Arity == collection.Arity && method.Parameters.Length == length && method.Parameters.All(p => p.RefKind == RefKind.None) &&
            Open(method.TypeParameters[0], dictionary) && (!dictionary || Open(method.TypeParameters[1], false)) &&
            Same(method.Parameters[0].Type, collection.OriginalDefinition.Construct(method.TypeParameters.Cast<ITypeSymbol>().ToArray()));

        static bool Same(ITypeSymbol left, ITypeSymbol right) => SymbolEqualityComparer.Default.Equals(left, right);

        static bool Open(ITypeParameterSymbol type, bool key) => type.ConstraintTypes.IsEmpty &&
            !type.HasUnmanagedTypeConstraint && !type.HasValueTypeConstraint && !type.HasReferenceTypeConstraint &&
            !type.HasConstructorConstraint && (key || !type.HasNotNullConstraint);
    }

    /// <summary>Matches the checked entry view exposed by the consumer's Core.</summary>
    /// <param name="compilation">The consumer compilation.</param>
    /// <returns>Whether the consumer provides checked hash-set traversal.</returns>
    internal static bool HasHashSetTraversal(Compilation compilation)
    {
        var marshal = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var set = compilation.GetTypeByMetadataName("System.Collections.Generic.HashSet`1");
        var view = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal+HashSetView`1");
        return set != null && view != null && marshal?.GetMembers("TryGetHashSetTraversal").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, Parameters.Length: 2,
                ReturnsByRef: false, ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } &&
            method.Parameters[0].RefKind == RefKind.None && method.Parameters[1].RefKind == RefKind.Out &&
            !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasReferenceTypeConstraint &&
            !method.TypeParameters[0].HasConstructorConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, set.Construct(method.TypeParameters[0])) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, view.Construct(method.TypeParameters[0]))) == true;
    }

    /// <summary>Checks the default-priority fast fill for a compatible fixed pair.</summary>
    /// <param name="compilation">The actual consumer references.</param>
    /// <param name="collection">The closed framework queue.</param>
    /// <returns>Whether the checked signature and both element contracts match.</returns>
    internal static bool HasPriorityReader(Compilation compilation, INamedTypeSymbol collection)
    {
        if (!collection.TypeArguments[0].IsUnmanagedType || collection.TypeArguments[0].SpecialType == SpecialType.System_Boolean ||
            collection.TypeArguments[1].SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Int64 or
                SpecialType.System_UInt32 or SpecialType.System_UInt64))
            return false;
        return HasPriorityStorageTransfer(compilation, collection, "TryReadPriorityQueueStorage", "LuminPackReader", 3);
    }

    /// <summary>Checks the exact binary storage writer accepted by the pair formatter.</summary>
    /// <param name="compilation">The actual consumer references.</param>
    /// <param name="collection">The closed framework queue.</param>
    /// <returns>Whether the checked signature and both fixed element types match.</returns>
    internal static bool HasPriorityWriter(Compilation compilation, INamedTypeSymbol collection) =>
        collection.TypeArguments.All(type => type.IsUnmanagedType) &&
        HasPriorityStorageTransfer(compilation, collection, "TryWritePriorityQueueStorage", "LuminPackWriter", 2);

    /// <summary>Checks the optional exact-array writer for native integer heap pairs.</summary>
    /// <param name="compilation">The actual consumer references.</param>
    /// <param name="collection">The closed framework queue.</param>
    /// <returns>Whether the runtime publishes the exact writer and both members use the supported wire widths.</returns>
    internal static bool HasPriorityAllocatingWriter(Compilation compilation, INamedTypeSymbol collection)
    {
        if (!collection.TypeArguments.All(argument => argument.SpecialType is SpecialType.System_Int32 or SpecialType.System_UInt32 or
            SpecialType.System_Int64 or SpecialType.System_UInt64))
            return false;
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            access.GetMembers("TryAllocatePriorityQueueRecord").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2,
                    ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType is IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Byte } &&
                method.TypeParameters.All(type => type.HasUnmanagedTypeConstraint && type.ConstraintTypes.IsEmpty) &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type,
                    collection.OriginalDefinition.Construct(method.TypeParameters[0], method.TypeParameters[1])));
    }

    /// <summary>Matches the reader or writer state, framework queue and optional collection count.</summary>
    /// <param name="compilation">The actual consumer references.</param>
    /// <param name="collection">The closed framework queue.</param>
    /// <param name="name">The runtime operation name.</param>
    /// <param name="state">The serializer state type.</param>
    /// <param name="parameters">The number of parameters required by the operation.</param>
    /// <returns>Whether the runtime publishes the complete signature.</returns>
    private static bool HasPriorityStorageTransfer(Compilation compilation, INamedTypeSymbol collection, string name, string state, int parameters)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var stateType = compilation.GetTypeByMetadataName("LuminPack.Core." + state);
        return stateType != null && access?.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.ReturnType.SpecialType == SpecialType.System_Boolean && method.TypeParameters.All(type => type.HasUnmanagedTypeConstraint) &&
            method.Parameters.Length == parameters && method.Parameters[0].RefKind == RefKind.Ref &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, stateType) &&
            method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                collection.OriginalDefinition.Construct(method.TypeParameters[0], method.TypeParameters[1])) &&
            (parameters == 2 || method.Parameters[2].RefKind == RefKind.None &&
                method.Parameters[2].Type.SpecialType == SpecialType.System_Int32)) == true;
    }

    /// <summary>Checks the profiled writer for sorted string keys and native scalar values.</summary>
    /// <param name="compilation">The actual runtime references.</param>
    /// <returns>Whether the writer accepts both storage arrays and their common count.</returns>
    internal static bool HasStringKeyRuns(Compilation compilation)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        return options != null && writer?.GetMembers("TryWriteStringKeyRuns").OfType<IMethodSymbol>().Any(m =>
            m is { DeclaredAccessibility: Accessibility.Public, IsStatic: false, Arity: 2, RefKind: RefKind.None,
                ReturnType.SpecialType: SpecialType.System_Boolean, Parameters.Length: 3 } &&
            m.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(m.TypeParameters[0].ConstraintTypes[0], options) &&
            m.TypeParameters[1].HasUnmanagedTypeConstraint && m.TypeParameters[1].ConstraintTypes.IsEmpty &&
            m.Parameters.All(p => p.RefKind == RefKind.None) &&
            m.Parameters[0].Type is IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_String } &&
            m.Parameters[1].Type is IArrayTypeSymbol { IsSZArray: true } values &&
            SymbolEqualityComparer.Default.Equals(values.ElementType, m.TypeParameters[1]) &&
            m.Parameters[2].Type.SpecialType == SpecialType.System_Int32) == true;
    }

    /// <summary>Checks the optional checked builder for fresh string heaps.</summary>
    /// <param name="compilation">The actual runtime references.</param>
    /// <param name="collection">The priority queue declaration.</param>
    /// <param name="write">Whether to check the heap writer instead of the binary reader.</param>
    /// <returns>Whether this runtime supports the typed operation.</returns>
    internal static bool HasPriorityStringTransfer(Compilation compilation, INamedTypeSymbol collection, bool write)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var state = compilation.GetTypeByMetadataName(write ? "LuminPack.Core.LuminPackWriter" : "LuminPack.Core.LuminPackReader");
        var text = compilation.GetSpecialType(SpecialType.System_String);
        return state != null && owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            owner.GetMembers(write ? "TryWritePriorityStrings" : "TryReadPriorityStrings").OfType<IMethodSymbol>().Any(m =>
                m is { DeclaredAccessibility: Accessibility.Public, IsStatic: true, Arity: 1, RefKind: RefKind.None,
                    ReturnType.SpecialType: SpecialType.System_Boolean } && m.Parameters.Length == (write ? 2 : 3) &&
                m.TypeParameters[0].HasUnmanagedTypeConstraint && m.TypeParameters[0].ConstraintTypes.IsEmpty &&
                m.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type, state) &&
                m.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(m.Parameters[1].Type,
                    collection.OriginalDefinition.Construct(text, m.TypeParameters[0])) &&
                (write || m.Parameters[2] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 }));
    }

    /// <summary>Checks the complete typed contract for a string heap refill.</summary>
    /// <param name="compilation">The actual runtime metadata.</param>
    /// <param name="collection">The priority queue declaration.</param>
    /// <returns>Whether every generated operation is available.</returns>
    internal static bool HasPriorityStringRefill(Compilation compilation, INamedTypeSymbol collection)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var handle = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess+PriorityStringRefill`1");
        if (owner is not { DeclaredAccessibility: Accessibility.Public, IsStatic: true } ||
            handle is not { IsRefLikeType: true, DeclaredAccessibility: Accessibility.Public } || !Open(handle.TypeParameters[0]))
            return false;
        var text = compilation.GetSpecialType(SpecialType.System_String);
        return owner.GetMembers("TryBeginPriorityStringRefill").OfType<IMethodSymbol>().Any(m =>
                m is { DeclaredAccessibility: Accessibility.Public, IsStatic: true, Arity: 1, RefKind: RefKind.None,
                    ReturnType.SpecialType: SpecialType.System_Boolean, Parameters.Length: 2 } && Open(m.TypeParameters[0]) &&
                m.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type,
                    collection.OriginalDefinition.Construct(text, m.TypeParameters[0])) &&
                m.Parameters[1].RefKind == RefKind.Out && SymbolEqualityComparer.Default.Equals(m.Parameters[1].Type, handle.Construct(m.TypeParameters[0]))) &&
            handle.GetMembers("Next").OfType<IPropertySymbol>().Any(p => p is { IsStatic: false, Parameters.Length: 0,
                GetMethod.DeclaredAccessibility: Accessibility.Public, Type.SpecialType: SpecialType.System_String }) &&
            handle.GetMembers("Enqueue").OfType<IMethodSymbol>().Any(m => Mutator(m, 2) &&
                m.Parameters[0].Type.SpecialType == SpecialType.System_String &&
                SymbolEqualityComparer.Default.Equals(m.Parameters[1].Type, handle.TypeParameters[0])) &&
            handle.GetMembers("Finish").OfType<IMethodSymbol>().Any(m => Mutator(m, 0));

        static bool Mutator(IMethodSymbol method, int length) =>
            method is { DeclaredAccessibility: Accessibility.Public, IsStatic: false, ReturnsVoid: true, Arity: 0 } &&
            method.Parameters.Length == length && method.Parameters.All(p => p.RefKind == RefKind.None);

        static bool Open(ITypeParameterSymbol type) => type.ConstraintTypes.IsEmpty && !type.HasUnmanagedTypeConstraint &&
            !type.HasValueTypeConstraint && !type.HasReferenceTypeConstraint && !type.HasConstructorConstraint && !type.HasNotNullConstraint;
    }

    /// <summary>Checks the checked heap-span and version operations against the actual framework tuple.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="collection">The closed priority queue.</param>
    /// <returns>Whether both operations accept the exact generated signatures.</returns>
    internal static bool HasPriorityTraversal(Compilation compilation, INamedTypeSymbol collection)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        var tuple = compilation.GetTypeByMetadataName("System.ValueTuple`2");
        if (access == null || span == null || tuple == null)
            return false;
        return access.GetMembers("TryGetPriorityQueueTraversal").OfType<IMethodSymbol>().Any(method => Matches(method, true)) &&
            access.GetMembers("CheckPriorityQueueTraversalVersion").OfType<IMethodSymbol>().Any(method => Matches(method, false));

        bool Matches(IMethodSymbol method, bool capture)
        {
            if (!method.IsStatic || method.DeclaredAccessibility != Accessibility.Public || method.Arity != 2 ||
                method.Parameters.Length != (capture ? 3 : 2) || method.Parameters[0].RefKind != RefKind.None ||
                !SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type,
                    collection.OriginalDefinition.Construct(method.TypeParameters[0], method.TypeParameters[1])))
                return false;
            var version = method.Parameters[capture ? 2 : 1];
            if (version.Type.SpecialType != SpecialType.System_Int32 || version.RefKind != (capture ? RefKind.Out : RefKind.None))
                return false;
            return capture ? method.ReturnType.SpecialType == SpecialType.System_Boolean &&
                method.Parameters[1].RefKind == RefKind.Out && method.Parameters[1].Type is INamedTypeSymbol range &&
                SymbolEqualityComparer.Default.Equals(range.OriginalDefinition, span) &&
                range.TypeArguments[0] is INamedTypeSymbol pair &&
                SymbolEqualityComparer.Default.Equals((pair.TupleUnderlyingType ?? pair).OriginalDefinition, tuple) &&
                SymbolEqualityComparer.Default.Equals(pair.TypeArguments[0], method.TypeParameters[0]) &&
                SymbolEqualityComparer.Default.Equals(pair.TypeArguments[1], method.TypeParameters[1]) : method.ReturnsVoid;
        }
    }

    /// <summary>Captures the stack and queue operations usable by one closed sequence.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="collection">The closed framework collection.</param>
    /// <param name="isStack">Whether the sequence is a stack.</param>
    /// <param name="result">The available runtime operations.</param>
    internal static void Capture(Compilation compilation, INamedTypeSymbol collection, bool isStack, List<string> result)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        if (access == null || options == null)
            return;

        var element = collection.TypeArguments[0];
        if (element.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 &&
            HasKernel(isStack ? "TryWriteIntegerStackJson" : "TryWriteIntegerQueueJson", "LuminPackJsonWriter", 2, false, false))
            result.Add("OrderedIntegerJson");
        if (!isStack)
        {
            if ((element.IsReferenceType && element.SpecialType != SpecialType.System_String ||
                element is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T }) &&
                compilation.GetTypeByMetadataName("System.ReadOnlySpan`1") is { } segment &&
                access.GetMembers("TryGetQueueSegments").OfType<IMethodSymbol>().Any(method => QueueMethod(method, 5) &&
                    method.ReturnType.SpecialType == SpecialType.System_Boolean &&
                    method.Parameters[2].RefKind == RefKind.Out && method.Parameters[3].RefKind == RefKind.Out &&
                    SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type, segment.Construct(method.TypeParameters[0])) &&
                    SymbolEqualityComparer.Default.Equals(method.Parameters[3].Type, method.Parameters[2].Type) &&
                    method.Parameters[4].RefKind == RefKind.Out && method.Parameters[4].Type.SpecialType == SpecialType.System_Int32) &&
                access.GetMembers("CheckQueueTraversalVersion").OfType<IMethodSymbol>().Any(method => QueueMethod(method, 2) && method.ReturnsVoid))
                result.Add("QueueSegments");
            if (element.SpecialType == SpecialType.System_String &&
                HasKernel("TryWriteStringQueueStorage", "LuminPackWriter", 1, true, true, SpecialType.System_Boolean))
                result.Add("WriteStringQueueStorage");
            if (element.IsUnmanagedType && HasKernel("TryWriteQueueRecord", "LuminPackWriter", 1, true, false))
                result.Add("WriteQueueRecord");
            return;
        }
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        if (HasStackSpanKernel("RestoreStackFromTop", RefKind.None, SpecialType.System_Void))
            result.Add("RestoreStackFromTop");
        if (element.IsReferenceType)
        {
            if (HasStackSpanKernel("TryGetBottomFirstStackItems", RefKind.Out, SpecialType.System_Boolean))
                result.Add("GetBottomFirstStackItems");
            if (HasStackSpanKernel("RestoreStackFromBottom", RefKind.None, SpecialType.System_Void))
                result.Add("RestoreStackFromBottom");
        }
        if (element.SpecialType == SpecialType.System_String)
        {
            if (HasKernel("TryWriteStringStackStorage", "LuminPackWriter", 1, true, true, SpecialType.System_Boolean))
                result.Add("WriteStringStackStorage");
            if (HasKernel("TryReadStringStackStorage", "LuminPackReader", 1, true, true))
                result.Add("ReadStringStackStorage");
        }
        else if (element.IsUnmanagedType)
        {
            if (HasKernel("TryWriteStackRecord", "LuminPackWriter", 1, true, false))
                result.Add("WriteStackRecord");
            if (HasKernel("TryWriteStackStorage", "LuminPackWriter", 1, true, false))
                result.Add("WriteStackStorage");
            if (HasKernel("TryReadStackStorage", "LuminPackReader", 1, true, false))
                result.Add("ReadStackStorage");
        }

        bool QueueMethod(IMethodSymbol method, int parameters) =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasReferenceTypeConstraint &&
            !method.TypeParameters[0].HasConstructorConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
            method.Parameters.Length == parameters && method.Parameters[0].RefKind == RefKind.None &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, collection.OriginalDefinition.Construct(method.TypeParameters[0])) &&
            method.Parameters[1].RefKind == RefKind.None && method.Parameters[1].Type.SpecialType == SpecialType.System_Int32;

        bool HasStackSpanKernel(string name, RefKind spanKind, SpecialType resultType) =>
            span != null && access.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false, ReturnsByRefReadonly: false, Arity: 1 } &&
                method.ReturnType.SpecialType == resultType && method.Parameters.Length == 2 &&
                method.Parameters[0].RefKind == RefKind.None && method.Parameters[1].RefKind == spanKind &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, collection.OriginalDefinition.Construct(method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, span.Construct(method.TypeParameters[0])));

        bool HasKernel(string name, string state, int arity, bool hasCount, bool text, SpecialType final = SpecialType.System_Int32)
        {
            var stateType = compilation.GetTypeByMetadataName("LuminPack.Core." + state);
            return stateType != null && access.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Arity == arity &&
                method.Parameters.Length == (hasCount ? 3 : 2) && method.Parameters[0].RefKind == RefKind.Ref &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, stateType) && method.Parameters[1].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, text ? collection :
                    collection.OriginalDefinition.Construct(method.TypeParameters[arity - 1])) &&
                (text || method.TypeParameters[arity - 1].HasUnmanagedTypeConstraint) &&
                (arity == 1 && !text || method.TypeParameters[0].HasValueTypeConstraint &&
                    !method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.Length == 1 &&
                    SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options)) &&
                (!hasCount || method.Parameters[2].RefKind == RefKind.None &&
                    method.Parameters[2].Type.SpecialType == final));
        }
    }
}
