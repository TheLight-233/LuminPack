using System;
using System.Collections.Generic;
using System.Linq;
using LuminPack.SourceGenerator.Next.Diagnostics;
using LuminPack.SourceGenerator.Next.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LuminPack.SourceGenerator.Next.Analysis;

internal static partial class TypeModelFactory
{
    /// <summary>Rejects binary container roots without Protobuf field numbers or element lengths.</summary>
    /// <param name="type">The closed payload selected by a facade call.</param>
    /// <param name="compilation">The consumer compilation.</param>
    /// <param name="options">The normalized generator options.</param>
    /// <returns>A diagnostic if any element would consume the remainder of the container.</returns>
    internal static DiagnosticInfo? ProtobufContainer(ITypeSymbol type, Compilation compilation, GeneratorOptions options)
    {
        if (type is not (IArrayTypeSymbol or INamedTypeSymbol { IsGenericType: true }))
            return null;
        Session session = Sessions.GetValue(compilation, item => new Session(item, options));
        if (session.ProtobufElement(type) is not { } message)
            return null;
        return DiagnosticInfo.Capture(DiagnosticDescriptors.InvalidProtobuf.Id,
            message.Locations.FirstOrDefault(location => location.IsInSource), [type.ToDisplayString(),
                "put the collection in a numbered field of a Protobuf message."]);
    }

    private sealed partial class Session
    {
        /// <summary>Finds an unframed Protobuf message in a non-Protobuf member or collection.</summary>
        /// <param name="type">The field or element being checked.</param>
        /// <returns>The first message that requires a containing Protobuf contract.</returns>
        internal INamedTypeSymbol? ProtobufElement(ITypeSymbol type)
        {
            if (type is IArrayTypeSymbol array)
                return ProtobufElement(array.ElementType);
            if (type is not INamedTypeSymbol named || named.SpecialType != SpecialType.None && !named.IsGenericType)
                return null;
            if (SelectedGeneration(named) == PayloadGeneration.Protobuf)
                return named;
            foreach (ITypeSymbol argument in named.TypeArguments)
                if (ProtobufElement(argument) is { } message)
                    return message;
            return null;
        }

        /// <summary>Identifies the opt-in storage for unknown fields without reserving a protocol number.</summary>
        /// <param name="member">A serialized field or property.</param>
        /// <returns>Whether the declared type is Core's opaque field storage.</returns>
        private static bool ProtobufUnknownStorage(ISymbol member) =>
            StorageType(member) is INamedTypeSymbol { Name: "LuminPackProtobufUnknownFields" } type &&
            type.ToDisplayString() == "LuminPack.LuminPackProtobufUnknownFields";

        /// <summary>Builds the explicit message schema in the same order as the normalized storage members.</summary>
        /// <param name="type">The message declaration.</param>
        /// <param name="members">Serialized fields and properties.</param>
        /// <param name="diagnostics">Receives invalid declarations at their source locations.</param>
        /// <param name="unknown">The optional member that receives unrecognized fields.</param>
        /// <returns>The number-ordered field contracts.</returns>
        private ProtobufField[] ProtobufSchema(INamedTypeSymbol type, IEnumerable<ISymbol> members,
            ref DeclarationDiagnosticBag diagnostics, out string? unknown)
        {
            unknown = null;
            bool union = type.IsAbstract && type.TypeKind is TypeKind.Class or TypeKind.Interface;
            if (type.IsGenericType || !union && type.TypeKind is not (TypeKind.Class or TypeKind.Struct) ||
                type.BaseType is { SpecialType: not (SpecialType.System_Object or SpecialType.System_ValueType) } parent &&
                    (union || !ProtobufUnion(parent)) ||
                !union && HasAttribute(type, UnionAttribute) || TracksTypeReferences(type) || HasAttribute(type, BoundedAttribute) ||
                TypeSwitch(type, "IncludeDerivedTypes"))
                diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, type, type.Name,
                    "use a non-generic message or a stateless oneof root without reference tracking or LuminPackBounded.");
            if (union)
            {
                UnionCaseDeclaration[] cases = UnionCaseDeclarations(type);
                if (members.Any() || cases.Length == 0 || Callbacks(type) || Rent(type))
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, type, type.Name,
                        "a Protobuf oneof needs at least one case and cannot declare storage, callbacks or pooling.");
                var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
                foreach (UnionCaseDeclaration branch in cases)
                    if (branch.Tag is 0 or >= 19000 and <= 19999 || !seen.Add(branch.Type) ||
                        branch.Type is not { TypeKind: TypeKind.Class, IsAbstract: false } ||
                        ProtobufScalar(branch.Type) != ProtobufKind.Message)
                        diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, type, type.Name,
                            "each oneof case must be a distinct concrete Protobuf class with a valid nonzero field number.");
                bool retain = (_canMatchProtobuf ??= ProtobufMatchingAvailable()) && PlainProtobufMessage(type);
                return cases.Select(branch => new ProtobufField((uint)branch.Tag, ProtobufCardinality.Singular,
                    branch.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), ProtobufKind.Message, false, null,
                    ProtobufKind.Invalid, retain, false, false, false)).OrderBy(field => field.Number).ToArray();
            }
            bool match = (_canMatchProtobuf ??= ProtobufMatchingAvailable()) && !Callbacks(type) && !Rent(type);
            var fields = new List<ProtobufField>();
            var numbers = new HashSet<uint>();
            foreach (ISymbol member in members)
            {
                if (HasAttribute(member, CompressAttribute) || HasAttribute(member, PackableObjectAttribute))
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "Protobuf fields cannot use custom framing or compression.");
                if (ProtobufUnknownStorage(member))
                {
                    bool writable = member switch
                    {
                        IFieldSymbol field => !field.IsReadOnly &&
                            _compilation.IsSymbolAccessibleWithin(field, _compilation.Assembly),
                        IPropertySymbol { GetMethod: { } get, SetMethod: { IsInitOnly: false } set } =>
                            _compilation.IsSymbolAccessibleWithin(get, _compilation.Assembly) &&
                            _compilation.IsSymbolAccessibleWithin(set, _compilation.Assembly),
                        _ => false,
                    };
                    if (unknown != null || Order(member).HasValue || !writable)
                        diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name,
                            "declare one accessible writable LuminPackProtobufUnknownFields member without LuminPackOrder.");
                    unknown = EscapeIdentifier(member.Name);
                    continue;
                }
                uint? order = Order(member);
                if (!order.HasValue && StorageType(member) is INamedTypeSymbol root && ProtobufUnion(root))
                {
                    uint[] tags = ProtobufCaseNumbers(root);
                    if (tags.Length == 0 || tags.Any(tag => !numbers.Add(tag)))
                        diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name,
                            "inline oneof fields must have unique numbers in the containing message.");
                    fields.Add(new ProtobufField(tags.FirstOrDefault(), ProtobufCardinality.Inline,
                        root.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), ProtobufKind.Message, false, null,
                        ProtobufKind.Invalid, match && member is not IFieldSymbol { IsVolatile: true } && PlainProtobufMessage(root),
                        false, false, false, tags));
                    continue;
                }
                if (order is not uint number || number is 0 or > 536870911 or >= 19000 and <= 19999)
                {
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name,
                        "specify [LuminPackOrder(n)] with a field number from 1 to 536870911, excluding 19000 through 19999.");
                    continue;
                }
                if (!numbers.Add(number))
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "duplicate Protobuf field number.");
                int encoding = 0;
                int? keyEncoding = null;
                string? group = null;
                bool? packed = null;
                bool optional = false;
                foreach (var option in member.GetAttributes().First(a => a.AttributeClass?.ToDisplayString() == OrderAttribute).NamedArguments)
                {
                    if (option.Key == "ProtobufEncoding" && option.Value.Value is byte format)
                        encoding = format;
                    if (option.Key == "ProtobufKeyEncoding" && option.Value.Value is byte keyFormat)
                        keyEncoding = keyFormat;
                    if (option.Key == "ProtobufOneOf")
                    {
                        group = option.Value.Value as string;
                        if (string.IsNullOrWhiteSpace(group))
                            diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "specify a nonempty ProtobufOneOf group.");
                    }
                    if (option.Key == "ProtobufPacked" && option.Value.Value is bool pack)
                        packed = pack;
                    if (option.Key == "ProtobufOptional" && option.Value.Value is bool present)
                        optional = present;
                }

                ITypeSymbol item = StorageType(member);
                ProtobufCardinality cardinality = ProtobufCardinality.Singular;
                ITypeSymbol? key = null;
                if (item is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
                {
                    cardinality = ProtobufCardinality.Nullable;
                    item = nullable.TypeArguments[0];
                }
                else if (item is IArrayTypeSymbol { IsSZArray: true } array && array.ElementType.SpecialType != SpecialType.System_Byte)
                {
                    cardinality = ProtobufCardinality.Array;
                    item = array.ElementType;
                }
                else if (item is INamedTypeSymbol { IsGenericType: true } collection)
                {
                    if (IsFrameworkCollection(collection, "System.Collections.Generic.List`1"))
                    {
                        cardinality = ProtobufCardinality.List;
                        item = collection.TypeArguments[0];
                    }
                    else if (IsFrameworkCollection(collection, "System.Collections.Generic.Dictionary`2"))
                    {
                        cardinality = ProtobufCardinality.Map;
                        key = collection.TypeArguments[0];
                        item = collection.TypeArguments[1];
                    }
                }

                ProtobufKind keyKind = key == null ? ProtobufKind.Invalid : ProtobufScalar(key);
                if (keyEncoding.HasValue && keyKind is not (ProtobufKind.Int32 or ProtobufKind.Int64 or ProtobufKind.UInt32 or ProtobufKind.UInt64))
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "ProtobufKeyEncoding requires an integer map key.");
                keyKind = ProtobufEncoding(keyEncoding ?? 0, keyKind);
                if (key != null && keyKind is not (ProtobufKind.Int32 or ProtobufKind.Int64 or ProtobufKind.UInt32 or
                    ProtobufKind.UInt64 or ProtobufKind.SInt32 or ProtobufKind.SInt64 or ProtobufKind.Fixed32 or ProtobufKind.Fixed64 or
                    ProtobufKind.Bool or ProtobufKind.String))
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "use a valid integer, Boolean or string map key encoding.");
                ProtobufKind kind = ProtobufEncoding(encoding, ProtobufScalar(item));
                if (kind == ProtobufKind.Invalid)
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name,
                        "unsupported type or integer encoding. Nested messages must also declare GeneratorType.Protobuf.");
                bool packable = cardinality is ProtobufCardinality.Array or ProtobufCardinality.List &&
                    kind is not (ProtobufKind.String or ProtobufKind.Bytes or ProtobufKind.Message or ProtobufKind.Struct);
                if (packed.HasValue && !packable)
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "ProtobufPacked requires repeated scalar values.");
                if (group != null)
                {
                    if (optional || cardinality != ProtobufCardinality.Nullable &&
                        (cardinality != ProtobufCardinality.Singular || kind is not (ProtobufKind.String or ProtobufKind.Bytes or ProtobufKind.Message)) ||
                        item is INamedTypeSymbol choice && ProtobufUnion(choice))
                        diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name,
                            "a ProtobufOneOf branch requires a nullable value, string, bytes or concrete message without ProtobufOptional.");
                    if (kind is ProtobufKind.String or ProtobufKind.Bytes)
                        cardinality = ProtobufCardinality.Optional;
                }
                if (optional)
                {
                    if (cardinality != ProtobufCardinality.Singular || kind is not (ProtobufKind.String or ProtobufKind.Bytes))
                        diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "ProtobufOptional requires a string or byte array.");
                    cardinality = ProtobufCardinality.Optional;
                }
                fields.Add(new ProtobufField(number, cardinality, item.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    kind, packed ?? packable, key?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), keyKind,
                    match && member is not IFieldSymbol { IsVolatile: true } &&
                    (kind is not (ProtobufKind.Message or ProtobufKind.Struct) || PlainProtobufMessage((INamedTypeSymbol)item)),
                    kind == ProtobufKind.Struct && !item.IsUnmanagedType &&
                    cardinality is ProtobufCardinality.Singular or ProtobufCardinality.Nullable,
                    packable && packed != false && kind is ProtobufKind.Int32 or ProtobufKind.UInt32 or ProtobufKind.SInt32 &&
                    (_typedPackedWriter ??= TypedPackedWriterAvailable()),
                    group == null && (cardinality is ProtobufCardinality.Singular or ProtobufCardinality.Nullable) &&
                    member is not IFieldSymbol { IsVolatile: true } &&
                    kind is not (ProtobufKind.Invalid or ProtobufKind.String or ProtobufKind.Bytes or ProtobufKind.Message or ProtobufKind.Struct) &&
                    (_reservedProtobufWriter ??= ReservedProtobufWriterAvailable()),
                    item is INamedTypeSymbol message && ProtobufUnion(message) ? ProtobufCaseNumbers(message) : null, group,
                    kind is ProtobufKind.Message or ProtobufKind.Struct &&
                    cardinality is ProtobufCardinality.Singular or ProtobufCardinality.Nullable &&
                    item is INamedTypeSymbol { IsAbstract: false } nested && CanMergeProtobufSegments(nested)));
            }
            return fields.OrderBy(field => field.Number).ToArray();
        }

        /// <summary>Combines adjacent occurrences only for plain receivers with explicit unknown storage.</summary>
        /// <param name="type">The child whose generated reader can consume the run.</param>
        /// <returns>Whether a single publication preserves construction and callback behavior.</returns>
        private bool CanMergeProtobufSegments(INamedTypeSymbol type) =>
            type.GetMembers().Any(member => TryStorage(member, out _) && ProtobufUnknownStorage(member)) &&
            type.InstanceConstructors.All(ctor => ctor.IsImplicitlyDeclared) && !Callbacks(type) && !Rent(type);

        /// <summary>Applies the integer wire selection to a map key or a field value.</summary>
        /// <param name="encoding">The declared default, ZigZag or fixed encoding.</param>
        /// <param name="kind">The natural scalar kind.</param>
        /// <returns>The normalized wire encoding or Invalid for an incompatible selection.</returns>
        private static ProtobufKind ProtobufEncoding(int encoding, ProtobufKind kind) => (encoding, kind) switch
        {
            (0, _) => kind,
            (1, ProtobufKind.Int32) => ProtobufKind.SInt32,
            (1, ProtobufKind.Int64) => ProtobufKind.SInt64,
            (2, ProtobufKind.Int32 or ProtobufKind.UInt32) => ProtobufKind.Fixed32,
            (2, ProtobufKind.Int64 or ProtobufKind.UInt64) => ProtobufKind.Fixed64,
            _ => ProtobufKind.Invalid,
        };

        /// <summary>Identifies a statically generated Protobuf choice in this compilation.</summary>
        /// <param name="type">The declared message or member type.</param>
        /// <returns>Whether its concrete type selects a message field.</returns>
        private bool ProtobufUnion(INamedTypeSymbol type) => type.IsAbstract && type.TypeKind is TypeKind.Class or TypeKind.Interface &&
            ProtobufScalar(type) == ProtobufKind.Message;

        /// <summary>Collects the field numbers used to validate, order and dispatch a oneof member.</summary>
        /// <param name="root">The declared Union contract.</param>
        /// <returns>All generated case numbers in ascending order.</returns>
        private uint[] ProtobufCaseNumbers(INamedTypeSymbol root) =>
            UnionCaseDeclarations(root).Select(item => (uint)item.Tag).OrderBy(tag => tag).ToArray();

        private bool? _reservedProtobufWriter;

        /// <summary>Checks the reserved varint helper before emitting calls into an optional Core surface.</summary>
        /// <returns>Whether the writer accepts a cursor, one-byte tag and unsigned integer bits.</returns>
        private bool ReservedProtobufWriterAvailable()
        {
            var writer = _compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
            return writer is { DeclaredAccessibility: Accessibility.Public } &&
                writer.GetMembers("StoreProtobufField").OfType<IMethodSymbol>().Any(method =>
                    method.IsStatic && method.Arity == 0 && method.DeclaredAccessibility == Accessibility.Public &&
                    method.ReturnsByRef && !method.ReturnsByRefReadonly && method.ReturnType.SpecialType == SpecialType.System_Byte &&
                    method.Parameters.Length == 3 && method.Parameters[0].RefKind == RefKind.Ref &&
                    method.Parameters[0].Type.SpecialType == SpecialType.System_Byte && method.Parameters[1].RefKind == RefKind.None &&
                    method.Parameters[1].Type.SpecialType == SpecialType.System_Byte && method.Parameters[2].RefKind == RefKind.None &&
                    method.Parameters[2].Type.SpecialType == SpecialType.System_UInt64);
        }

        private bool? _typedPackedWriter;

        /// <summary>Checks the optional typed helper without requiring older runtimes to expose it.</summary>
        /// <returns>Whether the writer accepts a typed span and the ZigZag flag.</returns>
        private bool TypedPackedWriterAvailable()
        {
            var writer = _compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackWriter");
            var span = _compilation.GetTypeByMetadataName("System.ReadOnlySpan`1");
            return writer is { DeclaredAccessibility: Accessibility.Public } && span != null &&
                writer.GetMembers("TryWriteProtobufPacked32").OfType<IMethodSymbol>().Any(method =>
                    !method.IsStatic && method.Arity == 1 && method.DeclaredAccessibility == Accessibility.Public &&
                    !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.ReturnType.SpecialType == SpecialType.System_Boolean &&
                    method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.None &&
                    SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, span.Construct(method.TypeParameters[0])) &&
                    method.Parameters[1].RefKind == RefKind.None && method.Parameters[1].Type.SpecialType == SpecialType.System_Boolean);
        }

        private bool? _canMatchProtobuf;

        /// <summary>Checks the complete optional reader surface used by generated comparisons.</summary>
        /// <returns>Whether the selected Core exposes the tag, string and byte checks.</returns>
        private bool ProtobufMatchingAvailable()
        {
            INamedTypeSymbol? reader = _compilation.GetTypeByMetadataName("LuminPack.Core.LuminPackProtobufReader");
            return reader is { DeclaredAccessibility: Accessibility.Public } &&
                Check("TryReadTag", _compilation.GetSpecialType(SpecialType.System_UInt32)) &&
                Check("MatchesString", _compilation.GetSpecialType(SpecialType.System_String)) &&
                Check("MatchesBytes", _compilation.CreateArrayTypeSymbol(_compilation.GetSpecialType(SpecialType.System_Byte)));

            bool Check(string name, ITypeSymbol argument) => reader!.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                !method.IsStatic && method.Arity == 0 && method.DeclaredAccessibility == Accessibility.Public &&
                !method.ReturnsByRef && !method.ReturnsByRefReadonly && method.ReturnType.SpecialType == SpecialType.System_Boolean &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, argument));
        }

        private Dictionary<INamedTypeSymbol, bool>? _plainProtobufMessages;

        /// <summary>Proves the entire nested declaration before borrowing a published object graph.</summary>
        /// <param name="type">The class or struct reached through a Protobuf field.</param>
        /// <returns>False for recursive paths, including indirect recursion through collection elements.</returns>
        private bool PlainProtobufMessage(INamedTypeSymbol type)
        {
            lock (_gate)
            {
                _plainProtobufMessages ??= new Dictionary<INamedTypeSymbol, bool>(SymbolEqualityComparer.Default);
                if (_plainProtobufMessages.TryGetValue(type, out bool plain))
                    return plain;
                // A repeated visit before completing this graph is a cycle. Keep the ordinary checked reader.
                _plainProtobufMessages.Add(type, false);
                return _plainProtobufMessages[type] = HasPlainProtobufStorage(type);
            }
        }

        /// <summary>Excludes observable construction, callbacks and non-serialized state from message retention.</summary>
        /// <param name="type">The nested Protobuf type.</param>
        /// <returns>Whether its storage can be compared without running application code.</returns>
        private bool HasPlainProtobufStorage(INamedTypeSymbol type)
        {
            if (ProtobufUnion(type))
                return UnionCaseDeclarations(type).All(branch => PlainProtobufMessage(branch.Type));
            if (type.BaseType is { SpecialType: SpecialType.None } parent &&
                (parent.InstanceConstructors.Any(ctor => !ctor.IsImplicitlyDeclared) ||
                 parent.GetMembers().Any(member => member is IFieldSymbol { IsStatic: false })))
                return false;
            if (IsRecord(type) || type.InstanceConstructors.Any(ctor => !ctor.IsImplicitlyDeclared) ||
                Callbacks(type) || Rent(type))
                return false;
            foreach (ISymbol member in type.GetMembers())
            {
                if (member is IMethodSymbol { MethodKind: MethodKind.Destructor } or IEventSymbol { IsStatic: false })
                    return false;
                if (member is not IFieldSymbol { IsStatic: false } field)
                    continue;
                ISymbol storage = field.AssociatedSymbol ?? field;
                if (field.IsVolatile || !TryStorage(storage, out _) || HasObservableProtobufInitializer(storage, field.Type) ||
                    ProtobufElement(field.Type) is { } child && !PlainProtobufMessage(child))
                    return false;
            }
            return true;
        }

        /// <summary>Allows literals and empty framework storage, excluding observable initialization.</summary>
        /// <param name="member">A serialized field or auto-property.</param>
        /// <param name="type">The declared storage type before any application conversion.</param>
        /// <returns>Whether its initializer could execute application code.</returns>
        private bool HasObservableProtobufInitializer(ISymbol member, ITypeSymbol type)
        {
            foreach (SyntaxReference reference in member.DeclaringSyntaxReferences)
            {
                ExpressionSyntax? initializer = reference.GetSyntax() switch
                {
                    VariableDeclaratorSyntax field => field.Initializer?.Value,
                    PropertyDeclarationSyntax property => property.Initializer?.Value,
                    _ => null,
                };
                if (initializer is PostfixUnaryExpressionSyntax postfix && postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression))
                    initializer = postfix.Operand;
                if (initializer == null || initializer.IsKind(SyntaxKind.NullLiteralExpression) ||
                    initializer.IsKind(SyntaxKind.DefaultLiteralExpression) ||
                    initializer is LiteralExpressionSyntax && type.SpecialType != SpecialType.None)
                    continue;
                if (type.SpecialType == SpecialType.System_String &&
                    initializer is MemberAccessExpressionSyntax { Expression: PredefinedTypeSyntax keyword, Name.Identifier.ValueText: "Empty" } &&
                    keyword.Keyword.IsKind(SyntaxKind.StringKeyword))
                    continue;
                bool collection = type is INamedTypeSymbol named && (IsFrameworkCollection(named, "System.Collections.Generic.List`1") ||
                    IsFrameworkCollection(named, "System.Collections.Generic.Dictionary`2"));
                if (collection && initializer is BaseObjectCreationExpressionSyntax { ArgumentList.Arguments.Count: 0, Initializer: null } &&
                    SymbolEqualityComparer.Default.Equals(type, BindingSemanticModel.For(_compilation, reference.SyntaxTree).GetTypeInfo(initializer).Type))
                    continue;
                if (type is IArrayTypeSymbol && initializer is InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0 } &&
                    BindingSemanticModel.For(_compilation, reference.SyntaxTree).GetSymbolInfo(initializer).Symbol is IMethodSymbol
                        { IsStatic: true, Name: "Empty", ContainingType.SpecialType: SpecialType.System_Array })
                    continue;
                // The Roslyn 3.8 host has no CollectionExpressionSyntax. Accept only an empty pair of brackets.
                if ((collection || type is IArrayTypeSymbol) && initializer.GetFirstToken().IsKind(SyntaxKind.OpenBracketToken) &&
                    initializer.GetLastToken().IsKind(SyntaxKind.CloseBracketToken) && !initializer.ChildNodes().Any())
                    continue;
                return true;
            }
            return false;
        }

        /// <summary>Resolves the natural proto3 scalar type without inferring a contract from object storage.</summary>
        /// <param name="type">The non-null value or element type.</param>
        /// <returns>The encoding, or Invalid for unrepresentable storage.</returns>
        private ProtobufKind ProtobufScalar(ITypeSymbol type) => type.SpecialType switch
        {
            SpecialType.System_Int32 => ProtobufKind.Int32,
            SpecialType.System_UInt32 => ProtobufKind.UInt32,
            SpecialType.System_Int64 => ProtobufKind.Int64,
            SpecialType.System_UInt64 => ProtobufKind.UInt64,
            SpecialType.System_Boolean => ProtobufKind.Bool,
            SpecialType.System_Single => ProtobufKind.Float,
            SpecialType.System_Double => ProtobufKind.Double,
            SpecialType.System_String => ProtobufKind.String,
            _ when type is IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Byte } => ProtobufKind.Bytes,
            _ when type is INamedTypeSymbol { EnumUnderlyingType.SpecialType: SpecialType.System_Int32 } => ProtobufKind.Enum,
            _ when type is INamedTypeSymbol { IsGenericType: false } message && Owned(message) && (IsPackable(message) || Marked(message)) &&
                SelectedGeneration(message) == PayloadGeneration.Protobuf => message.IsValueType ? ProtobufKind.Struct : ProtobufKind.Message,
            _ => ProtobufKind.Invalid,
        };
    }
}
