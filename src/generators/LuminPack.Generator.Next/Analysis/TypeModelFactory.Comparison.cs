using System.Collections.Generic;
using System.Linq;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Pipeline;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;
using LuminPack.SourceGenerator.Next.Rendering.Formatters;
using Microsoft.CodeAnalysis;

namespace LuminPack.SourceGenerator.Next.Analysis;

internal static partial class TypeModelFactory
{
    /// <summary>Captures only the binary layout required by a closed comparison call.</summary>
    /// <param name="type">The complete serialized type.</param>
    /// <param name="compilation">The consumer compilation.</param>
    /// <param name="location">The compiler or IL interception attribute, if available.</param>
    /// <returns>The comparison contract, or null for an unproven representation.</returns>
    internal static BinaryComparison? Comparison(ITypeSymbol type, Compilation compilation, string location)
    {
        Compilation view = Complete(compilation);
        if (!ReferenceEquals(view, compilation))
            type = InView(type, view);
        Session session = Sessions.GetValue(view, static item => new Session(item, GeneratorOptionsFactory.From(item)));
        using var names = ReadableTypeName.Use(session.Options.AmbiguousNames);
        return session.Comparison(type, location);
    }

    private sealed partial class Session
    {
        private Dictionary<ITypeSymbol, BinaryComparison?>? _comparisons;

        /// <summary>Shares a closed storage description across all calls in this compilation.</summary>
        /// <param name="type">The complete record type.</param>
        /// <param name="location">The current static binding attribute.</param>
        /// <returns>The shared facts with the current location, or null for unsupported storage.</returns>
        internal BinaryComparison? Comparison(ITypeSymbol type, string location)
        {
            lock (_gate)
            {
                if (_comparisons != null && _comparisons.TryGetValue(type, out var cached))
                    return cached == null ? null : new BinaryComparison(cached.Payload, cached.Collection, cached.Storage, cached.Layout, location);
            }
            BinaryComparison? result = ClassifyComparison(type, location);
            lock (_gate)
                (_comparisons ??= new Dictionary<ITypeSymbol, BinaryComparison?>(SymbolEqualityComparer.Default))[type] = result;
            return result;
        }

        /// <summary>Follows the formatter's standalone or contiguous representation without requesting a reader or writer.</summary>
        /// <param name="type">The closed record type.</param>
        /// <param name="location">The static binding attribute.</param>
        /// <returns>The complete field layout, or null if comparing it could miss data.</returns>
        private BinaryComparison? ClassifyComparison(ITypeSymbol type, string location)
        {
            ITypeSymbol element = type switch
            {
                IArrayTypeSymbol { IsSZArray: true } array => array.ElementType,
                INamedTypeSymbol { Arity: 1 } list when IsFrameworkCollection(list, "System.Collections.Generic.List`1") => list.TypeArguments[0],
                _ => type
            };
            bool collection = !ReferenceEquals(element, type);
            if (element is not INamedTypeSymbol named || !named.IsUnmanagedType && !IsNullableValueType(named) ||
                FormatterCore(named, 0, new Path()) is not { } formatter ||
                formatter.Payload is UnionModel or StructModel { Storage: StructStorage.ManagedRecord } ||
                ContainsNonRawContract(named, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default)))
                return null;

            ComparisonStorage storage;
            FormatterStorageModel layout;
            if (collection && formatter.NullableStorage is { } nullable)
            {
                layout = nullable;
                storage = formatter.NullableEncoding == 1 ? ComparisonStorage.Tagged : ComparisonStorage.Native;
            }
            else if (formatter.Layout is { } portable && (collection || formatter.Definition == GenericIdentity.ValueTuple ||
                formatter.Payload is StructModel { Storage: StructStorage.PortableUnmanaged }))
            {
                layout = portable;
                storage = collection && portable.Tagged ? ComparisonStorage.Tagged : ComparisonStorage.Packed;
            }
            else
            {
                if (!(collection ? formatter.RawCollection : formatter.Raw && formatter.RawStorage) ||
                    AnalyzePortable(named, strict: true) is not { } plan || HasVolatile(plan) || !CanDescribe(plan))
                    return null;
                layout = NormalizeStorage(plan);
                storage = layout.Aggregate ? ComparisonStorage.Native : ComparisonStorage.Packed;
            }
            if (layout.Tagged && (AnalyzePortable(layout.NullablePayload == null ? named : named.TypeArguments[0], strict: true)
                is not { } payload || !CanDescribe(payload)))
                return null;
            return HasComparisonHelper(storage) ? new BinaryComparison(FormatterSpelling(type), collection, storage, layout, location) : null;
        }

        /// <summary>Requires accessible mirror types and complete field metadata, including private storage.</summary>
        /// <param name="plan">The recursive field description.</param>
        /// <returns>Whether the generated caller can declare the complete mirror.</returns>
        private bool CanDescribe(PortablePlan plan)
        {
            if (!_compilation.IsSymbolAccessibleWithin(plan.Type, _compilation.Assembly))
                return false;
            if (plan.Children == null)
                return true;
            if (_compilation.Options.MetadataImportOptions != MetadataImportOptions.All &&
                plan.Type is INamedTypeSymbol named && !SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, _compilation.Assembly) &&
                !IsValueTuple(named) && !IsKeyValuePair(named) && !IsNullableValueType(named))
                return false;
            return plan.Children.All(CanDescribe);
        }

        /// <summary>Checks the selected Core entry against the actual referenced asset.</summary>
        /// <param name="storage">The binary representation to compare.</param>
        /// <returns>Whether the entry has the required signature and layout constraint.</returns>
        private bool HasComparisonHelper(ComparisonStorage storage)
        {
            if (_compilation.GetTypeByMetadataName("LuminPack.Utility.LuminBinaryComparison") is not
                { IsStatic: true, DeclaredAccessibility: Accessibility.Public } helper)
                return false;
            var span = _compilation.GetTypeByMetadataName("System.ReadOnlySpan`1")?.Construct(_compilation.GetSpecialType(SpecialType.System_Byte));
            var layout = _compilation.GetTypeByMetadataName(storage == ComparisonStorage.Tagged
                ? "LuminPack.Utility.ILuminStorageLayout" : "LuminPack.Utility.ILuminPortableLayout");
            int arity = storage == ComparisonStorage.Packed ? 0 : storage == ComparisonStorage.Native ? 2 : 1;
            int count = storage == ComparisonStorage.Packed ? 4 : storage == ComparisonStorage.Native ? 3 : 2;
            return helper.GetMembers(storage.ToString()).OfType<IMethodSymbol>().Any(method =>
                method is { IsStatic: true, DeclaredAccessibility: Accessibility.Public, ReturnsByRef: false, ReturnsByRefReadonly: false } &&
                method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Arity == arity &&
                method.Parameters.Length == count && method.Parameters.All(parameter => parameter.RefKind == RefKind.None) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, span) &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[1].Type, span) &&
                (count != 4 || method.Parameters[2].Type.SpecialType == SpecialType.System_Int32) &&
                (count == 2 || method.Parameters[count - 1].Type.SpecialType == SpecialType.System_Boolean) &&
                (arity != 2 || method.TypeParameters[0] is { HasReferenceTypeConstraint: false, HasValueTypeConstraint: false,
                    HasConstructorConstraint: false, ConstraintTypes.Length: 0 }) &&
                (arity == 0 || method.TypeParameters[arity - 1] is { HasValueTypeConstraint: true, HasUnmanagedTypeConstraint: false,
                    ConstraintTypes.Length: 1 } parameter && SymbolEqualityComparer.Default.Equals(parameter.ConstraintTypes[0], layout)));
        }
    }
}
