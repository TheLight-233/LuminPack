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
    /// <summary>Captures only the binary layout required by a closed snapshot call.</summary>
    /// <param name="type">The complete serialized type.</param>
    /// <param name="compilation">The consumer compilation.</param>
    /// <param name="location">The compiler or IL interception attribute, if available.</param>
    /// <returns>The snapshot contract, or null for an unproven representation.</returns>
    internal static BinarySnapshot? Snapshot(ITypeSymbol type, Compilation compilation, string location)
    {
        Compilation view = Complete(compilation);
        if (!ReferenceEquals(view, compilation))
            type = InView(type, view);
        Session session = Sessions.GetValue(view, static item => new Session(item, GeneratorOptionsFactory.From(item)));
        using var names = ReadableTypeName.Use(session.Options.AmbiguousNames);
        return session.Snapshot(type, location);
    }

    private sealed partial class Session
    {
        private Dictionary<ITypeSymbol, BinarySnapshot?>? _snapshots;

        /// <summary>Tracks only the current closed snapshot, keeping recursive edges out of the immutable model tree.</summary>
        private sealed class SnapshotPath
        {
            internal readonly HashSet<string> Active = new(StringComparer.Ordinal);
            internal readonly HashSet<string> Recursive = new(StringComparer.Ordinal);
            internal readonly Dictionary<(int Parent, string Key, int Depth), SnapshotShape?> Complete = new();
            internal int Parent;
            internal int Next;
        }

        /// <summary>Shares a closed storage description across all calls in this compilation.</summary>
        /// <param name="type">The complete record type.</param>
        /// <param name="location">The current static binding attribute.</param>
        /// <returns>The shared facts with the current location, or null for unsupported storage.</returns>
        internal BinarySnapshot? Snapshot(ITypeSymbol type, string location)
        {
            lock (_gate)
            {
                if (_snapshots != null && _snapshots.TryGetValue(type, out var cached))
                    return cached == null ? null : new BinarySnapshot(cached.Payload, cached.Shape, location);
            }
            BinarySnapshot? result = ClassifySnapshot(type, location);
            lock (_gate)
                (_snapshots ??= new Dictionary<ITypeSymbol, BinarySnapshot?>(SymbolEqualityComparer.Default))[type] = result;
            return result;
        }

        /// <summary>Follows the formatter's standalone or contiguous representation without requesting a reader or writer.</summary>
        /// <param name="type">The closed record type.</param>
        /// <param name="location">The static binding attribute.</param>
        /// <returns>The complete field layout, or null if hashing it could miss data.</returns>
        private BinarySnapshot? ClassifySnapshot(ITypeSymbol type, string location)
        {
            var path = new SnapshotPath();
            var shape = SnapshotValue(path, type, _assemblyPolicy.Strings, 0, false);
            if (shape == null)
                return null;
            if (_compilation.GetTypeByMetadataName("LuminPack.Utility.LuminBinaryHash+Cursor") is not
                { IsRefLikeType: true, DeclaredAccessibility: Accessibility.Public })
                return null;
            return new BinarySnapshot(FormatterSpelling(type), shape, location);
        }

        /// <summary>Follows standalone, contiguous and element-wise formatters without retaining their executable owners.</summary>
        /// <param name="path">The active contracts and completed subtrees.</param>
        /// <param name="type">The declared type of the next value.</param>
        /// <param name="strings">The inherited string profile.</param>
        /// <param name="depth">Current nesting in the bounded analysis.</param>
        /// <param name="block">Whether the container uses contiguous storage when available.</param>
        /// <param name="slot">Whether the element uses collection-slot nullable storage.</param>
        /// <param name="unionBody">Whether the preceding case hash replaces a positional object marker.</param>
        /// <returns>A closed snapshot tree, or null if any part of the wire shape is unknown.</returns>
        private SnapshotShape? SnapshotValue(SnapshotPath path, ITypeSymbol type, StringProfile strings, int depth,
            bool block, bool slot = false, bool unionBody = false)
        {
            if (depth > MaxDepth)
                return null;
            if (type.SpecialType == SpecialType.System_String)
                return new SnapshotShape(SnapshotStorage.Text, strings: strings);
            if (type is IArrayTypeSymbol array)
                return array.IsSZArray || array.Rank > 1 ? Sequence(array.ElementType, array.Rank) : null;
            if (type is not INamedTypeSymbol named || SelectedGeneration(named) is PayloadGeneration.Custom or PayloadGeneration.LegacyManual ||
                FormatterCore(type, 0, new Path()) is not { } formatter)
                return null;

            if ((block || slot && formatter.NativeNullableElement) && formatter.NullableStorage is { } nullable)
                return Layout(nullable, formatter.NullableEncoding == 1 ? SnapshotStorage.Tagged : SnapshotStorage.Native);
            if (formatter.Layout is { } portable && (block || formatter.Definition is GenericIdentity.ValueTuple or FormatterDefinitions.FrameworkScalar ||
                formatter.Payload is StructModel { Storage: StructStorage.PortableUnmanaged }))
                return Layout(portable, block && portable.Tagged ? SnapshotStorage.Tagged : SnapshotStorage.Packed);
            if (block ? formatter.RawCollection : formatter.Raw && formatter.RawStorage)
            {
                // These framework scalars have no inter-field gaps. Keep their widths local to snapshot
                // analysis so this support cannot change the serializer's native layout selection.
                if (formatter.Definition == FormatterDefinitions.FrameworkScalar && named.DeclaringSyntaxReferences.IsEmpty)
                {
                    int width = formatter.Type switch
                    {
                        "global::System.Half" => 2,
                        "global::System.Text.Rune" => 4,
                        "global::System.Int128" or "global::System.UInt128" or "global::System.Numerics.Complex" => 16,
                        "global::System.Numerics.Matrix3x2" => 24,
                        "global::System.Numerics.Matrix4x4" => 64,
                        _ => 0
                    };
                    if (width != 0)
                        return new SnapshotShape(SnapshotStorage.Packed, new FormatterStorageModel(formatter.Type,
                            null, Array.Empty<FormatterStorageField>(), width, false, false, Array.Empty<int>(), Array.Empty<int[]>()));
                }
                if (!named.IsUnmanagedType || ContainsNonRawContract(named, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default)) ||
                    AnalyzePortable(named, strict: true) is not { } plan || HasVolatile(plan) || !CanDescribe(plan))
                    return null;
                var layout = NormalizeStorage(plan);
                return new SnapshotShape(layout.Aggregate ? SnapshotStorage.Native : SnapshotStorage.Packed, layout);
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
                    return new SnapshotShape(SnapshotStorage.Recursive, target: key);
                }
                // Siblings can share a result. A recursive edge from another parent could bind to a different ancestor.
                int parent = path.Parent;
                if (!path.Complete.TryGetValue((parent, key, depth), out var record))
                {
                    path.Parent = ++path.Next;
                    record = payload is UnionModel or null
                        ? SnapshotUnion(path, named, payload as UnionModel, strings, depth, key)
                        : SnapshotMembers(path, named, payload, strings, depth, key, unionBody);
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
                case "System.Collections.Generic.IEnumerable":
                case "System.Collections.Generic.ICollection":
                case "System.Collections.Generic.IReadOnlyCollection":
                case "System.Collections.Generic.IList":
                case "System.Collections.Generic.IReadOnlyList":
                case "System.Collections.Generic.ISet":
                case "System.Collections.Generic.IReadOnlySet":
                    // Element loops use standalone representations for portable elements, without a block tag.
                    return Sequence(args[0], 1, elementWise: true);
                case "System.Collections.Generic.SortedSet":
                case "System.Collections.ObjectModel.Collection":
                case "System.Collections.ObjectModel.ReadOnlyCollection":
                case "System.Collections.ObjectModel.ObservableCollection":
                case "System.Collections.ObjectModel.ReadOnlyObservableCollection":
                    return Sequence(args[0], 1);
                case "System.Collections.Generic.Queue":
                    return Sequence(args[0], 1, elementWise: true, queue: true);
                case "System.Collections.Generic.Dictionary":
                case "System.Collections.Generic.SortedDictionary":
                case "System.Collections.Generic.SortedList":
                case "System.Collections.Generic.IDictionary":
                case "System.Collections.Generic.IReadOnlyDictionary":
                case "System.Collections.ObjectModel.ReadOnlyDictionary":
                    return Group(SnapshotStorage.Sequence, 1, entries: true);
                case GenericIdentity.Nullable:
                case GenericIdentity.Lazy:
                    return Group(SnapshotStorage.Record, 0);
                case GenericIdentity.Tuple:
                    return Group(SnapshotStorage.Record, args.Length);
                case GenericIdentity.KeyValuePair:
                case GenericIdentity.ValueTuple:
                    return Group(SnapshotStorage.Compound, 0);
                default:
                    return null;
            }

            SnapshotShape? Sequence(ITypeSymbol element, int rank, bool elementWise = false, bool queue = false)
            {
                bool contiguous = !elementWise || FormatterCore(element, 0, new Path()) is { RawCollection: true, Layout: null };
                var child = SnapshotValue(path, element, strings, depth + 1, contiguous, elementWise);
                return child == null ? null : new SnapshotShape(queue ? SnapshotStorage.Queue : SnapshotStorage.Sequence,
                    header: rank, children: new[] { child });
            }

            SnapshotShape? Group(SnapshotStorage storage, int header, bool entries = false)
            {
                var children = new SnapshotShape[args.Length];
                for (int i = 0; i < children.Length; i++)
                {
                    if (SnapshotValue(path, args[i], strings, depth + 1, false, entries) is not { } child)
                        return null;
                    children[i] = child;
                }
                return new SnapshotShape(storage, header: header, children: children);
            }

            SnapshotShape? Layout(FormatterStorageModel layout, SnapshotStorage storage)
            {
                if (layout.Tagged && (AnalyzePortable(layout.NullablePayload == null ? named : named.TypeArguments[0], strict: true)
                    is not { } payload || !CanDescribe(payload)))
                    return null;
                return new SnapshotShape(storage, layout);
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
        private SnapshotShape? SnapshotUnion(SnapshotPath path, INamedTypeSymbol type, UnionModel? model,
            StringProfile strings, int depth, string key)
        {
            if (model == null)
            {
                var cases = CompilerUnion.Cases(type, _compilation);
                var indexed = new SnapshotShape[cases.Length];
                for (int i = 0; i < cases.Length; i++)
                {
                    if (SnapshotValue(path, cases[i], strings, depth + 1, false, slot: true) is not { } entry)
                        return null;
                    indexed[i] = entry;
                }
                return new SnapshotShape(SnapshotStorage.Union, children: indexed,
                    target: path.Recursive.Contains(key) ? key : null);
            }
            var issues = new List<string>();
            var declarations = UnionMembers(type, issues, out _);
            if (issues.Count != 0 || model.Cases.Length == 0)
                return null;
            var tags = new uint[model.Cases.Length];
            var children = new SnapshotShape[tags.Length];
            var seen = new HashSet<uint>();
            for (int i = 0; i < tags.Length; i++)
            {
                var item = model.Cases[i];
                var symbol = declarations.FirstOrDefault(entry => entry.Tag == item.Tag).Type;
                if (symbol == null || item.NameHash == 0 || !seen.Add(item.NameHash) ||
                    SnapshotValue(path, symbol, strings, depth + 1, false, unionBody: !symbol.IsValueType) is not { } child)
                    return null;
                tags[i] = item.NameHash;
                children[i] = child;
            }
            return new SnapshotShape(SnapshotStorage.Union, children: children, tags: tags,
                target: path.Recursive.Contains(key) ? key : null);
        }

        /// <summary>Pairs the writer's ordered positional members with their storage declarations.</summary>
        /// <param name="path">The current traversal.</param>
        /// <param name="type">The closed declaration.</param>
        /// <param name="model">The actual binary member order and policies.</param>
        /// <param name="strings">Inherited string framing.</param>
        /// <param name="depth">Current snapshot depth.</param>
        /// <param name="key">The identity to call on recursive edges.</param>
        /// <param name="unionBody">Whether a case hash replaces the positional marker.</param>
        /// <returns>The record with its exact header and field shapes, or null for an unsupported member.</returns>
        private SnapshotShape? SnapshotMembers(SnapshotPath path, INamedTypeSymbol type, TypeModel model,
            StringProfile strings, int depth, string key, bool unionBody)
        {
            var schema = model is RecordModel record ? record.Version : ((StructModel)model).Version;
            bool tracked = model.Policy.TrackReferences;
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
            var children = new SnapshotShape[model.Members.Length];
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
                    SnapshotValue(path, StorageType(symbol), profile, depth + 1, false) is not { } child)
                    return null;
                if (member.Compressed)
                {
                    if (CompressedSnapshot(child) is not { } compressed)
                        return null;
                    child = compressed;
                }
                if (schema != null)
                {
                    int width = (byte)(schema.Descriptors[i] >> 56);
                    if (width == 255)
                        child = new SnapshotShape(SnapshotStorage.SizedField, children: new[] { child });
                    else if (schema.FixedNullable[i])
                        child = new SnapshotShape(SnapshotStorage.FixedNullable, header: width - 1, children: child.Children);
                }
                children[i] = child;
            }
            var storage = type.IsValueType || tracked ? SnapshotStorage.ValueRecord :
                unionBody && schema == null ? SnapshotStorage.Compound : SnapshotStorage.Record;
            return new SnapshotShape(storage, header: children.Length, children: children,
                target: path.Recursive.Contains(key) ? key : null, trackedType: tracked ? FormatterSpelling(type) : null,
                descriptors: schema?.Descriptors, aliases: schema?.NameKeys.SelectMany((keys, index) =>
                    keys.Skip(1).SelectMany(alias => new[] { (uint)index, alias })).ToArray(), versionProfile: schema == null ? -1 :
                    ProfileTag(model.Policy.Declared ? model.Policy.Strings : strings));
        }

        /// <summary>Propagates compression through forwarded jagged arrays to their innermost native blocks.</summary>
        /// <param name="shape">The ordinary collection wire operations.</param>
        /// <returns>The compressed member operation, or null for unsupported element formats.</returns>
        private static SnapshotShape? CompressedSnapshot(SnapshotShape shape)
        {
            if (shape.Storage != SnapshotStorage.Sequence || shape.Header != 1 || shape.Children.Length != 1)
                return null;
            var element = shape.Children[0];
            if (element.Storage == SnapshotStorage.Sequence)
                return CompressedSnapshot(element) is { } child
                    ? new SnapshotShape(SnapshotStorage.Sequence, header: 1, children: new[] { child }) : null;
            if (element.Storage == SnapshotStorage.Native ||
                element.Storage == SnapshotStorage.Packed && !element.Layout!.Aggregate)
                return new SnapshotShape(SnapshotStorage.Compressed, children: shape.Children);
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
    }
}
