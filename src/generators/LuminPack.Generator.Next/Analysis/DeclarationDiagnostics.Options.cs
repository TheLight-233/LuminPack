using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LuminPack.SourceGenerator.Next.Diagnostics;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Formatters;
using Microsoft.CodeAnalysis;

namespace LuminPack.SourceGenerator.Next.Analysis;

internal static partial class TypeModelFactory
{
    /// <summary>Reports a recursive Packed layout that cannot be generated for a closed serializer call.</summary>
    /// <param name="type">The closed call payload.</param>
    /// <param name="compilation">The compilation supplying the payload symbols.</param>
    /// <param name="options">The normalized generator options.</param>
    /// <returns>An unsupported-storage diagnostic, if required.</returns>
    internal static DiagnosticInfo? UnsupportedPackedCallStorage(ITypeSymbol type, Compilation compilation, GeneratorOptions options)
    {
        Session session = Sessions.GetValue(compilation, item => new Session(item, options));
        INamedTypeSymbol? unsupported = session.UnsupportedPackedStorage(type);
        if (unsupported == null || SymbolEqualityComparer.Default.Equals(type, unsupported) && IsPackable(unsupported) &&
            !unsupported.IsGenericType && unsupported.DeclaringSyntaxReferences.Length != 0)
            return null;
        return DiagnosticInfo.Capture(DiagnosticDescriptors.UnsupportedPortableStorage.Id,
            unsupported.Locations.FirstOrDefault(location => location.IsInSource), [unsupported.ToDisplayString()]);
    }

    private sealed partial class Session
    {
        private DiagnosticInfo[]? _assemblyDiagnostics;

        /// <summary>Validates assembly declarations once and shares the completed diagnostic snapshot.</summary>
        /// <returns>The captured assembly diagnostics.</returns>
        internal DiagnosticInfo[] DiagnoseAssembly()
        {
            lock (_gate)
            {
                if (_assemblyDiagnostics != null)
                    return _assemblyDiagnostics;
                var diagnostics = new DeclarationDiagnosticBag();
                ValidatePackableMarkers(_compilation.Assembly, ref diagnostics);
                ValidateAssemblyOptions(ref diagnostics);
                _assemblyDiagnostics = diagnostics.ToArray();
                return _assemblyDiagnostics;
            }
        }

        /// <summary>Checks each assembly option against its declared target and matching external marker.</summary>
        /// <param name="diagnostics">Receives errors at the affected assembly option.</param>
        private void ValidateAssemblyOptions(ref DeclarationDiagnosticBag diagnostics)
        {
            var assembly = _compilation.Assembly;
            var markers = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            var targeted = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            foreach (AttributeData attribute in assembly.GetAttributes())
                if (attribute.AttributeClass?.ToDisplayString() == PackableAttribute && AssemblyTarget(attribute) is { } marker)
                    markers.Add(marker);

            bool untargeted = false;
            foreach (AttributeData attribute in assembly.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() != OptionAttribute || attribute.AttributeConstructor == null)
                    continue;

                if (IsUntargetedOption(attribute))
                {
                    if (untargeted)
                        ReportTargetError(attribute, "Apply the default assembly LuminPackOption only once.", ref diagnostics);
                    untargeted = true;
                    ValidateCompiledOption(attribute, assembly, ref diagnostics);
                    continue;
                }

                if (AssemblyTarget(attribute) is not { } target || SymbolEqualityComparer.Default.Equals(target.ContainingAssembly, assembly))
                {
                    ReportTargetError(attribute, "Use [assembly: LuminPackOption(typeof(T))] to configure a class, struct or interface from a referenced assembly.", ref diagnostics);
                    continue;
                }

                if (!targeted.Add(target))
                {
                    ReportTargetError(attribute, $"Apply the assembly LuminPackOption for '{target.ToDisplayString()}' only once.", ref diagnostics);
                    continue;
                }

                if (!markers.Contains(target) && (target.IsDefinition || !markers.Contains(target.OriginalDefinition)))
                {
                    ReportTargetError(attribute, $"Add a matching assembly LuminPackable marker for '{target.ToDisplayString()}'.", ref diagnostics);
                    continue;
                }

                ValidateCompiledOption(attribute, target, ref diagnostics, assemblyMarker: true);
                if (SelectedGeneration(target) == PayloadGeneration.Custom)
                    ValidateCustom(target, ref diagnostics);
                else if (SelectedGeneration(target) == PayloadGeneration.Protobuf)
                    ProtobufSchema(target, Levels(target).SelectMany(OrderedStorageMembers).Where(m => TryStorage(m, out _)), ref diagnostics, out _);
                else
                    ValidatePortableStorage(target, ref diagnostics, attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
            }
        }

        /// <summary>Reports an assembly option whose target cannot supply a contract.</summary>
        /// <param name="attribute">The invalid option.</param>
        /// <param name="message">The reason the target is invalid.</param>
        /// <param name="diagnostics">The assembly diagnostic bag.</param>
        private static void ReportTargetError(AttributeData attribute, string message, ref DeclarationDiagnosticBag diagnostics) =>
            diagnostics.Add(DiagnosticInfo.Capture(DiagnosticDescriptors.InvalidOptionTarget.Id,
                attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(), new[] { message }));

        /// <summary>Checks that type declarations and external assembly markers use their respective constructors.</summary>
        /// <param name="symbol">The marked type or consuming assembly declaration.</param>
        /// <param name="diagnostics">Receives marker errors at their source attributes.</param>
        private static void ValidatePackableMarkers(ISymbol symbol, ref DeclarationDiagnosticBag diagnostics)
        {
            bool seen = false;
            foreach (AttributeData attribute in symbol.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() != PackableAttribute || attribute.AttributeConstructor == null)
                    continue;
                var arguments = attribute.ConstructorArguments;
                string? error = null;
                if (symbol is IAssemblySymbol assembly)
                {
                    if (arguments.Length != 1 || arguments[0].Kind != TypedConstantKind.Type ||
                        arguments[0].Value is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Interface } target ||
                        SymbolEqualityComparer.Default.Equals(target.ContainingAssembly, assembly))
                        error = "Use [assembly: LuminPackable(typeof(T))] to mark a class, struct or interface from a referenced assembly.";
                    else if (HasUnresolvedImportedMarker(target))
                        error = $"The imported type '{target.ToDisplayString()}' uses a LuminPackable constructor unavailable in this runtime. Recompile its declaring assembly with the current LuminPack attributes.";
                }
                else if (arguments.Length != 0 && (arguments.Length != 1 || arguments[0].Kind != TypedConstantKind.Enum))
                {
                    error = "Use [LuminPackable] on a type declaration. The typeof argument is reserved for assembly markers.";
                }
                else if (seen)
                {
                    error = "Apply [LuminPackable] once per type declaration, including partial declarations.";
                }
                if (error != null)
                    diagnostics.Add(DiagnosticInfo.Capture(DiagnosticDescriptors.InvalidPackableMarker.Id,
                        attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(), new[] { error }));
                seen = true;
            }
        }

        /// <summary>Validates constants before any generated upper bound can rely on their encoding widths.</summary>
        /// <param name="symbol">An assembly, type, field or property declaration.</param>
        /// <param name="diagnostics">Receives errors at the original attribute syntax.</param>
        private void ValidateCompiledOptions(ISymbol symbol, ref DeclarationDiagnosticBag diagnostics)
        {
            foreach (var attribute in symbol.GetAttributes())
                if (IsUntargetedOption(attribute))
                    ValidateCompiledOption(attribute, symbol, ref diagnostics);
        }

        /// <summary>Validates option values against the effective declaration receiving them.</summary>
        /// <param name="attribute">The declared option.</param>
        /// <param name="symbol">The assembly, type or member that receives the option.</param>
        /// <param name="diagnostics">Receives errors at the option syntax.</param>
        /// <param name="assemblyMarker">Whether the target is marked by the consuming assembly.</param>
        private void ValidateCompiledOption(AttributeData attribute, ISymbol symbol, ref DeclarationDiagnosticBag diagnostics,
            bool assemblyMarker = false)
        {
            foreach (var argument in attribute.NamedArguments)
            {
                string? error = null;
                if (argument.Key is "StringEncoding" or "StringRecording")
                {
                    int value = Convert.ToInt32(argument.Value.Value, CultureInfo.InvariantCulture);
                    if (value < 0 || value > (argument.Key == "StringRecording" ? 2 : 1))
                        error = "the value must be one of the declared encoding or recording enum members.";
                }
                if (argument.Key == "StandardFormat")
                {
                    string? value = argument.Value.Value as string;
                    if (value == null || value.Length == 0 || value.Length > 3 || value[0] > 127 || value.Length > 1 &&
                        (!byte.TryParse(value.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out byte precision) || precision > 99))
                        error = "use one ASCII format symbol followed by an optional precision from 0 through 99.";
                }
                if (argument.Key == "StructLayout" && Convert.ToInt32(argument.Value.Value, CultureInfo.InvariantCulture) is < 0 or > 2)
                    error = "the value must be a declared LuminPackStructLayout member.";
                if (argument.Key == "StructLayout" && symbol is not (IAssemblySymbol or INamedTypeSymbol { TypeKind: TypeKind.Struct }))
                    error = "StructLayout applies only to assembly and struct declarations.";
                if (argument.Key is "FramedGroupings" or "RequireCompleteBinaryInput" && symbol is not IAssemblySymbol)
                    error = argument.Key + " applies only to assembly declarations.";
                if (argument.Key == "IncludeCollectionBase" && (symbol is not INamedTypeSymbol declaration || !CanIncludeCollectionBase(declaration)))
                    error = "IncludeCollectionBase applies to a concrete LuminPackable class in Default mode with a closed List<T> base and no reference tracking.";
                if (argument.Key is "WideTag" or "SingleImplementation" && symbol is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Interface })
                    error = "Union contract switches apply only to class and interface declarations.";
                if (argument.Key == "ReuseRectangularArraySlots" && symbol is not INamedTypeSymbol { TypeKind: TypeKind.Class })
                    error = "ReuseRectangularArraySlots applies only to the element class declaration.";
                bool inputLimit = argument.Key is "MaxInputBytes" or "MaxDecompressedBytes" or "MaxAllocationBytes" or
                    "MaxCollectionLength" or "MaxStringLength" or "MaxObjectCount" or "MaxReadWork" or "MaxDepth";
                if (inputLimit && Convert.ToInt64(argument.Value.Value, CultureInfo.InvariantCulture) < 0)
                    error = "input resource limits must be nonnegative.";
                if (argument.Key == "MaxDepth" && Convert.ToInt64(argument.Value.Value, CultureInfo.InvariantCulture) < 1)
                    error = "external-input nesting depth must be at least one.";
                if ((inputLimit || argument.Key == "UntrustedData") && symbol is not (IAssemblySymbol or INamedTypeSymbol))
                    error = "input policy applies to assembly and type declarations; nested values share their root budget.";
                if ((assemblyMarker || symbol is IAssemblySymbol) && argument.Key == "GeneratorType")
                    error = GenerationOptionError(symbol, argument.Value, assemblyMarker);
                if ((assemblyMarker || symbol is IAssemblySymbol) && argument.Key == "TrackReferences" &&
                    symbol is not INamedTypeSymbol { TypeKind: TypeKind.Class })
                    error = "TrackReferences applies only to class declarations.";
                if (argument.Key == "IncludeDerivedTypes" && (assemblyMarker || symbol is IAssemblySymbol))
                    error = "IncludeDerivedTypes applies only to LuminPackable class declarations.";
                if (error != null)
                    diagnostics.Add(DiagnosticInfo.Capture(DiagnosticDescriptors.InvalidCompiledOption.Id,
                        attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? symbol.Locations.FirstOrDefault(), new[] { argument.Key, error }));
            }
        }


        /// <summary>Checks a complete-record maximum before using it in generated capacity reservations.</summary>
        /// <param name="type">The payload declaration.</param>
        /// <returns>Whether the declaration supplies a positive Int32 byte bound.</returns>
        private static bool ValidBound(INamedTypeSymbol type)
        {
            foreach (AttributeData attribute in type.GetAttributes())
                if (attribute.AttributeClass?.ToDisplayString() == BoundedAttribute)
                    return attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Value is int value && value > 0;
            return true;
        }

        /// <summary>Checks packed storage before an unsupported field can fall back to raw bytes.</summary>
        /// <param name="type">The payload declaration.</param>
        /// <param name="diagnostics">Receives unsupported portable storage.</param>
        /// <param name="location">The explicit option location for an imported declaration.</param>
        private void ValidatePortableStorage(INamedTypeSymbol type, ref DeclarationDiagnosticBag diagnostics, Location? location = null)
        {
            bool packed = type.TypeKind == TypeKind.Struct && (type.IsUnmanagedType || DeclaredStructLayout(type) == 1) &&
                LayoutStrategy(type) == 1;
            if (packed && (SelectedGeneration(type) != PayloadGeneration.Default || !SupportedPortableStorage(type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default))))
                diagnostics.Add(DiagnosticInfo.Capture(DiagnosticDescriptors.UnsupportedPortableStorage.Id,
                    location ?? type.Locations.FirstOrDefault(item => item.IsInSource), new[] { type.ToDisplayString() }));
        }

        /// <summary>Finds unsupported Packed payloads among closed array and framework formatter arguments.</summary>
        /// <param name="type">The payload or formatter container.</param>
        /// <returns>The first unsupported aggregate, or null when the contract can be emitted.</returns>
        internal INamedTypeSymbol? UnsupportedPackedStorage(ITypeSymbol type)
        {
            if (type is IArrayTypeSymbol array)
                return UnsupportedPackedStorage(array.ElementType);
            if (type is not INamedTypeSymbol named)
                return null;
            if (IsUnsupportedPackedStorage(named))
                return named;
            if (named.IsUnmanagedType || !named.IsGenericType ||
                !(SequenceKind(named) != null || DictionaryKind(named) != null || GenericIdentity.Of(FormatterSpelling(named)) != null))
                return null;
            foreach (ITypeSymbol argument in named.TypeArguments)
                if (UnsupportedPackedStorage(argument) is { } unsupported)
                    return unsupported;
            return null;
        }

        /// <summary>Validates generic portable storage without constructing closed native layout permutations.</summary>
        /// <param name="type">The field storage type.</param>
        /// <param name="visited">Storage nodes already checked in this declaration.</param>
        /// <returns>Whether every storage node has the legacy portable representation.</returns>
        private bool SupportedPortableStorage(ITypeSymbol type, HashSet<ITypeSymbol> visited)
        {
            if (!visited.Add(type) || PortableScalarSize(type) != 0 || Builtin(type) == FormatterStorageModel.Timestamp ||
                type is INamedTypeSymbol leaf && Opaque(leaf) != null)
                return true;
            if (type is ITypeParameterSymbol parameter)
                return parameter.HasUnmanagedTypeConstraint;
            if (type is not INamedTypeSymbol { IsUnmanagedType: true, TypeKind: TypeKind.Struct } named ||
                named.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr || IsRuntimeSizedVector(named) ||
                SelectedGeneration(named) == PayloadGeneration.Custom || HasAttribute(named, "System.Runtime.CompilerServices.InlineArrayAttribute"))
                return false;
            PortablePlanField[]? fields = PlanFields(named, strict: true);
            return fields != null && fields.All(field => SupportedPortableStorage(field.Type, visited));
        }
    }
}
