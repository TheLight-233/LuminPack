using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using LuminPack.SourceGenerator.Next.Diagnostics;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Formatters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace LuminPack.SourceGenerator.Next.Analysis;

/// <summary>Models referenced types that the consuming assembly marks with <c>[assembly: LuminPackable(typeof(T))]</c>.</summary>
/// <remarks>This ports the original <c>ReferencedTypeMetadata</c> and the assembly marker roots of <c>CompilationTypeAnalysis</c>.
/// A marked type is packable in the consuming assembly, which generates its operations. Ordinary metadata import omits private
/// fields and automatic-property backing fields of referenced assemblies, so a compilation that declares markers is analyzed through
/// a view importing all metadata. A reference assembly that omits backing storage cannot prove the storage contract and reports
/// LuminPack112.</remarks>
internal static partial class TypeModelFactory
{
    private static readonly ConditionalWeakTable<Compilation, Compilation> CompleteViews = new();
    private static readonly ConditionalWeakTable<Compilation, IReadOnlyList<INamedTypeSymbol>> ExternalMarkers = new();
    private const string ReferenceAssemblyAttribute = "System.Runtime.CompilerServices.ReferenceAssemblyAttribute";

    /// <summary>Checks the reference assembly marker without formatting unrelated attribute names.</summary>
    /// <param name="assembly">The declaring assembly, if known.</param>
    /// <returns>Whether the assembly metadata is marked as a reference image.</returns>
    private static bool IsReferenceAssembly(IAssemblySymbol? assembly)
    {
        if (assembly == null)
            return false;
        foreach (AttributeData attribute in assembly.GetAttributes())
            if (attribute.AttributeClass is { Name: "ReferenceAssemblyAttribute" } marker && marker.ToDisplayString() == ReferenceAssemblyAttribute)
                return true;
        return false;
    }

    /// <summary>Returns the compilation analysis runs on: itself, or its complete-metadata view when it declares external roots.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>The analysis compilation.</returns>
    internal static Compilation Complete(Compilation compilation) => CompleteViews.GetValue(compilation, static item =>
        item.Options.MetadataImportOptions == MetadataImportOptions.All || MarkedTypes(item).Count == 0
            ? item
            : item.WithOptions(item.Options.WithMetadataImportOptions(MetadataImportOptions.All)));

    /// <summary>Finds the same type in another view of the compilation.</summary>
    /// <param name="type">A type of the consuming compilation.</param>
    /// <param name="view">The analysis view.</param>
    /// <returns>The equivalent type, or the original type when it cannot be resolved.</returns>
    /// <typeparam name="T">The value type processed by the operation.</typeparam>
    internal static T InView<T>(T type, Compilation view) where T : class, ITypeSymbol
    {
        if (type is IErrorTypeSymbol || type is ITypeParameterSymbol)
            return type;
        string? id = DocumentationCommentId.CreateReferenceId(type);
        if (id == null)
            return type;
        foreach (ISymbol candidate in DocumentationCommentId.GetSymbolsForReferenceId(id, view))
            if (candidate is T resolved)
                return resolved;
        return type;
    }

    /// <summary>Reads the referenced definitions marked by the assembly, with the declared cases of a marked Union.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>The marked definitions in declaration order.</returns>
    internal static IReadOnlyList<INamedTypeSymbol> MarkedTypes(Compilation compilation) =>
        ExternalMarkers.GetValue(compilation, static item => ReadMarkedTypes(item));

    /// <summary>Recognizes a marked Union whose definition owns generic dispatch.</summary>
    /// <param name="type">The marked type.</param>
    /// <returns>Whether the type declares a Union contract.</returns>
    internal static bool IsUnion(INamedTypeSymbol type) => HasAttribute(type, UnionAttribute);

    /// <summary>Identifies the constructor shared by untargeted options at assembly, type and member scope.</summary>
    /// <param name="attribute">The candidate option.</param>
    /// <returns>Whether the attribute supplies untargeted options.</returns>
    internal static bool IsUntargetedOption(AttributeData attribute) =>
        attribute.AttributeClass?.ToDisplayString() == OptionAttribute && attribute.ConstructorArguments.Length == 0;

    /// <summary>Decodes a referenced type specified by an assembly marker or option.</summary>
    /// <param name="attribute">The bound attribute.</param>
    /// <returns>The exact referenced type or the normalized open generic definition.</returns>
    private static INamedTypeSymbol? AssemblyTarget(AttributeData attribute) =>
        attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Kind == TypedConstantKind.Type &&
        attribute.ConstructorArguments[0].Value is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Interface } type
            ? type.IsUnboundGenericType ? type.OriginalDefinition : type
            : null;

    /// <summary>Finds omitted storage in marked generic constructions reached by a serializer call.</summary>
    /// <param name="type">The closed payload or formatter container.</param>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>The missing storage diagnostics, or an empty array.</returns>
    internal static DiagnosticInfo[] MissingCallStorage(ITypeSymbol type, Compilation compilation)
    {
        IReadOnlyList<INamedTypeSymbol> markers = MarkedTypes(compilation);
        List<DiagnosticInfo>? diagnostics = null;
        Visit(type);
        return diagnostics?.ToArray() ?? Array.Empty<DiagnosticInfo>();

        void Visit(ITypeSymbol item)
        {
            if (item is IArrayTypeSymbol array)
            {
                Visit(array.ElementType);
                return;
            }
            if (item is not INamedTypeSymbol { IsGenericType: true } named)
                return;
            if (!SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, compilation.Assembly))
            {
                bool open = false;
                for (int index = 0; index < markers.Count; index++)
                {
                    INamedTypeSymbol marker = markers[index];
                    if (SymbolEqualityComparer.Default.Equals(marker, named))
                        return;
                    open |= SymbolEqualityComparer.Default.Equals(marker, named.OriginalDefinition);
                }
                if (open)
                {
                    DiagnosticInfo[] missing = MissingStorage(InView(named, Complete(compilation)));
                    if (missing.Length != 0)
                        (diagnostics ??= new List<DiagnosticInfo>()).AddRange(missing);
                    return;
                }
            }
            string definition = named.OriginalDefinition.ContainingNamespace.ToDisplayString() + "." + named.OriginalDefinition.Name;
            if (FormatterDefinitions.HasGeneric(definition) || FormatterRegistry.FindSequence(definition) != null ||
                FormatterRegistry.FindDictionary(Session.FormatterSpelling(named)) != null)
                foreach (ITypeSymbol argument in named.TypeArguments)
                    Visit(argument);
        }
    }

    /// <summary>Reads exact closed markers and the definitions selected by open markers.</summary>
    /// <param name="compilation">The consuming compilation.</param>
    /// <returns>The external marker index in declaration order.</returns>
    private static IReadOnlyList<INamedTypeSymbol> ReadMarkedTypes(Compilation compilation)
    {
        List<INamedTypeSymbol>? types = null;
        HashSet<INamedTypeSymbol>? seen = null;
        foreach (AttributeData attribute in compilation.Assembly.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != PackableAttribute || attribute.ConstructorArguments.Length != 1 ||
                attribute.ConstructorArguments[0].Value is not INamedTypeSymbol type || type.TypeKind == TypeKind.Error ||
                type.ContainingAssembly == null || SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly))
                continue;
            INamedTypeSymbol marker = type.IsUnboundGenericType ? type.OriginalDefinition : type;
            if ((seen ??= new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default)).Add(marker))
                (types ??= new List<INamedTypeSymbol>()).Add(marker);
        }
        if (types == null || seen == null)
            return Array.Empty<INamedTypeSymbol>();
        // An imported Union owns its declared case contracts just as a source-declared root does.
        for (int index = 0; index < types.Count; index++)
            foreach (AttributeData attribute in types[index].GetAttributes())
                if (attribute.AttributeClass?.ToDisplayString() == UnionAttribute && attribute.ConstructorArguments.Length == 2 &&
                    attribute.ConstructorArguments[1].Value is INamedTypeSymbol member && member.TypeKind != TypeKind.Error)
                {
                    INamedTypeSymbol marker = member.IsUnboundGenericType ? member.OriginalDefinition : member;
                    if (seen.Add(marker))
                        types.Add(marker);
                }
        return types;
    }

    /// <summary>Reports referenced storage that cannot be safely reproduced by a generated formatter.</summary>
    /// <param name="type">The marked type in the complete-metadata view.</param>
    /// <returns>The diagnostics for absent automatic storage or an unrepresentable metadata name.</returns>
    internal static DiagnosticInfo[] MissingStorage(INamedTypeSymbol type)
    {
        List<DiagnosticInfo>? diagnostics = null;
        for (INamedTypeSymbol? current = type; current != null && current.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType);
            current = current.BaseType)
        {
            if (current.DeclaringSyntaxReferences.Length != 0)
                continue;
            if (Session.UnnameableStorage(current) is { } unnameable)
                (diagnostics ??= new List<DiagnosticInfo>()).Add(DiagnosticInfo.Capture(DiagnosticDescriptors.UnnameableReferencedStorage.Id,
                    null, new[] { current.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(),
                        Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(unnameable.Name, true) }));
            if (!IsReferenceAssembly(current.ContainingAssembly))
                continue;
            foreach (ISymbol member in current.GetMembers())
            {
                if (member is not IPropertySymbol property || property.IsStatic || property.IsAbstract || property.IsExtern || property.IsIndexer ||
                    current.GetMembers("<" + property.Name + ">k__BackingField").Length != 0)
                    continue;
                if (property.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal) &&
                    !HasAttribute(property, IncludeAttribute) || HasAttribute(property, IgnoreAttribute))
                    continue;
                bool generated = property.GetMethod != null && HasAttribute(property.GetMethod, "System.Runtime.CompilerServices.CompilerGeneratedAttribute") ||
                    property.SetMethod != null && HasAttribute(property.SetMethod, "System.Runtime.CompilerServices.CompilerGeneratedAttribute");
                if (!generated)
                    continue;
                (diagnostics ??= new List<DiagnosticInfo>()).Add(DiagnosticInfo.Capture(DiagnosticDescriptors.IncompleteReferencedPropertyStorage.Id,
                    null, new[] { current.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(), property.Name }));
            }
        }
        return diagnostics?.ToArray() ?? Array.Empty<DiagnosticInfo>();
    }

    private sealed partial class Session
    {
        private HashSet<INamedTypeSymbol>? _marked;
        private Dictionary<INamedTypeSymbol, AttributeData>? _targetedOptions;

        /// <summary>Finds an imported storage slot whose name cannot be written as a C# identifier.</summary>
        /// <param name="type">One level of the storage declaration.</param>
        /// <returns>The first unrepresentable field or automatic property, or null.</returns>
        internal static ISymbol? UnnameableStorage(INamedTypeSymbol type)
        {
            if (type.DeclaringSyntaxReferences.Length != 0)
                return null;
            foreach (ISymbol member in OrderedStorageMembers(type))
                if (!member.IsImplicitlyDeclared && !member.IsStatic &&
                    (member is IFieldSymbol || member is IPropertySymbol property && IsAutoProperty(property)) &&
                    !SyntaxFacts.IsValidIdentifier(member.Name))
                    return member;
            return null;
        }

        /// <summary>Finds an option targeted at one exact reference type or open definition.</summary>
        /// <param name="type">The normalized option target.</param>
        /// <returns>The option explicitly addressed to this symbol.</returns>
        private AttributeData? TargetedOption(INamedTypeSymbol type)
        {
            if (SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, _compilation.Assembly))
                return null;

            Dictionary<INamedTypeSymbol, AttributeData>? options = System.Threading.Volatile.Read(ref _targetedOptions);
            if (options == null)
            {
                options = new Dictionary<INamedTypeSymbol, AttributeData>(SymbolEqualityComparer.Default);
                foreach (AttributeData attribute in _compilation.Assembly.GetAttributes())
                    if (attribute.AttributeClass?.ToDisplayString() == OptionAttribute && AssemblyTarget(attribute) is { } target &&
                        !options.ContainsKey(target))
                        options.Add(target, attribute);
                options = System.Threading.Interlocked.CompareExchange(ref _targetedOptions, options, null) ?? options;
            }

            return options.TryGetValue(type, out AttributeData? option) ? option : null;
        }

        /// <summary>Whether this compilation declares an exact or open option for the type.</summary>
        /// <param name="type">The external type.</param>
        /// <returns>Whether the consuming assembly configures this contract.</returns>
        internal bool HasTargetedOption(INamedTypeSymbol type) =>
            TargetedOption(type) != null || !type.IsDefinition && TargetedOption(type.OriginalDefinition) != null;

        /// <summary>Resolves a single named option, preserving any explicit value declared on the type.</summary>
        /// <param name="type">The target type.</param>
        /// <param name="name">The named option.</param>
        /// <returns>The exact or open assembly option, if declared.</returns>
        private object? TargetedOptionValue(INamedTypeSymbol type, string name)
        {
            if (Find(TargetedOption(type), name) is { } exact)
                return exact;
            return type.IsDefinition ? null : Find(TargetedOption(type.OriginalDefinition), name);

            static object? Find(AttributeData? attribute, string name)
            {
                if (attribute != null)
                    foreach (var argument in attribute.NamedArguments)
                        if (argument.Key == name)
                            return argument.Value.Value;
                return null;
            }
        }

        /// <summary>Resolves the type's generation mode over any consuming assembly option for it.</summary>
        /// <param name="type">The payload type.</param>
        /// <returns>The effective mode.</returns>
        internal PayloadGeneration SelectedGeneration(INamedTypeSymbol type) => GenerationMode(type,
            TargetedOptionValue(type, "GeneratorType") is byte value && IsCurrentGenerationMode(value)
                ? (PayloadGeneration)value : PayloadGeneration.Default);

        /// <summary>Resolves a declaration switch over any consuming assembly option for the type.</summary>
        /// <param name="type">The payload type.</param>
        /// <param name="name">The switch name.</param>
        /// <param name="fallback">The default when neither scope sets the switch.</param>
        /// <returns>The effective switch value.</returns>
        private bool TypeSwitch(INamedTypeSymbol type, string name, bool fallback = false) =>
            OptionSwitch(type, name, TargetedOptionValue(type, name) as bool? ?? fallback);

        /// <summary>Checks for reference framing in the selected consuming-assembly contract.</summary>
        /// <param name="type">The payload type.</param>
        /// <returns>Whether the selected record carries reference identities.</returns>
        private bool TracksTypeReferences(INamedTypeSymbol type) => type is { TypeKind: TypeKind.Class, IsAbstract: false } &&
            (TypeSwitch(type, "TrackReferences") || SelectedGeneration(type) == PayloadGeneration.LegacyTrackedVersion);

        /// <summary>Requires the generated dispatch of an imported Union root: the public compiled binary and JSON slots its own
        /// assembly declares. The defining assembly retains ownership of the virtual and generic case slots.</summary>
        /// <param name="root">The imported Union root.</param>
        /// <param name="suffix">The root's slot suffix.</param>
        /// <param name="issues">Receives the reason the root cannot be read here.</param>
        private void ReferencedDispatch(INamedTypeSymbol root, string suffix, List<string> issues)
        {
            foreach (string slot in new[] { "Write_" + suffix + "_Compiled", "WriteJson_" + suffix + "_Compiled" })
                if (!root.GetMembers(slot).OfType<IMethodSymbol>().Any(method => method.IsStatic && method.Arity == 1 &&
                        method.Parameters.Length == 2 && _compilation.IsSymbolAccessibleWithin(method, _compilation.Assembly)))
                {
                    issues.Add("the imported Union root '" + root.ToDisplayString() + "' does not expose its generated dispatch '" + slot + "'");
                    return;
                }
        }

        /// <summary>Whether this compilation generates the type's operations: it declares the type or marks it as an external root.</summary>
        /// <param name="type">A type of this session's compilation.</param>
        /// <returns>Whether the type's operations are generated here.</returns>
        internal bool Owned(INamedTypeSymbol type) =>
            SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, _compilation.Assembly) || Marked(type);

        /// <summary>Whether the consuming assembly marks a referenced type as packable.</summary>
        /// <param name="type">A type of this session's compilation.</param>
        /// <returns>Whether its definition is an external root.</returns>
        internal bool Marked(INamedTypeSymbol type) =>
            ExplicitMarker(type) || !type.IsDefinition && ExplicitMarker(type.OriginalDefinition);

        /// <summary>Whether the marker index contains this exact type symbol.</summary>
        /// <param name="type">A type of this session's compilation.</param>
        /// <returns>Whether publication can start from this marker directly.</returns>
        private bool ExplicitMarker(INamedTypeSymbol type)
        {
            HashSet<INamedTypeSymbol>? marked = System.Threading.Volatile.Read(ref _marked);
            if (marked == null)
            {
                marked = new HashSet<INamedTypeSymbol>(MarkedTypes(_compilation), SymbolEqualityComparer.Default);
                marked = System.Threading.Interlocked.CompareExchange(ref _marked, marked, null) ?? marked;
            }
            return marked.Contains(type);
        }
    }
}
