using System.Linq;
using Microsoft.CodeAnalysis;

namespace LuminPack.SourceGenerator.Next.Analysis;
/// <summary>Checks optional immutable storage operations in the consumer's runtime.</summary>
internal static class FormatterImmutableTraits
{
    /// <summary>Checks the text queue constructor that can retain an already matched suffix.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>Whether the runtime accepts an exact string array, two counts and a string stack.</returns>
    internal static bool HasTextQueueFactory(Compilation compilation)
    {
        var text = compilation.GetSpecialType(SpecialType.System_String);
        var queue = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableQueue`1")?.Construct(text);
        var stack = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableStack`1")?.Construct(text);
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return queue != null && stack != null && access?.GetMembers("CreateImmutableTextQueue").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 0, RefKind: RefKind.None, Parameters.Length: 4 } &&
            method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
            method.Parameters[0].Type is IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_String } &&
            method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
            method.Parameters[2].Type.SpecialType == SpecialType.System_Int32 &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[3].Type, stack) &&
            SymbolEqualityComparer.Default.Equals(method.ReturnType, queue)) == true;
    }

    /// <summary>Checks the framework operation that exposes an immutable array without boxing it.</summary>
    /// <param name="compilation">The consumer's framework references.</param>
    /// <returns>Whether the array can be passed directly to the existing sequence writer.</returns>
    internal static bool HasStringArrayStorage(Compilation compilation)
    {
        var storage = compilation.GetTypeByMetadataName("System.Runtime.InteropServices.ImmutableCollectionsMarshal");
        var array = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableArray`1");
        return storage is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && array is not null &&
            SymbolEqualityComparer.Default.Equals(storage.ContainingAssembly, array.ContainingAssembly) &&
            storage.GetMembers("AsArray").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false,
                    ReturnsByRefReadonly: false, Parameters.Length: 1 } && method.Parameters[0].RefKind == RefKind.None &&
                method.ReturnType is IArrayTypeSymbol { IsSZArray: true } result &&
                !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasConstructorConstraint &&
                method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                SymbolEqualityComparer.Default.Equals(result.ElementType, method.TypeParameters[0]) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, array.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the referenced reader for the validated short native window.</summary>
    /// <param name="compilation">The consumer's actual framework and runtime references.</param>
    /// <returns>Whether the exact public reader is available.</returns>
    internal static bool HasSmallNativeSpanReader(Compilation compilation)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        return reader is not null && span is not null && reader.GetMembers("TryReadSmallNativeSpan").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 1,
                ReturnsByRef: false, ReturnsByRefReadonly: false } && method.ReturnType.SpecialType == SpecialType.System_Boolean &&
            method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
            method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.None &&
            method.Parameters[0].Type.SpecialType == SpecialType.System_Int32 && method.Parameters[1].RefKind == RefKind.Out &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, span.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks for the changed string suffix reader in the referenced runtime.</summary>
    /// <param name="compilation">The consumer's runtime and framework references.</param>
    /// <returns>Whether the reader can decode into a private string array.</returns>
    internal static bool HasChangedStrings(Compilation compilation)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var text = compilation.GetSpecialType(SpecialType.System_String);
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1")?.Construct(text);
        return reader is not null && span is not null &&
            reader.GetMembers("ReadChangedUtf16LengthStrings").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0,
                    ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType is IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_String } &&
                method.Parameters.Length == 3 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, span) &&
                method.Parameters[1] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 } &&
                method.Parameters[2] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_String });
    }

    /// <summary>Checks for the direct raw array reader in the referenced runtime.</summary>
    /// <param name="compilation">The consumer's actual framework and runtime references.</param>
    /// <param name="reuse">Whether the method must accept the existing immutable array.</param>
    /// <returns>Whether the requested raw array reader is available.</returns>
    internal static bool HasRawArrayReader(Compilation compilation, bool reuse = false)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var array = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableArray`1");
        return reader is not null && array is not null && reader.GetMembers("ReadRawImmutableArray").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 1,
                ReturnsByRef: false, ReturnsByRefReadonly: false } && method.TypeParameters[0].HasUnmanagedTypeConstraint &&
            method.Parameters.Length == (reuse ? 1 : 0) &&
            (!reuse || method.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, method.ReturnType)) &&
            method.TypeParameters[0].ConstraintTypes.Length == 0 &&
            SymbolEqualityComparer.Default.Equals(method.ReturnType, array.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks that a sealed framework dictionary can replace a boxed interface enumerator.</summary>
    /// <param name="compilation">The consumer's actual BCL references.</param>
    /// <param name="target">The closed dictionary interface used by the owner.</param>
    /// <param name="family">The immutable dictionary family.</param>
    /// <returns>Whether the implementation provides a public value enumerator.</returns>
    internal static bool CanEnumerateDictionary(Compilation compilation, INamedTypeSymbol target, string family)
    {
        var type = compilation.GetTypeByMetadataName("System.Collections.Immutable." + family + "`2");
        var pair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        if (type is not { IsSealed: true, DeclaredAccessibility: Accessibility.Public } || pair is null)
            return false;

        var arguments = target.TypeArguments.ToArray();
        var closed = type.Construct(arguments);
        return HasValueEnumerator(closed, target, pair.Construct(arguments));
    }

    /// <summary>Checks whether the sealed set implements the requested interface with a typed enumerator.</summary>
    /// <param name="type">The open immutable set.</param>
    /// <param name="target">The closed interface declared by the owner.</param>
    /// <returns>Whether an exact-framework traversal can be emitted.</returns>
    internal static bool CanEnumerateSet(INamedTypeSymbol type, INamedTypeSymbol target)
        => type is { IsSealed: true, DeclaredAccessibility: Accessibility.Public } &&
            HasValueEnumerator(type.Construct(target.TypeArguments[0]), target, target.TypeArguments[0]);

    /// <summary>Verifies the value enumerator's public pattern and element type.</summary>
    /// <param name="closed">The exact closed framework implementation.</param>
    /// <param name="target">The declared interface to dispatch from.</param>
    /// <param name="element">The required element type of the enumerator.</param>
    /// <returns>Whether the behavior can use the closed framework method.</returns>
    private static bool HasValueEnumerator(INamedTypeSymbol closed, INamedTypeSymbol target, ITypeSymbol element)
    {
        return closed.AllInterfaces.Any(candidate => SymbolEqualityComparer.Default.Equals(candidate, target)) &&
            closed.GetMembers("GetEnumerator").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0, Parameters.Length: 0,
                    ReturnType: INamedTypeSymbol { IsValueType: true, DeclaredAccessibility: Accessibility.Public } enumerator } &&
                enumerator.GetMembers("MoveNext").OfType<IMethodSymbol>().Any(move =>
                    move is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0, Parameters.Length: 0,
                        ReturnType.SpecialType: SpecialType.System_Boolean }) &&
                enumerator.GetMembers("Current").OfType<IPropertySymbol>().Any(current =>
                    !current.IsStatic && current.GetMethod?.DeclaredAccessibility == Accessibility.Public &&
                    SymbolEqualityComparer.Default.Equals(current.Type, element)));
    }

    /// <summary>Checks the two runtime operations used to traverse a queue without populating its reversal cache.</summary>
    /// <param name="compilation">The consuming compilation and its framework and runtime references.</param>
    /// <returns>Whether both operations accept the framework's closed queue and stack types.</returns>
    internal static bool HasQueueTraversal(Compilation compilation)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var queue = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableQueue`1");
        var stack = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableStack`1");
        if (access is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || queue is not { IsSealed: true } || stack == null)
            return false;
        return access.GetMembers("TryGetImmutableQueueTraversal").OfType<IMethodSymbol>().Any(method =>
            Eligible(method, 4) && method.ReturnType.SpecialType == SpecialType.System_Boolean &&
            IsParameter(method, 0, RefKind.None, queue) && IsParameter(method, 1, RefKind.Out, stack) &&
            IsParameter(method, 2, RefKind.Out, stack) && method.Parameters[3].RefKind == RefKind.Out &&
            method.Parameters[3].Type.SpecialType == SpecialType.System_Boolean) &&
            access.GetMembers("RentImmutableQueueReversal").OfType<IMethodSymbol>().Any(method =>
            Eligible(method, 2) && IsParameter(method, 0, RefKind.None, stack) &&
            method.Parameters[1].RefKind == RefKind.Out && method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
            method.ReturnType is IArrayTypeSymbol { IsSZArray: true } array &&
            SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[0]));

        static bool Eligible(IMethodSymbol method, int count) => method is
            { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.Parameters.Length == count && Unconstrained(method.TypeParameters[0]) && !method.TypeParameters[0].HasNotNullConstraint;
        static bool IsParameter(IMethodSymbol method, int index, RefKind kind, INamedTypeSymbol type) =>
            method.Parameters[index].RefKind == kind &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[index].Type, type.Construct(method.TypeParameters[0]));
    }

    /// <summary>Checks the operation that captures a complete item from a local immutable stack.</summary>
    /// <param name="compilation">The consuming compilation and its Core reference.</param>
    /// <returns>Whether the exact stack, element and passing conventions are available.</returns>
    internal static bool HasStackItem(Compilation compilation)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var stack = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableStack`1");
        return access is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && stack is { IsSealed: true } &&
            access.GetMembers("TryTakeImmutableStackItem").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, Parameters.Length: 2,
                    ReturnsByRef: false, ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } &&
                Unconstrained(method.TypeParameters[0]) && !method.TypeParameters[0].HasNotNullConstraint &&
                method.Parameters[0].RefKind == RefKind.Ref && method.Parameters[1].RefKind == RefKind.Out &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, stack.Construct(method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, method.TypeParameters[0]));
    }

    /// <summary>Checks the wire-order comparison for an immutable set of raw elements.</summary>
    /// <param name="compilation">The consumer compilation.</param>
    /// <param name="set">The immutable set being formatted.</param>
    /// <returns>Whether the checked comparison can be emitted.</returns>
    internal static bool HasRawSetMatch(Compilation compilation, INamedTypeSymbol set)
    {
        var storage = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        return span != null && storage?.GetMembers("MatchesRaw").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, Parameters.Length: 2,
                ReturnsByRef: false, ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } &&
            method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
            method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, set.OriginalDefinition.Construct(method.TypeParameters[0])) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, span.Construct(method.TypeParameters[0]))) == true;
    }

    /// <summary>Checks for tree copy.</summary>
    /// <param name="compilation">The compilation that supplies source symbols and references.</param>
    /// <param name="family">The family supplied to <c>HasTreeCopy</c>.</param>
    /// <param name="arity">The arity supplied to <c>HasTreeCopy</c>.</param>
    /// <returns>Whether the input has tree copy.</returns>
    internal static bool HasTreeCopy(Compilation compilation, string family, int arity)
    {
        var storage = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var tree = compilation.GetTypeByMetadataName("System.Collections.Immutable." + family + "`" + arity);
        var span = compilation.GetTypeByMetadataName("System.Span`1");
        var pair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        return storage is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && tree is { IsSealed: true } && span != null &&
            (arity == 1 || pair != null) && storage.GetMembers("CopyTo").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, ReturnsVoid: true } &&
            method.Arity == arity && method.Parameters.Length == 2 &&
            method.TypeParameters.All(Unconstrained) &&
            method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, tree.Construct(method.TypeParameters.Cast<ITypeSymbol>().ToArray())) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, span.Construct(arity == 1 ? method.TypeParameters[0] :
                pair!.Construct(method.TypeParameters.Cast<ITypeSymbol>().ToArray()))));
    }

    /// <summary>Checks the optional bounded prefix operation for staged string pairs.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <returns>Whether the profile-aware operation accepts a concrete pair span.</returns>
    internal static bool HasBinaryStringPairPrefix(Compilation compilation)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        var pair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        var text = compilation.GetSpecialType(SpecialType.System_String);
        if (writer is null || options is null || span is null || pair is null)
            return false;
        var pairs = span.Construct(pair.Construct(text, text));
        return writer.GetMembers("WriteStringPairPrefix").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.ReturnType.SpecialType == SpecialType.System_Int32 &&
            method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
            method.TypeParameters[0].ConstraintTypes.Length == 1 &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, pairs));
    }

    /// <summary>Checks the immutable sequence factory that accepts a read-only span.</summary>
    /// <param name="compilation">The consuming project's references.</param>
    /// <param name="family">The concrete immutable sequence name.</param>
    /// <returns>Whether the sequence can be built directly from a validated native window.</returns>
    internal static bool HasSpanFactory(Compilation compilation, string family)
    {
        bool list = family == "ImmutableList";
        var storage = compilation.GetTypeByMetadataName(list || family == "ImmutableSortedSet"
            ? "LuminPack.Utility.LuminTreeStorage" : "LuminPack.Code.LuminPackCollectionAccess");
        var sequence = compilation.GetTypeByMetadataName("System.Collections.Immutable." + family + "`1");
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        return storage is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && sequence != null && span != null &&
            storage.GetMembers("Create" + family).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                (list ? Unconstrained(method.TypeParameters[0]) && !method.TypeParameters[0].HasNotNullConstraint :
                    method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, span.Construct(method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, sequence.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the typed root copy for a queue with a verified forward chain.</summary>
    /// <param name="compilation">The consumer's framework and runtime references.</param>
    /// <returns>Whether a matched immutable queue can be rewrapped directly.</returns>
    internal static bool HasQueueRewrap(Compilation compilation)
    {
        var queue = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableQueue`1");
        return queue != null && compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess") is
            { IsStatic: true, DeclaredAccessibility: Accessibility.Public } access &&
            access.GetMembers("RewrapImmutableQueue").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, queue.Construct(method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, method.Parameters[0].Type));
    }

    /// <summary>Checks the default-comparer immutable sorted set replacement helper.</summary>
    /// <param name="compilation">The runtime and framework references.</param>
    /// <returns>Whether the complete source and replacement signature is available.</returns>
    internal static bool HasSetReplacement(Compilation compilation)
    {
        var storage = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var set = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableSortedSet`1");
        return storage is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && set != null &&
            storage.GetMembers("ReplaceImmutableSetItem").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.Parameters.Length == 3 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                Unconstrained(method.TypeParameters[0]) && !method.TypeParameters[0].HasNotNullConstraint &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, set.Construct(method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, method.ReturnType) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, method.TypeParameters[0]) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type, method.TypeParameters[0]));
    }

    /// <summary>Checks for a collection factory that accepts a staging array and its valid length.</summary>
    /// <param name="compilation">The compilation that supplies source symbols and references.</param>
    /// <param name="family">The exact framework collection family returned by the factory.</param>
    /// <param name="name">The name to look up or emit.</param>
    /// <param name="storageType">The runtime helper type declaring the factory.</param>
    /// <returns>Whether the referenced runtime offers the collection factory.</returns>
    internal static bool HasStagedFactory(Compilation compilation, string family, string name, string storageType = "LuminPack.Utility.LuminTreeStorage")
    {
        var storage = compilation.GetTypeByMetadataName(storageType);
        var set = compilation.GetTypeByMetadataName("System.Collections.Immutable." + family + "`1");
        return storage is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && set != null &&
            storage.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.Parameters.Length == 2 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                Unconstrained(method.TypeParameters[0]) && !method.TypeParameters[0].HasNotNullConstraint &&
                method.Parameters[0].Type is IArrayTypeSymbol { IsSZArray: true } array &&
                SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[0]) &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, set.Construct(method.TypeParameters[0])));
    }

    /// <summary>Proves the absence of declared user equality on a source-owned closed sealed reference contract.</summary>
    /// <param name="compilation">The compilation that owns the class and provides the framework symbols.</param>
    /// <param name="element">The exact collection element type.</param>
    /// <returns>Whether the runtime may attempt its independent linked-type check.</returns>
    internal static bool IsIdentityHashElement(Compilation compilation, ITypeSymbol element)
    {
        if (element is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsSealed: true, IsGenericType: false } named ||
            !SymbolEqualityComparer.Default.Equals(named.BaseType, compilation.GetSpecialType(SpecialType.System_Object)) ||
            !SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, compilation.Assembly) ||
            named.DeclaringSyntaxReferences.IsEmpty || named.GetMembers("Equals").Length != 0 ||
            named.GetMembers("GetHashCode").Length != 0 ||
            compilation.GetTypeByMetadataName("System.IEquatable`1") is not { } equatable)
            return false;
        return !named.AllInterfaces.Any(contract =>
            SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, equatable) &&
            SymbolEqualityComparer.Default.Equals(contract.TypeArguments[0], named));
    }

    /// <summary>Checks the optional identity-set construction entry and its result type.</summary>
    /// <param name="compilation">The actual framework and Core references.</param>
    /// <returns>Whether generated code can call the shared Core helper.</returns>
    internal static bool HasIdentityHashSetFactory(Compilation compilation)
    {
        var storage = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var set = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableHashSet`1");
        return storage is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && set != null &&
            storage.GetMembers("TryCreateIdentityImmutableHashSet").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 3 &&
                Unconstrained(method.TypeParameters[0]) && !method.TypeParameters[0].HasNotNullConstraint &&
                method.Parameters[0] is { RefKind: RefKind.None, Type: IArrayTypeSymbol { IsSZArray: true } array } &&
                SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[0]) &&
                method.Parameters[1].RefKind == RefKind.None && method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
                method.Parameters[2].RefKind == RefKind.Out &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type, set.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the string-key factory, its constrained value reader and the binary options contract.</summary>
    /// <param name="compilation">The consumer's actual framework and runtime references.</param>
    /// <returns>Whether the factory can read a concrete value without boxing or a delegate.</returns>
    internal static bool HasStringDictionaryReader(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var result = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableDictionary`2");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var strategy = compilation.GetTypeByMetadataName("LuminPack.Code.ILuminPackReader`1");
        var profile = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        return owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } && result != null && reader != null &&
            strategy is { TypeKind: TypeKind.Interface, DeclaredAccessibility: Accessibility.Public } && profile != null &&
            owner.GetMembers("ReadImmutableStringDictionary").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 3, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                Unconstrained(method.TypeParameters[0]) && !method.TypeParameters[0].HasNotNullConstraint &&
                StructParameter(method.TypeParameters[1], strategy.Construct(method.TypeParameters[0])) &&
                StructParameter(method.TypeParameters[2], profile) &&
                method.Parameters.Length == 3 && method.Parameters[0].RefKind == RefKind.Ref &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 } &&
                method.Parameters[2] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Boolean } &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, result.Construct(
                    compilation.GetSpecialType(SpecialType.System_String), method.TypeParameters[0])));
    }

    /// <summary>Checks the public string-set reader and the exact closed candidate type.</summary>
    /// <param name="compilation">The consumer's framework and runtime references.</param>
    /// <returns>Whether the generator can call the optional reader.</returns>
    internal static bool HasStringSetReader(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var set = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableHashSet`1")
            ?.Construct(compilation.GetSpecialType(SpecialType.System_String));
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var profile = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        return owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } && set != null && reader != null &&
            profile != null && owner.GetMembers("TryReadImmutableStringSet").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                StructParameter(method.TypeParameters[0], profile) &&
                method.Parameters.Length == 5 && method.Parameters[0].RefKind == RefKind.Ref &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1] is { RefKind: RefKind.None, Type: IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_String } } &&
                method.Parameters[2] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 } &&
                method.Parameters[3].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[3].Type, set) &&
                method.Parameters[4] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Boolean } &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, set));
    }

    /// <summary>Checks an options or strategy type parameter for exactly one interface constraint.</summary>
    /// <param name="parameter">The helper's generic parameter.</param>
    /// <param name="contract">The required interface.</param>
    /// <returns>Whether the generated struct argument can satisfy this declaration.</returns>
    private static bool StructParameter(ITypeParameterSymbol parameter, ITypeSymbol contract) =>
        parameter.HasValueTypeConstraint && !parameter.HasUnmanagedTypeConstraint && parameter.ConstraintTypes.Length == 1 &&
        SymbolEqualityComparer.Default.Equals(parameter.ConstraintTypes[0], contract);

    /// <summary>Checks that the string map factory accepts a completed pair prefix and a candidate map.</summary>
    /// <param name="compilation">The referenced runtime and collection types.</param>
    /// <param name="json">Whether the caller needs replacement semantics for duplicate JSON properties.</param>
    /// <returns>Whether the exact optional factory is available.</returns>
    internal static bool HasSeededDictionaryFactory(Compilation compilation, bool json = false)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var map = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableDictionary`2");
        var pair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        var key = compilation.GetSpecialType(SpecialType.System_String);
        return owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } && map != null && pair != null &&
            owner.GetMembers(json ? "CreateSeededJsonImmutableDictionary" : "CreateSeededImmutableDictionary").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                Unconstrained(method.TypeParameters[0]) && !method.TypeParameters[0].HasNotNullConstraint &&
                method.Parameters.Length == 3 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                method.Parameters[0].Type is IArrayTypeSymbol { IsSZArray: true } array &&
                SymbolEqualityComparer.Default.Equals(array.ElementType, pair.Construct(key, method.TypeParameters[0])) &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type, map.Construct(key, method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, method.Parameters[2].Type));
    }

    /// <summary>Checks the exact staged dictionary factory before emitting the selected construction policy.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="family">The concrete immutable framework family.</param>
    /// <param name="json">Whether to select replacement semantics for JSON properties.</param>
    /// <returns>Whether the two-parameter factory accepts a pair array and its live count.</returns>
    internal static bool HasStagedDictionaryFactory(Compilation compilation, string family = "ImmutableDictionary", bool json = false)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var result = compilation.GetTypeByMetadataName("System.Collections.Immutable." + family + "`2");
        var pair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        return owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } && result != null && pair != null &&
            owner.GetMembers((json ? "CreateJson" : "Create") + family).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.Parameters.Length == 2 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                method.TypeParameters.All(Unconstrained) && !method.TypeParameters[1].HasNotNullConstraint &&
                method.Parameters[0].Type is IArrayTypeSymbol { IsSZArray: true } array &&
                SymbolEqualityComparer.Default.Equals(array.ElementType, pair.Construct(method.TypeParameters[0], method.TypeParameters[1])) &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, result.Construct(method.TypeParameters[0], method.TypeParameters[1])));
    }

    // A nullable annotation such as 'notnull' does not change the storage constraints of the tree parameters.
    /// <summary>Handles unconstrained for <c>FormatterImmutableTraits</c>.</summary>
    /// <param name="parameter">The parameter supplied to <c>Unconstrained</c>.</param>
    /// <returns>Whether the input satisfies the unconstrained check.</returns>
    private static bool Unconstrained(ITypeParameterSymbol parameter) =>
        !parameter.HasValueTypeConstraint && !parameter.HasReferenceTypeConstraint && !parameter.HasUnmanagedTypeConstraint &&
        !parameter.HasConstructorConstraint && parameter.ConstraintTypes.IsEmpty;

    /// <summary>Checks for raw tree writer.</summary>
    /// <param name="compilation">The compilation that supplies source symbols and references.</param>
    /// <param name="tree">The syntax tree being inspected.</param>
    /// <returns>Whether the input has raw tree writer.</returns>
    internal static bool HasRawTreeWriter(Compilation compilation, INamedTypeSymbol tree)
    {
        var storage = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        return storage is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && writer != null &&
            storage.GetMembers("WriteRaw").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true } &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.Ref &&
                method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, tree.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the runtime's complete immutable-list raw writer.</summary>
    /// <param name="compilation">The consumer's referenced runtime and framework metadata.</param>
    /// <returns>Whether the generated list root can call the direct output operation.</returns>
    internal static bool HasRawListWriter(Compilation compilation)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminTreeStorage");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var list = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableList`1");
        return writer != null && list != null && access?.DeclaredAccessibility == Accessibility.Public &&
            access.GetMembers("WriteRawList").OfType<IMethodSymbol>().Any(method =>
            method.IsStatic && method.ReturnsVoid && method.DeclaredAccessibility == Accessibility.Public && method.Arity == 1 &&
            method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
            method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.Ref && method.Parameters[1].RefKind == RefKind.None &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, list.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks both exact methods needed to rent and return the existing result family's builder.</summary>
    /// <param name = "compilation">The consumer's actual runtime and framework metadata.</param>
    /// <param name = "family">The concrete factory name without its Immutable prefix.</param>
    /// <param name = "arity">The number of element contracts.</param>
    /// <returns>Whether both matching ownership operations can be emitted.</returns>
    internal static bool Available(Compilation compilation, string family, int arity)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Utility.LuminImmutableBuilders");
        var collection = compilation.GetTypeByMetadataName("System.Collections.Immutable.Immutable" + family + "`" + arity);
        if (access is null || access.DeclaredAccessibility != Accessibility.Public || collection is null)
            return false;
        bool Matches(IMethodSymbol method, bool rent)
        {
            if (!method.IsStatic || method.DeclaredAccessibility != Accessibility.Public || method.Arity != arity || method.ReturnsByRef || method.ReturnsByRefReadonly || method.TypeParameters.Any(parameter => !parameter.ConstraintTypes.IsEmpty || parameter.HasReferenceTypeConstraint || parameter.HasValueTypeConstraint || parameter.HasUnmanagedTypeConstraint || parameter.HasConstructorConstraint || (parameter.HasNotNullConstraint && !(arity == 2 && parameter.Ordinal == 0))))
                return false;
            var builder = collection.Construct(method.TypeParameters.Cast<ITypeSymbol>().ToArray()).GetTypeMembers("Builder").SingleOrDefault();
            return builder is not null && (rent ? method.Parameters.IsEmpty && SymbolEqualityComparer.Default.Equals(method.ReturnType, builder) : method.ReturnsVoid && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, builder));
        }

        return access.GetMembers("Rent" + family).OfType<IMethodSymbol>().Any(method => Matches(method, true)) && access.GetMembers("Return" + family).OfType<IMethodSymbol>().Any(method => Matches(method, false));
    }

    /// <summary>Checks the bounded writer for the forward string stack of an immutable queue.</summary>
    /// <param name="compilation">The actual runtime references.</param>
    /// <returns>Whether the complete closed signature is available.</returns>
    internal static bool HasStringStackWriter(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var stack = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableStack`1");
        return writer != null && stack != null && owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            owner.GetMembers("WriteImmutableStringStack").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 0, RefKind: RefKind.None,
                    ReturnType.SpecialType: SpecialType.System_Int32, Parameters.Length: 2 } &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) &&
                method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    stack.Construct(compilation.GetSpecialType(SpecialType.System_String))));
    }
}
