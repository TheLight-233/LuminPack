using System.Collections.Generic;
using System.Linq;
using LuminPack.SourceGenerator.Next.Diagnostics;
using LuminPack.SourceGenerator.Next.Model;
using Microsoft.CodeAnalysis;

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

        /// <summary>Builds the explicit message schema in the same order as the normalized storage members.</summary>
        /// <param name="type">The message declaration.</param>
        /// <param name="members">Serialized fields and properties.</param>
        /// <param name="diagnostics">Receives invalid declarations at their source locations.</param>
        /// <returns>The number-ordered field contracts.</returns>
        private ProtobufField[] ProtobufSchema(INamedTypeSymbol type, IEnumerable<ISymbol> members, ref DeclarationDiagnosticBag diagnostics)
        {
            if (type.IsGenericType || type.IsAbstract || type.TypeKind is not (TypeKind.Class or TypeKind.Struct) ||
                type.BaseType is { SpecialType: not (SpecialType.System_Object or SpecialType.System_ValueType) } ||
                HasAttribute(type, UnionAttribute) || TracksTypeReferences(type) || HasAttribute(type, BoundedAttribute) ||
                TypeSwitch(type, "IncludeDerivedTypes"))
                diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, type, type.Name,
                    "use a concrete non-generic message without inheritance, Union, reference tracking or LuminPackBounded.");
            var fields = new List<ProtobufField>();
            var numbers = new HashSet<uint>();
            foreach (ISymbol member in members)
            {
                if (Order(member) is not uint number || number is 0 or > 536870911 or >= 19000 and <= 19999)
                {
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name,
                        "specify [LuminPackOrder(n)] with a field number from 1 to 536870911, excluding 19000 through 19999.");
                    continue;
                }
                if (!numbers.Add(number))
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "duplicate Protobuf field number.");
                if (HasAttribute(member, CompressAttribute) || HasAttribute(member, PackableObjectAttribute))
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "Protobuf fields cannot use custom framing or compression.");
                int encoding = 0;
                bool? packed = null;
                bool optional = false;
                foreach (var option in member.GetAttributes().First(a => a.AttributeClass?.ToDisplayString() == OrderAttribute).NamedArguments)
                {
                    if (option.Key == "ProtobufEncoding" && option.Value.Value is byte format)
                        encoding = format;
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
                if (key != null && keyKind is not (ProtobufKind.Int32 or ProtobufKind.Int64 or ProtobufKind.UInt32 or
                    ProtobufKind.UInt64 or ProtobufKind.Bool or ProtobufKind.String))
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "use an integer, Boolean or string map key.");
                ProtobufKind kind = (encoding, ProtobufScalar(item)) switch
                {
                    (0, var scalar) => scalar,
                    (1, ProtobufKind.Int32) => ProtobufKind.SInt32,
                    (1, ProtobufKind.Int64) => ProtobufKind.SInt64,
                    (2, ProtobufKind.Int32 or ProtobufKind.UInt32) => ProtobufKind.Fixed32,
                    (2, ProtobufKind.Int64 or ProtobufKind.UInt64) => ProtobufKind.Fixed64,
                    _ => ProtobufKind.Invalid,
                };
                if (kind == ProtobufKind.Invalid)
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name,
                        "unsupported type or integer encoding. Nested messages must also declare GeneratorType.Protobuf.");
                bool packable = cardinality is ProtobufCardinality.Array or ProtobufCardinality.List &&
                    kind is not (ProtobufKind.String or ProtobufKind.Bytes or ProtobufKind.Message or ProtobufKind.Struct);
                if (packed.HasValue && !packable)
                    diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "ProtobufPacked requires repeated scalar values.");
                if (optional)
                {
                    if (cardinality != ProtobufCardinality.Singular || kind is not (ProtobufKind.String or ProtobufKind.Bytes))
                        diagnostics.Add(DiagnosticDescriptors.InvalidProtobuf, member, member.Name, "ProtobufOptional requires a string or byte array.");
                    cardinality = ProtobufCardinality.Optional;
                }
                fields.Add(new ProtobufField(number, cardinality, item.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    kind, packed ?? packable, key?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), keyKind));
            }
            return fields.OrderBy(field => field.Number).ToArray();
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
