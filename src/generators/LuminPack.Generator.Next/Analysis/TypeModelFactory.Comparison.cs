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

        /// <summary>Tracks only the current closed comparison, keeping recursive edges out of the immutable model tree.</summary>
        private sealed class ComparisonPath
        {
            internal readonly HashSet<string> Active = new(StringComparer.Ordinal);
            internal readonly HashSet<string> Recursive = new(StringComparer.Ordinal);
            internal readonly Dictionary<(int Parent, string Key, int Depth), ComparisonShape?> Complete = new();
            internal int Parent;
            internal int Next;
            internal bool NeedsRecordHelpers;
        }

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
            var path = new ComparisonPath();
            var shape = CompareValue(path, type, _assemblyPolicy.Strings, 0, false);
            if (shape == null)
                return null;
            // Earlier Core assets expose the positional cursor without graph or compressed member support.
            if (path.NeedsRecordHelpers && _compilation.GetTypeByMetadataName("LuminPack.Utility.LuminBinaryComparison+VersionTable")
                is not { DeclaredAccessibility: Accessibility.Public })
                return null;
            var block = shape.DirectBlock;
            if (block != null ? !HasComparisonHelper(block.Storage) :
                _compilation.GetTypeByMetadataName("LuminPack.Utility.LuminBinaryComparison+Cursor") is not
                    { IsRefLikeType: true, DeclaredAccessibility: Accessibility.Public })
                return null;
            return new BinaryComparison(FormatterSpelling(type), shape, location);
        }

        /// <summary>Follows standalone, contiguous and element-wise formatters without retaining their executable owners.</summary>
        /// <param name="path">The active contracts and completed subtrees.</param>
        /// <param name="type">The declared type of the next value.</param>
        /// <param name="strings">The inherited string profile.</param>
        /// <param name="depth">Current nesting in the bounded analysis.</param>
        /// <param name="block">Whether the container uses contiguous storage when available.</param>
        /// <param name="slot">Whether the element uses collection-slot nullable storage.</param>
        /// <param name="unionBody">Whether the preceding case hash replaces a positional object marker.</param>
        /// <returns>A closed comparison tree, or null if any part of the wire shape is unknown.</returns>
        private ComparisonShape? CompareValue(ComparisonPath path, ITypeSymbol type, StringProfile strings, int depth,
            bool block, bool slot = false, bool unionBody = false)
        {
            if (depth > MaxDepth)
                return null;
            if (type.SpecialType == SpecialType.System_String)
                return new ComparisonShape(ComparisonStorage.Text, strings: strings);
            if (type is IArrayTypeSymbol array)
                return array.IsSZArray || array.Rank > 1 ? Sequence(array.ElementType, array.Rank) : null;
            if (type is not INamedTypeSymbol named || SelectedGeneration(named) is PayloadGeneration.Custom or PayloadGeneration.LegacyManual ||
                FormatterCore(type, 0, new Path()) is not { } formatter)
                return null;

            if ((block || slot && formatter.NativeNullableElement) && formatter.NullableStorage is { } nullable)
                return Layout(nullable, formatter.NullableEncoding == 1 ? ComparisonStorage.Tagged : ComparisonStorage.Native);
            if (formatter.Layout is { } portable && (block || formatter.Definition is GenericIdentity.ValueTuple or FormatterDefinitions.FrameworkScalar ||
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

            if (formatter.Definition == FormatterDefinitions.CompilerUnion ||
                formatter.Payload is RecordModel { Rejection: null, SequenceBase: null, CollectionBase: null } or
                StructModel { Storage: StructStorage.ManagedRecord, Rejection: null } or UnionModel { Rejection: null })
            {
                var payload = formatter.Payload;
                if (depth == 0 && payload?.Policy.Declared == true)
                    strings = payload.Policy.Strings;
                string key = FormatterSpelling(named) + "|" + ProfileTag(strings) + (unionBody ? "|case" : "");
                if (!path.Active.Add(key))
                {
                    path.Recursive.Add(key);
                    return new ComparisonShape(ComparisonStorage.Recursive, target: key);
                }
                // Siblings can share a result. A recursive edge from another parent could bind to a different ancestor.
                int parent = path.Parent;
                if (!path.Complete.TryGetValue((parent, key, depth), out var record))
                {
                    path.Parent = ++path.Next;
                    record = payload is UnionModel or null
                        ? CompareUnion(path, named, payload as UnionModel, strings, depth, key)
                        : CompareMembers(path, named, payload, strings, depth, key, unionBody);
                    path.Parent = parent;
                    path.Complete.Add((parent, key, depth), record);
                }
                path.Active.Remove(key);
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
                var child = CompareValue(path, element, strings, depth + 1, contiguous, elementWise);
                return child == null ? null : new ComparisonShape(queue ? ComparisonStorage.Queue : ComparisonStorage.Sequence,
                    header: rank, children: new[] { child });
            }

            ComparisonShape? Group(ComparisonStorage storage, int header, bool entries = false)
            {
                var children = new ComparisonShape[args.Length];
                for (int i = 0; i < children.Length; i++)
                {
                    if (CompareValue(path, args[i], strings, depth + 1, false, entries) is not { } child)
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

        /// <summary>Maps a compiled string profile to the version record form byte.</summary>
        /// <param name="strings">The active binary string format.</param>
        /// <returns>One of the six built-in profile tags.</returns>
        private static int ProfileTag(StringProfile strings) => strings.Recording == StringRecording.VarInt
            ? strings.Encoding == StringEncoding.Utf8 ? 4 : 5
            : (strings.Encoding == StringEncoding.Utf8 ? 0 : 2) + (strings.Recording == StringRecording.Token ? 1 : 0);

        /// <summary>Pairs case symbols with the name hashes used by the generated Union slots.</summary>
        /// <param name="path">The current traversal.</param>
        /// <param name="type">The closed Union declaration.</param>
        /// <param name="model">The selected dispatch model, or null for a C# union declaration.</param>
        /// <param name="strings">The caller's binary string format.</param>
        /// <param name="depth">Current nesting depth.</param>
        /// <param name="key">The identity to call on recursive edges.</param>
        /// <returns>A closed dispatch table if all cases have a known representation.</returns>
        private ComparisonShape? CompareUnion(ComparisonPath path, INamedTypeSymbol type, UnionModel? model,
            StringProfile strings, int depth, string key)
        {
            path.NeedsRecordHelpers = true;
            if (model == null)
            {
                var cases = CompilerUnion.Cases(type, _compilation);
                var indexed = new ComparisonShape[cases.Length];
                for (int i = 0; i < cases.Length; i++)
                {
                    if (CompareValue(path, cases[i], strings, depth + 1, false, slot: true) is not { } entry)
                        return null;
                    indexed[i] = entry;
                }
                return new ComparisonShape(ComparisonStorage.Union, children: indexed,
                    target: path.Recursive.Contains(key) ? key : null);
            }
            var issues = new List<string>();
            var declarations = UnionMembers(type, issues, out _);
            if (issues.Count != 0 || model.Cases.Length == 0)
                return null;
            var tags = new uint[model.Cases.Length];
            var children = new ComparisonShape[tags.Length];
            var seen = new HashSet<uint>();
            for (int i = 0; i < tags.Length; i++)
            {
                var item = model.Cases[i];
                var symbol = declarations.FirstOrDefault(entry => entry.Tag == item.Tag).Type;
                if (symbol == null || item.NameHash == 0 || !seen.Add(item.NameHash) ||
                    CompareValue(path, symbol, strings, depth + 1, false, unionBody: !symbol.IsValueType) is not { } child)
                    return null;
                tags[i] = item.NameHash;
                children[i] = child;
            }
            return new ComparisonShape(ComparisonStorage.Union, children: children, tags: tags,
                target: path.Recursive.Contains(key) ? key : null);
        }

        /// <summary>Pairs the writer's ordered positional members with their storage declarations.</summary>
        /// <param name="path">The current traversal.</param>
        /// <param name="type">The closed declaration.</param>
        /// <param name="model">The actual binary member order and policies.</param>
        /// <param name="strings">Inherited string framing.</param>
        /// <param name="depth">Current comparison depth.</param>
        /// <param name="key">The identity to call on recursive edges.</param>
        /// <param name="unionBody">Whether a case hash replaces the positional marker.</param>
        /// <returns>The record with its exact header and field shapes, or null for an unsupported member.</returns>
        private ComparisonShape? CompareMembers(ComparisonPath path, INamedTypeSymbol type, TypeModel model,
            StringProfile strings, int depth, string key, bool unionBody)
        {
            var schema = model is RecordModel record ? record.Version : ((StructModel)model).Version;
            bool tracked = model.Policy.TrackReferences;
            path.NeedsRecordHelpers |= tracked || schema != null;
            if (model.Members.Length > 249 || schema != null && schema.RuntimeContracts.Any(value => value))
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
                if (schema == null && !profile.Equals(strings) && member is PayloadMember or CollectionMember or Model.DictionaryMember &&
                    RenderModelFactory.Member(member, GeneratedNames.Extension(Options.AssemblyName), Options) is
                        { Kind: RenderMemberKind.Object or RenderMemberKind.List or RenderMemberKind.Dictionary })
                    profile = strings;
                if (!declarations.TryGetValue(member.Name, out var symbol) ||
                    !member.Compressed && HasAttribute(symbol, PackableObjectAttribute) ||
                    CompareValue(path, StorageType(symbol), profile, depth + 1, false) is not { } child)
                    return null;
                if (member.Compressed)
                {
                    path.NeedsRecordHelpers = true;
                    if (CompressedComparison(child) is not { } compressed)
                        return null;
                    child = compressed;
                }
                if (schema != null)
                {
                    int width = (byte)(schema.Descriptors[i] >> 56);
                    if (width == 255)
                        child = new ComparisonShape(ComparisonStorage.SizedField, children: new[] { child });
                    else if (schema.FixedNullable[i])
                        child = new ComparisonShape(ComparisonStorage.FixedNullable, header: width - 1, children: child.Children);
                }
                children[i] = child;
            }
            var storage = type.IsValueType || tracked ? ComparisonStorage.ValueRecord :
                unionBody && schema == null ? ComparisonStorage.Compound : ComparisonStorage.Record;
            return new ComparisonShape(storage, header: children.Length, children: children,
                target: path.Recursive.Contains(key) ? key : null, trackedType: tracked ? FormatterSpelling(type) : null,
                descriptors: schema?.Descriptors, aliases: schema?.NameKeys.SelectMany((keys, index) =>
                    keys.Skip(1).SelectMany(alias => new[] { (uint)index, alias })).ToArray(), versionProfile: schema == null ? -1 :
                    ProfileTag(model.Policy.Declared ? model.Policy.Strings : strings));
        }

        /// <summary>Propagates compression through forwarded jagged arrays to their innermost native blocks.</summary>
        /// <param name="shape">The ordinary collection wire operations.</param>
        /// <returns>The compressed member operation, or null for unsupported element formats.</returns>
        private static ComparisonShape? CompressedComparison(ComparisonShape shape)
        {
            if (shape.Storage != ComparisonStorage.Sequence || shape.Header != 1 || shape.Children.Length != 1)
                return null;
            var element = shape.Children[0];
            if (element.Storage == ComparisonStorage.Sequence)
                return CompressedComparison(element) is { } child
                    ? new ComparisonShape(ComparisonStorage.Sequence, header: 1, children: new[] { child }) : null;
            if (element.Storage == ComparisonStorage.Native ||
                element.Storage == ComparisonStorage.Packed && !element.Layout!.Aggregate)
                return new ComparisonShape(ComparisonStorage.Compressed, children: shape.Children);
            return null;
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
