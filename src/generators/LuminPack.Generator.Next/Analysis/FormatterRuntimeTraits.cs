using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using LuminPack.SourceGenerator.Next.Rendering.Formatters;

namespace LuminPack.SourceGenerator.Next.Analysis;
/// <summary>Checks optional formatter runtime APIs against the consumer metadata.</summary>
internal static class FormatterRuntimeTraits
{
    /// <summary>Checks the exact callback-free allocating collection writer signature.</summary>
    /// <param name="compilation">The consumer compilation.</param>
    /// <param name="type">The expected framework collection type.</param>
    /// <param name="name">The allocating helper name.</param>
    /// <returns>Whether the runtime exposes the optional allocating writer.</returns>
    internal static bool HasRawRecordWriter(Compilation compilation, INamedTypeSymbol type, string name)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            owner.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1 } &&
                !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
                method.ReturnType is IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Byte } &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type.OriginalDefinition.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the reader's optional short tracked version probe.</summary>
    /// <param name="compilation">The consumer's referenced Core metadata.</param>
    /// <returns>Whether generated readers can probe a complete fixed prefix.</returns>
    internal static bool HasTrackedVersionWindow(Compilation compilation)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var cache = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackVersionMapCache");
        return cache != null && reader?.GetMembers("TryReadTrackedVersion").OfType<IMethodSymbol>().Any(method =>
            !method.IsStatic && method.Arity == 0 && method.DeclaredAccessibility == Accessibility.Public &&
            method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 3 &&
            method.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, cache) &&
            method.Parameters[1].RefKind == RefKind.None && method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
            method.Parameters[2].RefKind == RefKind.Out && method.Parameters[2].Type.SpecialType == SpecialType.System_UInt32) == true;
    }

    /// <summary>Checks for the writer's short tracked UTF-16 version header.</summary>
    /// <param name="compilation">The consumer's referenced Core metadata.</param>
    /// <returns>Whether the generated record can reserve the header and its complete payload together.</returns>
    internal static bool HasTrackedVersionWriter(Compilation compilation)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var cache = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackVersionMapCache");
        return cache != null && writer?.GetMembers("TryWriteTrackedUtf16Version").OfType<IMethodSymbol>().Any(method =>
            !method.IsStatic && method.Arity == 0 && method.DeclaredAccessibility == Accessibility.Public &&
            !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.ReturnType.SpecialType == SpecialType.System_Boolean &&
            method.Parameters.Length == 5 && method.Parameters.All(p => p.RefKind == RefKind.None) &&
            method.Parameters[0].Type.SpecialType == SpecialType.System_Byte &&
            method.Parameters[1].Type.SpecialType == SpecialType.System_UInt32 &&
            method.Parameters[2].Type.SpecialType == SpecialType.System_UInt64 &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[3].Type, cache) &&
            method.Parameters[4].Type.SpecialType == SpecialType.System_Int64) == true;
    }

    /// <summary>Checks whether the referenced version cache can publish an exact alternate table marker.</summary>
    /// <param name="compilation">The consumer's referenced Core metadata.</param>
    /// <returns>Whether the paired cache and its mapped result are available.</returns>
    internal static bool HasVersionPair(Compilation compilation)
    {
        var cache = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackVersionMapCache");
        var slot = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackVersionSlot");
        var match = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackVersionMatch");
        var map = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackDescriptorMap");
        return slot is { TypeKind: TypeKind.Delegate } && match is { TypeKind: TypeKind.Delegate } &&
            cache?.InstanceConstructors.Any(ctor => ctor.DeclaredAccessibility == Accessibility.Public && ctor.Parameters.Length == 2 &&
                SymbolEqualityComparer.Default.Equals(ctor.Parameters[0].Type, slot) &&
                SymbolEqualityComparer.Default.Equals(ctor.Parameters[1].Type, match)) == true &&
            map?.GetMembers("IsExactAlternate").OfType<IPropertySymbol>().Any(property => !property.IsStatic &&
                property.Type.SpecialType == SpecialType.System_Boolean && property.GetMethod?.DeclaredAccessibility == Accessibility.Public) == true;
    }

    /// <summary>Checks the optional collection builder traversal and its element capture operation.</summary>
    /// <param name="compilation">The consumer's runtime references.</param>
    /// <param name="builder">The closed framework builder.</param>
    /// <returns>Whether generated code can use the complete value traversal.</returns>
    internal static bool HasBuilderTraversal(Compilation compilation, INamedTypeSymbol builder)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var traversal = access?.GetTypeMembers("BuilderTraversal", 1).SingleOrDefault();
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            traversal is { IsValueType: true, DeclaredAccessibility: Accessibility.Public } &&
            traversal.GetMembers("MoveNext").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 1 &&
                method.Parameters[0].RefKind == RefKind.Out && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, traversal.TypeParameters[0])) &&
            access.GetMembers("TryGetBuilderTraversal").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 2 &&
                method.Parameters[0].RefKind == RefKind.None && method.Parameters[1].RefKind == RefKind.Out &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, builder.OriginalDefinition.Construct(method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, traversal.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the existing listener-aware insertion API.</summary>
    /// <param name="compilation">The referenced runtime and framework metadata.</param>
    /// <returns>Whether the exact append operation is available.</returns>
    internal static bool HasObservableAppend(Compilation compilation)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var collection = compilation.GetTypeByMetadataName("System.Collections.ObjectModel.ObservableCollection`1");
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && collection is not null &&
            access.GetMembers("AppendObservable").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true } &&
                method.Parameters.Length == 2 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasReferenceTypeConstraint &&
                !method.TypeParameters[0].HasConstructorConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, collection.Construct(method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, method.TypeParameters[0]));
    }

    /// <summary>Checks the listener-aware probe for bulk refill storage.</summary>
    /// <param name="compilation">The referenced runtime and framework metadata.</param>
    /// <returns>Whether the exact list probe is available.</returns>
    internal static bool HasUnobservedObservableList(Compilation compilation)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var collection = compilation.GetTypeByMetadataName("System.Collections.ObjectModel.ObservableCollection`1");
        var list = compilation.GetTypeByMetadataName("System.Collections.Generic.List`1");
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && collection is not null && list is not null &&
            access.GetMembers("GetUnobservedObservableList").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasReferenceTypeConstraint &&
                !method.TypeParameters[0].HasConstructorConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, collection.Construct(method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, list.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the existing exact sequence storage API used to size fresh observable results.</summary>
    /// <param name="compilation">The referenced runtime and framework metadata.</param>
    /// <returns>Whether the public storage operation is available.</returns>
    internal static bool HasSequenceStorage(Compilation compilation)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var sequence = compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1");
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && sequence is not null &&
            access.GetMembers("GetSequenceStorage").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Object &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasReferenceTypeConstraint &&
                !method.TypeParameters[0].HasConstructorConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, sequence.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the optional probe for a fixed backing of the exact framework collection.</summary>
    /// <param name="compilation">The referenced runtime metadata.</param>
    /// <param name="collection">The closed framework collection.</param>
    /// <returns>Whether the source generator can call the complete probe.</returns>
    internal static bool HasFixedCollectionBacking(Compilation compilation, INamedTypeSymbol collection)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            access.GetMembers("HasFixedCollectionBacking").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasReferenceTypeConstraint &&
                !method.TypeParameters[0].HasConstructorConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, collection.OriginalDefinition.Construct(method.TypeParameters[0])));
    }

    /// <summary>Proves the Core staging lease and prefix release APIs are available in the consumer.</summary>
    /// <param name="compilation">The referenced runtime metadata.</param>
    /// <returns>Whether the generated lease can use Core-owned staging.</returns>
    internal static bool HasStaging(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminStaging`1");
        if (owner is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public })
            return false;
        var element = owner.TypeParameters[0];
        var array = compilation.CreateArrayTypeSymbol(element);
        return owner.GetMembers("Rent").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 0, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            SymbolEqualityComparer.Default.Equals(method.ReturnType, array) && method.Parameters.Length == 1 && IsCount(method.Parameters[0])) &&
            owner.GetMembers("Return").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 0, ReturnsVoid: true } &&
                method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, array) && IsCount(method.Parameters[1]));

        static bool IsCount(IParameterSymbol parameter) => parameter.RefKind == RefKind.None && parameter.Type.SpecialType == SpecialType.System_Int32;
    }

    /// <summary>Checks complete grouping spans and lookup cursors against the exact LINQ interfaces.</summary>
    /// <param name="compilation">The consumer compilation.</param>
    /// <param name="source">The grouping or lookup definition.</param>
    /// <param name="lookup">Whether the method must return a bounded lookup cursor.</param>
    /// <returns>Whether the requested traversal and its members are present.</returns>
    internal static bool HasFrameworkTraversal(Compilation compilation, INamedTypeSymbol source, bool lookup)
    {
        const string accessName = "LuminPack.Code.LuminPackCollectionAccess";
        var access = compilation.GetTypeByMetadataName(accessName);
        var result = compilation.GetTypeByMetadataName(lookup ? accessName + "+FrameworkLookupEntries`2" : "System.ReadOnlySpan`1");
        if (access is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } ||
            result is not { DeclaredAccessibility: Accessibility.Public, TypeKind: TypeKind.Struct })
            return false;
        if (lookup)
        {
            var grouping = compilation.GetTypeByMetadataName("System.Linq.IGrouping`2");
            if (grouping == null || !result.GetMembers("Next").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0, Parameters.Length: 0,
                    ReturnsByRef: false, ReturnsByRefReadonly: false } && SymbolEqualityComparer.Default.Equals(method.ReturnType,
                        grouping.Construct(result.TypeParameters[0], result.TypeParameters[1]))))
                return false;
        }
        string name = lookup ? "TryGetFrameworkLookupEntries" : "TryGetFrameworkGroupingSpan";
        return access.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, Parameters.Length: 2,
                ReturnsByRef: false, ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } &&
            method.TypeParameters.All(t => t.ConstraintTypes.IsEmpty && !t.HasNotNullConstraint && !t.HasConstructorConstraint &&
                !t.HasReferenceTypeConstraint && !t.HasValueTypeConstraint && !t.HasUnmanagedTypeConstraint) &&
            method.Parameters[0].RefKind == RefKind.None && method.Parameters[1].RefKind == RefKind.Out &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type,
                source.OriginalDefinition.Construct(method.TypeParameters[0], method.TypeParameters[1])) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, lookup
                ? result.Construct(method.TypeParameters[0], method.TypeParameters[1])
                : result.Construct(method.TypeParameters[1])));
    }

    /// <summary>Checks the exact array allocator for an embedded UTF-16 length record.</summary>
    /// <param name="compilation">The consumer metadata.</param>
    /// <returns>Whether a captured string and its two fixed widths can be passed by value.</returns>
    internal static bool HasTextFieldAllocation(Compilation compilation) =>
        compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter")?.GetMembers("AllocateUtf16Field")
            .OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 0, RefKind: RefKind.None,
                    Parameters.Length: 3, ReturnType: IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Byte } } &&
                method.Parameters.All(item => item.RefKind == RefKind.None) &&
                method.Parameters[0].Type.SpecialType == SpecialType.System_String &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
                method.Parameters[2].Type.SpecialType == SpecialType.System_Int32) == true;

    /// <summary>Checks the framework grouping copy source's exact public signature.</summary>
    /// <param name="compilation">The referenced runtime and framework metadata.</param>
    /// <param name="grouping">The closed grouping being projected.</param>
    /// <returns>Whether the optional grouping optimization is callable.</returns>
    internal static bool HasFrameworkGroupingCopy(Compilation compilation, INamedTypeSymbol grouping)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var collection = compilation.GetTypeByMetadataName("System.Collections.Generic.ICollection`1");
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && collection != null &&
            access.GetMembers("GetFrameworkGroupingCopySource").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type,
                    grouping.OriginalDefinition.Construct(method.TypeParameters[0], method.TypeParameters[1])) &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, collection.Construct(method.TypeParameters[1])));
    }

    /// <summary>Checks for the bounded marker-prefixed nullable writer on the referenced binary state.</summary>
    /// <param name="compilation">The referenced runtime metadata.</param>
    /// <returns>Whether the generator can emit the bounded span fast path.</returns>
    internal static bool HasFramedNullableSpanWriter(Compilation compilation)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var nullable = compilation.GetSpecialType(SpecialType.System_Nullable_T);
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        return writer is not null && span is not null &&
            writer.GetMembers("TryWriteFramedNullableSpan").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                method.TypeParameters[0].ConstraintTypes.IsEmpty && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, span.Construct(nullable.Construct(method.TypeParameters[0]))));
    }

    /// <summary>Checks for the bounded reader of a marker-prefixed nullable integer span.</summary>
    /// <param name="compilation">The consuming compilation and its runtime metadata.</param>
    /// <param name="element">The closed element type.</param>
    /// <returns>Whether the runtime supports reading the exact framed element.</returns>
    internal static bool HasFramedNullableInt32Reader(Compilation compilation, ITypeSymbol element)
    {
        if (element is not INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ||
            nullable.TypeArguments[0].SpecialType != SpecialType.System_Int32)
            return false;
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var span = compilation.GetTypeByMetadataName("System.Span`1")?.Construct(element);
        return reader != null && span != null &&
            reader.GetMembers("ReadFramedNullableInt32s").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0, ReturnsVoid: true } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, span));
    }

    /// <summary>Recognizes the complete Core contract for nullable collection storage.</summary>
    /// <param name="compilation">The consuming compilation and its Core reference.</param>
    /// <returns>Whether the selected runtime exposes the complete block contract.</returns>
    internal static bool HasNullableCollectionStorage(Compilation compilation)
    {
        var operations = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackNullableRectangle");
        var layout = compilation.GetTypeByMetadataName("LuminPack.Utility.ILuminNullableStorageLayout");
        return operations is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            layout is { TypeKind: TypeKind.Interface, DeclaredAccessibility: Accessibility.Public } &&
            HasBlock("Write", 4) && HasBlock("Validate", 5) && HasBlock("Read", 4) &&
            HasBlock("WriteCollection", 4) && HasBlock("ReadCollection", 4) &&
            Methods("ValidateNative", 1, 2).Any() && Methods("ReadNative", 1, 2).Any();

        bool HasBlock(string name, int count) => Methods(name, 2, count).Any(method =>
            method.TypeParameters[1].HasValueTypeConstraint &&
            method.TypeParameters[1].ConstraintTypes.Length == 1 &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[1].ConstraintTypes[0], layout));
        IEnumerable<IMethodSymbol> Methods(string name, int arity, int count) =>
            operations!.GetMembers(name).OfType<IMethodSymbol>().Where(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, ReturnsVoid: true } &&
                method.Arity == arity && method.Parameters.Length == count && method.Parameters[0].RefKind == RefKind.Ref &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint);
    }

    /// <summary>Checks for the optional direct Tagged transfer into an existing rectangle.</summary>
    /// <param name="compilation">The consumer's runtime and platform references.</param>
    /// <returns>Whether generated reads can use the exact transfer signature.</returns>
    internal static bool HasReusableTaggedRectangle(Compilation compilation)
    {
        var operations = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackNullableRectangle");
        var layout = compilation.GetTypeByMetadataName("LuminPack.Utility.ILuminNullableStorageLayout");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var span = compilation.GetTypeByMetadataName("System.Span`1");
        var nullable = compilation.GetSpecialType(SpecialType.System_Nullable_T);
        return operations is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            layout != null && reader != null && span != null &&
            operations.GetMembers("ReadReusableTagged").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, ReturnsVoid: true } &&
                method.Parameters.Length == 3 && method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                method.TypeParameters[1].HasValueTypeConstraint && method.TypeParameters[1].ConstraintTypes.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[1].ConstraintTypes[0], layout) &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, span.Construct(nullable.Construct(method.TypeParameters[0]))) &&
                method.Parameters[2].RefKind == RefKind.None && method.Parameters[2].Type.SpecialType == SpecialType.System_Byte);
    }

    /// <summary>Checks the referenced runtime for the present nullable native-payload reader.</summary>
    /// <param name="compilation">The consuming compilation's runtime metadata.</param>
    /// <returns>Whether the exact advancing reader entry is available.</returns>
    internal static bool HasNativeNullablePayloadReader(Compilation compilation)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var nullable = compilation.GetSpecialType(SpecialType.System_Nullable_T);
        return reader != null && reader.GetMembers("ReadNativeNullablePayload").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true } &&
            method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
            method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.Ref &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, nullable.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the optional owning reader for an exact scalar sorted list.</summary>
    /// <param name="compilation">The referenced framework and Core metadata.</param>
    /// <param name="list">The selected exact framework list.</param>
    /// <returns>Whether the reader has the expected public metadata.</returns>
    internal static bool HasSeededSortedListKeys(Compilation compilation, INamedTypeSymbol list)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var key = compilation.GetSpecialType(SpecialType.System_String);
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && reader != null && options != null &&
            access.GetMembers("TryReadSeededSortedListKeys").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2,
                    ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 3 &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    list.OriginalDefinition.Construct(key, method.TypeParameters[0])) &&
                method.Parameters[2].RefKind == RefKind.None && method.Parameters[2].Type.SpecialType == SpecialType.System_Int32 &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                method.TypeParameters[1].HasValueTypeConstraint && !method.TypeParameters[1].HasUnmanagedTypeConstraint &&
                method.TypeParameters[1].ConstraintTypes.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[1].ConstraintTypes[0], options));
    }

    /// <summary>Checks the optional stable-key reader for the exact framework wrapper.</summary>
    /// <param name="compilation">The referenced Core and framework metadata.</param>
    /// <param name="wrapper">The selected framework wrapper.</param>
    /// <returns>Whether the exact public reader is available.</returns>
    internal static bool HasStableReadOnlyDictionaryRead(Compilation compilation, INamedTypeSymbol wrapper)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var key = compilation.GetSpecialType(SpecialType.System_String);
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && reader != null && options != null &&
            access.GetMembers("TryReadStableReadOnlyDictionary").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2,
                    ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 2 &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    wrapper.OriginalDefinition.Construct(key, method.TypeParameters[0])) &&
                !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasReferenceTypeConstraint &&
                !method.TypeParameters[0].HasConstructorConstraint && !method.TypeParameters[0].HasNotNullConstraint &&
                method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                method.TypeParameters[1].HasValueTypeConstraint && !method.TypeParameters[1].HasUnmanagedTypeConstraint &&
                method.TypeParameters[1].ConstraintTypes.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[1].ConstraintTypes[0], options));
    }

    /// <summary>Checks the optional dictionary backing getter for a framework read-only wrapper.</summary>
    /// <param name="compilation">The consuming compilation and its Core references.</param>
    /// <param name="wrapper">The dictionary wrapper symbol.</param>
    /// <returns>Whether the referenced helper has the expected signature.</returns>
    internal static bool HasReadOnlyStringDictionaryStorage(Compilation compilation, INamedTypeSymbol wrapper)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var dictionary = compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2");
        var text = compilation.GetSpecialType(SpecialType.System_String);
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && dictionary != null &&
            access.GetMembers("GetReadOnlyStringDictionaryStorage").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1,
                    ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                method.TypeParameters[0] is { HasValueTypeConstraint: false, HasReferenceTypeConstraint: false, HasConstructorConstraint: false } parameter &&
                parameter.ConstraintTypes.IsEmpty &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type,
                    wrapper.OriginalDefinition.Construct(text, parameter)) &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, dictionary.Construct(text, parameter)));
    }

    /// <summary>Checks the generic writer taking a sequence of string-keyed pairs.</summary>
    /// <param name="compilation">The consuming project.</param>
    /// <returns>Whether the exact runtime operation is available.</returns>
    internal static bool HasStringMapRecord(Compilation compilation)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var sequence = compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1");
        var pair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && sequence is not null && pair is not null &&
            access.GetMembers("TryAllocateStringMapRecord").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType is IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Byte } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                method.TypeParameters[0] is { HasReferenceTypeConstraint: false, HasValueTypeConstraint: false, HasConstructorConstraint: false,
                    HasUnmanagedTypeConstraint: false, HasNotNullConstraint: false, ConstraintTypes.IsEmpty: true } &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, sequence.Construct(
                    pair.Construct(compilation.GetSpecialType(SpecialType.System_String), method.TypeParameters[0]))));
    }

    /// <summary>Checks the exact allocating writer for sequences of UTF-16 length strings.</summary>
    /// <param name="compilation">The referenced runtime and framework metadata.</param>
    /// <param name="type">The generic sequence definition the runtime helper accepts.</param>
    /// <param name="name">The exact allocating helper to bind.</param>
    /// <returns>Whether the consumer can allocate a string sequence record directly.</returns>
    internal static bool HasStringSequenceRecord(Compilation compilation,
        string type = "System.Collections.Generic.IEnumerable`1", string name = "TryAllocateStringSequenceRecord")
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var sequence = compilation.GetTypeByMetadataName(type);
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && sequence is not null &&
            access.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 0, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType is IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Byte } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, sequence.Construct(compilation.GetSpecialType(SpecialType.System_String))));
    }

    /// <summary>Checks the binary writer that accepts an enumerable string wrapper.</summary>
    /// <param name="compilation">The referenced runtime and framework metadata.</param>
    /// <returns>Whether the exact profile-aware operation is available.</returns>
    internal static bool HasWrappedStringWriter(Compilation compilation)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var sequence = compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            options is not null && sequence is not null && writer is not null &&
            access.GetMembers("TryWriteWrappedStrings").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean &&
                method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                method.TypeParameters[0].ConstraintTypes.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
                method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.Ref &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) && method.Parameters[1].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, sequence.Construct(compilation.GetSpecialType(SpecialType.System_String))));
    }

    /// <summary>Checks a complete collection operation against the actual referenced API.</summary>
    /// <param name="compilation">The referenced runtime and framework metadata.</param>
    /// <param name="collection">The framework collection type.</param>
    /// <param name="owner">The fully qualified operation owner.</param>
    /// <param name="name">The operation name.</param>
    /// <param name="state">The reader or writer type name.</param>
    /// <param name="result">The required result type.</param>
    /// <param name="takesCount">Whether the operation takes a count, with no profile type parameter.</param>
    /// <param name="nullableElement">Whether the element is the nullable form of the unmanaged parameter, with no profile.</param>
    /// <returns>Whether the exact public signature exists.</returns>
    internal static bool HasCollectionTransfer(Compilation compilation, INamedTypeSymbol collection, string owner, string name,
        string state, SpecialType result, bool takesCount, bool nullableElement = false)
    {
        var access = compilation.GetTypeByMetadataName(owner);
        var operationState = compilation.GetTypeByMetadataName("LuminPack.Core." + state);
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        bool hasProfile = !takesCount && !nullableElement;
        var nullable = nullableElement ? compilation.GetSpecialType(SpecialType.System_Nullable_T) : null;
        if (access is null || !access.IsStatic || access.DeclaredAccessibility != Accessibility.Public ||
            operationState is null || (hasProfile && options is null))
            return false;
        return access.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            method.IsStatic && method.DeclaredAccessibility == Accessibility.Public &&
            method.Arity == (hasProfile ? 2 : 1) && method.ReturnType.SpecialType == result &&
            !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
            method.TypeParameters[method.Arity - 1].HasUnmanagedTypeConstraint &&
            method.TypeParameters[method.Arity - 1].ConstraintTypes.IsEmpty &&
            (!hasProfile || (method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                method.TypeParameters[0].ConstraintTypes.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options))) &&
            method.Parameters.Length == (takesCount ? 3 : 2) &&
            method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, operationState) &&
            method.Parameters[1].RefKind == RefKind.None &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, collection.OriginalDefinition.Construct(
                nullable?.Construct(method.TypeParameters[0]) ?? (ITypeSymbol)method.TypeParameters[method.Arity - 1])) &&
            (!takesCount || (method.Parameters[2].RefKind == RefKind.None && method.Parameters[2].Type.SpecialType == SpecialType.System_Int32)));
    }

    /// <summary>Checks a profile-aware span operation on a reader or writer.</summary>
    /// <param name="compilation">The referenced runtime and framework metadata.</param>
    /// <param name="owner">The short reader or writer name.</param>
    /// <param name="name">The optional runtime operation.</param>
    /// <param name="element">The span's element type.</param>
    /// <param name="withCaptureOrder">Whether the operation takes a second argument for the input load order.</param>
    /// <returns>Whether the expected public overload exists.</returns>
    internal static bool HasReadOnlySpanWriter(Compilation compilation, string owner, string name, ITypeSymbol element, bool withCaptureOrder = false)
    {
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        var type = compilation.GetTypeByMetadataName("LuminPack.Core." + owner);
        if (options is null || span is null || type is null)
            return false;
        var closedSpan = span.Construct(element);
        return type.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.ReturnsVoid &&
            method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
            method.TypeParameters[0].ConstraintTypes.Length == 1 &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.Parameters.Length == (withCaptureOrder ? 2 : 1) && method.Parameters[0].RefKind == RefKind.None &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, closedSpan) &&
            (!withCaptureOrder || method.Parameters[1].RefKind == RefKind.None &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Boolean));
    }

    /// <summary>Checks the profile-aware string slot reader on the referenced binary runtime.</summary>
    /// <param name="compilation">The referenced runtime and framework metadata.</param>
    /// <param name="element">The string element of the destination span.</param>
    /// <returns>Whether a compatible public reader is available.</returns>
    internal static bool HasStringSpanReader(Compilation compilation, ITypeSymbol element)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var span = compilation.GetTypeByMetadataName("System.Span`1")?.Construct(element);
        return reader is not null && options is not null && span is not null &&
            reader.GetMembers("ReadStrings").OfType<IMethodSymbol>().Any(method =>
                !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.ReturnsVoid &&
                method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                method.TypeParameters[0].ConstraintTypes.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, span));
    }

    /// <summary>Checks the two backing arrays supplied to a fresh sorted-list reader.</summary>
    /// <param name="compilation">The consumer compilation.</param>
    /// <param name="list">The sorted list being formatted.</param>
    /// <returns>Whether the consumer exposes writable sorted-list storage.</returns>
    internal static bool HasSortedListArrays(Compilation compilation, INamedTypeSymbol list)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return access?.GetMembers("TryGetSortedListStorage").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, Parameters.Length: 3,
                ReturnsByRef: false, ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } &&
            method.Parameters[0].RefKind == RefKind.None &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, list.OriginalDefinition.Construct(method.TypeParameters[0], method.TypeParameters[1])) &&
            IsArray(method, 1) && IsArray(method, 2) && method.TypeParameters.All(type =>
                !type.HasValueTypeConstraint && !type.HasReferenceTypeConstraint && !type.HasConstructorConstraint && type.ConstraintTypes.IsEmpty)) == true;

        static bool IsArray(IMethodSymbol method, int index) =>
            method.Parameters[index].RefKind == RefKind.Out && method.Parameters[index].Type is IArrayTypeSymbol { IsSZArray: true } array &&
            SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[index - 1]);
    }

    /// <summary>Checks the matching sorted traversal factory and its item or complete-pair step.</summary>
    /// <param name="compilation">The consumer's framework and runtime metadata.</param>
    /// <param name="source">The closed sorted set or dictionary.</param>
    /// <returns>Whether a verified tree can supply entries to the existing generated JSON loop.</returns>
    internal static bool HasSortedTraversal(Compilation compilation, INamedTypeSymbol source)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var cursor = owner?.GetTypeMembers("SortedTraversal", 1).SingleOrDefault();
        var pair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        if (owner is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } ||
            cursor is not { IsRefLikeType: true, DeclaredAccessibility: Accessibility.Public } || pair is null ||
            !cursor.GetMembers("TryTake").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, Arity: 0, DeclaredAccessibility: Accessibility.Public, Parameters.Length: 1,
                    ReturnsByRef: false, ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } &&
                method.Parameters[0].RefKind == RefKind.Out &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, cursor.TypeParameters[0])))
            return false;
        foreach (var method in owner.GetMembers("TryGetSortedTraversal").OfType<IMethodSymbol>())
        {
            if (method is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Parameters.Length: 2,
                    ReturnsByRef: false, ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } ||
                method.Arity != source.Arity || method.Parameters[0].RefKind != RefKind.None || method.Parameters[1].RefKind != RefKind.Out ||
                method.TypeParameters.Any(t => t.HasValueTypeConstraint || t.HasReferenceTypeConstraint || t.HasConstructorConstraint ||
                    t.HasNotNullConstraint && (method.Arity != 2 || t.Ordinal != 0) || !t.ConstraintTypes.IsEmpty))
                continue;
            var args = method.TypeParameters.Cast<ITypeSymbol>().ToArray();
            var item = args.Length == 1 ? args[0] : pair.Construct(args);
            if (SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, source.OriginalDefinition.Construct(args)) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, cursor.Construct(item)))
                return true;
        }
        return false;
    }

    /// <summary>Checks both halves of the checked sorted-list traversal.</summary>
    /// <param name="compilation">The consumer's referenced runtime.</param>
    /// <returns>Whether the runtime can capture and validate the matching sorted-list storage.</returns>
    internal static bool HasSortedListTraversal(Compilation compilation)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var list = compilation.GetTypeByMetadataName("System.Collections.Generic.SortedList`2");
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        if (access is null || list is null || span is null)
            return false;
        bool Matches(IMethodSymbol method, bool capture)
        {
            if (!method.IsStatic || method.DeclaredAccessibility != Accessibility.Public || method.Arity != 2 ||
                method.Parameters.Length != (capture ? 4 : 2) || method.Parameters[0].RefKind != RefKind.None ||
                !SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, list.Construct(method.TypeParameters[0], method.TypeParameters[1])))
                return false;
            var version = method.Parameters[capture ? 3 : 1];
            if (version.Type.SpecialType != SpecialType.System_Int32 || version.RefKind != (capture ? RefKind.Out : RefKind.None))
                return false;
            return capture ? method.ReturnType.SpecialType == SpecialType.System_Boolean &&
                method.Parameters[1].RefKind == RefKind.Out && method.Parameters[2].RefKind == RefKind.Out &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, span.Construct(method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type, span.Construct(method.TypeParameters[1])) : method.ReturnsVoid;
        }
        return access.GetMembers("TryGetSortedListTraversal").OfType<IMethodSymbol>().Any(method => Matches(method, true)) &&
            access.GetMembers("CheckSortedListTraversalVersion").OfType<IMethodSymbol>().Any(method => Matches(method, false));
    }

    /// <summary>Checks for the runtime predicate identifying built-in strict JSON profiles.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>Whether the exact profile predicate can be emitted.</returns>
    internal static bool HasStrictJsonProfile(Compilation compilation)
    {
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        return options != null && reader?.GetMembers("IsBuiltInStrictJson").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, Arity: 1, Parameters.Length: 0, DeclaredAccessibility: Accessibility.Public,
                RefKind: RefKind.None, ReturnType.SpecialType: SpecialType.System_Boolean } &&
            method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options)) == true;
    }

    /// <summary>Checks whether the generated list loop can distinguish owned buffers from external destinations.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>Whether the JSON writer exposes its buffer owner.</returns>
    internal static bool HasJsonWriterOwner(Compilation compilation)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonWriter");
        var owner = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminBufferWriter");
        return owner is { IsReferenceType: true } && writer?.GetMembers("Owner").OfType<IPropertySymbol>().Any(property =>
            !property.IsStatic && !property.IsIndexer && property.GetMethod?.DeclaredAccessibility == Accessibility.Public &&
            SymbolEqualityComparer.Default.Equals(property.Type, owner)) == true;
    }

    /// <summary>Checks one exact string run overload on the referenced JSON reader.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="destination">The closed staging span or list type.</param>
    /// <param name="existing">Whether the reader must keep equal strings in initialized slots.</param>
    /// <param name="indexed">Whether the list loop supplies an initial index.</param>
    /// <returns>Whether the reader accepts that destination and returns the completed count.</returns>
    internal static bool HasJsonStringRunReader(Compilation compilation, INamedTypeSymbol? destination,
        bool existing = false, bool indexed = false) =>
        HasJsonRunReader(compilation, existing ? "ReadExistingStringRun" : "ReadFreshStringRun", destination, RefKind.None,
            indexed ? RefKind.None : (RefKind?)null);

    /// <summary>Checks a verified contiguous or stack prefix against the exact runtime reader.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="chain">Whether the caller advances an immutable forward chain by reference.</param>
    /// <returns>Whether the reader accepts the candidate type and returns a completed count.</returns>
    internal static bool HasMatchingJsonStrings(Compilation compilation, bool chain)
    {
        var type = compilation.GetTypeByMetadataName(chain ? "System.Collections.Immutable.ImmutableStack`1" : "System.ReadOnlySpan`1");
        return HasJsonRunReader(compilation, chain ? "ReadMatchingStackRun" : "ReadMatchingStringRun",
            type?.Construct(compilation.GetSpecialType(SpecialType.System_String)), chain ? RefKind.Ref : RefKind.None, null);
    }

    /// <summary>Checks the exact string-array lookahead with a matched-prefix output.</summary>
    /// <param name="compilation">The consumer's runtime references.</param>
    /// <returns>Whether the reader accepts a string span and an output count.</returns>
    internal static bool HasJsonStringArrayPrefix(Compilation compilation) =>
        HasJsonRunReader(compilation, "CountAndMatchStringArray",
            compilation.GetTypeByMetadataName("System.ReadOnlySpan`1")?.Construct(compilation.GetSpecialType(SpecialType.System_String)),
            RefKind.None, RefKind.Out);

    /// <summary>Checks a profile-aware run reader against the selected storage and return type.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="operation">The expected instance method.</param>
    /// <param name="destination">The exact closed storage type.</param>
    /// <param name="storage">The passing mode of the first parameter.</param>
    /// <param name="integer">The passing mode for an optional second integer argument.</param>
    /// <returns>Whether the runtime exposes the required overload.</returns>
    private static bool HasJsonRunReader(Compilation compilation, string operation, INamedTypeSymbol? destination,
        RefKind storage, RefKind? integer)
    {
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        return options != null && destination != null && reader?.GetMembers(operation).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, Arity: 1, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None,
                ReturnType.SpecialType: SpecialType.System_Int32 } &&
            method.Parameters.Length == (integer.HasValue ? 2 : 1) &&
            (!integer.HasValue || method.Parameters[1].RefKind == integer.Value &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32) &&
            method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.Parameters[0].RefKind == storage && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, destination)) == true;
    }

    /// <summary>Checks the floating-point row reader and its generic staging span.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>Whether consecutive rows can use the referenced reader.</returns>
    internal static bool HasJsonFloatingPointRows(Compilation compilation)
    {
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        var span = compilation.GetTypeByMetadataName("System.Span`1");
        return options != null && span != null && reader?.GetMembers("ReadFreshFloatingPointRows").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, Arity: 2, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None,
                ReturnType.SpecialType: SpecialType.System_Int32, Parameters.Length: 1 } &&
            method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.TypeParameters[1] is { HasValueTypeConstraint: false, HasReferenceTypeConstraint: false, HasConstructorConstraint: false, ConstraintTypes.Length: 0 } &&
            method.Parameters[0].RefKind == RefKind.None &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, span.Construct(method.TypeParameters[1]))) == true;
    }

    /// <summary>Checks the span-based integer reader before emitting bounded local storage.</summary>
    /// <param name="compilation">The consumer metadata.</param>
    /// <returns>Whether a built-in integer span and an output count can be supplied.</returns>
    internal static bool HasJsonLocalIntegerRun(Compilation compilation)
    {
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        var span = compilation.GetTypeByMetadataName("System.Span`1");
        return options != null && span != null && reader?.GetMembers("TryReadLocalIntegerRun").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, Arity: 2, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None,
                ReturnType.SpecialType: SpecialType.System_Boolean, Parameters.Length: 2 } &&
            method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.TypeParameters[1] is { HasUnmanagedTypeConstraint: true, ConstraintTypes.Length: 0 } &&
            method.Parameters[0].RefKind == RefKind.None &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, span.Construct(method.TypeParameters[1])) &&
            method.Parameters[1] is { RefKind: RefKind.Out, Type.SpecialType: SpecialType.System_Int32 }) == true;
    }

    /// <summary>Requires an unconstrained list return and a read-only span of the same element type.</summary>
    /// <param name="compilation">The consuming project and its Core references.</param>
    /// <returns>Whether the runtime can commit a complete scalar list in one operation.</returns>
    internal static bool HasJsonListCommit(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var list = compilation.GetTypeByMetadataName("System.Collections.Generic.List`1");
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && list != null && span != null &&
            owner.GetMembers("CommitJsonList").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None,
                    Arity: 1, Parameters.Length: 2 } &&
                method.TypeParameters[0] is { HasValueTypeConstraint: false, HasReferenceTypeConstraint: false,
                    HasNotNullConstraint: false, HasConstructorConstraint: false, ConstraintTypes.Length: 0 } &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, list.Construct(method.TypeParameters[0])) &&
                method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, method.ReturnType) &&
                method.Parameters[1].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, span.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the full reader contract for a leased or owned primitive array.</summary>
    /// <param name="compilation">The consumer metadata.</param>
    /// <param name="operation">The exact name of the requested reader.</param>
    /// <param name="withCount">Whether a lease requires a separate initialized element count.</param>
    /// <returns>Whether the locally referenced runtime exposes the complete contract.</returns>
    internal static bool HasJsonIntegerRunReader(Compilation compilation, string operation = "TryRentIntegerArray", bool withCount = true)
    {
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        return options != null && reader?.GetMembers(operation).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, Arity: 2, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None } &&
            method.ReturnType.SpecialType == SpecialType.System_Boolean &&
            method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.TypeParameters[1] is { HasValueTypeConstraint: false, HasReferenceTypeConstraint: false, HasConstructorConstraint: false, ConstraintTypes.Length: 0 } &&
            method.Parameters.Length == (withCount ? 2 : 1) && method.Parameters[0].RefKind == RefKind.Out &&
            method.Parameters[0].Type is IArrayTypeSymbol { IsSZArray: true } array &&
            SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[1]) &&
            (!withCount || (method.Parameters[1].RefKind == RefKind.Out && method.Parameters[1].Type.SpecialType == SpecialType.System_Int32))) == true;
    }

    /// <summary>Checks the read-only structural hint before emitting a presized JSON list.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <returns>Whether the runtime exposes the profile-aware array capacity hint.</returns>
    internal static bool HasJsonArrayCapacityHint(Compilation compilation) => HasJsonCapacityHint(compilation, "GetArrayCapacityHint");

    /// <summary>Checks a parameterless JSON reader operation with the compiled profile contract.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="operation">The requested Core method.</param>
    /// <returns>Whether the reader provides the exact Boolean operation.</returns>
    internal static bool HasJsonTokenReader(Compilation compilation, string operation)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        return options != null && reader?.GetMembers(operation).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, Arity: 1, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None,
                Parameters.Length: 0, ReturnType.SpecialType: SpecialType.System_Boolean } &&
            method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options)) == true;
    }

    /// <summary>Checks the two complete generated property literals and the reader's profile contract.</summary>
    /// <param name="compilation">The consuming compilation and its referenced runtime.</param>
    /// <param name="operation">The generated field or adjacent property selector.</param>
    /// <returns>Whether a generated case may select the matched field directly.</returns>
    internal static bool HasJsonPropertyHead(Compilation compilation, string operation)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        if (reader == null || options == null || span == null)
            return false;
        var utf8 = span.Construct(compilation.GetSpecialType(SpecialType.System_Byte));
        var utf16 = span.Construct(compilation.GetSpecialType(SpecialType.System_Char));
        return reader.GetMembers(operation).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, Arity: 1, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None } &&
            method.ReturnType.SpecialType == SpecialType.System_Boolean &&
            method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.None && method.Parameters[1].RefKind == RefKind.None &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, utf8) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, utf16));
    }

    /// <summary>Checks the exact key and value-head reader before emitting a fresh property loop.</summary>
    /// <param name="compilation">The consuming compilation and its referenced runtime.</param>
    /// <returns>Whether the reader accepts a closed profile and an output string.</returns>
    internal static bool HasCompactJsonProperty(Compilation compilation)
        => HasJsonTextReader(compilation, "TryReadCompactProperty", compilation.GetSpecialType(SpecialType.System_String));

    /// <summary>Checks the optional integer property reader and both generic constraints.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="compact">Whether the method must also check the separator and select the value.</param>
    /// <returns>Whether the reader can decode a canonical integer key into its declared type.</returns>
    internal static bool HasJsonIntegerProperty(Compilation compilation, bool compact)
    {
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        string operation = compact ? "TryReadIntegerProperty" : "TryReadIntegerPropertyName";
        int key = compact ? 1 : 0;
        return options != null && reader?.GetMembers(operation).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, Arity: 2, RefKind: RefKind.None, DeclaredAccessibility: Accessibility.Public,
                ReturnType.SpecialType: SpecialType.System_Boolean } &&
            method.Parameters.Length == key + 1 && (!compact || method.Parameters[0] is
                { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Boolean }) &&
            method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.TypeParameters[1] is { HasUnmanagedTypeConstraint: true, ConstraintTypes.Length: 0 } &&
            method.Parameters[key].RefKind == RefKind.Out &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[key].Type, method.TypeParameters[1])) == true;
    }

    /// <summary>Checks the optional literal reader and the exact span type of the consuming compilation.</summary>
    /// <param name="compilation">The consuming compilation and its referenced runtime.</param>
    /// <returns>Whether the reader returns a UTF-16 span under a compiled profile.</returns>
    internal static bool HasJsonStringLiteral(Compilation compilation) =>
        HasJsonTextReader(compilation, "TryReadNextStringLiteral",
            compilation.GetTypeByMetadataName("System.ReadOnlySpan`1")?.Construct(compilation.GetSpecialType(SpecialType.System_Char)));

    /// <summary>Checks a profile-aware JSON reader with one output parameter.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="operation">The reader method name.</param>
    /// <param name="output">The exact output type.</param>
    /// <returns>Whether the method matches the generated call.</returns>
    private static bool HasJsonTextReader(Compilation compilation, string operation, ITypeSymbol? output)
    {
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        return options != null && output != null && reader?.GetMembers(operation).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, Arity: 1, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None } &&
            method.ReturnType.SpecialType == SpecialType.System_Boolean &&
            method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.Out &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, output)) == true;
    }

    /// <summary>Checks the exact capacity operation against the referenced JSON reader.</summary>
    /// <param name="compilation">The consumer metadata.</param>
    /// <param name="operation">The name of the checked capacity method.</param>
    /// <returns>Whether the runtime exposes the profile-aware capacity hint.</returns>
    internal static bool HasJsonCapacityHint(Compilation compilation, string operation)
    {
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        return options != null && reader?.GetMembers(operation).OfType<IMethodSymbol>().Any(method =>
            !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public &&
            !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.ReturnType.SpecialType == SpecialType.System_Int32 &&
            method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
            method.TypeParameters[0].ConstraintTypes.Length == 1 &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
            method.Parameters[0].Type.SpecialType == SpecialType.System_Int32) == true;
    }

    /// <summary>Recognizes established raw framework scalar storage.</summary>
    /// <param name = "type">The declared type or its source-ready spelling.</param>
    /// <returns>Whether the requested contract or capability is available.</returns>
    private static bool IsKnownScalar(ITypeSymbol type) => type != null && type.IsUnmanagedType && (type.SpecialType != SpecialType.None || FrameworkScalarBody.Contains(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
    /// <summary>Checks the compiled string-key comparer guard against the referenced reader.</summary>
    /// <param name = "compilation">The consuming compilation and its runtime references.</param>
    /// <returns>Whether the requested contract or capability is available.</returns>
    internal static bool HasEnumeratedStringKeyCheck(Compilation compilation) => compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader")?.GetMembers("CanReuseEnumeratedStringKey").OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None && method.Parameters[0].Type.ToDisplayString() == "System.Collections.Generic.IEqualityComparer<string>") == true;
    /// <summary>Checks the closed small native storage family and the referenced runtime's grouped-store capability.</summary>
    /// <param name = "element">The exact collection element type.</param>
    /// <param name = "compilation">The consumer compilation supplying the actual runtime API.</param>
    /// <returns>Whether generation may select the one-/two-byte dense hash-set writer.</returns>
    internal static bool CanGroupSmallHashSetWrites(ITypeSymbol element, Compilation compilation)
    {
        if (!IsKnownScalar(element))
            return false;
        bool small = element.SpecialType is SpecialType.System_Boolean or SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Char || element.MetadataName == "Half" && element.ContainingNamespace.ToDisplayString() == "System";
        return small && compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal")?.GetMembers("WriteSmallHashSetRaw").OfType<IMethodSymbol>().Any(method => method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.Ref && method.ReturnsVoid) == true;
    }

    /// <summary>Checks the runtime's optional fresh sorted-set builder.</summary>
    /// <param name = "element">The closed element formatter contract.</param>
    /// <param name = "compilation">The consumer compilation supplying the referenced runtime.</param>
    /// <returns>Whether a fresh set may avoid the public constructor's sort for ordered input.</returns>
    /// <remarks>Any element type qualifies: the builder uses the same default comparer as the constructor, checking the
    /// order with one comparison per element and falling back to the constructor otherwise.</remarks>
    internal static bool CanBuildSortedSet(ITypeSymbol element, Compilation compilation)
    {
        return element is not null && compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage")?.GetMembers("CreateSortedSet").OfType<IMethodSymbol>().Any(method => method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.None && method.Parameters[1].RefKind == RefKind.None && method.Parameters[0].Type is IArrayTypeSymbol { Rank: 1 } array && SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[0]) && method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 && method.ReturnType is INamedTypeSymbol { MetadataName: "SortedSet`1", TypeArguments.Length: 1 } result && result.ContainingNamespace.ToDisplayString() == "System.Collections.Generic" && SymbolEqualityComparer.Default.Equals(result.TypeArguments[0], method.TypeParameters[0])) == true;
    }

    /// <summary>Checks both optional mutable sorted-set helpers.</summary>
    /// <param name = "element">The independently formatted element contract.</param>
    /// <param name = "compilation">The consumer compilation supplying the actual runtime API.</param>
    /// <returns>Whether generation may use the existing shared element pool and ordered reconstruction.</returns>
    /// <remarks>The runtime admits only destinations using the default comparer, so user comparers keep Clear/Add.</remarks>
    internal static bool CanRebuildSortedSet(ITypeSymbol element, Compilation compilation)
    {
        if (element is null)
            return false;
        var owner = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        bool Common(IMethodSymbol method) => method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) && method.Parameters[0].Type is INamedTypeSymbol { MetadataName: "SortedSet`1", TypeArguments.Length: 1 } set && set.ContainingNamespace.ToDisplayString() == "System.Collections.Generic" && SymbolEqualityComparer.Default.Equals(set.TypeArguments[0], method.TypeParameters[0]);
        return owner?.GetMembers("CanRebuildSortedSet").OfType<IMethodSymbol>().Any(method => method.Parameters.Length == 1 && Common(method)) == true && owner.GetMembers("TryRebuildSortedSet").OfType<IMethodSymbol>().Any(method => method.Parameters.Length == 3 && Common(method) && method.Parameters[1].Type is IArrayTypeSymbol { Rank: 1 } array && SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[0]) && method.Parameters[2].Type.SpecialType == SpecialType.System_Int32);
    }

    /// <summary>Checks string-key eligibility and the complete optional ordered-list append signatures.</summary>
    /// <param name = "key">The selected key formatter contract.</param>
    /// <param name = "compilation">The consumer compilation supplying the actual runtime API.</param>
    /// <returns>Whether generated reads may bypass a certified append's binary search.</returns>
    internal static bool CanAppendSortedListOrdered(ITypeSymbol key, Compilation compilation)
    {
        if (key?.SpecialType is not (SpecialType.System_String or SpecialType.System_Int32 or SpecialType.System_Int64))
            return false;
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        bool Common(IMethodSymbol method) => method.IsStatic && method.Arity == 2 && method.DeclaredAccessibility == Accessibility.Public && method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) && method.Parameters[0].Type is INamedTypeSymbol { MetadataName: "SortedList`2", TypeArguments.Length: 2 } list && list.ContainingNamespace.ToDisplayString() == "System.Collections.Generic" && SymbolEqualityComparer.Default.Equals(list.TypeArguments[0], method.TypeParameters[0]) && SymbolEqualityComparer.Default.Equals(list.TypeArguments[1], method.TypeParameters[1]);
        return owner?.GetMembers("CanAppendSortedListOrdered").OfType<IMethodSymbol>().Any(method => method.Parameters.Length == 1 && Common(method)) == true && owner.GetMembers("TryAppendSortedListOrdered").OfType<IMethodSymbol>().Any(method => method.Parameters.Length == 4 && Common(method) && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, method.TypeParameters[0]) && SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type, method.TypeParameters[1]) && method.Parameters[3].Type.SpecialType == SpecialType.System_Boolean);
    }

    /// <summary>Checks a referenced public sequence factory instead of inferring its API from target symbols.</summary>
    /// <param name = "compilation">The consuming compilation and its actual immutable collection references.</param>
    /// <param name = "name">The concrete immutable sequence family name.</param>
    /// <returns>Whether the factory can construct the sequence from the complete buffered span.</returns>
    internal static bool CanCreateImmutableSequenceFromSpan(Compilation compilation, string name)
    {
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        var sequence = compilation.GetTypeByMetadataName("System.Collections.Immutable." + name + "`1");
        return span is not null && sequence is not null && compilation.GetTypeByMetadataName("System.Collections.Immutable." + name)?.GetMembers("Create").OfType<IMethodSymbol>().Any(method => method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 1 && method.TypeParameters[0].ConstraintTypes.IsEmpty && !method.TypeParameters[0].HasReferenceTypeConstraint && !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint && !method.TypeParameters[0].HasConstructorConstraint && !method.TypeParameters[0].HasNotNullConstraint && method.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, span.Construct(method.TypeParameters[0])) && SymbolEqualityComparer.Default.Equals(method.ReturnType, sequence.Construct(method.TypeParameters[0]))) == true;
    }

    /// <summary>Checks whether a consumer may initialize the mutable memory layout before JIT compilation.</summary>
    /// <param name="compilation">The consumer's actual runtime and framework metadata.</param>
    /// <returns>Whether the required initializer attribute and runtime method are available.</returns>
    internal static bool HasMemoryStorageInitializer(Compilation compilation) =>
        compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.ModuleInitializerAttribute") is { DeclaredAccessibility: Accessibility.Public } &&
        compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal")?.GetMembers("InitializeMemoryStorage")
            .OfType<IMethodSymbol>().Any(method => method is { IsStatic: true, Arity: 0, DeclaredAccessibility: Accessibility.Public, ReturnsVoid: true } &&
                method.Parameters.Length == 0) == true;

    /// <summary>Checks the exact optional portable bit-storage writer signature.</summary>
    /// <param name = "compilation">The consumer's referenced runtime metadata.</param>
    /// <returns>Whether the direct writer can be emitted.</returns>
    internal static bool CanWriteBitArrayPayload(Compilation compilation)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var bits = compilation.GetTypeByMetadataName("System.Collections.BitArray");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        return access is not null && bits is not null && writer is not null && access.GetMembers("TryWriteBitArrayPayload").OfType<IMethodSymbol>().Any(method => method.IsStatic && method.Arity == 0 && method.DeclaredAccessibility == Accessibility.Public && !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) && method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, bits));
    }

    /// <summary>Checks the complete optional fresh bit-array construction signature.</summary>
    /// <param name = "compilation">The consumer's actual runtime and framework metadata.</param>
    /// <returns>Whether portable readers can fill final bit storage.</returns>
    internal static bool CanCreateBitArrayPayload(Compilation compilation)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var bits = compilation.GetTypeByMetadataName("System.Collections.BitArray");
        var span = compilation.GetTypeByMetadataName("System.Span`1");
        return access is not null && bits is not null && span is not null && access.GetMembers("TryCreateBitArrayPayload").OfType<IMethodSymbol>().Any(method => method.IsStatic && method.Arity == 0 && method.DeclaredAccessibility == Accessibility.Public && !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 3 && method.Parameters[0].RefKind == RefKind.None && method.Parameters[0].Type.SpecialType == SpecialType.System_Int32 && method.Parameters[1].RefKind == RefKind.Out && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, bits) && method.Parameters[2].RefKind == RefKind.Out && SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type, span.Construct(compilation.GetSpecialType(SpecialType.System_Byte))));
    }

    /// <summary>Checks whether the runtime exposes its bit-array refill version operation.</summary>
    /// <param name="compilation">The consuming compilation and runtime references.</param>
    /// <returns>Whether the version operation is available.</returns>
    internal static bool CanMarkBitArrayRefilled(Compilation compilation)
    {
        var bits = compilation.GetTypeByMetadataName("System.Collections.BitArray");
        return bits is not null && compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess")?
            .GetMembers("MarkBitArrayRefilled").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, Arity: 0, DeclaredAccessibility: Accessibility.Public, ReturnsVoid: true } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, bits)) == true;
    }

    /// <summary>Checks the optional exact sequence accessor on the sealed runtime grouping.</summary>
    /// <param name="compilation">The consuming compilation and runtime references.</param>
    /// <returns>Whether the complete grouping accessor signature is available.</returns>
    internal static bool HasDirectGroupingStorage(Compilation compilation)
    {
        var grouping = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminPackGrouping`2");
        var sequence = compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1");
        var contract = compilation.GetTypeByMetadataName("System.Linq.IGrouping`2");
        if (grouping is not { TypeKind: TypeKind.Class, IsSealed: true, DeclaredAccessibility: Accessibility.Public } ||
            sequence is null || contract is null)
            return false;

        var groupingType = contract.Construct(grouping.TypeParameters[0], grouping.TypeParameters[1]);
        var elements = sequence.Construct(grouping.TypeParameters[1]);
        return grouping.AllInterfaces.Any(type => SymbolEqualityComparer.Default.Equals(type, groupingType)) &&
            grouping.GetMembers("GetDirectStorage").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.Parameters.Length == 0 && SymbolEqualityComparer.Default.Equals(method.ReturnType, elements));
    }

    /// <summary>Checks the optional unboxed enumerator for a sealed runtime lookup.</summary>
    /// <param name="compilation">The consuming compilation and runtime references.</param>
    /// <returns>Whether the complete enumerator signature is available.</returns>
    internal static bool CanEnumerateLookupEntries(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminPackLookup`2");
        var lookup = compilation.GetTypeByMetadataName("System.Linq.ILookup`2");
        var grouping = compilation.GetTypeByMetadataName("System.Linq.IGrouping`2");
        var dictionary = compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2");
        if (owner is not { TypeKind: TypeKind.Class, IsSealed: true, DeclaredAccessibility: Accessibility.Public } ||
            lookup is null || grouping is null || dictionary is null)
            return false;

        var key = owner.TypeParameters[0];
        var element = owner.TypeParameters[1];
        var lookupType = lookup.Construct(key, element);
        if (!owner.AllInterfaces.Any(type => SymbolEqualityComparer.Default.Equals(type, lookupType)))
            return false;

        var group = grouping.Construct(key, element);
        var entries = dictionary.Construct(key, group).GetTypeMembers("Enumerator", 0).FirstOrDefault();
        return entries is { IsValueType: true, DeclaredAccessibility: Accessibility.Public } &&
            owner.GetMembers("GetEntryEnumerator").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, Arity: 0, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.Parameters.Length == 0 && SymbolEqualityComparer.Default.Equals(method.ReturnType, entries));
    }

    /// <summary>Checks the optional factory for empty lookups.</summary>
    /// <param name="compilation">The consuming compilation and runtime references.</param>
    /// <returns>Whether the complete factory signature is available.</returns>
    internal static bool CanCreateEmptyLookup(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminPackLookup`2");
        return owner is { DeclaredAccessibility: Accessibility.Public } && owner.GetMembers("CreateEmpty").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, Arity: 0, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.Parameters.Length == 0 && SymbolEqualityComparer.Default.Equals(method.ReturnType, owner));
    }

    /// <summary>Checks the optional factory for lookups with a null key.</summary>
    /// <param name="compilation">The consuming compilation and runtime references.</param>
    /// <returns>Whether the complete factory signature is available.</returns>
    internal static bool CanCreateLookupWithNullKey(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminPackLookup`2");
        var lookup = compilation.GetTypeByMetadataName("System.Linq.ILookup`2");
        var grouping = compilation.GetTypeByMetadataName("System.Linq.IGrouping`2");
        var dictionary = compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2");
        if (owner is null || lookup is null || grouping is null || dictionary is null)
            return false;

        var keyType = owner.TypeParameters[0];
        var elementType = owner.TypeParameters[1];
        var groupType = grouping.Construct(keyType, elementType);
        var lookupType = lookup.Construct(keyType, elementType);
        var dictionaryType = dictionary.Construct(keyType, groupType);
        return owner.GetMembers("CreateWithNullKey").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, Arity: 0, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.Parameters.Length == 3 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
            SymbolEqualityComparer.Default.Equals(method.ReturnType, lookupType) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, dictionaryType) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, groupType) &&
            method.Parameters[2].Type.SpecialType == SpecialType.System_Int32);
    }
}
