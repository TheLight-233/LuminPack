using System.Collections.Generic;
using System.Linq;
using LuminPack.SourceGenerator.Next.Model;
using Microsoft.CodeAnalysis;

namespace LuminPack.SourceGenerator.Next.Analysis;
/// <summary>Preserves the runtime capability checks of specialized framework formatters.</summary>
internal static class FormatterBuiltinCapabilities
{
    /// <summary>Checks both culture operations for standalone formatters and declared members.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="type">The framework culture type.</param>
    /// <returns>The cache operations available in this runtime.</returns>
    internal static CultureCacheSupport GetCultureCacheSupport(Compilation compilation, ITypeSymbol type)
    {
        var cache = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCultureInfoCache");
        if (cache?.DeclaredAccessibility != Accessibility.Public ||
            !cache.GetMembers("Name").OfType<IPropertySymbol>().Any(property => property.IsStatic &&
                property.GetMethod?.DeclaredAccessibility == Accessibility.Public && property.Type.SpecialType == SpecialType.System_String) ||
            !cache.GetMembers("ResolveCulture").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, Arity: 0, DeclaredAccessibility: Accessibility.Public, Parameters.Length: 1 } &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, type) &&
                method.Parameters[0] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_String }))
            return CultureCacheSupport.None;
        var binary = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        if (binary is not null && options is not null &&
            cache.GetMembers("TryReadCachedCulture").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, Arity: 1, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false,
                    ReturnsByRefReadonly: false, ReturnType.SpecialType: SpecialType.System_Boolean, Parameters.Length: 3 } &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, binary) &&
                method.Parameters[1] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Boolean } &&
                method.Parameters[2].RefKind == RefKind.Out && SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type, type) &&
                method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                method.TypeParameters[0].ConstraintTypes.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options)))
            return CultureCacheSupport.Name | CultureCacheSupport.Record;
        return CultureCacheSupport.Name;
    }

    /// <summary>Checks the catalog record operations against the referenced runtime.</summary>
    /// <param name="compilation">The consuming compilation and its runtime references.</param>
    /// <param name="type">The time-zone type.</param>
    /// <returns>Whether the reader and writer can use both binary record forms.</returns>
    internal static bool HasBinaryTimeZoneCatalog(Compilation compilation, ITypeSymbol type)
    {
        var cache = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackTimeZoneInfoCache");
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        if (cache is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || writer is null || options is null)
            return false;
        return cache.GetMembers("SystemTimeZoneMarker").OfType<IFieldSymbol>().Any(field =>
                field is { IsConst: true, DeclaredAccessibility: Accessibility.Public, Type.SpecialType: SpecialType.System_Byte }) &&
            cache.GetMembers("GetBinaryText").OfType<IMethodSymbol>().Any(method =>
                IsPublicStatic(method, 0, 2) && method.ReturnType.SpecialType == SpecialType.System_String &&
                method.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type) &&
                method.Parameters[1].RefKind == RefKind.Out && method.Parameters[1].Type.SpecialType == SpecialType.System_Byte) &&
            cache.GetMembers("ResolveSystemTimeZone").OfType<IMethodSymbol>().Any(method =>
                IsPublicStatic(method, 0, 1) && SymbolEqualityComparer.Default.Equals(method.ReturnType, type) &&
                method.Parameters[0].RefKind == RefKind.None && method.Parameters[0].Type.SpecialType == SpecialType.System_String) &&
            cache.GetMembers("WriteBinaryTimeZone").OfType<IMethodSymbol>().Any(method =>
                IsWriterExtension(method, 2, writer, options) && method.Parameters[1].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, type)) &&
            cache.GetMembers("WriteTimeZoneText").OfType<IMethodSymbol>().Any(method =>
                IsWriterExtension(method, 4, writer, options) &&
                method.Parameters.Skip(1).All(parameter => parameter.RefKind == RefKind.None) &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_String &&
                method.Parameters[2].Type.SpecialType == SpecialType.System_Byte &&
                method.Parameters[3] is { IsOptional: true, Type.SpecialType: SpecialType.System_Boolean });

        static bool IsWriterExtension(IMethodSymbol method, int count, INamedTypeSymbol writer, INamedTypeSymbol options) =>
                IsPublicStatic(method, 1, count) && method.IsExtensionMethod && method.ReturnsVoid &&
                method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                method.TypeParameters[0].ConstraintTypes.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
                method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, writer);

        static bool IsPublicStatic(IMethodSymbol method, int arity, int count) =>
            method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.Arity == arity && method.Parameters.Length == count;
    }

    /// <summary>Checks the exact optional shared quoted scalar operation.</summary>
    /// <param name="compilation">The consuming compilation and runtime references.</param>
    /// <returns>The types the referenced reader supports with the exact generated signature.</returns>
    internal static QuotedScalarSupport GetQuotedScalarSupport(Compilation compilation)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        if (reader is null || options is null)
            return QuotedScalarSupport.None;
        if (HasOperation("ReadQuotedScalar"))
            return QuotedScalarSupport.All;
        return HasOperation("ReadCommonQuotedScalar") ? QuotedScalarSupport.Common : QuotedScalarSupport.None;

        bool HasOperation(string name)
        {
            foreach (var member in reader.GetMembers(name))
                if (member is IMethodSymbol
                    {
                        IsStatic: false, Arity: 2, DeclaredAccessibility: Accessibility.Public,
                        ReturnsByRef: false, ReturnsByRefReadonly: false
                    } method && method.Parameters.IsEmpty &&
                    SymbolEqualityComparer.Default.Equals(method.ReturnType, method.TypeParameters[0]) &&
                    method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                    method.TypeParameters[0].ConstraintTypes.IsEmpty && method.TypeParameters[1].HasValueTypeConstraint &&
                    !method.TypeParameters[1].HasUnmanagedTypeConstraint && method.TypeParameters[1].ConstraintTypes.Length == 1 &&
                    SymbolEqualityComparer.Default.Equals(method.TypeParameters[1].ConstraintTypes[0], options))
                    return true;
            return false;
        }
    }

    /// <summary>Checks for the signed bit count and an exact little-endian Int128 writer.</summary>
    /// <param name="compilation">The consuming framework references.</param>
    /// <param name="type">The signed integer being written.</param>
    /// <returns>Whether short values can use the fixed-width conversion.</returns>
    internal static bool CanWriteShortBigInteger(Compilation compilation, ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol integer ||
            compilation.GetTypeByMetadataName("System.Int128") is not { DeclaredAccessibility: Accessibility.Public } word ||
            compilation.GetTypeByMetadataName("System.Buffers.Binary.BinaryPrimitives") is not { } binary ||
            compilation.GetTypeByMetadataName("System.Span`1") is not { } span)
            return false;

        var bytes = span.Construct(compilation.GetSpecialType(SpecialType.System_Byte));
        return integer.GetMembers("GetBitLength").OfType<IMethodSymbol>().Any(method =>
                   method is { DeclaredAccessibility: Accessibility.Public, IsStatic: false, Arity: 0, Parameters.Length: 0,
                       ReturnType.SpecialType: SpecialType.System_Int64 }) &&
               integer.GetMembers("op_Explicit").OfType<IMethodSymbol>().Any(method =>
                   method is { MethodKind: MethodKind.Conversion, DeclaredAccessibility: Accessibility.Public, IsStatic: true,
                       Parameters.Length: 1 } && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type) &&
                   SymbolEqualityComparer.Default.Equals(method.ReturnType, word)) &&
               binary.GetMembers("WriteInt128LittleEndian").OfType<IMethodSymbol>().Any(method =>
                   method is { DeclaredAccessibility: Accessibility.Public, IsStatic: true, ReturnsVoid: true, Arity: 0,
                       Parameters.Length: 2 } && method.Parameters[0].RefKind == RefKind.None &&
                   method.Parameters[1].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, bytes) &&
                   SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, word));
    }

    /// <summary>Checks the public signed little-endian BigInteger writer used by generated binary entries.</summary>
    /// <param name="compilation">The consumer's framework references.</param>
    /// <param name="type">The BigInteger type in that compilation.</param>
    /// <returns>Whether both measurement and writing can use the existing span path.</returns>
    internal static bool CanWriteBinaryBigInteger(Compilation compilation, ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol integer || compilation.GetTypeByMetadataName("System.Span`1") is not { } span)
            return false;

        ITypeSymbol bytes = span.Construct(compilation.GetSpecialType(SpecialType.System_Byte));
        return integer.GetMembers("GetByteCount").OfType<IMethodSymbol>().Any(method =>
                   IsMethod(method, SpecialType.System_Int32, 1) && IsSignedDefault(method.Parameters[0])) &&
               integer.GetMembers("TryWriteBytes").OfType<IMethodSymbol>().Any(method =>
                   IsMethod(method, SpecialType.System_Boolean, 4) &&
                   method.Parameters[0].RefKind == RefKind.None &&
                   SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, bytes) &&
                   method.Parameters[1] is { RefKind: RefKind.Out, Type.SpecialType: SpecialType.System_Int32 } &&
                   IsSignedDefault(method.Parameters[2]) && IsSignedDefault(method.Parameters[3]));

        static bool IsMethod(IMethodSymbol method, SpecialType result, int parameters) =>
            method is { IsStatic: false, DeclaredAccessibility: Accessibility.Public, Arity: 0, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
            method.ReturnType.SpecialType == result && method.Parameters.Length == parameters;

        static bool IsSignedDefault(IParameterSymbol parameter) =>
            parameter is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Boolean, IsOptional: true,
                HasExplicitDefaultValue: true, ExplicitDefaultValue: false };
    }

    /// <summary>Captures optional built-in operations from the exact consumer metadata.</summary>
    /// <param name = "compilation">The consuming compilation and its runtime references.</param>
    /// <param name = "type">The declared type or its source-ready spelling.</param>
    /// <param name = "result">The result used by this operation.</param>
    internal static void Capture(Compilation compilation, ITypeSymbol type, List<string> result)
    {
        string display = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        if (display is "global::System.DateOnly" or "global::System.TimeOnly" && HasCheckedBinaryTemporalScalar(compilation, type))
            result.Add("CanReadBinaryTemporalScalar");

        if (display == "global::System.DateOnly")
        {
            var chars = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1")?.Construct(compilation.GetSpecialType(SpecialType.System_Char));
            var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
            if (chars is not null && reader?.GetMembers("ParseRoundTripDate").OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, Arity: 0, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, chars) &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, type)) == true)
                result.Add("ParseRoundTripDate");
        }

        if (display == "global::System.TimeZoneInfo")
        {
            var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
            if (HasBinaryTimeZoneCatalog(compilation, type))
            {
                result.Add("BinaryTimeZoneCatalog");
                var binary = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
                var cache = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackTimeZoneInfoCache");
                bool HasReader(string name, SpecialType returnType, RefKind zoneRef) =>
                    binary is not null && options is not null &&
                    cache?.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                        method is { IsStatic: true, Arity: 1, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false,
                            ReturnsByRefReadonly: false } && method.ReturnType.SpecialType == returnType &&
                        method.Parameters.Length == 2 &&
                        method.Parameters[0].RefKind == RefKind.Ref &&
                        SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, binary) &&
                        method.Parameters[1].RefKind == zoneRef &&
                        SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, type) &&
                        method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                        method.TypeParameters[0].ConstraintTypes.Length == 1 &&
                        SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options)) == true;
                if (HasReader("GetCatalogIdentifierSeed", SpecialType.System_String, RefKind.None))
                    result.Add("CanSeedBinaryTimeZoneIdentifier");
                if (HasReader("TryReadShortSystemTimeZone", SpecialType.System_Boolean, RefKind.Out))
                    result.Add("CanReadShortSystemTimeZone");
            }
            var methods = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader")?.GetMembers("ReadTimeZoneInfo").OfType<IMethodSymbol>().Where(method => !method.IsStatic && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 0 && !method.ReturnsByRef && !method.ReturnsByRefReadonly && SymbolEqualityComparer.Default.Equals(method.ReturnType, type) && (method.Arity == 0 || method.Arity == 1 && method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint && method.TypeParameters[0].ConstraintTypes.Length == 1 && SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options))).ToArray();
            if (methods != null && methods.Any(method => method.Arity == 0) && methods.Any(method => method.Arity == 1))
                result.Add("CanReadJsonTimeZoneInfo");
        }

        if (display == "global::System.Type" &&
            compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCoreTypeName") is
                { IsStatic: true, DeclaredAccessibility: Accessibility.Public } typeCache &&
            typeCache.GetMembers("Seed").OfType<IMethodSymbol>().Any(m => Method(m, 0) && m.ReturnType.SpecialType == SpecialType.System_String) &&
            typeCache.GetMembers("Match").OfType<IMethodSymbol>().Any(m => Method(m, 1) && SymbolEqualityComparer.Default.Equals(m.ReturnType, type)) &&
            typeCache.GetMembers("Remember").OfType<IMethodSymbol>().Any(m => Method(m, 2) && m.ReturnsVoid &&
                SymbolEqualityComparer.Default.Equals(m.Parameters[1].Type, type)))
            result.Add("CoreTypeName");

        static bool Method(IMethodSymbol method, int parameters) =>
            method is { DeclaredAccessibility: Accessibility.Public, IsStatic: true, Arity: 0, RefKind: RefKind.None } &&
            method.Parameters.Length == parameters && method.Parameters.All(p => p.RefKind == RefKind.None) &&
            (parameters == 0 || method.Parameters[0].Type.SpecialType == SpecialType.System_String);

        if (display == "global::System.Numerics.BigInteger")
        {
            if (CanWriteBinaryBigInteger(compilation, type))
            {
                result.Add("CanWriteBinaryBigInteger");
                if (CanWriteShortBigInteger(compilation, type))
                    result.Add("CanWriteShortBigInteger");
            }
            var bytes = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1")?.Construct(compilation.GetSpecialType(SpecialType.System_Byte));
            if (compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal")?.GetMembers("ReadBigInteger").OfType<IMethodSymbol>().Any(method => method.IsStatic && method.ReturnsVoid && method.Arity == 0 && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, bytes) && method.Parameters[1].RefKind == RefKind.Out && SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, type)) == true)
                result.Add("CanReadBinaryBigInteger");
            if (compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonWriter")?.GetMembers("WriteBigInteger").OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.ReturnsVoid && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type)) == true)
                result.Add("CanWriteJsonBigInteger");
            if (compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader")?.GetMembers("ReadBigInteger").OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 0 && SymbolEqualityComparer.Default.Equals(method.ReturnType, type)) == true)
                result.Add("CanReadJsonBigInteger");
        }

        if (display == "global::System.Globalization.CultureInfo")
        {
            var support = GetCultureCacheSupport(compilation, type);
            if ((support & CultureCacheSupport.Name) != 0)
                result.Add("CanReuseCultureInfo");
            if ((support & CultureCacheSupport.Record) != 0)
                result.Add("CanReadCachedCulture");
        }

        if (display == "global::System.Version")
        {
            if (compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonWriter")?.GetMembers("WriteVersion").OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.ReturnsVoid && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type)) == true)
                result.Add("CanWriteJsonVersion");
            if (compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader")?.GetMembers("ReadVersion").OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 0 && SymbolEqualityComparer.Default.Equals(method.ReturnType, type)) == true)
                result.Add("CanReadJsonVersion");
            if (compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader")?.GetMembers("ReadVersion").OfType<IMethodSymbol>()
                .Any(method => !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public &&
                    method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                    SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type) &&
                    SymbolEqualityComparer.Default.Equals(method.ReturnType, type)) == true)
                result.Add("CanReuseJsonVersion");
        }

        if (display == "global::System.Half" &&
            compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader")?.GetMembers("ReadHalf").OfType<IMethodSymbol>()
                .Any(method => !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public &&
                    method.Parameters.Length == 0 && SymbolEqualityComparer.Default.Equals(method.ReturnType, type)) == true)
            result.Add("CanReadJsonHalf");

        if (display == "global::System.Text.StringBuilder" && type is INamedTypeSymbol builder)
        {
            if (compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader")?.GetMembers("ReadStringBuilder").OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.ReturnsVoid && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type)) == true)
                result.Add("CanReadJsonStringBuilder");
            if (compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonWriter")?.GetMembers("WriteStringBuilder").OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.ReturnsVoid && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type)) == true)
                result.Add("CanWriteJsonStringBuilder");
            if (builder.GetMembers("CopyTo").OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.DeclaredAccessibility == Accessibility.Public && method.ReturnsVoid && method.Arity == 0 && method.Parameters.Length == 3 && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) && method.Parameters[0].Type.SpecialType == SpecialType.System_Int32 && method.Parameters[2].Type.SpecialType == SpecialType.System_Int32 && method.Parameters[1].Type is INamedTypeSymbol { MetadataName: "Span`1", TypeArguments.Length: 1 } span && span.ContainingNamespace.ToDisplayString() == "System" && span.TypeArguments[0].SpecialType == SpecialType.System_Char))
                result.Add("CanCopyStringBuilder");
        }

        if ((display is "global::System.Numerics.Complex" or "global::System.Numerics.Plane" ||
            type is INamedTypeSymbol { MetadataName: "IGrouping`2" } grouping && grouping.ContainingNamespace.ToDisplayString() == "System.Linq") &&
            HasJsonStringChoice(compilation))
            result.Add("CanReadJsonStringChoice");

        if (display == "global::System.Collections.BitArray")
        {
            if (compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader")?.GetMembers("TryReadBitArray").OfType<IMethodSymbol>()
                .Any(method => !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public &&
                    method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.Out &&
                    SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type) &&
                    method.ReturnType.SpecialType == SpecialType.System_Boolean) == true)
                result.Add("CanReadJsonBits");
            if (compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonWriter")?.GetMembers("WriteBitArrayItems").OfType<IMethodSymbol>()
                .Any(method => !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public &&
                    method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                    SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type) && method.ReturnsVoid) == true)
                result.Add("CanWriteJsonBits");
            if (FormatterRuntimeTraits.CanWriteBitArrayPayload(compilation))
                result.Add("CanWriteBitArrayPayload");
            if (FormatterRuntimeTraits.CanCreateBitArrayPayload(compilation))
                result.Add("CanCreateBitArrayPayload");
            if (FormatterRuntimeTraits.CanMarkBitArrayRefilled(compilation))
                result.Add("CanMarkBitArrayRefilled");
        }
    }

    /// <summary>Checks both guarded standalone temporal read signatures in the referenced Core asset.</summary>
    /// <param name="compilation">The consuming compilation and runtime metadata.</param>
    /// <param name="type">The time or date payload type.</param>
    /// <returns>Whether the advancing and fixed read operations are available.</returns>
    private static bool HasCheckedBinaryTemporalScalar(Compilation compilation, ITypeSymbol type)
    {
        var policy = compilation.GetTypeByMetadataName("LuminPack.Security.LuminPackInputPolicy");
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        if (policy is not { IsStatic: true, DeclaredAccessibility: Accessibility.Public } || reader is null)
            return false;

        bool advancing = false, fixedInput = false;
        foreach (var member in policy.GetMembers("Read" + type.Name))
        {
            if (member is not IMethodSymbol { IsStatic: true, Arity: 0, DeclaredAccessibility: Accessibility.Public,
                    ReturnsByRef: false, ReturnsByRefReadonly: false } method)
                continue;
            var parameters = method.Parameters;
            if (parameters.Length == 1 && parameters[0].RefKind == RefKind.Ref && SymbolEqualityComparer.Default.Equals(parameters[0].Type, reader) &&
                SymbolEqualityComparer.Default.Equals(method.ReturnType, type))
                advancing = true;
            if (parameters.Length == 2 && parameters[0] is { RefKind: RefKind.Ref, Type.SpecialType: SpecialType.System_Byte } &&
                parameters[1].RefKind == RefKind.Out && SymbolEqualityComparer.Default.Equals(parameters[1].Type, type) &&
                method.ReturnType.SpecialType == SpecialType.System_Int32)
                fixedInput = true;
        }
        return advancing && fixedInput;
    }

    /// <summary>Checks the referenced runtime for a profile-aware comparison of two decoded JSON names.</summary>
    /// <param name="compilation">The consuming compilation and runtime metadata.</param>
    /// <returns>Whether the current reader exposes the expected operation.</returns>
    private static bool HasJsonStringChoice(Compilation compilation)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonReader");
        var options = compilation.GetTypeByMetadataName("LuminPack.Option.ILuminPackOptions");
        var span = compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
        if (reader is null || options is null || span is null)
            return false;

        var bytes = span.Construct(compilation.GetSpecialType(SpecialType.System_Byte));
        var chars = span.Construct(compilation.GetSpecialType(SpecialType.System_Char));
        return reader.GetMembers("ReadStringChoice").OfType<IMethodSymbol>().Any(method =>
            !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public &&
            !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.ReturnType.SpecialType == SpecialType.System_Int32 &&
            method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
            method.TypeParameters[0].ConstraintTypes.Length == 1 &&
            SymbolEqualityComparer.Default.Equals(method.TypeParameters[0].ConstraintTypes[0], options) &&
            method.Parameters.Length == 4 && method.Parameters.Select((parameter, index) => parameter.RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(parameter.Type, index % 2 == 0 ? bytes : chars)).All(matches => matches));
    }
}
