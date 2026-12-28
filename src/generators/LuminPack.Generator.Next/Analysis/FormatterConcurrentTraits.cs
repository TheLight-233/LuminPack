using System.Linq;
using LuminPack.SourceGenerator.Next.Rendering.Formatters;
using Microsoft.CodeAnalysis;

namespace LuminPack.SourceGenerator.Next.Analysis;
/// <summary>Selects compatible value traversals without changing concurrent capture contracts.</summary>
internal static class FormatterConcurrentTraits
{
    /// <summary>Checks the optional string-key JSON constructor against the closed dictionary.</summary>
    /// <param name="compilation">The consumer compilation.</param>
    /// <param name="dictionary">The concrete destination type.</param>
    /// <returns>Whether the generated factory call has a compatible signature.</returns>
    internal static bool HasJsonConcurrentDictionaryFactory(Compilation compilation, INamedTypeSymbol dictionary)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && reader != null && options != null &&
            owner.GetMembers("CreateJsonConcurrentDictionary").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, RefKind: RefKind.None,
                    Parameters.Length: 2, ReturnType: INamedTypeSymbol result } &&
                method.TypeParameters[0] is { HasValueTypeConstraint: false, HasReferenceTypeConstraint: false,
                    HasNotNullConstraint: false, HasConstructorConstraint: false, ConstraintTypes.Length: 0 } &&
                method.TypeParameters[1] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[1].ConstraintTypes[0], options) &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Boolean } &&
                SymbolEqualityComparer.Default.Equals(result, dictionary.OriginalDefinition.Construct(dictionary.TypeArguments[0], method.TypeParameters[0])));
    }

    /// <summary>Checks the closed string-key refill factory and its generated call surface.</summary>
    /// <param name="compilation">The consumer's compilation.</param>
    /// <param name="dictionary">The closed concurrent dictionary type.</param>
    /// <param name="jsonPrefix">Whether the same state can stage a compact JSON object prefix.</param>
    /// <returns>Whether the referenced runtime can refill by decoded key.</returns>
    internal static bool HasConcurrentDictionaryKeyRefill(Compilation compilation, INamedTypeSymbol dictionary, out bool jsonPrefix)
    {
        jsonPrefix = false;
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var state = compilation.GetTypeByMetadataName("LuminPack.Code.ConcurrentDictionaryKeyRefill`1");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        if (access is not { DeclaredAccessibility: Accessibility.Public, IsStatic: true } ||
            state is not { DeclaredAccessibility: Accessibility.Public, IsValueType: true } || reader is null)
            return false;

        var value = dictionary.TypeArguments[1];
        var closed = state.Construct(value);
        var text = compilation.GetSpecialType(SpecialType.System_String);
        bool factory = access.GetMembers("TryBeginConcurrentDictionaryKeyRefill").OfType<IMethodSymbol>().Any(method =>
        {
            if (!method.IsStatic || method.DeclaredAccessibility != Accessibility.Public || method.Arity != 1 ||
                method.Parameters.Length != 3 || method.ReturnType.SpecialType != SpecialType.System_Boolean ||
                method.ReturnsByRef || method.ReturnsByRefReadonly || !method.TypeParameters[0].ConstraintTypes.IsEmpty ||
                method.TypeParameters[0].HasValueTypeConstraint || method.TypeParameters[0].HasReferenceTypeConstraint ||
                method.TypeParameters[0].HasUnmanagedTypeConstraint || method.TypeParameters[0].HasNotNullConstraint ||
                method.TypeParameters[0].HasConstructorConstraint)
                return false;
            var bound = method.Construct(value);
            return SymbolEqualityComparer.Default.Equals(bound.Parameters[0].Type, dictionary) &&
                bound.Parameters[0].RefKind == RefKind.None &&
                bound.Parameters[1].Type.SpecialType == SpecialType.System_Int32 && bound.Parameters[1].RefKind == RefKind.None &&
                bound.Parameters[2].RefKind == RefKind.Out && SymbolEqualityComparer.Default.Equals(bound.Parameters[2].Type, closed);
        });
        bool direct = value.SpecialType == SpecialType.System_String || value.IsUnmanagedType;
        if (direct)
        {
            var json = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
            var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
            var empty = compilation.GetSpecialType(SpecialType.System_Void);
            if (!Instance("ReadScalarKey", text, (reader, RefKind.Ref), (value, RefKind.Out)) ||
                !Instance("StageScalar", empty, (text, RefKind.None), (value, RefKind.None), (value, RefKind.None)) ||
                !Instance("RestorePrefix", empty) || json is null || options is null ||
                !closed.GetMembers("ReadJsonKey").OfType<IMethodSymbol>().Any(method =>
                    method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                    method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                    method.TypeParameters[0].ConstraintTypes.Length == 1 && SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
                    method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.Ref && method.Parameters[1].RefKind == RefKind.Out &&
                    SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, json) &&
                    SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, value) &&
                    SymbolEqualityComparer.Default.Equals(method.ReturnType, text)))
                return false;
            jsonPrefix = closed.GetMembers("StageJsonPrefix").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true,
                    Parameters.Length: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, json));
        }
        return factory &&
            Instance("ReadKey", text, (reader, RefKind.Ref), (value, RefKind.Out)) &&
            Instance("Store", compilation.GetSpecialType(SpecialType.System_Void), (text, RefKind.None), (value, RefKind.None), (value, RefKind.None)) &&
            Instance("Complete", compilation.GetSpecialType(SpecialType.System_Void)) &&
            Instance("Dispose", compilation.GetSpecialType(SpecialType.System_Void));

        bool Instance(string name, ITypeSymbol result, params (ITypeSymbol Type, RefKind Ref)[] arguments) =>
            closed.GetMembers(name).OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.Arity == 0 &&
                !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
                method.DeclaredAccessibility == Accessibility.Public && SymbolEqualityComparer.Default.Equals(method.ReturnType, result) &&
                method.Parameters.Length == arguments.Length && method.Parameters.Zip(arguments, (parameter, argument) =>
                    parameter.RefKind == argument.Ref && SymbolEqualityComparer.Default.Equals(parameter.Type, argument.Type)).All(match => match));
    }

    /// <summary>Checks the optional staged publication operation for the concrete string-key dictionary.</summary>
    /// <param name="compilation">The referenced Core and framework assemblies.</param>
    /// <param name="dictionary">The closed string-key concurrent dictionary.</param>
    /// <returns>Whether the referenced Core can publish its decoded pairs.</returns>
    internal static bool HasStagedStringPublication(Compilation compilation, INamedTypeSymbol dictionary)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var entry = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        if (access is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || entry == null)
            return false;
        var pairs = compilation.CreateArrayTypeSymbol(entry.Construct(dictionary.TypeArguments.ToArray()));
        return access.GetMembers("TryPublishStagedStringDictionary").OfType<IMethodSymbol>().Any(method =>
        {
            if (method.DeclaredAccessibility != Accessibility.Public || !method.IsStatic || method.Arity != 1 ||
                method.ReturnType.SpecialType != SpecialType.System_Boolean || method.Parameters.Length != 3)
                return false;
            var parameters = method.Construct(dictionary.TypeArguments[1]).Parameters;
            return parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                SymbolEqualityComparer.Default.Equals(parameters[0].Type, dictionary) &&
                SymbolEqualityComparer.Default.Equals(parameters[1].Type, pairs) &&
                parameters[2].Type.SpecialType == SpecialType.System_Int32;
        });
    }

    /// <summary>Checks the optional fresh or prepared string map reader against the actual framework types.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="dictionary">The open dictionary definition.</param>
    /// <param name="prepared">Whether the reader fills an existing empty dictionary.</param>
    /// <returns>Whether the referenced runtime exposes the complete generated signature.</returns>
    internal static bool HasStringMapReader(Compilation compilation, INamedTypeSymbol dictionary, bool prepared = false)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var profile = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var key = compilation.GetSpecialType(SpecialType.System_String);
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && reader != null && profile != null &&
            owner.GetMembers(prepared ? "TryReadPreparedStringMap" : "ReadFreshStringMap").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, ReturnsByRef: false,
                    ReturnsByRefReadonly: false } && method.Parameters.Length == (prepared ? 3 : 2) &&
                method.TypeParameters[0] is { HasValueTypeConstraint: false, HasReferenceTypeConstraint: false,
                    HasNotNullConstraint: false, HasConstructorConstraint: false, ConstraintTypes.Length: 0 } &&
                method.TypeParameters[1] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[1].ConstraintTypes[0], profile) &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 } &&
                (prepared ? method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters[2].RefKind == RefKind.None &&
                    SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type, dictionary.Construct(key, method.TypeParameters[0])) :
                    SymbolEqualityComparer.Default.Equals(method.ReturnType, dictionary.Construct(key, method.TypeParameters[0]))));
    }

    /// <summary>Checks the streaming string-key dictionary reader and its stateless value strategy.</summary>
    /// <param name="compilation">The consumer compilation.</param>
    /// <param name="dictionary">The open dictionary definition.</param>
    /// <param name="prepared">Whether the caller provides an exclusive empty builder.</param>
    /// <param name="json">Whether the reader consumes a JSON object instead of a counted binary stream.</param>
    /// <returns>Whether the complete generated call is supported.</returns>
    internal static bool HasPayloadMapReader(Compilation compilation, INamedTypeSymbol dictionary, bool prepared = false, bool json = false)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var reader = compilation.GetTypeByMetadataName(json ? "LuminPack.Core.LuminPackJsonReader" : "LuminPack.Core.LuminPackReader");
        var profile = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var strategy = compilation.GetTypeByMetadataName(json ? "LuminPack.Code.ILuminPackJsonReader`1" : "LuminPack.Code.ILuminPackReader`1");
        string name = json
            ? prepared ? "TryReadPreparedJsonPayloadMap" : "TryReadFreshJsonPayloadMap"
            : prepared ? "TryReadPreparedPayloadMap" : "TryReadFreshPayloadMap";
        int destination = json ? 1 : 2;
        var key = compilation.GetSpecialType(SpecialType.System_String);
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && reader != null && profile != null &&
            strategy is { TypeKind: TypeKind.Interface, DeclaredAccessibility: Accessibility.Public } &&
            owner.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 3, ReturnsByRef: false,
                    ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } &&
                method.Parameters.Length == destination + 1 &&
                method.TypeParameters[0] is { HasValueTypeConstraint: false, HasReferenceTypeConstraint: false,
                    HasNotNullConstraint: false, HasConstructorConstraint: false, ConstraintTypes.Length: 0 } &&
                Strategy(method.TypeParameters[1], strategy.Construct(method.TypeParameters[0])) &&
                Strategy(method.TypeParameters[2], profile) &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                (json || method.Parameters[1] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 }) &&
                method.Parameters[destination].RefKind == (prepared ? RefKind.None : RefKind.Ref) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[destination].Type, dictionary.Construct(key, method.TypeParameters[0])));

        static bool Strategy(ITypeParameterSymbol parameter, ITypeSymbol contract) =>
            parameter.HasValueTypeConstraint && !parameter.HasUnmanagedTypeConstraint && parameter.ConstraintTypes.Length == 1 &&
            SymbolEqualityComparer.Default.Equals(parameter.ConstraintTypes[0], contract);
    }

    /// <summary>Checks the optional checked ordered-key reader for direct raw values.</summary>
    /// <param name="compilation">The actual consumer references.</param>
    /// <param name="dictionary">The open framework dictionary type.</param>
    /// <returns>Whether both generic constraints and all parameters match.</returns>
    internal static bool HasOrderedDictionaryReader(Compilation compilation, INamedTypeSymbol dictionary)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var profile = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var key = compilation.GetSpecialType(SpecialType.System_String);
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && reader != null && profile != null &&
            owner.GetMembers("TryReadOrderedDictionaryValues").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, ReturnsByRef: false, ReturnsByRefReadonly: false,
                    ReturnType.SpecialType: SpecialType.System_Boolean, Parameters.Length: 3 } &&
                method.TypeParameters[0] is { HasUnmanagedTypeConstraint: true, ConstraintTypes.Length: 0 } &&
                method.TypeParameters[1] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[1].ConstraintTypes[0], profile) &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    dictionary.Construct(key, method.TypeParameters[0])) &&
                method.Parameters[2] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 });
    }

    /// <summary>Checks an optional commit operation for a staged string or integer dictionary.</summary>
    /// <param name="compilation">The consuming project's Core and framework references.</param>
    /// <param name="dictionary">The open framework dictionary definition.</param>
    /// <param name="integerOperation">The integer operation, or null for the stable string commit.</param>
    /// <returns>Whether Core can accept an arbitrary value type and its complete staged pair array.</returns>
    internal static bool HasStagedKeyCommit(Compilation compilation, INamedTypeSymbol dictionary, string? integerOperation = null)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var pair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        if (owner is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || pair is null)
            return false;

        bool integer = integerOperation != null;
        string name = integerOperation ?? "TryCommitStableStringKeys";
        return owner.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
        {
            if (method is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None,
                    ReturnType.SpecialType: SpecialType.System_Boolean, Parameters.Length: 3 } ||
                method.Arity != (integer ? 2 : 1) ||
                integer && method.TypeParameters[0] is not { HasUnmanagedTypeConstraint: true, ConstraintTypes.Length: 0 })
                return false;

            ITypeSymbol key = integer ? method.TypeParameters[0] : compilation.GetSpecialType(SpecialType.System_String);
            var value = method.TypeParameters[method.Arity - 1];
            return !value.HasReferenceTypeConstraint && !value.HasValueTypeConstraint && !value.HasNotNullConstraint &&
                !value.HasConstructorConstraint && value.ConstraintTypes.IsEmpty &&
                method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, dictionary.Construct(key, value)) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    compilation.CreateArrayTypeSymbol(pair.Construct(key, value))) &&
                method.Parameters[2].Type.SpecialType == SpecialType.System_Int32;
        });
    }

    /// <summary>Checks the profile, cursor and string parameters of a generated property loop.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="pair">Whether the helper must also consume the string value.</param>
    /// <returns>Whether the exact reader call is available.</returns>
    internal static bool HasJsonDictionaryProperty(Compilation compilation, bool pair)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        if (owner is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || reader is null || options is null)
            return false;

        string name = pair ? "ReadJsonTextProperty" : "ReadJsonDictionaryKey";
        return owner.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, Arity: 1, DeclaredAccessibility: Accessibility.Public, RefKind: RefKind.None,
                ReturnType.SpecialType: SpecialType.System_Boolean } &&
            method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.Parameters.Length == (pair ? 6 : 4) && method.Parameters[0].RefKind == RefKind.Ref &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
            method.Parameters[1] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_String } &&
            method.Parameters[2] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Boolean } &&
            (!pair || method.Parameters[3] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_String } &&
                method.Parameters[4] is { RefKind: RefKind.Out, Type.SpecialType: SpecialType.System_String }) &&
            method.Parameters[method.Parameters.Length - 1] is { RefKind: RefKind.Out, Type.SpecialType: SpecialType.System_String });
    }

    /// <summary>Checks the optional JSON reader of a dense dictionary with intrinsic values.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="dictionary">The framework dictionary definition.</param>
    /// <param name="prepared">Whether a fresh object is built with an explicit duplicate policy.</param>
    /// <param name="frozen">Whether the frozen builder must retain its original property checks.</param>
    /// <returns>Whether the complete generated call is supported.</returns>
    internal static bool HasJsonStringMapReader(Compilation compilation, INamedTypeSymbol dictionary,
        bool prepared = false, bool frozen = false)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        var profile = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var key = compilation.GetSpecialType(SpecialType.System_String);
        string name = frozen ? "TryReadPreparedFrozenJsonMap" : prepared ? "TryReadPreparedJsonStringMap" : "TryRefillJsonStringMap";
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && reader != null && profile != null &&
            owner.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, RefKind: RefKind.None,
                    ReturnType.SpecialType: SpecialType.System_Boolean } && method.Parameters.Length == (prepared ? 3 : 2) &&
                (!prepared || method.Parameters[2] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Boolean }) &&
                method.TypeParameters[0] is { HasValueTypeConstraint: false, HasReferenceTypeConstraint: false,
                    HasNotNullConstraint: false, HasConstructorConstraint: false, ConstraintTypes.Length: 0 } &&
                method.TypeParameters[1] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[1].ConstraintTypes[0], profile) &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    dictionary.Construct(key, method.TypeParameters[0])));
    }

    /// <summary>Requires the exact mutable dictionary and explicit duplicate policy for an integer property prefix.</summary>
    /// <param name="compilation">The consumer compilation and its Core references.</param>
    /// <returns>Whether the fresh integer prefix reader is available with the required constraints.</returns>
    internal static bool HasJsonIntegerPrefix(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        var profile = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var dictionary = compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2");
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            reader != null && profile != null && dictionary != null &&
            owner.GetMembers("ReadJsonIntegerPrefix").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, ReturnsVoid: true,
                    Arity: 3, Parameters.Length: 3 } &&
                method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], profile) &&
                method.TypeParameters[1] is { HasUnmanagedTypeConstraint: true, ConstraintTypes.Length: 0 } &&
                method.TypeParameters[2] is { HasValueTypeConstraint: false, HasReferenceTypeConstraint: false,
                    HasNotNullConstraint: false, HasConstructorConstraint: false, ConstraintTypes.Length: 0 } &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    dictionary.Construct(method.TypeParameters[1], method.TypeParameters[2])) &&
                method.Parameters[2] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Boolean });
    }

    /// <summary>Checks for a profile-aware concurrent writer accepting string keys and native values.</summary>
    /// <param name="compilation">The consumer's runtime references.</param>
    /// <param name="dictionary">The closed concurrent dictionary type.</param>
    /// <returns>Whether the helper accepts the writer by reference and returns the observed count.</returns>
    internal static bool HasStringKeyWriter(Compilation compilation, INamedTypeSymbol dictionary)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        if (access is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || writer is null || options is null)
            return false;

        return access.GetMembers("TryWriteConcurrentStringKeys").OfType<IMethodSymbol>().Any(m =>
            m is { DeclaredAccessibility: Accessibility.Public, IsStatic: true, Arity: 2, RefKind: RefKind.None,
                ReturnType.SpecialType: SpecialType.System_Boolean, Parameters.Length: 3 } &&
            m.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(m.TypeParameters[0].ConstraintTypes[0], options) &&
            m.TypeParameters[1].HasUnmanagedTypeConstraint && m.TypeParameters[1].ConstraintTypes.IsEmpty &&
            m.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type, writer) &&
            m.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(m.Parameters[1].Type,
                dictionary.OriginalDefinition.Construct(dictionary.TypeArguments[0], m.TypeParameters[1])) &&
            m.Parameters[2] is { RefKind: RefKind.Out, Type.SpecialType: SpecialType.System_Int32 });
    }

    /// <summary>Recognizes the optional bounded raw reader of a rented or concurrent dictionary.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="concurrent">Whether the helper owns the existing concurrent fresh or reuse operation.</param>
    /// <returns>Whether the referenced method accepts the reader, exact dictionary shape and count.</returns>
    internal static bool HasRawDictionaryReader(Compilation compilation, bool concurrent)
    {
        var owner = compilation.GetTypeByMetadataName(concurrent
            ? "LuminPack.Code.LuminPackCollectionAccess" : "LuminPack.Utility.LuminFrozenConstruction");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var dictionary = compilation.GetTypeByMetadataName(concurrent
            ? "System.Collections.Concurrent.ConcurrentDictionary`2" : "System.Collections.Generic.Dictionary`2");
        if (owner is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || reader is null || dictionary is null)
            return false;

        string name = concurrent ? "TryReadConcurrentRawPairs" : "TryAddRawDictionaryPairs";
        return owner.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.ReturnType.SpecialType == SpecialType.System_Boolean &&
            method.TypeParameters.All(parameter => parameter.HasUnmanagedTypeConstraint && parameter.ConstraintTypes.IsEmpty) &&
            method.Parameters.Length == 3 &&
            method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
            method.Parameters[1].RefKind == (concurrent ? RefKind.Ref : RefKind.None) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, dictionary.Construct(method.TypeParameters[0], method.TypeParameters[1])) &&
            method.Parameters[2] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 });
    }

    /// <summary>Checks the live byte cursor and the complete bounds needed by positional class windows.</summary>
    /// <param name="compilation">The consumer's runtime references.</param>
    /// <param name="set">Whether an interface also needs the mutation guard.</param>
    /// <returns>Whether a writer can keep a cursor for the duration of one bounded loop.</returns>
    internal static bool HasObjectWindow(Compilation compilation, bool set)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        return writer != null && HasRecordWindow(writer) &&
            HasBinaryWriterOperation(writer, "RecordRoom", false, 0, SpecialType.System_Int32, (SpecialType.System_Byte, RefKind.Ref)) &&
            (!set || compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackExceptionHelper") is { } helper &&
                HasBinaryWriterOperation(helper, "ThrowCollectionModifiedDuringSerialization", true, 0, SpecialType.System_Void));
    }

    /// <summary>Checks the writable cursor and the checked single-record scalar store.</summary>
    /// <param name="compilation">The consuming project's runtime references.</param>
    /// <returns>Whether an enumerated scalar can advance the writer directly.</returns>
    internal static bool HasScalarRecordWriter(Compilation compilation)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        return writer != null && HasRecordWindow(writer) &&
            writer.GetMembers("WriteRecord").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 1,
                    ReturnsByRef: true, ReturnType.SpecialType: SpecialType.System_Byte } &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                method.Parameters.Length == 2 &&
                method.Parameters[0] is { RefKind: RefKind.Ref, Type.SpecialType: SpecialType.System_Byte } &&
                method.Parameters[1].RefKind == RefKind.In &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, method.TypeParameters[0]));
    }

    /// <summary>Checks the common cursor and record limit API.</summary>
    /// <param name="writer">The actual runtime writer.</param>
    /// <returns>Whether the current byte and its remaining record width are both available.</returns>
    private static bool HasRecordWindow(INamedTypeSymbol writer) =>
#if LUMINPACK_ROSLYN_38
        // C# 9 has no ref fields. Portable Core exposes a Span<byte> cursor.
        false;
#else
        writer.GetMembers("Cursor").OfType<IFieldSymbol>().Any(field =>
            field is { IsStatic: false, RefKind: RefKind.Ref, DeclaredAccessibility: Accessibility.Public, Type.SpecialType: SpecialType.System_Byte }) &&
        HasBinaryWriterOperation(writer, "RecordRoom", false, 0, SpecialType.System_Int32);
#endif

    /// <summary>Checks direct access to the current byte and the default string record operations.</summary>
    /// <param name="compilation">The consumer's runtime references.</param>
    /// <returns>Whether the writer exposes a mutable byte cursor and the bounded record operations.</returns>
    internal static bool HasTextFieldWriter(Compilation compilation)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        return writer != null && HasRecordWindow(writer) &&
            HasBinaryWriterOperation(writer, "WriteReservedUtf16Record", true, 0, SpecialType.System_Int32,
                (SpecialType.System_Byte, RefKind.Ref), (SpecialType.System_String, RefKind.None)) &&
            HasBinaryWriterOperation(writer, "CompleteRun", false, 0, SpecialType.System_Void,
                (SpecialType.System_Int32, RefKind.None));
    }

    /// <summary>Checks the binary writer operations for a bounded UTF-16 key and raw value.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <returns>Whether all fixed record operations required by the generated loop are available.</returns>
    internal static bool HasBinaryTextPairWriter(Compilation compilation)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        return writer != null &&
            HasBinaryWriterOperation(writer, "RecordRoom", false, 0, SpecialType.System_Int32) &&
            HasBinaryWriterOperation(writer, "WindowRecordBound", false, 1, SpecialType.System_Int64,
                (SpecialType.System_String, RefKind.None)) &&
            HasBinaryWriterOperation(writer, "WriteReservedRecordWidth", false, 1, SpecialType.System_Int32,
                (SpecialType.System_Byte, RefKind.Ref), (SpecialType.System_String, RefKind.None)) &&
            HasBinaryWriterOperation(writer, "CompleteRun", false, 0, SpecialType.System_Void,
                (SpecialType.System_Int32, RefKind.None));
    }

    /// <summary>Checks whether bounded string pairs can keep their cursor detached between records.</summary>
    /// <param name="compilation">The consumer's runtime references.</param>
    /// <returns>Whether the bounded record and cursor publication operations are available.</returns>
    internal static bool HasBinaryTextPairCursor(Compilation compilation)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        return writer != null && HasBinaryTextPairWriter(compilation) &&
            HasBinaryWriterOperation(writer, "RecordRoom", false, 0, SpecialType.System_Int32,
                (SpecialType.System_Byte, RefKind.Ref)) &&
            HasBinaryWriterOperation(writer, "CommitRecords", false, 0, SpecialType.System_Void,
                (SpecialType.System_Byte, RefKind.Ref));
    }

    /// <summary>Checks the closed dictionary's nonthrowing layout probe.</summary>
    /// <param name="compilation">The compilation that supplies source symbols and references.</param>
    /// <param name="dictionary">The dictionary supplied to <c>HasDictionaryView</c>.</param>
    /// <returns>Whether the input has dictionary view.</returns>
    /// <param name="operation">The layout probe the generated traversal calls.</param>
    internal static bool HasDictionaryView(Compilation compilation, INamedTypeSymbol dictionary, string operation = "TryGetDictionaryView")
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var view = owner?.GetTypeMembers("DictionaryView", 2).SingleOrDefault();
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            view is { IsValueType: true, DeclaredAccessibility: Accessibility.Public } &&
            owner.GetMembers(operation).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2,
                    ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 2 &&
                method.Parameters[0].RefKind == RefKind.None && method.Parameters[1].RefKind == RefKind.Out &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type,
                    dictionary.Construct(method.TypeParameters[0], method.TypeParameters[1])) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    view.Construct(method.TypeParameters[0], method.TypeParameters[1])));
    }

    /// <summary>Checks the optional comparer reference in the probed dictionary view.</summary>
    /// <param name="compilation">The consumer's runtime and framework references.</param>
    /// <returns>Whether generated code can inspect the stored comparer of a value-type key.</returns>
    internal static bool HasDictionaryComparer(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var view = owner?.GetTypeMembers("DictionaryView", 2).SingleOrDefault();
        var comparer = compilation.GetTypeByMetadataName("System.Collections.Generic.IEqualityComparer`1");
        return view != null && comparer != null && view.GetMembers("_comparer").OfType<IPropertySymbol>().Any(property =>
            property is { IsStatic: false, IsIndexer: false, GetMethod.DeclaredAccessibility: Accessibility.Public } &&
            SymbolEqualityComparer.Default.Equals(property.Type, comparer.Construct(view.TypeParameters[0])));
    }

    /// <summary>Checks writable links and publication fields used by the fresh integer-key reader.</summary>
    /// <param name="compilation">The actual runtime reference.</param>
    /// <returns>Whether the closed dictionary view exposes the required storage.</returns>
    internal static bool HasWritableIntegerBuckets(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var view = owner?.GetTypeMembers("DictionaryView", 2).SingleOrDefault();
        var entry = view?.GetTypeMembers("Entry", 0).SingleOrDefault();
        if (view == null || entry is not { IsValueType: true, DeclaredAccessibility: Accessibility.Public })
            return false;
        return view.GetMembers("_buckets").OfType<IPropertySymbol>().Any(property =>
                property is { IsStatic: false, GetMethod.DeclaredAccessibility: Accessibility.Public,
                    Type: IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Int32 } }) &&
            Counter("_count") && Counter("_version") && Field("HashCode", SpecialType.System_UInt32) && Field("Next", SpecialType.System_Int32);

        bool Counter(string name) => view.GetMembers(name).OfType<IPropertySymbol>().Any(property =>
            property is { IsStatic: false, ReturnsByRef: true, GetMethod.DeclaredAccessibility: Accessibility.Public,
                Type.SpecialType: SpecialType.System_Int32 });

        bool Field(string name, SpecialType type) => entry.GetMembers(name).OfType<IFieldSymbol>().Any(field =>
            field is { IsStatic: false, IsReadOnly: false, DeclaredAccessibility: Accessibility.Public } && field.Type.SpecialType == type);
    }

    /// <summary>Checks the dictionary link field and the runtime probe for removed entries.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <returns>Whether a sparse dictionary writer can test the link encoding before using it.</returns>
    internal static bool HasActiveDictionaryEntries(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        return owner != null && HasWritableIntegerBuckets(compilation) &&
            owner.GetMembers("CanScanSparseDictionary").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 0,
                    ReturnsByRef: false, ReturnsByRefReadonly: false, Parameters.Length: 0,
                    ReturnType.SpecialType: SpecialType.System_Boolean });
    }

    /// <summary>Checks the closed dictionary entry array and the operands captured by JSON property writers.</summary>
    /// <param name="compilation">The runtime metadata available to the consumer.</param>
    /// <returns>Whether the dense view, active links, version and both entry fields are available.</returns>
    internal static bool HasJsonDictionaryEntries(Compilation compilation)
    {
        var dictionary = compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2");
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var view = owner?.GetTypeMembers("DictionaryView", 2).SingleOrDefault();
        var entry = view?.GetTypeMembers("Entry", 0).SingleOrDefault();
        return dictionary != null && view != null && entry != null && HasActiveDictionaryEntries(compilation) &&
            HasDictionaryView(compilation, dictionary, "TryGetDenseDictionaryView") &&
            view.GetMembers("_entries").OfType<IPropertySymbol>().Any(property =>
                property is { IsStatic: false, IsIndexer: false, GetMethod.DeclaredAccessibility: Accessibility.Public,
                    Type: IArrayTypeSymbol { IsSZArray: true } array } && SymbolEqualityComparer.Default.Equals(array.ElementType, entry)) &&
            Operand("Key", view.TypeParameters[0]) && Operand("Value", view.TypeParameters[1]);

        bool Operand(string name, ITypeSymbol type) => entry!.GetMembers(name).OfType<IFieldSymbol>().Any(field =>
            field is { IsStatic: false, DeclaredAccessibility: Accessibility.Public } &&
            SymbolEqualityComparer.Default.Equals(field.Type, type));
    }

    /// <summary>Checks reservation operations shared by the fixed pair writers.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <returns>Whether a generated pair can validate and advance once.</returns>
    internal static bool HasBinaryRawPairWriter(Compilation compilation)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        return writer != null &&
            HasBinaryWriterOperation(writer, "RecordRoom", false, 0, SpecialType.System_Int32) &&
            HasBinaryWriterOperation(writer, "CompleteRun", false, 0, SpecialType.System_Void, (SpecialType.System_Int32, RefKind.None));
    }

    /// <summary>Checks the runtime's optional bounded writer for a dense dictionary of raw pairs.</summary>
    /// <param name="compilation">The consumer's actual Core and framework references.</param>
    /// <returns>Whether a generated interface writer can call the bounded dense operation.</returns>
    internal static bool HasBoundedDenseRawPairs(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var dictionary = compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2");
        return owner != null && writer != null && dictionary != null &&
            owner.GetMembers("TryWriteBoundedDenseRawPairs").OfType<IMethodSymbol>().Any(method =>
                method.IsStatic && method.DeclaredAccessibility == Accessibility.Public && method.Arity == 2 &&
                !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
                method.TypeParameters.All(parameter => parameter.HasUnmanagedTypeConstraint) &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 3 &&
                method.Parameters[0].RefKind == RefKind.Ref &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) &&
                method.Parameters[1].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    dictionary.Construct(method.TypeParameters[0], method.TypeParameters[1])) &&
                method.Parameters[2].RefKind == RefKind.Out && method.Parameters[2].Type.SpecialType == SpecialType.System_Int32);
    }

    /// <summary>Checks the optional runtime writer for a complete Version-framed dense dictionary.</summary>
    /// <param name="compilation">The consuming compilation and its actual runtime references.</param>
    /// <returns>Whether the generated member can call the bounded writer.</returns>
    internal static bool HasVersionDenseRawDictionaryWriter(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var dictionary = compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2");
        return owner != null && writer != null && dictionary != null &&
            owner.GetMembers("TryWriteVersionDenseRawDictionary").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1,
                    ReturnsByRef: false, ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.Ref &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) &&
                method.Parameters[1].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    dictionary.Construct(compilation.GetSpecialType(SpecialType.System_Int32), method.TypeParameters[0])));
    }

    /// <summary>Checks the runtime's optional complete record writer for small dense Int32 dictionaries.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <returns>Whether the consumer can call the bounded operation.</returns>
    internal static bool HasSmallDenseInt32DictionaryWriter(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var dictionary = compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2");
        if (owner is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || writer == null || dictionary == null)
            return false;

        var integer = compilation.GetSpecialType(SpecialType.System_Int32);
        var concrete = dictionary.Construct(integer, integer);
        return owner.GetMembers("TryWriteSmallDenseInt32Dictionary").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 0,
                ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 2 &&
            method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) &&
            method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, concrete));
    }

    /// <summary>Checks the expansion helper that consumes a validated byte span and a fresh dictionary view.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="operation">The optional raw pair reader to match.</param>
    /// <returns>Whether the validated pair block and empty view can be passed to this operation.</returns>
    internal static bool HasRawDictionaryExpansion(Compilation compilation, string operation = "TryExpandDenseRawPairs")
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        var view = owner?.GetTypeMembers("DictionaryView", 2).SingleOrDefault();
        if (owner is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || span is null ||
            view is not { IsValueType: true, DeclaredAccessibility: Accessibility.Public })
            return false;
        var bytes = span.Construct(compilation.GetSpecialType(SpecialType.System_Byte));
        return owner.GetMembers(operation).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.TypeParameters.All(parameter => parameter.HasUnmanagedTypeConstraint) &&
            method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 3 &&
            method.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, bytes) &&
            method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                view.Construct(method.TypeParameters[0], method.TypeParameters[1])) &&
            method.Parameters[2] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 });
    }

    /// <summary>Checks an optional runtime transfer of staged raw pair arrays.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="interleave">Whether keys and values are stored in separate arrays.</param>
    /// <param name="read">Whether the operation reads staged pairs.</param>
    /// <returns>Whether generated code can call the corresponding bounded transfer.</returns>
    internal static bool HasCapturedRawPairTransfer(Compilation compilation, bool interleave, bool read = false)
    {
        var owner = compilation.GetTypeByMetadataName(interleave ? "LuminPack.Utility.LuminFrozenConstruction" : "LuminPack.Utility.LuminTreeStorage");
        var state = compilation.GetTypeByMetadataName(read ? "LuminPack.Core.LuminPackReader" : "LuminPack.Core.LuminPackWriter");
        var pair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        if (owner is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || state is null || pair is null)
            return false;
        string name = interleave
            ? (read ? "TryReadInterleavedPairs" : "TryWriteInterleavedPairs")
            : (read ? "TryReadPackedPairs" : "TryWritePackedPairs");
        return owner.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.Arity == 2 && method.Parameters.Length == (interleave ? 4 : 3) &&
            method.TypeParameters.All(parameter => parameter.HasUnmanagedTypeConstraint) &&
            method.ReturnType.SpecialType == SpecialType.System_Boolean &&
            method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, state) &&
            method.Parameters.Last() is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32 } &&
            (interleave
                ? MatchesArray(method.Parameters[1], method.TypeParameters[0]) && MatchesArray(method.Parameters[2], method.TypeParameters[1])
                : MatchesArray(method.Parameters[1], pair.Construct(method.TypeParameters[0], method.TypeParameters[1]))));

        static bool MatchesArray(IParameterSymbol parameter, ITypeSymbol element) =>
            parameter is { RefKind: RefKind.None, Type: IArrayTypeSymbol { IsSZArray: true } array } &&
            SymbolEqualityComparer.Default.Equals(array.ElementType, element);
    }

    /// <summary>Checks a raw collection writer against its exact framework signature.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="member">The Core entry point.</param>
    /// <param name="collectionName">The framework collection metadata name.</param>
    /// <param name="result">The entry point's return type.</param>
    /// <param name="checksCapacity">Whether the operation can retain checked scalar fallback writes.</param>
    /// <returns>Whether generated code can call the writer.</returns>
    internal static bool HasRawCollectionWriter(Compilation compilation, string member, string collectionName, SpecialType result, bool checksCapacity = false)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var collection = compilation.GetTypeByMetadataName(collectionName);
        if (owner is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || writer is null || collection is null)
            return false;
        return owner.GetMembers(member).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.Arity == collection.Arity && method.TypeParameters.All(parameter => parameter.HasUnmanagedTypeConstraint) &&
            method.ReturnType.SpecialType == result && method.Parameters.Length == (checksCapacity ? 3 : 2) &&
            method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) &&
            method.Parameters[1].RefKind == RefKind.None &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, collection.Construct(method.TypeParameters.Cast<ITypeSymbol>().ToArray())) &&
            (!checksCapacity || method.Parameters[2] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Boolean }));
    }

    /// <summary>Checks one optional string set reader including its profile and result shape.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="json">Whether to check the JSON reader.</param>
    /// <param name="prepared">Whether a binary reader accepts an already empty set.</param>
    /// <returns>Whether the corresponding checked string loop is available.</returns>
    internal static bool HasStringSetReader(Compilation compilation, bool json, bool prepared = false)
    {
        var marshal = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var reader = compilation.GetTypeByMetadataName(json ? "LuminPack.Core.LuminPackJsonReader" : "LuminPack.Core.LuminPackReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var set = compilation.GetTypeByMetadataName("System.Collections.Generic.HashSet`1");
        if (marshal is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || reader is null || options is null || set is null)
            return false;
        var strings = set.Construct(compilation.GetSpecialType(SpecialType.System_String));
        string name = json ? "TryReadJsonStringSet" : prepared ? "TryReadPreparedStringSet" : "TryRefillStringSet";
        return marshal.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, RefKind: RefKind.None } &&
            method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
            method.TypeParameters[0].ConstraintTypes.Length == 1 && SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            (json ? SymbolEqualityComparer.Default.Equals(method.ReturnType, strings) : method.ReturnType.SpecialType == SpecialType.System_Boolean) &&
            method.Parameters.Length == 3 && method.Parameters[0].RefKind == RefKind.Ref &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
            method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, strings) &&
            method.Parameters[2].RefKind == RefKind.None && method.Parameters[2].Type.SpecialType == (json ? SpecialType.System_Boolean : SpecialType.System_Int32));
    }

    /// <summary>Checks the optional writer for an exact framework set of strings.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <returns>Whether the profile-aware writer has the expected public shape.</returns>
    internal static bool HasStringSetWriter(Compilation compilation)
    {
        var marshal = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var set = compilation.GetTypeByMetadataName("System.Collections.Generic.HashSet`1");
        if (marshal is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || writer is null || options is null || set is null)
            return false;
        var strings = set.Construct(compilation.GetSpecialType(SpecialType.System_String));
        return marshal.GetMembers("TryWriteStringSet").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.TypeParameters[0].HasValueTypeConstraint && method.TypeParameters[0].ConstraintTypes.Length == 1 &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 2 &&
            method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) &&
            method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, strings));
    }

    /// <summary>Checks a non-generic binary writer operation against its expected signature.</summary>
    /// <param name="owner">The binary writer type.</param>
    /// <param name="name">The operation name.</param>
    /// <param name="isStatic">Whether the operation is static.</param>
    /// <param name="arity">The number of required type arguments.</param>
    /// <param name="result">The operation's return type.</param>
    /// <param name="parameters">The required types and passing conventions.</param>
    /// <returns>Whether the operation can be called by generated code.</returns>
    private static bool HasBinaryWriterOperation(INamedTypeSymbol owner, string name, bool isStatic, int arity, SpecialType result,
        params (SpecialType Type, RefKind Passing)[] parameters)
    {
        foreach (IMethodSymbol method in owner.GetMembers(name).OfType<IMethodSymbol>())
        {
            if (method.DeclaredAccessibility != Accessibility.Public || method.IsStatic != isStatic || method.Arity != arity ||
                method.ReturnType.SpecialType != result || method.ReturnsByRef || method.ReturnsByRefReadonly ||
                method.Parameters.Length != parameters.Length)
                continue;
            if (method.Parameters.Select(parameter => (parameter.Type.SpecialType, parameter.RefKind)).SequenceEqual(parameters))
                return true;
        }
        return false;
    }

    /// <summary>Checks the existing JSON writer's bounded integer element operation.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <param name="element">The concrete sequence element.</param>
    /// <returns>Whether the formatter can combine its separator and integer output.</returns>
    internal static bool HasJsonIntegerElement(Compilation compilation, ITypeSymbol element)
    {
        if (element.SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Int64))
            return false;
        return HasJsonWriterOperation(compilation, "WriteEnumerationElement", element, compilation.GetSpecialType(SpecialType.System_Boolean));
    }

    /// <summary>Checks the operation that combines a captured string with its sequence separator.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <returns>Whether the runtime accepts a string and a by-value Boolean under the compiled profile.</returns>
    internal static bool HasJsonStringElement(Compilation compilation) =>
        HasJsonWriterOperation(compilation, "WriteEnumerationString", compilation.GetSpecialType(SpecialType.System_String),
            compilation.GetSpecialType(SpecialType.System_Boolean));

    /// <summary>Checks both complete integer entry writer overloads for generic scalar roots.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <returns>Whether the runtime can combine one pair's framing and numeric writes.</returns>
    internal static bool HasJsonIntegerPairs(Compilation compilation)
    {
        var int32 = compilation.GetSpecialType(SpecialType.System_Int32);
        return HasJsonWriterOperation(compilation, "WriteIntegerEntry", int32, int32) &&
            HasJsonWriterOperation(compilation, "WriteIntegerEntry", int32, compilation.GetSpecialType(SpecialType.System_Int64));
    }

    /// <summary>Checks the exact property overload for a captured string key and a built-in scalar value.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <param name="value">The closed dictionary value type.</param>
    /// <returns>Whether the generated formatter can try one bounded property write.</returns>
    internal static bool HasJsonStringKeyProperty(Compilation compilation, ITypeSymbol value) =>
        value.SpecialType is SpecialType.System_String or SpecialType.System_Int32 &&
        HasJsonWriterOperation(compilation, "TryWriteStringKeyProperty", compilation.GetSpecialType(SpecialType.System_String), value,
            SpecialType.System_Boolean);

    /// <summary>Checks a quoted integer name operation or the complete captured property overload.</summary>
    /// <param name="compilation">The consumer's runtime references.</param>
    /// <param name="pair">Whether the operation must also accept the value.</param>
    /// <param name="text">Whether the second operand is a string instead of an integer.</param>
    /// <returns>Whether the closed call can use the requested optional Core operation.</returns>
    internal static bool HasJsonIntegerPropertyWriter(Compilation compilation, bool pair, bool text = false)
    {
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonWriter");
        string name = pair ? "TryWriteIntegerKeyProperty" : "TryWriteIntegerPropertyName";
        return options != null && writer?.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false,
                ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } &&
            method.Parameters.Length == (pair ? 2 : 1) && method.Arity == (pair && !text ? 3 : 2) &&
            method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.TypeParameters.Skip(1).All(type => type is { HasUnmanagedTypeConstraint: true, ConstraintTypes.Length: 0 }) &&
            method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, method.TypeParameters[1]) &&
            (!pair || (text ? method.Parameters[1].Type.SpecialType == SpecialType.System_String :
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, method.TypeParameters[2])))) == true;
    }

    /// <summary>Checks a profile-specialized JSON writer overload with two by-value operands.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <param name="name">The operation name.</param>
    /// <param name="first">The first operand's type.</param>
    /// <param name="second">The second operand's type.</param>
    /// <param name="result">The expected by-value return type.</param>
    /// <returns>Whether the public operation has the expected signature.</returns>
    private static bool HasJsonWriterOperation(Compilation compilation, string name, ITypeSymbol first, ITypeSymbol second,
        SpecialType result = SpecialType.System_Void)
    {
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonWriter");
        return options != null && writer?.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            !method.IsStatic && method.Arity == 1 && method.ReturnType.SpecialType == result && !method.ReturnsByRef &&
            !method.ReturnsByRefReadonly && method.DeclaredAccessibility == Accessibility.Public &&
            method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
            method.TypeParameters[0].ConstraintTypes.Length == 1 &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.Parameters.Length == 2 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, first) &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, second)) == true;
    }

    /// <summary>Checks the complete signature of a counted queue copy factory.</summary>
    /// <param name="compilation">The actual consumer metadata.</param>
    /// <param name="collection">The closed concurrent queue or blocking collection.</param>
    /// <param name="name">The factory method name.</param>
    /// <returns>Whether the referenced Core can construct the collection from a rented array prefix.</returns>
    internal static bool HasCountedQueueFactory(Compilation compilation, INamedTypeSymbol collection, string name)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                method.IsStatic && method.DeclaredAccessibility == Accessibility.Public && method.Arity == 1 &&
                !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.Parameters.Length == 2 &&
                method.TypeParameters[0].ConstraintTypes.IsEmpty && !method.TypeParameters[0].HasReferenceTypeConstraint &&
                !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                !method.TypeParameters[0].HasConstructorConstraint && !method.TypeParameters[0].HasNotNullConstraint &&
                method.Parameters[0].RefKind == RefKind.None && method.Parameters[0].Type is IArrayTypeSymbol { IsSZArray: true } items &&
                SymbolEqualityComparer.Default.Equals(items.ElementType, method.TypeParameters[0]) &&
                method.Parameters[1].RefKind == RefKind.None && method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, collection.OriginalDefinition.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the optional accessor for the array behind an existing read-only collection.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <returns>Whether the referenced helper has the expected public signature.</returns>
    internal static bool HasReadOnlyCollectionRefill(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var wrapper = compilation.GetTypeByMetadataName("System.Collections.ObjectModel.ReadOnlyCollection`1");
        return wrapper is not null && owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers("GetArrayBackedWrapperItems").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1 } && method.Parameters.Length == 2 &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type.OriginalDefinition, wrapper) &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 && method.ReturnType is IArrayTypeSymbol);
    }

    /// <summary>Checks the optional accessor for the dictionary behind an existing read-only dictionary.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <returns>Whether the referenced helper has the expected public signature.</returns>
    internal static bool HasReadOnlyDictionaryRefill(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var wrapper = compilation.GetTypeByMetadataName("System.Collections.ObjectModel.ReadOnlyDictionary`2");
        var dictionary = compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2");
        return wrapper is not null && dictionary is not null && owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers("GetReadOnlyDictionaryStorage").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2 } && method.Parameters.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type.OriginalDefinition, wrapper) &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType.OriginalDefinition, dictionary));
    }

    /// <summary>Checks the optional in-place concurrent dictionary refill.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <returns>Whether the referenced entry point and its state type have the expected public shape.</returns>
    internal static bool HasConcurrentDictionaryRefill(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var state = compilation.GetTypeByMetadataName("LuminPack.Code.ConcurrentDictionaryRefill`2");
        var map = compilation.GetTypeByMetadataName("System.Collections.Concurrent.ConcurrentDictionary`2");
        return map is not null && state is { DeclaredAccessibility: Accessibility.Public, IsValueType: true } &&
            owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers("BeginConcurrentDictionaryRefill").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2 } && method.Parameters.Length == 3 &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type.OriginalDefinition, map) &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
                method.Parameters[2].Type.SpecialType == SpecialType.System_Boolean &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType.OriginalDefinition, state)) &&
            new[] { "Ordered", "NextKey", "Find", "Store", "Complete" }.All(name =>
                state.GetMembers(name).Any(member => member.DeclaredAccessibility == Accessibility.Public));
    }

    /// <summary>Checks whether the concurrent dictionary refill can return unpublished staging after a failed read.</summary>
    /// <param name="compilation">The consumer's Core reference.</param>
    /// <returns>Whether the referenced refill state exposes the cleanup method.</returns>
    internal static bool HasConcurrentDictionaryRefillCleanup(Compilation compilation) =>
        compilation.GetTypeByMetadataName("LuminPack.Code.ConcurrentDictionaryRefill`2") is { DeclaredAccessibility: Accessibility.Public, IsValueType: true } state &&
        state.GetMembers("Dispose").OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0, ReturnsVoid: true } && method.Parameters.Length == 0);

    /// <summary>Checks the optional seeding of a concurrent stack read buffer with the existing items.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <returns>Whether the referenced helper has the expected public signature.</returns>
    internal static bool HasConcurrentStackSeed(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var stack = compilation.GetTypeByMetadataName("System.Collections.Concurrent.ConcurrentStack`1");
        return stack is not null && owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers("SeedConcurrentStack").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true } &&
                method.Parameters.Length == 3 &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type.OriginalDefinition, stack) &&
                method.Parameters[1].Type is IArrayTypeSymbol && method.Parameters[2].Type.SpecialType == SpecialType.System_Int32);
    }

    /// <summary>Checks the optional in-place stack refill operations.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <returns>Whether both referenced helpers have the expected public signatures.</returns>
    internal static bool HasStackRefill(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var stack = compilation.GetTypeByMetadataName("System.Collections.Generic.Stack`1");
        return stack is not null && owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers("PrepareStackRefill").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1 } && method.Parameters.Length == 2 &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, stack.Construct(method.TypeParameters[0])) &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 && method.ReturnType.Name == "Span") &&
            owner.GetMembers("CompleteStackRefill").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true } && method.Parameters.Length == 2);
    }

    /// <summary>Checks the optional in-place queue refill operations.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <returns>Whether both referenced helpers have the expected public signatures.</returns>
    internal static bool HasQueueRefill(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var queue = compilation.GetTypeByMetadataName("System.Collections.Generic.Queue`1");
        return queue is not null && owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers("PrepareQueueRefill").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1 } && method.Parameters.Length == 2 &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, queue.Construct(method.TypeParameters[0])) &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 && method.ReturnType.Name == "Span") &&
            owner.GetMembers("CompleteQueueRefill").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true } && method.Parameters.Length == 2);
    }

    /// <summary>Checks the optional pair-by-pair concurrent dictionary builder.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <returns>Whether the referenced helper has the expected public signature.</returns>
    internal static bool HasConcurrentDictionaryBuilder(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var builder = compilation.GetTypeByMetadataName("LuminPack.Code.ConcurrentDictionaryBuilder`2");
        return builder is { DeclaredAccessibility: Accessibility.Public } &&
            builder.GetMembers("Add").OfType<IMethodSymbol>().Any(method => method.Parameters.Length == 2) &&
            builder.GetMembers("Complete").OfType<IMethodSymbol>().Any(method => method.Parameters.IsEmpty) &&
            owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers("BeginConcurrentDictionary").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2 } &&
                method.Parameters.Length == 1 && method.Parameters[0].Type.SpecialType == SpecialType.System_Int32 &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, builder.Construct(method.TypeParameters[0], method.TypeParameters[1])));
    }

    /// <summary>Checks a layout-probed linked-list writer against its full static signature.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="list">The closed list type receiving the fast path.</param>
    /// <param name="text">Whether the helper specializes the string profile.</param>
    /// <returns>Whether the runtime exposes the corresponding writer.</returns>
    internal static bool HasLinkedListRingWriter(Compilation compilation, INamedTypeSymbol list, bool text)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var comparer = SymbolEqualityComparer.Default;
        return writer != null && (!text || options != null) && owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            owner.GetMembers(text ? "TryWriteLinkedListStrings" : "TryWriteLinkedListRaw").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1 } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
                method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.Ref && comparer.Equals(method.Parameters[0].Type, writer) &&
                method.Parameters[1].RefKind == RefKind.None && (text
                    ? comparer.Equals(method.Parameters[1].Type, list) && method.TypeParameters[0].HasValueTypeConstraint &&
                        !method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.Length == 1 &&
                        comparer.Equals(method.TypeParameters[0].ConstraintTypes[0], options)
                    : method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                        comparer.Equals(method.Parameters[1].Type, list.OriginalDefinition.Construct(method.TypeParameters[0]))));
    }

    /// <summary>Checks the optional direct linked-list appender.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <returns>Whether the referenced helper has the expected public signature.</returns>
    internal static bool HasLinkedListAppender(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var list = compilation.GetTypeByMetadataName("System.Collections.Generic.LinkedList`1");
        var appender = compilation.GetTypeByMetadataName("LuminPack.Code.LinkedListAppender`1");
        return list is not null && appender is { DeclaredAccessibility: Accessibility.Public } &&
            appender.GetMembers("Append").OfType<IMethodSymbol>().Any(method => method.Parameters.Length == 1) &&
            appender.GetMembers("Publish").OfType<IMethodSymbol>().Any(method => method.Parameters.Length == 1) &&
            appender.GetMembers("Direct").OfType<IPropertySymbol>().Any() &&
            owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers("BeginLinkedList").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1 } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, list.Construct(method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, appender.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the optional reused hash-set refill preparation.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <returns>Whether the referenced helper has the expected public signature.</returns>
    internal static bool HasHashSetRefill(Compilation compilation)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var set = compilation.GetTypeByMetadataName("System.Collections.Generic.HashSet`1");
        return set is not null && owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers("PrepareHashSetForRefill").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1 } &&
                method.Parameters.Length == 2 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                method.TypeParameters[0].ConstraintTypes.IsEmpty && !method.TypeParameters[0].HasValueTypeConstraint &&
                !method.TypeParameters[0].HasReferenceTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                !method.TypeParameters[0].HasNotNullConstraint && !method.TypeParameters[0].HasConstructorConstraint &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, set.Construct(method.TypeParameters[0])) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type.OriginalDefinition, set) &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32);
    }

    /// <summary>Checks that the referenced runtime can publish an unchanged JSON string stack.</summary>
    /// <param name="compilation">The consumer's runtime references.</param>
    /// <param name="stack">The exact closed concurrent stack of strings.</param>
    /// <returns>Whether the reader accepts the original snapshot and reports the additional matched count.</returns>
    internal static bool HasJsonStackTail(Compilation compilation, INamedTypeSymbol stack)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var traversal = owner?.GetTypeMembers("ConcurrentStackTraversal", 1).SingleOrDefault()?.Construct(stack.TypeArguments[0]);
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && traversal != null &&
            reader != null && options != null && owner.GetMembers("TryReadConcurrentStackTail").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, Parameters.Length: 5,
                    ReturnsByRef: false, ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } &&
                method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, stack) &&
                method.Parameters[2].RefKind == RefKind.In && SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type, traversal) &&
                method.Parameters[3] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_String } &&
                method.Parameters[4] is { RefKind: RefKind.Out, Type.SpecialType: SpecialType.System_Int32 });
    }

    /// <summary>Checks the profile, item type constraint and exact parameters of a concurrent JSON writer.</summary>
    /// <param name="compilation">The consumer's runtime references.</param>
    /// <param name="collection">The closed sequence or string-keyed concurrent dictionary.</param>
    /// <param name="integerQueue">Whether to require an unmanaged element for a preserved integer queue.</param>
    /// <returns>Whether the writer accepts this exact family and reports success by value.</returns>
    internal static bool HasJsonTraversalWriter(Compilation compilation, INamedTypeSymbol collection, bool integerQueue = false)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonWriter");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && writer != null && options != null &&
            owner.GetMembers((integerQueue ? "TryWriteInteger" : "TryWrite") + collection.Name + "Json").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 2, Parameters.Length: 2,
                    ReturnsByRef: false, ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean } &&
                method.TypeParameters[0] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false, ConstraintTypes.Length: 1 } &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
                (integerQueue ? method.TypeParameters[1] is { HasUnmanagedTypeConstraint: true, ConstraintTypes.IsEmpty: true } :
                    method.TypeParameters[1] is { HasValueTypeConstraint: false, HasReferenceTypeConstraint: false,
                        HasNotNullConstraint: false, HasConstructorConstraint: false, ConstraintTypes.Length: 0 }) &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) &&
                method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    collection.Arity == 1 ? collection.OriginalDefinition.Construct(method.TypeParameters[1]) :
                        collection.OriginalDefinition.Construct(compilation.GetSpecialType(SpecialType.System_String), method.TypeParameters[1])));
    }

    /// <summary>Checks the optional single-observation queue writer after the reserved count header.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="queue">The closed framework queue or blocking collection.</param>
    /// <param name="blocking">Whether the runtime must also check the producer of a blocking collection.</param>
    /// <returns>Whether the referenced helper accepts the writer, queue and observed count.</returns>
    internal static bool HasQueueObservation(Compilation compilation, INamedTypeSymbol queue, bool blocking)
    {
        var access = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        string name = blocking ? "TryWriteBlockingQueueItems" : "TryWriteConcurrentQueueItems";
        return access is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } && writer != null &&
            access.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1,
                    ReturnsByRef: false, ReturnsByRefReadonly: false, Parameters.Length: 3 } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) &&
                method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type,
                    queue.OriginalDefinition.Construct(method.TypeParameters[0])) &&
                method.Parameters[2] is { RefKind: RefKind.Out, Type.SpecialType: SpecialType.System_Int32 });
    }

    /// <summary>Checks the optional reused-queue drain operation.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="queue">The exact closed framework queue.</param>
    /// <returns>Whether the referenced helper has the expected public signature.</returns>
    internal static bool HasQueueDrain(Compilation compilation, INamedTypeSymbol queue)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers("DrainConcurrentQueue").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                method.TypeParameters[0].ConstraintTypes.IsEmpty && !method.TypeParameters[0].HasValueTypeConstraint &&
                !method.TypeParameters[0].HasReferenceTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                !method.TypeParameters[0].HasNotNullConstraint && !method.TypeParameters[0].HasConstructorConstraint &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, queue.OriginalDefinition.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks both operations needed for a string queue transfer.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="queue">The exact closed string queue.</param>
    /// <returns>Whether both signatures are available in this Core.</returns>
    internal static bool HasQueueStringTransfer(Compilation compilation, INamedTypeSymbol queue)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            Has("DrainConcurrentQueueStrings", SpecialType.System_Int32) && Has("AppendConcurrentQueueStrings", SpecialType.System_Void);

        bool Has(string name, SpecialType result) =>
            owner!.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 0, RefKind: RefKind.None } &&
                method.ReturnType.SpecialType == result && method.Parameters.Length == 3 &&
                method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, queue) &&
                method.Parameters[1].Type is IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_String } &&
                method.Parameters[2].Type.SpecialType == SpecialType.System_Int32);
    }

    /// <summary>Checks the optional reused-queue refill operation.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="queue">The exact closed framework queue.</param>
    /// <param name="operation">The drain-and-append or append-only public method.</param>
    /// <returns>Whether the referenced helper has the expected public signature.</returns>
    internal static bool HasQueueRefill(Compilation compilation, INamedTypeSymbol queue, string operation = "RefillConcurrentQueue")
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers(operation).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true } &&
                method.Parameters.Length == 3 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, queue.OriginalDefinition.Construct(method.TypeParameters[0])) &&
                method.Parameters[1].Type is IArrayTypeSymbol { Rank: 1 } array &&
                SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[0]) &&
                method.Parameters[2].Type.SpecialType == SpecialType.System_Int32);
    }

    /// <summary>Checks the optional exact concurrent queue reset in the referenced Core.</summary>
    /// <param name="compilation">The actual consumer metadata.</param>
    /// <param name="queue">The declared concurrent queue.</param>
    /// <returns>Whether the bounded raw reader can attempt the queue reset.</returns>
    internal static bool HasSizedConcurrentQueueClear(Compilation compilation, INamedTypeSymbol queue)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return owner is { DeclaredAccessibility: Accessibility.Public, IsStatic: true } &&
            owner.GetMembers("TryClearConcurrentQueue").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1,
                    ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 2 &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                method.Parameters[0].RefKind == RefKind.None && method.Parameters[1].RefKind == RefKind.None &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, queue.OriginalDefinition.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the callback-free framework contract and complete staged-publication helper.</summary>
    /// <param name = "compilation">The actual consumer metadata.</param>
    /// <param name = "element">The declared stack element.</param>
    /// <returns>Whether staged JSON construction preserves every user callback boundary.</returns>
    internal static bool CanStageStack(Compilation compilation, ITypeSymbol element)
    {
        if (element is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            element = nullable.TypeArguments[0];
        if (!(element.SpecialType == SpecialType.System_String || element.IsUnmanagedType && (element.SpecialType != SpecialType.None || FrameworkScalarBody.Contains(element.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)))) || !SymbolEqualityComparer.Default.Equals(element.ContainingAssembly, compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly))
            return false;
        var stack = compilation.GetTypeByMetadataName("System.Collections.Concurrent.ConcurrentStack`1");
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        if (stack is null || owner is null || owner.DeclaredAccessibility != Accessibility.Public || !owner.IsStatic)
            return false;
        return owner.GetMembers("PublishConcurrentStack").OfType<IMethodSymbol>().Any(method => method.IsStatic && method.DeclaredAccessibility == Accessibility.Public && method.Arity == 1 && method.ReturnsVoid && method.Parameters.Length == 4 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) && method.TypeParameters[0].ConstraintTypes.IsEmpty && !method.TypeParameters[0].HasReferenceTypeConstraint && !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint && !method.TypeParameters[0].HasConstructorConstraint && !method.TypeParameters[0].HasNotNullConstraint && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, stack.Construct(method.TypeParameters[0])) && method.Parameters[1].Type is IArrayTypeSymbol { Rank: 1 } array && SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[0]) && method.Parameters[2].Type.SpecialType == SpecialType.System_Int32 && method.Parameters[3].Type.SpecialType == SpecialType.System_Boolean);
    }

    /// <summary>Checks the optional raw concurrent stack record write.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="stack">The exact closed framework stack.</param>
    /// <returns>Whether the referenced helper has the expected public signature.</returns>
    internal static bool HasStackRawWrite(Compilation compilation, INamedTypeSymbol stack)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && writer is not null &&
            owner.GetMembers("WriteConcurrentStackTopFirst").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true } &&
                method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.Ref &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) &&
                method.Parameters[1].RefKind == RefKind.None && method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, stack.OriginalDefinition.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks an optional fresh collection reader over a raw scalar block.</summary>
    /// <param name="compilation">The referenced Core and framework types.</param>
    /// <param name="collection">The framework collection to construct.</param>
    /// <returns>Whether a checked raw block can be read directly into this collection.</returns>
    internal static bool HasRawConcurrentRead(Compilation compilation, string collection)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var result = compilation.GetTypeByMetadataName("System.Collections.Concurrent." + collection + "`1");
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && reader != null && result != null &&
            owner.GetMembers("TryReadRaw" + collection).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1 } &&
                !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.Ref &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1].RefKind == RefKind.None && method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, result.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks the optional direct read of a top-first native stack payload.</summary>
    /// <param name="compilation">The consumer's referenced runtime.</param>
    /// <param name="stack">The closed framework stack.</param>
    /// <returns>Whether the reader, stack and count bind to the unmanaged helper.</returns>
    internal static bool HasStackRangeRead(Compilation compilation, INamedTypeSymbol stack)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } && reader != null &&
            owner.GetMembers("TryReadConcurrentStackRange").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnType.SpecialType: SpecialType.System_Boolean } &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.IsEmpty &&
                method.Parameters.Length == 3 && method.Parameters[0].RefKind == RefKind.Ref &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, reader) &&
                method.Parameters[1].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, stack.OriginalDefinition.Construct(method.TypeParameters[0])) &&
                method.Parameters[2].RefKind == RefKind.None && method.Parameters[2].Type.SpecialType == SpecialType.System_Int32);
    }

    /// <summary>Checks the optional detached range push operation.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="stack">The exact closed framework stack.</param>
    /// <returns>Whether the referenced helper has the expected public signature.</returns>
    internal static bool HasStackRangePush(Compilation compilation, INamedTypeSymbol stack)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            owner.GetMembers("PushConcurrentStackRange").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true } &&
                method.Parameters.Length == 3 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                method.TypeParameters[0].ConstraintTypes.IsEmpty && !method.TypeParameters[0].HasValueTypeConstraint &&
                !method.TypeParameters[0].HasReferenceTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                !method.TypeParameters[0].HasNotNullConstraint && !method.TypeParameters[0].HasConstructorConstraint &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, stack.OriginalDefinition.Construct(method.TypeParameters[0])) &&
                method.Parameters[1].Type is IArrayTypeSymbol { Rank: 1 } array &&
                SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[0]) &&
                method.Parameters[2].Type.SpecialType == SpecialType.System_Int32);
    }

    /// <summary>Identifies the exact API for copying a staged tail or writing into a retained root.</summary>
    /// <param name="compilation">The project's framework and Core references.</param>
    /// <param name="bag">The concrete bag type.</param>
    /// <param name="write">Whether to check the retained writer instead of the staged reader.</param>
    /// <returns>Whether the requested operation can be called for this bag.</returns>
    internal static bool HasBagTransfer(Compilation compilation, INamedTypeSymbol bag, bool write)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var buffer = write ? compilation.GetTypeByMetadataName("LuminPack.Utility.LuminBufferWriter") : null;
        if (owner is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public })
            return false;
        foreach (var method in owner.GetMembers(write ? "TryWriteRetainedBag" : "TryAppendStagedBag").OfType<IMethodSymbol>())
        {
            if (!method.IsStatic || method.Arity != 1 || method.DeclaredAccessibility != Accessibility.Public ||
                method.ReturnType.SpecialType != SpecialType.System_Boolean || method.ReturnsByRef || method.ReturnsByRefReadonly ||
                method.Parameters.Length != (write ? 2 : 3) || method.Parameters.Any(parameter => parameter.RefKind != RefKind.None))
                continue;
            var element = method.TypeParameters[0];
            if (!element.ConstraintTypes.IsEmpty || element.HasReferenceTypeConstraint || element.HasNotNullConstraint ||
                !SymbolEqualityComparer.Default.Equals(method.Parameters[write ? 1 : 0].Type, bag.OriginalDefinition.Construct(element)))
                continue;
            if (write)
            {
                if (element.HasUnmanagedTypeConstraint && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, buffer))
                    return true;
            }
            else if (!element.HasValueTypeConstraint && !element.HasConstructorConstraint &&
                method.Parameters[1].Type is IArrayTypeSymbol { IsSZArray: true } array &&
                SymbolEqualityComparer.Default.Equals(array.ElementType, element) &&
                method.Parameters[2].Type.SpecialType == SpecialType.System_Int32)
                return true;
        }
        return false;
    }

    /// <summary>Checks the exact callback-free allocating bag writer signature.</summary>
    /// <param name="compilation">The consumer compilation.</param>
    /// <param name="bag">The closed framework bag.</param>
    /// <returns>Whether the runtime exposes the optional allocating writer.</returns>
    internal static bool HasBagRecord(Compilation compilation, INamedTypeSymbol bag) =>
        FormatterRuntimeTraits.HasRawRecordWriter(compilation, bag, "TryAllocateBagRecord");

    /// <summary>Checks the optional initial work-queue sizing operation.</summary>
    /// <param name="compilation">The consumer's Core and framework references.</param>
    /// <param name="bag">The exact framework bag definition.</param>
    /// <returns>Whether the referenced helper has the expected public signature.</returns>
    internal static bool HasBagFreshSizing(Compilation compilation, INamedTypeSymbol bag)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        return owner is { IsStatic: true, DeclaredAccessibility: Accessibility.Public } &&
            owner.GetMembers("PresizeFreshConcurrentBag").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, ReturnsVoid: true } &&
                method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.None &&
                method.Parameters[1].RefKind == RefKind.None && method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 &&
                !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasReferenceTypeConstraint &&
                !method.TypeParameters[0].HasConstructorConstraint && !method.TypeParameters[0].HasNotNullConstraint &&
                method.TypeParameters[0].ConstraintTypes.IsEmpty && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type,
                    bag.OriginalDefinition.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks that local storage and the reference snapshot helper agree on their type and lifetime.</summary>
    /// <param name="compilation">The consumer's runtime references.</param>
    /// <param name="bag">The closed framework bag type.</param>
    /// <returns>Whether the local snapshot can be used for this reference element.</returns>
    internal static bool HasBagReferenceSnapshot(Compilation compilation, INamedTypeSymbol bag)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var buffer = owner?.GetTypeMembers("BagSnapshotBuffer", 1).SingleOrDefault();
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        if (owner is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || span is null ||
            buffer is not { TypeKind: TypeKind.Struct, DeclaredAccessibility: Accessibility.Public } ||
            !ReferenceOnly(buffer.TypeParameters[0]))
            return false;

        var element = bag.TypeArguments[0];
        var same = SymbolEqualityComparer.Default;
        foreach (var method in owner.GetMembers("CaptureConcurrentBagInAddOrder").OfType<IMethodSymbol>())
        {
            if (method is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public, Arity: 1, Parameters.Length: 3 } ||
                method.ReturnsByRef || method.ReturnsByRefReadonly || !ReferenceOnly(method.TypeParameters[0]))
                continue;
            var closed = method.Construct(element);
            var p = closed.Parameters;
            if (p[0].RefKind == RefKind.None && same.Equals(p[0].Type, bag) &&
                p[1].RefKind == RefKind.Ref && same.Equals(p[1].Type, buffer.Construct(element)) &&
                p[2].RefKind == RefKind.Out && same.Equals(p[2].Type, compilation.CreateArrayTypeSymbol(element)) &&
                same.Equals(closed.ReturnType, span.Construct(element)))
                return true;
        }
        return false;

        static bool ReferenceOnly(ITypeParameterSymbol parameter) =>
            parameter.HasReferenceTypeConstraint && !parameter.HasConstructorConstraint && parameter.ConstraintTypes.IsEmpty;
    }

    /// <summary>Checks the exact lease or raw snapshot API before selecting it.</summary>
    /// <param name = "compilation">The actual runtime metadata.</param>
    /// <param name = "raw">Whether to check direct unmanaged output.</param>
    /// <returns>Whether the complete expected contract is present.</returns>
    internal static bool HasBagSnapshot(Compilation compilation, bool raw)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var bag = compilation.GetTypeByMetadataName("System.Collections.Concurrent.ConcurrentBag`1");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        if (owner is null || owner.DeclaredAccessibility != Accessibility.Public || !owner.IsStatic || bag is null || writer is null)
            return false;
        return owner.GetMembers(raw ? "TryWriteConcurrentBagRawInAddOrder" : "RentConcurrentBagInAddOrder").OfType<IMethodSymbol>().Any(method => method.IsStatic && method.DeclaredAccessibility == Accessibility.Public && method.Arity == 1 && !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.TypeParameters[0].ConstraintTypes.IsEmpty && !method.TypeParameters[0].HasReferenceTypeConstraint && !method.TypeParameters[0].HasNotNullConstraint && (raw ? method.TypeParameters[0].HasUnmanagedTypeConstraint && method.Parameters.Length == 2 && method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer) && method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, bag.Construct(method.TypeParameters[0])) : !method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasConstructorConstraint && method.Parameters.Length == 3 && method.ReturnType is IArrayTypeSymbol { Rank: 1 } array && SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[0]) && method.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, bag.Construct(method.TypeParameters[0])) && method.Parameters[1].RefKind == RefKind.Out && method.Parameters[1].Type.SpecialType == SpecialType.System_Int32 && method.Parameters[2].RefKind == RefKind.Out && method.Parameters[2].Type.SpecialType == SpecialType.System_Boolean));
    }

    /// <summary>Checks the exact public collection parameter and nested traversal result.</summary>
    /// <param name = "compilation">The actual consumer metadata.</param>
    /// <param name = "family">The concrete concurrent collection name.</param>
    /// <param name = "arity">The number of element types.</param>
    /// <param name="jsonQueue">Whether this is a JSON queue source sharing the preserved traversal type.</param>
    /// <returns>Whether the referenced helper has the complete expected signature.</returns>
    internal static bool Available(Compilation compilation, string family, int arity, bool jsonQueue = false)
    {
        var owner = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCollectionAccess");
        var collection = compilation.GetTypeByMetadataName("System.Collections.Concurrent." + family + "`" + arity);
        var traversal = owner?.GetTypeMembers(jsonQueue ? "JsonQueueTraversal" : family + "Traversal", arity).SingleOrDefault();
        if (owner is null || owner.DeclaredAccessibility != Accessibility.Public || !owner.IsStatic || collection is null || traversal is null || !traversal.IsValueType || traversal.IsRefLikeType || traversal.DeclaredAccessibility != Accessibility.Public || !traversal.AllInterfaces.Any(contract => SymbolEqualityComparer.Default.Equals(contract, compilation.GetTypeByMetadataName("System.IDisposable"))))
            return false;
        var pair = compilation.GetTypeByMetadataName("System.Collections.Generic.KeyValuePair`2");
        if (arity == 2 && pair is null)
            return false;
        ITypeSymbol current = arity == 1 ? traversal.TypeParameters[0] : pair!.Construct(traversal.TypeParameters.Cast<ITypeSymbol>().ToArray());
        if (!traversal.GetMembers("MoveNext").OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.Arity == 0 && !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.IsEmpty && method.ReturnType.SpecialType == SpecialType.System_Boolean) || !traversal.GetMembers("GetEnumerator").OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.Arity == 0 && !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.IsEmpty && SymbolEqualityComparer.Default.Equals(method.ReturnType, traversal)) || !traversal.GetMembers("Current").OfType<IPropertySymbol>().Any(property => !property.IsStatic && !property.IsIndexer && !property.ReturnsByRef && !property.ReturnsByRefReadonly && property.GetMethod?.DeclaredAccessibility == Accessibility.Public && SymbolEqualityComparer.Default.Equals(property.Type, current)))
            return false;
        return owner.GetMembers((jsonQueue ? "EnumerateJson" : "Enumerate") + family).OfType<IMethodSymbol>().Any(method => method.IsStatic && method.DeclaredAccessibility == Accessibility.Public && method.Arity == arity && !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None && method.TypeParameters.All(parameter => parameter.ConstraintTypes.IsEmpty && !parameter.HasReferenceTypeConstraint && !parameter.HasValueTypeConstraint && !parameter.HasUnmanagedTypeConstraint && !parameter.HasConstructorConstraint && (!parameter.HasNotNullConstraint || arity == 2 && parameter.Ordinal == 0)) && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, collection.Construct(method.TypeParameters.Cast<ITypeSymbol>().ToArray())) && SymbolEqualityComparer.Default.Equals(method.ReturnType, traversal.Construct(method.TypeParameters.Cast<ITypeSymbol>().ToArray())));
    }
}
