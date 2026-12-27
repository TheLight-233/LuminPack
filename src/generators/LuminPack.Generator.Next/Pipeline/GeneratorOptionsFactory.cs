using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using LuminPack.SourceGenerator.Next.Analysis;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace LuminPack.SourceGenerator.Next.Pipeline;

/// <summary>Reads the project facts a model and its renderer need from the consumer compilation.</summary>
internal static class GeneratorOptionsFactory
{
    private static readonly ConditionalWeakTable<Compilation, GeneratorOptions> Cache = new();

    /// <summary>Captures the project facts once per compilation.</summary>
    /// <param name="compilation">The consumer compilation.</param>
    /// <returns>The immutable project facts.</returns>
    /// <remarks>The per-payload transform calls this for every attributed type. The compilation is a weak key, so the
    /// options are shared by all payloads of one run without retaining a finished compilation.</remarks>
    internal static GeneratorOptions From(Compilation compilation) => Cache.GetValue(compilation, static item => Create(item));

    /// <summary>Reads the registration argument by enum identity across both supported assembly attribute constructors.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>The declared registration mode.</returns>
    private static RegisterMode Registration(Compilation compilation)
    {
        foreach (AttributeData attribute in compilation.Assembly.GetAttributes())
            if (attribute.AttributeClass?.ToDisplayString() == "LuminPack.Attribute.LuminPackGeneratorOptionsAttribute")
                foreach (TypedConstant argument in attribute.ConstructorArguments)
                    if (argument.Type?.ToDisplayString() == "LuminPack.Attribute.LuminPackRegisterMode" &&
                        Convert.ToInt32(argument.Value, System.Globalization.CultureInfo.InvariantCulture) == 1)
                        return RegisterMode.Disabled;
        return RegisterMode.Enabled;
    }

    /// <summary>Reads a Boolean option declared on the consuming assembly.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="option">The named option to read.</param>
    /// <returns>Whether the assembly enables the option.</returns>
    private static bool AssemblySwitch(Compilation compilation, string option)
    {
        foreach (AttributeData attribute in compilation.Assembly.GetAttributes())
            if (TypeModelFactory.IsUntargetedOption(attribute))
                foreach (var argument in attribute.NamedArguments)
                    if (argument.Key == option && argument.Value.Value is true)
                        return true;
        return false;
    }

    /// <summary>Reads the cursor field type from the selected Core reference.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>The runtime cursor type or null when the runtime is unavailable.</returns>
    private static ITypeSymbol? CursorType(Compilation compilation) =>
        compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter")?.GetMembers("Cursor").OfType<IFieldSymbol>().FirstOrDefault()?.Type;

    /// <summary>Captures target, language, registration and entry-binding facts.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>The immutable project facts.</returns>
    private static GeneratorOptions Create(Compilation compilation)
    {
        var csharp = compilation as CSharpCompilation;
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        bool interceptors = false;
        foreach (var tree in compilation.SyntaxTrees)
            if (tree.Options is CSharpParseOptions parse)
            {
                foreach (string symbol in parse.PreprocessorSymbolNames)
                    symbols.Add(symbol);
                if (SerializerCallAnalysis.SupportsCompilerInterception && (int)parse.LanguageVersion >= 1100 &&
                    (HasNamespace(parse, "InterceptorsNamespaces") || HasNamespace(parse, "InterceptorsPreviewNamespaces")))
                    interceptors = true;
            }
        bool net8 = symbols.Contains("NET8_0_OR_GREATER") || symbols.Contains("NET9_0_OR_GREATER") ||
            symbols.Contains("NET10_0_OR_GREATER") || symbols.Contains("NET11_0_OR_GREATER");
        bool unity = symbols.Any(symbol => symbol.StartsWith("UNITY", StringComparison.Ordinal)) ||
            compilation.GetTypeByMetadataName("UnityEngine.Application") != null || compilation.GetTypeByMetadataName("UnityEditor.Editor") != null;
        // Without compiler interception, the installed IL rewriter binds the same static entries after compilation.
        bool ilRewrite = !interceptors && symbols.Contains("LUMINPACK_IL_REWRITE");
        var cursor = CursorType(compilation);
        int language = csharp == null ? 0 : (int)csharp.LanguageVersion;
        var names = AmbiguousNames(compilation, out int availableAliases);
        return new GeneratorOptions(net8, language, csharp?.Options.AllowUnsafe ?? false, unity,
            Registration(compilation), availableAliases, compilation.AssemblyName ?? "Assembly", interceptors || ilRewrite, ilRewrite,
            cursor is IPointerTypeSymbol || cursor == null && !net8, names, FormatterInterfaces(compilation),
            compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackKnownFormatters") != null,
            FormatterBuiltinCapabilities.GetQuotedScalarSupport(compilation),
            cursor is INamedTypeSymbol { Name: "Span", Arity: 1 },
            generatedJsonPropertyWriter: net8 && !unity && GeneratedJsonProperty.Available(compilation),
            followingJsonProperty: net8 && !unity && language >= 1100 && FormatterRuntimeTraits.HasJsonPropertyHead(compilation, "TryReadFollowingProperty"),
            jsonObjectEnd: net8 && !unity && language >= 1100 && FormatterRuntimeTraits.HasJsonTokenReader(compilation, "TryReadObjectEnd"),
            namedJsonFields: net8 && !unity && language >= 1100 && FormatterRuntimeTraits.HasJsonPropertyHead(compilation, "TryReadNamedField"),
            generatedJsonInt32Reader: net8 && !unity && GeneratedJsonInt32Runs.Available(compilation),
            generatedJsonInt32Writer: net8 && !unity && language >= 1100 && HasGeneratedInt32Writer(compilation),
            hashSetRefill: FormatterConcurrentTraits.HasHashSetRefill(compilation),
            linkedListAppender: FormatterConcurrentTraits.HasLinkedListAppender(compilation),
            concurrentDictionaryBuilder: FormatterConcurrentTraits.HasConcurrentDictionaryBuilder(compilation),
            queueRefill: FormatterConcurrentTraits.HasQueueRefill(compilation),
            stackRefill: FormatterConcurrentTraits.HasStackRefill(compilation),
            readOnlyCollectionRefill: FormatterConcurrentTraits.HasReadOnlyCollectionRefill(compilation),
            readOnlyDictionaryRefill: FormatterConcurrentTraits.HasReadOnlyDictionaryRefill(compilation),
            concurrentDictionaryRefill: FormatterConcurrentTraits.HasConcurrentDictionaryRefill(compilation),
            concurrentDictionaryRefillCleanup: FormatterConcurrentTraits.HasConcurrentDictionaryRefillCleanup(compilation),
            concurrentStackSeed: FormatterConcurrentTraits.HasConcurrentStackSeed(compilation),
            referenceHeader: net8 && !unity && HasReferenceHeader(compilation),
            binaryStackGuard: net8 && !unity && HasStackGuard(compilation, "LuminPack.Core.LuminPackReader") &&
                HasStackGuard(compilation, "LuminPack.Core.LuminPackWriter"),
            binaryStringPairReader: net8 && !unity && HasBinaryStringPairReader(compilation),
            stringWindow: net8 && !unity ? StringWindow(compilation) : StringWindowSupport.None,
            nativeTimestamp: TypeModelFactory.NativeTimestamp(compilation),
            framedGroupings: AssemblySwitch(compilation, "FramedGroupings"), checkCultureInfo: HasCheckedCultureResolver(compilation),
            requireCompleteBinaryInput: AssemblySwitch(compilation, "RequireCompleteBinaryInput"),
            compressedListReader: HasListReader(compilation, "ReadCompressedList", unmanaged: false),
            rawArrayReader: net8 && !unity && HasRawArrayReader(compilation),
            rawListReader: net8 && !unity && HasListReader(compilation, "ReadRawList", unmanaged: true),
            readOnlyReferenceBridgeSymbols: language == 1100 && HasReadOnlyReferenceBridge(compilation)
                ? symbols.OrderBy(symbol => symbol, StringComparer.Ordinal).ToArray() : null,
            sequenceStagingCapacity: HasSequenceStagingCapacity(compilation),
            denseDictionaryView: compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2") is { } dictionary &&
                FormatterConcurrentTraits.HasDictionaryView(compilation, dictionary, "TryGetDenseDictionaryView"));
    }

    /// <summary>Checks both halves of the generated integer writer contract in the runtime reference.</summary>
    /// <param name="compilation">The consumer compilation.</param>
    /// <returns>Whether both the checked window and bounded field writer are available.</returns>
    private static bool HasGeneratedInt32Writer(Compilation compilation)
    {
        var writer = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackJsonWriter");
        return writer != null && writer.GetMembers("TryGetGeneratedInt32Window").OfType<IMethodSymbol>().Any(static method =>
            !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public &&
            method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 2 &&
            method.Parameters[0].RefKind == RefKind.None && method.Parameters[0].Type.SpecialType == SpecialType.System_Int32 &&
            method.Parameters[1].RefKind == RefKind.Out && method.Parameters[1].Type.ToDisplayString() == "System.Span<byte>") &&
            writer.GetMembers("WriteGeneratedInt32").OfType<IMethodSymbol>().Any(static method =>
                method.IsStatic && method.Arity == 0 && method.DeclaredAccessibility == Accessibility.Public &&
                method.ReturnType.SpecialType == SpecialType.System_Int32 && method.Parameters.Length == 3 &&
                method.Parameters.All(static p => p.RefKind == RefKind.None) &&
                method.Parameters[0].Type.ToDisplayString() == "System.Span<byte>" &&
                method.Parameters[1].Type.ToDisplayString() == "System.ReadOnlySpan<byte>" &&
                method.Parameters[2].Type.SpecialType == SpecialType.System_Int32);
    }

    /// <summary>Checks the exact public API used by the generated binary sequence reader.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>Whether Core supports sizing new staging leases.</returns>
    private static bool HasSequenceStagingCapacity(Compilation compilation) =>
        compilation.GetTypeByMetadataName("LuminPack.Utility.LuminBufferWriterPool")?.GetMembers("RentSequenceStaging")
            .OfType<IMethodSymbol>().Any(static method => method.IsStatic && method.DeclaredAccessibility == Accessibility.Public &&
                method.Arity == 0 && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.In &&
                method.Parameters[0].Type.ToDisplayString() == "System.Buffers.ReadOnlySequence<byte>" &&
                !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.ReturnType.ToDisplayString() == "LuminPack.Utility.LuminBufferWriter") == true;

    /// <summary>Checks whether Core can bridge the framework's ref-readonly parameters for older compiler modes.</summary>
    /// <param name="compilation">The compilation binding the framework and Core references.</param>
    /// <returns>Whether the framework requires the bridge and the expected Core methods are available.</returns>
    private static bool HasReadOnlyReferenceBridge(Compilation compilation)
    {
        // The Roslyn 4.3 build reference does not declare RefKind.RefReadOnlyParameter.
        var unsafeType = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.Unsafe");
        if (unsafeType?.GetMembers("AsRef").OfType<IMethodSymbol>().Any(method => method.IsStatic && method.Arity == 1 &&
                method.ReturnsByRef && method.Parameters.Length == 1 && method.Parameters[0].RefKind.ToString() == "RefReadOnlyParameter") != true)
            return false;

        var marshal = compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackMarshal");
        return marshal?.GetMembers("AsRef").OfType<IMethodSymbol>().Any(method =>
                BridgeSignature(method) && method.ReturnsByRef && SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, method.TypeParameters[0])) == true &&
            marshal.GetMembers("GetNullableValueRef").OfType<IMethodSymbol>().Any(method =>
                BridgeSignature(method) && method.ReturnsByRefReadonly && method.TypeParameters[0].HasValueTypeConstraint &&
                method.Parameters[0].Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable &&
                SymbolEqualityComparer.Default.Equals(nullable.TypeArguments[0], method.TypeParameters[0]));

        static bool BridgeSignature(IMethodSymbol method) => method.IsStatic && method.Arity == 1 && method.Parameters.Length == 1 &&
            method.DeclaredAccessibility == Accessibility.Public && method.Parameters[0].RefKind == RefKind.In &&
            SymbolEqualityComparer.Default.Equals(method.ReturnType, method.TypeParameters[0]);
    }

    /// <summary>Checks a by-reference list reader without changing the formatter graph of any element.</summary>
    /// <param name="compilation">The compilation binding the referenced Core.</param>
    /// <param name="name">The requested reader method.</param>
    /// <param name="unmanaged">Whether the method requires unmanaged elements.</param>
    /// <returns>Whether its typed by-reference operation is available.</returns>
    private static bool HasListReader(Compilation compilation, string name, bool unmanaged)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        var list = compilation.GetTypeByMetadataName("System.Collections.Generic.List`1");
        return reader is not null && list is not null && reader.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
            method is { IsStatic: false, Arity: 1, DeclaredAccessibility: Accessibility.Public, ReturnsVoid: true } &&
            method.TypeParameters[0].HasUnmanagedTypeConstraint == unmanaged && method.Parameters.Length == 1 &&
            method.Parameters[0].RefKind == RefKind.Ref &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, list.Construct(method.TypeParameters[0])));
    }

    /// <summary>Checks for the checked native array reader and its optional collection limit.</summary>
    /// <param name="compilation">The compilation binding the referenced Core.</param>
    /// <returns>Whether both the default and bounded array calls can bind.</returns>
    private static bool HasRawArrayReader(Compilation compilation) =>
        compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader")?.GetMembers("ReadRawArray")
            .OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: false, Arity: 1, DeclaredAccessibility: Accessibility.Public, ReturnsVoid: true } &&
                method.TypeParameters[0].HasUnmanagedTypeConstraint && method.Parameters.Length == 2 &&
                method.Parameters[0].RefKind == RefKind.Ref && method.Parameters[0].Type is IArrayTypeSymbol { IsSZArray: true } array &&
                SymbolEqualityComparer.Default.Equals(array.ElementType, method.TypeParameters[0]) &&
                method.Parameters[1] is { RefKind: RefKind.None, Type.SpecialType: SpecialType.System_Int32, IsOptional: true,
                    HasExplicitDefaultValue: true, ExplicitDefaultValue: int.MaxValue }) == true;

    /// <summary>Checks that the selected Core exposes the checked culture resolver.</summary>
    /// <param name="compilation">The compilation binding the referenced Core.</param>
    /// <returns>Whether the generated call can bind to the resolver.</returns>
    private static bool HasCheckedCultureResolver(Compilation compilation) =>
        compilation.GetTypeByMetadataName("LuminPack.Code.LuminPackCultureInfoInput") is { DeclaredAccessibility: Accessibility.Public } input &&
        input.GetMembers("ResolveCulture").OfType<IMethodSymbol>().Any(method => method.IsStatic && method.Arity == 0 &&
            method.DeclaredAccessibility == Accessibility.Public && !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
            method.ReturnType.ToDisplayString() == "System.Globalization.CultureInfo" && method.Parameters.Length == 1 &&
            method.Parameters[0].RefKind == RefKind.None && method.Parameters[0].Type.SpecialType == SpecialType.System_String);

    /// <summary>Finds the most capable checked positional string window available on this reader.</summary>
    /// <param name="compilation">The compilation binding the referenced Core.</param>
    /// <returns>The supported call shape for a writable string field.</returns>
    private static StringWindowSupport StringWindow(Compilation compilation)
    {
        var reader = compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader");
        if (Supports("TryReadShortStringWindow", RefKind.Ref))
            return Supports("TryReadShortStringPair", RefKind.Ref, pair: true)
                ? StringWindowSupport.Pair : StringWindowSupport.Read;
        return Supports("TryReadMatchedStringWindow", RefKind.None) ? StringWindowSupport.Match : StringWindowSupport.None;

        bool Supports(string name, RefKind text, bool pair = false) =>
            reader?.GetMembers(name).OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.Arity == 1 &&
                method.DeclaredAccessibility == Accessibility.Public && !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean &&
                method.TypeParameters[0].HasValueTypeConstraint && !method.TypeParameters[0].HasUnmanagedTypeConstraint &&
                method.TypeParameters[0].ConstraintTypes.Length == 1 &&
                method.TypeParameters[0].ConstraintTypes[0].ToDisplayString() == "LuminPack.Option.ILuminPackOptions" &&
                Parameters(method, text, pair)) == true;

        static bool Parameters(IMethodSymbol method, RefKind text, bool pair)
        {
            var parameters = method.Parameters;
            if (parameters.Length != (pair ? 8 : 4) || parameters[0].RefKind != text ||
                parameters[0].Type.SpecialType != SpecialType.System_String)
                return false;
            if (pair)
            {
                if (parameters[1].RefKind != RefKind.Ref || parameters[1].Type.SpecialType != SpecialType.System_String ||
                    parameters[7].RefKind != RefKind.Out || parameters[7].Type.SpecialType != SpecialType.System_Int32)
                    return false;
            }
            else if (parameters[1].RefKind != RefKind.None || parameters[1].Type.SpecialType != SpecialType.System_Byte)
                return false;
            for (int i = 2; i < (pair ? 7 : 4); i++)
                if (parameters[i].RefKind != RefKind.None || parameters[i].Type.SpecialType != SpecialType.System_Int32)
                    return false;
            return true;
        }
    }

    /// <summary>Checks for the exact binary reference header signature on the referenced Core.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>Whether the checked instance call returning a marker and an id can bind.</returns>
    private static bool HasReferenceHeader(Compilation compilation) =>
        compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader")?.GetMembers("ReadReferenceHeader")
            .OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.Arity == 0 &&
                method.DeclaredAccessibility == Accessibility.Public && !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
                method.ReturnType.SpecialType == SpecialType.System_Byte && method.Parameters.Length == 1 &&
                method.Parameters[0].RefKind == RefKind.Out && method.Parameters[0].Type.SpecialType == SpecialType.System_UInt32) == true;

    /// <summary>Checks whether a binary state can validate a recursive frame directly.</summary>
    /// <param name="compilation">The compilation referencing Core.</param>
    /// <param name="state">The metadata name of the reader or writer.</param>
    /// <returns>Whether the instance call can bind to the public parameterless guard.</returns>
    private static bool HasStackGuard(Compilation compilation, string state) =>
        compilation.GetTypeByMetadataName(state)?.GetMembers("EnsureSufficientStack").OfType<IMethodSymbol>().Any(method =>
            !method.IsStatic && method.ReturnsVoid && method.Arity == 0 && method.Parameters.Length == 0 &&
            method.DeclaredAccessibility == Accessibility.Public) == true;

    /// <summary>Checks the complete shape of the optional binary reader entry.</summary>
    /// <param name="compilation">The compilation binding the referenced Core.</param>
    /// <returns>Whether the generated by-reference call can bind.</returns>
    private static bool HasBinaryStringPairReader(Compilation compilation) =>
        compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackReader")?.GetMembers("ReadStringPair")
            .OfType<IMethodSymbol>().Any(method => !method.IsStatic && method.ReturnsVoid && method.Arity == 1 &&
                method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 2 &&
                method.TypeParameters[0].HasValueTypeConstraint && method.TypeParameters[0].ConstraintTypes.Length == 1 &&
                method.TypeParameters[0].ConstraintTypes[0].ToDisplayString() == "LuminPack.Option.ILuminPackOptions" &&
                method.Parameters.All(parameter => parameter.RefKind == RefKind.Ref &&
                    parameter.Type.SpecialType == SpecialType.System_String)) == true;

    /// <summary>Checks that the compiler feature enables the generated interception namespace.</summary>
    /// <param name="parse">The language version and target symbols for parsing.</param>
    /// <param name="feature">The feature supplied to <c>HasNamespace</c>.</param>
    /// <returns>Whether the input has namespace.</returns>
    private static bool HasNamespace(CSharpParseOptions parse, string feature)
    {
        if (!parse.Features.TryGetValue(feature, out string? namespaces))
            return false;
        const string name = "LuminPack";
        int start = 0;
        while (start < namespaces.Length)
        {
            int end = namespaces.IndexOf(';', start);
            if (end < 0)
                end = namespaces.Length;
            int next = end + 1;
            while (start < end && char.IsWhiteSpace(namespaces[start]))
                start++;
            while (end > start && char.IsWhiteSpace(namespaces[end - 1]))
                end--;
            if (end - start == name.Length && string.CompareOrdinal(namespaces, start, name, 0, name.Length) == 0)
                return true;
            start = next;
        }
        return false;
    }

    /// <summary>Reads whether the referenced runtime declares the formatter interfaces that shared generic formatters call.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>2 when the block interfaces of laid-out elements exist too, 1 when only the instance-member interfaces exist,
    /// otherwise 0, which keeps closed owners.</returns>
    private static int FormatterInterfaces(Compilation compilation)
    {
        if (compilation.GetTypeByMetadataName("LuminPack.Code.ILuminPackWriter`1") is not { } writer)
            return 0;
        foreach (ISymbol member in writer.GetMembers("Write"))
            if (member is IMethodSymbol { IsStatic: false })
                return compilation.GetTypeByMetadataName("LuminPack.Code.ILuminPackBlockWriter`1") is null ? 1 : 2;
        return 0;
    }

    /// <summary>The framework namespaces whose type names generated owners commonly spell.</summary>
    private static readonly string[] FrameworkNamespaces =
    {
        "System", "System.Collections", "System.Collections.Generic", "System.Collections.Concurrent", "System.Collections.Immutable",
        "System.Collections.ObjectModel", "System.Collections.Frozen", "System.Collections.Specialized", "System.Globalization",
        "System.Numerics", "System.Text", "LuminPack",
    };

    /// <summary>Finds the simple type names that the compilation's own declarations share across namespaces or with a common
    /// framework type, so generated names spelled from them would collide without their namespace.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <param name="availableAliases">The fixed helper aliases left available by the consumer.</param>
    /// <returns>The immutable simple-name and qualification facts.</returns>
    private static TypeNameAmbiguities AmbiguousNames(Compilation compilation, out int availableAliases)
    {
        var reserved = new HashSet<string>(StringComparer.Ordinal);
#if !LUMINPACK_ROSLYN_38
        foreach (var tree in compilation.SyntaxTrees)
            foreach (var directive in tree.GetCompilationUnitRoot().Usings)
                if (directive.GlobalKeyword.RawKind != 0 && directive.Alias != null &&
                    PublicationAliases.IsCandidate(directive.Alias.Name.Identifier.ValueText))
                    reserved.Add(directive.Alias.Name.Identifier.ValueText);
#endif
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        HashSet<string>? ambiguous = null;
        Dictionary<string, string>? qualifications = null;
        Dictionary<string, string>? collisions = null;
        var pending = new Stack<INamespaceOrTypeSymbol>();
        INamespaceSymbol?[]? frameworkScopes = null;
        pending.Push(compilation.Assembly.GlobalNamespace);
        while (pending.Count != 0)
        {
            INamespaceOrTypeSymbol container = pending.Pop();
            string? path = null;
            foreach (ISymbol member in container.GetMembers())
            {
                if ((member is INamespaceSymbol or INamedTypeSymbol || container.Name == "LuminPackSerializer") &&
                    PublicationAliases.IsCandidate(member.Name))
                    reserved.Add(member.Name);
                if (member is INamespaceSymbol nested)
                {
                    pending.Push(nested);
                    continue;
                }
                if (member is not INamedTypeSymbol type || type.IsImplicitlyDeclared)
                    continue;
                foreach (var parameter in type.TypeParameters)
                    if (PublicationAliases.IsCandidate(parameter.Name))
                        reserved.Add(parameter.Name);
                pending.Push(type);
                path ??= container.ToDisplayString();
                if (paths.TryGetValue(type.Name, out string? seen))
                {
                    if (!string.Equals(seen, path, StringComparison.Ordinal))
                    {
                        (ambiguous ??= new(StringComparer.Ordinal)).Add(type.Name);
                        ClaimQualification(type.Name, seen);
                        ClaimQualification(type.Name, path);
                    }
                }
                else
                {
                    paths.Add(type.Name, path);
                    string metadataName = type.MetadataName;
                    // Unusual metadata names can require the compiler's full-name parser.
                    var scopes = metadataName.StartsWith(type.Name, StringComparison.Ordinal) &&
                        metadataName.IndexOf('.') < 0 && metadataName.IndexOf('+') < 0 && type.Name.IndexOf('`') < 0
                        ? frameworkScopes ??= FrameworkScopes(compilation) : Array.Empty<INamespaceSymbol?>();
                    for (int index = 0; index < FrameworkNamespaces.Length; index++)
                    {
                        string framework = FrameworkNamespaces[index];
                        if (string.Equals(framework, path, StringComparison.Ordinal))
                            continue;
                        if (scopes.Length != 0 && !HasTypeMember(scopes[index], type.Name, metadataName))
                            continue;
                        if (compilation.GetTypeByMetadataName(framework + "." + metadataName) != null)
                        {
                            (ambiguous ??= new(StringComparer.Ordinal)).Add(type.Name);
                            break;
                        }
                    }
                }
            }
        }
        availableAliases = PublicationLayout.AllAliases;
        for (int index = 0; index < PublicationLayout.AliasCount; index++)
            if (reserved.Contains(PublicationLayout.AliasName(index)))
                availableAliases &= ~(1 << index);
        if (ambiguous == null && reserved.Count == 0)
            return TypeNameAmbiguities.Empty;

        Dictionary<string, string>? replacements = null;
        if (collisions != null)
        {
            var used = new HashSet<string>(qualifications!.Keys, StringComparer.Ordinal);
            replacements = new Dictionary<string, string>(collisions.Count, StringComparer.Ordinal);
            foreach (string identity in collisions.Keys.OrderBy(name => name, StringComparer.Ordinal))
            {
                string stem = collisions[identity] + "_" + JsonNames.ComputeUtf8BytesHash(Encoding.UTF8.GetBytes(identity))
                    .ToString("X16", CultureInfo.InvariantCulture);
                string name = stem;
                for (int suffix = 2; !used.Add(name); suffix++)
                    name = stem + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                replacements.Add(identity, name);
            }
        }
        return new TypeNameAmbiguities(ambiguous, replacements, reserved);

        void ClaimQualification(string name, string container)
        {
            // Open containing types are spelled with their arguments before the nested name.
            if (container.Length == 0 || container.IndexOf('<') >= 0)
                return;
            string path = container.Replace("@", string.Empty);
            string flat = path.Replace(".", string.Empty) + name;
            string identity = path + "." + name;
            qualifications ??= new(StringComparer.Ordinal);
            if (!qualifications.TryGetValue(flat, out string? prior))
                qualifications.Add(flat, identity);
            else if (prior != identity)
            {
                collisions ??= new(StringComparer.Ordinal);
                collisions[prior] = flat;
                collisions[identity] = flat;
            }
        }
    }

    /// <summary>Finds candidate namespaces for negative checks before resolving exact metadata names.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>The merged scopes in search order, or an empty array when the compiler's core library is outside them.</returns>
    private static INamespaceSymbol?[] FrameworkScopes(Compilation compilation)
    {
        INamespaceSymbol global = compilation.GlobalNamespace;
        var core = compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly;
        // The exact lookup also searches an extern-alias-only core library.
        if (core != null && !global.ConstituentNamespaces.Any(scope => SymbolEqualityComparer.Default.Equals(scope.ContainingAssembly, core)))
            return Array.Empty<INamespaceSymbol?>();
        var scopes = new INamespaceSymbol?[FrameworkNamespaces.Length];
        for (int index = 0; index < scopes.Length; index++)
            scopes[index] = FindNamespace(global, FrameworkNamespaces[index]);
        return scopes;
    }

    /// <summary>Walks a namespace path in the current compilation's merged namespace tree.</summary>
    /// <param name="root">The compilation's root namespace.</param>
    /// <param name="path">The dotted namespace path.</param>
    /// <returns>The namespace at that path, or null when the path is absent.</returns>
    private static INamespaceSymbol? FindNamespace(INamespaceSymbol root, string path)
    {
        INamespaceSymbol current = root;
        foreach (string part in path.Split('.'))
        {
            INamespaceSymbol? next = null;
            foreach (ISymbol member in current.GetMembers(part))
                if (member is INamespaceSymbol child)
                {
                    next = child;
                    break;
                }
            if (next == null)
                return null;
            current = next;
        }
        return current;
    }

    /// <summary>Checks both a generic simple name and its literal metadata spelling for possible candidates.</summary>
    /// <param name="scope">The merged namespace, when present.</param>
    /// <param name="name">The name without a generic arity suffix.</param>
    /// <param name="metadataName">The actual metadata name.</param>
    /// <returns>Whether an exact lookup is needed to resolve arity and reference ambiguity.</returns>
    private static bool HasTypeMember(INamespaceSymbol? scope, string name, string metadataName) =>
        scope != null && (!scope.GetTypeMembers(name).IsEmpty ||
            name != metadataName && !scope.GetTypeMembers(metadataName).IsEmpty);
}
