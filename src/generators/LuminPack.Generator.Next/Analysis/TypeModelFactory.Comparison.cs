using System;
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
        private Dictionary<(TypeModel Model, StringProfile Profile, int Depth), ComparisonShape?>? _comparisonMembers;

        /// <summary>Shares a closed storage description across all calls in this compilation.</summary>
        /// <param name="type">The complete record type.</param>
        /// <param name="location">The current static binding attribute.</param>
        /// <returns>The shared facts with the current location, or null for unsupported storage.</returns>
        internal BinaryComparison? Comparison(ITypeSymbol type, string location)
        {
            lock (_gate)
            {
                if (_comparisons != null && _comparisons.TryGetValue(type, out var cached))
                    return cached == null ? null : new BinaryComparison(cached.Payload, cached.Shape, location);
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
            var shape = CompareValue(type, _assemblyPolicy.Strings, 0, false);
            if (shape == null)
                return null;
            var block = shape.DirectBlock;
            if (block != null ? !HasComparisonHelper(block.Storage) :
                _compilation.GetTypeByMetadataName("LuminPack.Utility.LuminBinaryComparison+Cursor") is not
                    { IsRefLikeType: true, DeclaredAccessibility: Accessibility.Public })
                return null;
            return new BinaryComparison(FormatterSpelling(type), shape, location);
        }

        /// <summary>Follows standalone, contiguous and element-wise formatters without retaining their executable owners.</summary>
        /// <param name="type">The declared type of the next value.</param>
        /// <param name="strings">The inherited string profile.</param>
        /// <param name="depth">Current nesting in the bounded analysis.</param>
        /// <param name="block">Whether the container uses contiguous storage when available.</param>
        /// <param name="slot">Whether the element uses collection-slot nullable storage.</param>
        /// <returns>A closed comparison tree, or null if any part of the wire shape is unknown.</returns>
        private ComparisonShape? CompareValue(ITypeSymbol type, StringProfile strings, int depth, bool block, bool slot = false)
        {
            if (depth > MaxDepth)
                return null;
            if (type.SpecialType == SpecialType.System_String)
                return new ComparisonShape(ComparisonStorage.Text, strings: strings);
            if (type is IArrayTypeSymbol array)
                return array.IsSZArray || array.Rank > 1 ? Sequence(array.ElementType, array.Rank) : null;
            if (type is not INamedTypeSymbol named || SelectedGeneration(named) is PayloadGeneration.Custom or PayloadGeneration.LegacyManual ||
                FormatterCore(type, 0, new Path()) is not { } formatter || formatter.Payload is UnionModel)
                return null;

            if ((block || slot && formatter.NativeNullableElement) && formatter.NullableStorage is { } nullable)
                return Layout(nullable, formatter.NullableEncoding == 1 ? ComparisonStorage.Tagged : ComparisonStorage.Native);
            if (formatter.Layout is { } portable && (block || formatter.Definition == GenericIdentity.ValueTuple ||
                formatter.Payload is StructModel { Storage: StructStorage.PortableUnmanaged }))
                return Layout(portable, block && portable.Tagged ? ComparisonStorage.Tagged : ComparisonStorage.Packed);
            if (block ? formatter.RawCollection : formatter.Raw && formatter.RawStorage)
            {
                if (!named.IsUnmanagedType || ContainsNonRawContract(named, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default)) ||
                    AnalyzePortable(named, strict: true) is not { } plan || HasVolatile(plan) || !CanDescribe(plan))
                    return null;
                var layout = NormalizeStorage(plan);
                return new ComparisonShape(layout.Aggregate ? ComparisonStorage.Native : ComparisonStorage.Packed, layout);
            }

            if (formatter.Payload is RecordModel { Versioned: false, Recursive: false, Rejection: null, SequenceBase: null,
                    CollectionBase: null, Policy.TrackReferences: false } or
                StructModel { Versioned: false, Storage: StructStorage.ManagedRecord, Rejection: null, Policy.TrackReferences: false })
            {
                if (depth == 0 && formatter.Payload.Policy.Declared)
                    strings = formatter.Payload.Policy.Strings;
                var key = (formatter.Payload, strings, depth);
                lock (_gate)
                    if (_comparisonMembers != null && _comparisonMembers.TryGetValue(key, out var cached))
                        return cached;
                var record = CompareMembers(named, formatter.Payload, strings, depth);
                lock (_gate)
                    (_comparisonMembers ??= new())[key] = record;
                return record;
            }
            if (named.Arity == 0 || !SymbolEqualityComparer.Default.Equals(named.OriginalDefinition,
                    _compilation.GetTypeByMetadataName(formatter.Definition + "`" + named.Arity)) ||
                SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, _compilation.Assembly))
                return null;

            var args = named.TypeArguments;
            switch (formatter.Definition)
            {
                case "System.Collections.Generic.List":
                case "System.Collections.Immutable.ImmutableArray":
                case GenericIdentity.Memory:
                case GenericIdentity.ReadOnlyMemory:
                case GenericIdentity.ArraySegment:
                    return Sequence(args[0], 1);
                case GenericIdentity.ReadOnlySequence:
                case "System.Collections.Generic.Stack":
                case "System.Collections.Generic.HashSet":
                case "System.Collections.Generic.LinkedList":
                    // Element loops use standalone representations for portable elements, without a block tag.
                    return Sequence(args[0], 1, elementWise: true);
                case "System.Collections.Generic.Queue":
                    return Sequence(args[0], 1, elementWise: true, queue: true);
                case "System.Collections.Generic.Dictionary":
                    return Group(ComparisonStorage.Sequence, 1, entries: true);
                case GenericIdentity.Nullable:
                case GenericIdentity.Lazy:
                    return Group(ComparisonStorage.Record, 0);
                case GenericIdentity.Tuple:
                    return Group(ComparisonStorage.Record, args.Length);
                case GenericIdentity.KeyValuePair:
                case GenericIdentity.ValueTuple:
                    return Group(ComparisonStorage.Compound, 0);
                default:
                    return null;
            }

            ComparisonShape? Sequence(ITypeSymbol element, int rank, bool elementWise = false, bool queue = false)
            {
                bool contiguous = !elementWise || FormatterCore(element, 0, new Path()) is { RawCollection: true, Layout: null };
                var child = CompareValue(element, strings, depth + 1, contiguous, elementWise);
                return child == null ? null : new ComparisonShape(queue ? ComparisonStorage.Queue : ComparisonStorage.Sequence,
                    header: rank, children: new[] { child });
            }

            ComparisonShape? Group(ComparisonStorage storage, int header, bool entries = false)
            {
                var children = new ComparisonShape[args.Length];
                for (int i = 0; i < children.Length; i++)
                {
                    if (CompareValue(args[i], strings, depth + 1, false, entries) is not { } child)
                        return null;
                    children[i] = child;
                }
                return new ComparisonShape(storage, header: header, children: children);
            }

            ComparisonShape? Layout(FormatterStorageModel layout, ComparisonStorage storage)
            {
                if (layout.Tagged && (AnalyzePortable(layout.NullablePayload == null ? named : named.TypeArguments[0], strict: true)
                    is not { } payload || !CanDescribe(payload)))
                    return null;
                return new ComparisonShape(storage, layout);
            }
        }

        /// <summary>Pairs the writer's ordered positional members with their storage declarations.</summary>
        /// <param name="type">The closed declaration.</param>
        /// <param name="model">The actual binary member order and policies.</param>
        /// <param name="strings">Inherited string framing.</param>
        /// <param name="depth">Current comparison depth.</param>
        /// <returns>The record with its exact header and field shapes, or null for an unsupported member.</returns>
        private ComparisonShape? CompareMembers(INamedTypeSymbol type, TypeModel model, StringProfile strings, int depth)
        {
            if (model.Members.Length > 249)
                return null;
            var declarations = new Dictionary<string, ISymbol>(StringComparer.Ordinal);
            foreach (var symbol in Levels(type).SelectMany(OrderedStorageMembers))
            {
                if (!TryStorage(symbol, out _))
                    continue;
                if (declarations.ContainsKey(symbol.Name))
                    return null;
                declarations.Add(symbol.Name, symbol);
            }
            var children = new ComparisonShape[model.Members.Length];
            for (int i = 0; i < children.Length; i++)
            {
                var member = model.Members[i];
                var profile = member.Policy.Declared ? member.Policy.Strings : strings;
                // Inlined objects and list loops pass the operation profile through to the nested writer.
                if (!profile.Equals(strings) && member is PayloadMember or CollectionMember or Model.DictionaryMember &&
                    RenderModelFactory.Member(member, GeneratedNames.Extension(Options.AssemblyName), Options) is
                        { Kind: RenderMemberKind.Object or RenderMemberKind.List or RenderMemberKind.Dictionary })
                    profile = strings;
                if (member.Compressed || !declarations.TryGetValue(member.Name, out var symbol) ||
                    HasAttribute(symbol, PackableObjectAttribute) ||
                    CompareValue(StorageType(symbol), profile, depth + 1, false) is not { } child)
                    return null;
                children[i] = child;
            }
            return new ComparisonShape(type.IsValueType ? ComparisonStorage.ValueRecord : ComparisonStorage.Record,
                header: children.Length, children: children);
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
