using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using LuminPack.SourceGenerator.Next.Diagnostics;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;
using LuminPack.SourceGenerator.Next.Rendering.Formatters;
using LuminPack.SourceGenerator.Next.Pipeline;

namespace LuminPack.SourceGenerator.Next.Rendering.Facade;

/// <summary>A concrete root published by Next that ordinary facade calls may bind to.</summary>
internal sealed class RootEntry
{
    /// <summary>The root identifier used by <c>Serialize_</c> and <c>Deserialize_</c> members.</summary>
    internal readonly string Readable;

    /// <summary>The profile substituted for calls that use the declared profile.</summary>
    internal readonly string DeclaredProfile;

    /// <summary>Whether binary roots are published.</summary>
    internal readonly bool Binary;

    /// <summary>Whether JSON roots are published.</summary>
    internal readonly bool Json;

    /// <summary>The shared owner whose static <c>Write</c> and <c>Read</c> operations the entries call, or null for a payload's own
    /// <c>Serialize_</c> and <c>Deserialize_</c> roots.</summary>
    internal readonly string? Owner;

    /// <summary>The profile substituted for calls without a profile when the payload declares none.</summary>
    internal const string DefaultProfile = "global::LuminPack.Option.LuminPackUtf16LengthOptions";

    /// <summary>The payload's own frozen input cap; null for a trusted payload, whose entries check no input size.</summary>
    /// <remarks>Shared owners keep the assembly cap through the generic dispatch selector.</remarks>
    internal readonly int? Limit;

    /// <summary>The strict profile that replaces the declared profile in JSON reads of an explicitly untrusted payload, or null.</summary>
    internal readonly string? JsonReadProfile;

    /// <summary>Whether the entry is a generic Union definition, whose closed uses always bind its generic roots.</summary>
    internal readonly bool GenericUnion;

    /// <summary>The root method stem, which differs from the entry name for a closed generic payload.</summary>
    internal readonly string RootName;

    /// <summary>The closed type arguments the generic roots take before the profile, each followed by ", ".</summary>
    internal readonly string RootArguments;

    /// <summary>Whether the payload's own roots publish its exact record measure.</summary>
    internal readonly bool Measured;

    /// <summary>The direct fields of a positional text record eligible for a retained write.</summary>
    internal readonly PayloadRenderModel? TextRecord;

    /// <summary>Whether a framework root reads under the assembly's frozen input policy.</summary>
    internal readonly bool CheckedFrameworkRead;

    private readonly bool _reuseNullableRectangle;

    /// <summary>Describes a published root.</summary>
    /// <param name="readable">The payload's readable name.</param>
    /// <param name="declaredProfile">The effective declaration profile.</param>
    /// <param name="binary">Whether binary roots are published.</param>
    /// <param name="json">Whether JSON roots are published.</param>
    /// <param name="owner">The shared formatter state owner, if any.</param>
    /// <param name="limit">The payload's frozen input cap.</param>
    /// <param name="jsonReadProfile">The payload's strict JSON profile, if any.</param>
    /// <param name="rootName">The named root's method suffix.</param>
    /// <param name="rootArguments">The root's closed type arguments before the profile.</param>
    /// <param name="genericUnion">Whether the entry describes an open Union definition.</param>
    /// <param name="measured">Whether the root has an exact record measurement.</param>
    /// <param name="checkedFrameworkRead">Whether the framework binary read has a checked entry.</param>
    /// <param name="reuseNullableRectangle">Whether the standalone span read can reuse fixed nullable storage.</param>
    /// <param name="textRecord">The eligible field layout for a retained text record.</param>
    internal RootEntry(string readable, string declaredProfile, bool binary, bool json, string? owner = null, int? limit = null,
        string? jsonReadProfile = null, string? rootName = null, string rootArguments = "", bool genericUnion = false, bool measured = false,
        bool checkedFrameworkRead = false, bool reuseNullableRectangle = false, PayloadRenderModel? textRecord = null)
    {
        CheckedFrameworkRead = checkedFrameworkRead;
        _reuseNullableRectangle = reuseNullableRectangle;
        Measured = measured;
        TextRecord = textRecord;
        GenericUnion = genericUnion;
        RootName = rootName ?? readable;
        RootArguments = rootArguments;
        Limit = limit;
        JsonReadProfile = jsonReadProfile;
        Owner = owner;
        Readable = readable;
        DeclaredProfile = declaredProfile;
        Binary = binary;
        Json = json;
    }

    /// <summary>Whether this entry can commit a fixed nullable block directly to the caller's standalone destination.</summary>
    /// <param name="api">The exact facade overload.</param>
    /// <returns>Whether to bind the dedicated rectangular reader.</returns>
    internal bool ReusesNullableRectangle(SerializerApi api) =>
        api == SerializerApi.DeserializeSpanRef && _reuseNullableRectangle && !CheckedFrameworkRead;
}

/// <summary>Binds each observed facade signature directly to its published static root.</summary>
internal static partial class InterceptorRenderer
{
    /// <summary>Renders only the intercepted signatures and their required document boundaries.</summary>
    /// <param name="calls">The bound facade calls.</param>
    /// <param name="snapshots">The independently retained binary snapshots.</param>
    /// <param name="roots">The published roots keyed by payload spelling, omitted for snapshot-only output.</param>
    /// <param name="il">Whether the installed IL postprocessor binds the calls.</param>
    /// <param name="requireCompleteBinaryInput">Whether binary document reads returning a value must consume all input.</param>
    /// <param name="strategies">Existing formatter operations, or null when the runtime lacks the contracts.</param>
    /// <param name="sources">Receives shared document operations and their concrete formatter bindings.</param>
    /// <returns>The interceptor source, or an empty string when no root binds.</returns>
    internal static string Render(IReadOnlyList<SerializerCallModel> calls, IReadOnlyList<BinarySnapshot> snapshots,
        RootCatalog? roots, bool il, bool requireCompleteBinaryInput,
        DocumentStrategies? strategies, List<GeneratedSource> sources)
    {
        var writer = new StringBuilder();
        var documentBodies = new Dictionary<(SerializerApi Api, EntryShape Shape, bool Measured), string>();
        var documents = strategies == null ? null : new DocumentFormatters(strategies);
        Dictionary<(string Payload, bool OpenProfile), int>? streamReaders = null;
        int index = 0;
        foreach (var group in calls.Where(call => call.Location.Length != 0)
            .GroupBy(call => (call.Api, call.Payload, call.OpenProfile, call.ExactArrayBufferWriter))
            .OrderBy(group => group.Key.Payload, StringComparer.Ordinal).ThenBy(group => group.Key.Api).ThenBy(group => group.Key.OpenProfile)
            .ThenBy(group => group.Key.ExactArrayBufferWriter))
        {
            SerializerCallModel call = group.First();
            if (roots?.Find(call) is not { } root || (call.Json ? !root.Json : !root.Binary))
                continue;
            if (index == 0)
                writer.Append(Header).Append(il ? StaticCall : InterceptsLocation).Append(FacadeOpen);
            foreach (string location in group.Select(item => item.Location).Distinct(StringComparer.Ordinal).OrderBy(item => item, StringComparer.Ordinal))
                writer.Append("        ").Append(location).Append('\n');
            string profile = call.OpenProfile ? "TLuminProfile" :
                call.Json && !call.Writes ? root.JsonReadProfile ?? root.DeclaredProfile : root.DeclaredProfile;
            // The ordinary stream read sorts before the compatibility overload for this payload.
            int sharedStreamRead = -1;
            if (call.Api == SerializerApi.DeserializeStream)
                (streamReaders ??= new()).Add((call.Payload, call.OpenProfile), index);
            else if (call.Api == SerializerApi.DeserializeStreamValue &&
                streamReaders != null && streamReaders.TryGetValue((call.Payload, call.OpenProfile), out int reader))
                sharedStreamRead = reader;
            Interceptor(writer, call, root, profile, index++, root.Owner == null ? root.Measured : roots.Measured.Contains(root.RootName),
                documentBodies, documents, requireCompleteBinaryInput, sharedStreamRead);
        }
        documents?.Publish(sources);
        if (snapshots.Count != 0)
        {
            if (index == 0)
            {
                writer.Append(Header);
                if (snapshots.Any(item => item.Location.Length != 0))
                    writer.Append(il ? StaticCall : InterceptsLocation);
                writer.Append(FacadeOpen);
            }
            Snapshots(writer, snapshots);
        }
        return writer.Length == 0 ? string.Empty : writer.Append("    }\n}\n").ToString();
    }

    private const string Header = @"// <auto-generated/>
#nullable enable annotations
#pragma warning disable CS0162, CS0168, CS0219, CS0436, CS0649, CS1591, CS9113
using global::System;
using global::System.Buffers;
using global::System.Runtime.CompilerServices;
using global::System.Runtime.InteropServices;
using global::System.Text;
using global::LuminPack.Core;
using global::LuminPack.Code;
using global::LuminPack.Option;
using global::LuminPack.Utility;
using LuminPackSerializer = global::LuminPack.LuminPackSerializer;
using LuminPackInputPolicy = global::LuminPack.Security.LuminPackInputPolicy;
using LuminPackExceptionHelper = global::LuminPack.Code.LuminPackExceptionHelper;
using ILuminPackOptions = global::LuminPack.Option.ILuminPackOptions;

";

    /// <summary>The compiler interception attribute, declared file-local as the compiler requires.</summary>
    private const string InterceptsLocation = @"namespace System.Runtime.CompilerServices
{
    [global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple = true)]
    file sealed class InterceptsLocationAttribute : global::System.Attribute
    {
        public InterceptsLocationAttribute(int version, string data) { }
    }
}

";

    /// <summary>The build-only mapping attribute the installed IL rewriter consumes and removes.</summary>
    private const string StaticCall = @"namespace LuminPack.Generated
{
    [global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple = true)]
    internal sealed class StaticCallAttribute : global::System.Attribute
    {
        public StaticCallAttribute(string key, int profileArgument) { }
    }
}

";

    private const string FacadeOpen = @"namespace LuminPack
{
    public static partial class LuminPackSerializer
    {
";

    /// <summary>Applies the root's input boundary: a frozen cap, the shared assembly selector, or no check for a trusted payload.</summary>
    /// <param name="text">The entry template.</param>
    /// <param name="type">The payload spelling.</param>
    /// <param name="root">The published root.</param>
    /// <returns>The template with its input checks resolved.</returns>
    private static string Limits(string text, string type, RootEntry root)
    {
        // A stream read stages at most the frozen cap; a trusted payload keeps the assembly selector there, as the original
        // concrete facade only replaced that argument under an input policy.
        if (text.IndexOf("%STREAMLIMIT%", StringComparison.Ordinal) >= 0)
        {
            text = text.Replace("%STREAMLIMIT%", root.Owner == null && root.Limit is { } streamLimit
                ? streamLimit.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : "LuminPackSerializer.FormatterDispatch.LuminPackInputLimit<" + type + ">()");
        }
        if (text.IndexOf("%LIMIT", StringComparison.Ordinal) < 0)
            return text;
        string? limit = root.Owner != null
            ? "LuminPackSerializer.FormatterDispatch.LuminPackInputLimit<" + type + ">()"
            : root.Limit?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (limit == null)
        {
            // A transcoder still needs an input limit argument when the standalone checks are omitted.
            return string.Join("\n", text.Split('\n').Where(line => line.IndexOf("%LIMIT%", StringComparison.Ordinal) < 0))
                .Replace("%LIMIT_VALUE%", "int.MaxValue");
        }
        return text.Replace("%LIMIT%", limit).Replace("%LIMIT_VALUE%", limit);
    }

    /// <summary>Writes an interceptor with the facade signature and its root invocation.</summary>
    /// <param name="w">The interceptor source.</param>
    /// <param name="bound">The bound facade signature and payload facts.</param>
    /// <param name="root">The published root.</param>
    /// <param name="profile">The concrete or forwarded profile.</param>
    /// <param name="index">The unique interceptor index.</param>
    /// <param name="measured">Whether the root has an exact record measurement.</param>
    /// <param name="documents">The shared binary and JSON document entry points.</param>
    /// <param name="documentBodies">The document templates already assembled for this publication.</param>
    /// <param name="requireCompleteBinaryInput">Whether binary document reads returning a value must consume all input.</param>
    /// <param name="sharedStreamRead">The already emitted ordinary stream reader, or minus one.</param>
    private static void Interceptor(StringBuilder w, SerializerCallModel bound, RootEntry root, string profile, int index, bool measured,
        Dictionary<(SerializerApi Api, EntryShape Shape, bool Measured), string> documentBodies, DocumentFormatters? documents, bool requireCompleteBinaryInput,
        int sharedStreamRead)
    {
        SerializerApi api = bound.Api;
        string type = bound.Payload;
        string signature = Signature(api, type, InterceptorName(bound, root, index));
        bool stream = sharedStreamRead < 0 && api is SerializerApi.SerializeStream or SerializerApi.DeserializeStream or SerializerApi.DeserializeStreamValue;
        if (!stream)
            w.Append("        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n");
        w.Append("        internal static ");
        if (stream)
            w.Append("async ");
        w.Append(signature).Append('\n');
        if (bound.OpenProfile)
            w.Append("            where TLuminProfile : struct, ILuminPackOptions\n");

        if (sharedStreamRead >= 0)
        {
            w.Append("            => ").Append(InterceptorName(bound, root, sharedStreamRead)).Append("(stream, cancellationToken);\n\n");
            return;
        }

        string target = Target(bound, root, profile);
        if (api is SerializerApi.SerializeWriter or SerializerApi.DeserializeReader or SerializerApi.SerializeJsonWriter or SerializerApi.DeserializeJsonReader)
        {
            w.Append("            => ").Append(target).Append(bound.Writes ? "(ref state, in value);\n\n" : "(ref state, ref value);\n\n");
            return;
        }

        bool binaryShape = api is SerializerApi.SerializeArray or SerializerApi.SerializeBuffer or SerializerApi.DeserializeSpan or SerializerApi.DeserializeSpanRef or
            SerializerApi.DeserializeStream or SerializerApi.DeserializeStreamValue;
        var bodyKey = (Api: api, Shape: binaryShape ? bound.Shape : EntryShape.Pooled, Measured: binaryShape && measured);
        // Fixed UTF-16 length writers only apply to the matching profile. Reads still follow the formatter graph.
        if (api == SerializerApi.SerializeArray && profile != RootEntry.DefaultProfile &&
            bodyKey.Shape.Kind is EntryKind.CompoundDirect or EntryKind.StringSequenceRecord or EntryKind.ImmutableStringArrayRecord or
                EntryKind.StringBagRecord or EntryKind.StringQueueRecord or EntryKind.StringBlockingRecord or
                EntryKind.StringMapRecord)
            bodyKey = (api, EntryShape.Pooled, false);
        if (api == SerializerApi.SerializeArray && bodyKey.Shape.AllocatesText && profile != RootEntry.DefaultProfile)
            bodyKey = (api, new EntryShape(bodyKey.Shape.Kind), measured);
        if (api == SerializerApi.SerializeBuffer && profile != RootEntry.DefaultProfile &&
            bodyKey.Shape.Kind is EntryKind.RootString or EntryKind.RootUri or EntryKind.RootCulture or EntryKind.LazyString)
            bodyKey = (api, EntryShape.Pooled, false);
        if (root.CheckedFrameworkRead && bodyKey.Shape.NativeNullableRead &&
            api is SerializerApi.DeserializeSpan or SerializerApi.DeserializeSpanRef)
            bodyKey = (api, new EntryShape(EntryKind.Pooled, statelessRead: true), false);
        // A retained text body names this type's fields. The shared template key only knows the entry shape.
        string? body;
        if (api == SerializerApi.SerializeBuffer && profile == RootEntry.DefaultProfile &&
            bodyKey.Shape.RetainedDirect && bodyKey.Shape.NullObject && root.TextRecord != null)
            body = DocumentBody(api, bodyKey.Shape, measured, requireCompleteBinaryInput, root.TextRecord);
        else if (!documentBodies.TryGetValue(bodyKey, out body))
        {
            body = DocumentBody(bodyKey.Api, bodyKey.Shape, bodyKey.Measured, requireCompleteBinaryInput);
            documentBodies.Add(bodyKey, body);
        }
        if (documents?.TryWrite(w, bound, root, profile, bodyKey.Shape, body) == true)
            return;
        string measure = "LuminPackSerializer.MeasureRecord_" + root.RootName + "<" + root.RootArguments + profile + ">";
        string? checkedScalar = root.CheckedFrameworkRead ? type switch
        {
            "bool" => "ReadBoolean",
            "global::System.DateOnly" => "ReadDateOnly",
            "global::System.TimeOnly" => "ReadTimeOnly",
            _ => null,
        } : null;
        AppendBody(w, Limits(body, type, root), type, profile, measure, target, root.RootName, checkedScalar);
        w.Append('\n');
    }

    /// <summary>Spells an intercepted entry or its generated call target.</summary>
    /// <param name="bound">The serializer overload and profile form.</param>
    /// <param name="root">The published payload root.</param>
    /// <param name="index">The assigned interceptor number.</param>
    /// <returns>The method name including type arguments for an explicit profile.</returns>
    private static string InterceptorName(SerializerCallModel bound, RootEntry root, int index) =>
        (bound.Json ? "LuminInterceptJson_" : "LuminIntercept_") + root.Readable + "_" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) +
        (bound.OpenProfile ? "<T, TLuminProfile>" : string.Empty);

    /// <summary>Resolves the exact operation, including the document-owned JSON token boundary.</summary>
    /// <param name="bound">The bound facade overload.</param>
    /// <param name="root">The published root.</param>
    /// <param name="profile">The effective options type.</param>
    /// <returns>The exact static root invocation target.</returns>
    private static string Target(SerializerCallModel bound, RootEntry root, string profile)
    {
        string operation = bound.Writes ? "Serialize" : "Deserialize";
        if (bound.Json)
            operation += "Json";
        string target = root.Owner != null
            ? root.Owner + (bound.Writes ? ".Write" : ".Read") + "<" + profile + ">"
            : "LuminPackSerializer." + operation + "_" + root.RootName + "<" + root.RootArguments + profile + ">";
        if (root.ReusesNullableRectangle(bound.Api))
            return "LuminPackSerializer.LuminRoots_" + root.Readable + ".ReadReusableRectangle<" + profile + ">";
        if (root.CheckedFrameworkRead && !bound.Writes && !bound.Json)
            target = "LuminPackSerializer." + Emitters.InputRedirect.FrameworkHelper + ".Read_" + root.Readable + "<" + profile + ">";
        if (root.Owner != null && bound.Json && !bound.Writes && bound.Api != SerializerApi.DeserializeJsonReader)
            return "LuminPackSerializer.DeserializeJson_" + root.RootName + "<" + profile + ">";
        return target;
    }

    /// <summary>Spells a concrete interceptor or its corresponding generic document entry.</summary>
    /// <param name="api">The facade overload.</param>
    /// <param name="type">The payload type.</param>
    /// <param name="name">The generated method name and type parameters.</param>
    /// <returns>The return type, method name and parameters.</returns>
    private static string Signature(SerializerApi api, string type, string name)
    {
        string signature;
        switch (api)
        {
            case SerializerApi.SerializeStream:
                signature = "global::System.Threading.Tasks.ValueTask " + name + "(global::System.IO.Stream stream, " + type +
                    " value, global::System.Threading.CancellationToken cancellationToken)";
                break;
            case SerializerApi.DeserializeStream:
                signature = "global::System.Threading.Tasks.ValueTask<" + type + "> " + name +
                    "(global::System.IO.Stream stream, global::System.Threading.CancellationToken cancellationToken)";
                break;
            case SerializerApi.DeserializeStreamValue:
                // The value argument is a compatibility parameter: the result is deserialized independently.
                signature = "global::System.Threading.Tasks.ValueTask<" + type + "> " + name + "(global::System.IO.Stream stream, " + type +
                    " value, global::System.Threading.CancellationToken cancellationToken)";
                break;
            case SerializerApi.SerializeArray:
                signature = "byte[] " + name + "(in " + type + " value)";
                break;
            case SerializerApi.SerializeBufferWriter:
                signature = "void " + name + "(in " + type + " value, global::System.Buffers.IBufferWriter<byte> bufferWriter)";
                break;
            case SerializerApi.SerializeBuffer:
                signature = "void " + name + "(in " + type + " value, LuminBufferWriter writerBuffer)";
                break;
            case SerializerApi.DeserializeSpan:
                signature = type + " " + name + "(ReadOnlySpan<byte> buffer)";
                break;
            case SerializerApi.DeserializeSpanRef:
                signature = "int " + name + "(ReadOnlySpan<byte> buffer, ref " + type + " value)";
                break;
            case SerializerApi.DeserializeBuffer:
                signature = type + " " + name + "(LuminBufferWriter bufferWriter)";
                break;
            case SerializerApi.DeserializeBufferRef:
                signature = "int " + name + "(LuminBufferWriter bufferWriter, ref " + type + " value)";
                break;
            case SerializerApi.DeserializeSequenceRef:
                signature = "int " + name + "(global::System.Buffers.ReadOnlySequence<byte> buffer, ref " + type + " value)";
                break;
            case SerializerApi.DeserializeSequence:
                signature = type + " " + name + "(in global::System.Buffers.ReadOnlySequence<byte> buffer)";
                break;
            case SerializerApi.SerializeWriter:
                signature = "void " + name + "(ref LuminPackWriter state, scoped in " + type + " value)";
                break;
            case SerializerApi.DeserializeReader:
                signature = "void " + name + "(ref LuminPackReader state, scoped ref " + type + " value)";
                break;
            case SerializerApi.SerializeJsonWriter:
                signature = "void " + name + "(ref LuminPackJsonWriter state, scoped in " + type + " value)";
                break;
            case SerializerApi.DeserializeJsonReader:
                signature = "void " + name + "(ref LuminPackJsonReader state, scoped ref " + type + " value)";
                break;
            case SerializerApi.SerializeJsonString:
                signature = "string " + name + "(" + type + " value)";
                break;
            case SerializerApi.SerializeJsonBufferWriter:
                signature = "void " + name + "(" + type + " value, global::System.Buffers.IBufferWriter<byte> bufferWriter)";
                break;
            case SerializerApi.SerializeJsonBuffer:
                signature = "void " + name + "(" + type + " value, LuminBufferWriter writerBuffer)";
                break;
            case SerializerApi.DeserializeJsonString:
                signature = type + " " + name + "(string buffer)";
                break;
            case SerializerApi.DeserializeJsonElement:
                signature = type + " " + name + "(this global::LuminPack.LuminJsonElement element)";
                break;
            case SerializerApi.DeserializeJsonBytes:
                signature = type + " " + name + "(ReadOnlySpan<byte> buffer)";
                break;
            case SerializerApi.DeserializeJsonChars:
                signature = type + " " + name + "(ReadOnlySpan<char> buffer)";
                break;
            case SerializerApi.DeserializeJsonBuffer:
                signature = type + " " + name + "(LuminBufferWriter bufferWriter)";
                break;
            case SerializerApi.DeserializeJsonStringRef:
                signature = "int " + name + "(string buffer, ref " + type + " value)";
                break;
            case SerializerApi.DeserializeJsonBytesRef:
                signature = "int " + name + "(ReadOnlySpan<byte> buffer, ref " + type + " value)";
                break;
            case SerializerApi.DeserializeJsonCharsRef:
                signature = "int " + name + "(ReadOnlySpan<char> buffer, ref " + type + " value)";
                break;
            case SerializerApi.DeserializeJsonBufferRef:
                signature = "int " + name + "(LuminBufferWriter bufferWriter, ref " + type + " value)";
                break;
            default:
                LuminPackExceptionHelper.ThrowArgumentOutOfRange(nameof(api));
                return string.Empty;
        }
        return signature;
    }

    /// <summary>Writes the selected document body without materializing each substitution as a new body string.</summary>
    /// <param name="writer">The interceptor output.</param>
    /// <param name="body">The document template after applying input limits.</param>
    /// <param name="type">The closed payload spelling.</param>
    /// <param name="profile">The declared or forwarded profile.</param>
    /// <param name="measure">The exact record measurement call target.</param>
    /// <param name="target">The existing static read or write target.</param>
    /// <param name="rootName">The nested root's published suffix.</param>
    /// <param name="checkedScalar">The input-policy method for a validated direct load, if needed.</param>
    private static void AppendBody(StringBuilder writer, string body, string type, string profile, string measure, string target,
        string rootName, string? checkedScalar)
    {
        int start = 0;
        for (int marker = body.IndexOf('%'); marker >= 0; marker = body.IndexOf('%', start))
        {
            int end = body.IndexOf('%', marker + 1);
            if (end < 0)
                break;
            writer.Append(body, start, marker - start);
            switch (body.AsSpan(marker + 1, end - marker - 1))
            {
                case "TYPE":
                    writer.Append(type);
                    break;
                case "PROFILE":
                    writer.Append(profile);
                    break;
                case "MEASURE":
                    writer.Append(measure);
                    break;
                case "WRITE":
                    writer.Append(target).Append("(ref writer, in value);");
                    break;
                case "ALLOCATECOMPOUND":
                    writer.Append("LuminPackSerializer.AllocateCompound_").Append(rootName).Append("(in value)");
                    break;
                case "WRITEDIRECT":
                    writer.Append("LuminPackSerializer.WriteExact_").Append(rootName).Append("(ref writer, in directValue);");
                    break;
                case "FALLBACKWRITE":
                    writer.Append(target).Append("(ref fallbackWriter, in value);");
                    break;
                case "READ":
                    writer.Append(target).Append("(ref reader, ref value);");
                    break;
                case "RAWREAD":
                    if (checkedScalar == null)
                        writer.Append("LuminPackReader.ReadComplete(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(buffer), ref value)");
                    else
                        writer.Append("LuminPackInputPolicy.").Append(checkedScalar).Append("(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(buffer), out value)");
                    break;
                default:
                    writer.Append(body, marker, end - marker + 1);
                    break;
            }
            start = end + 1;
        }
        writer.Append(body, start, body.Length - start);
    }

    /// <summary>Selects the established document boundary and combines it with the required return shape.</summary>
    /// <param name="api">The intercepted facade overload.</param>
    /// <param name="shape">The payload's specialized binary entry form.</param>
    /// <param name="measured">Whether the root publishes its record measure.</param>
    /// <param name="requireCompleteBinaryInput">Whether binary document reads returning a value must consume all input.</param>
    /// <param name="textRecord">The field layout for a retained text write, when eligible.</param>
    /// <returns>The interceptor body template.</returns>
    private static string DocumentBody(SerializerApi api, EntryShape shape, bool measured, bool requireCompleteBinaryInput,
        PayloadRenderModel? textRecord = null)
    {
        string binaryRead = BinarySpanRead;
        if (api is SerializerApi.DeserializeSpan or SerializerApi.DeserializeSpanRef or SerializerApi.DeserializeStream or SerializerApi.DeserializeStreamValue)
        {
            if (shape.Kind == EntryKind.RawScalar)
                binaryRead = RawRead;
            else if (shape.NativeNullableRead && api is SerializerApi.DeserializeSpan or SerializerApi.DeserializeSpanRef)
                binaryRead = NativeNullableRead.Replace("%ELEMENT%", shape.Element!) + "\n" +
                    "                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]\n" +
                    LocalRead("ReadNullableSlow", "ReadOnlySpan<byte>", StatelessRead.Replace("%ENUMCHECK%", string.Empty));
            else if (shape.Kind == EntryKind.FixedTimestamp && shape.StatelessRead &&
                api is SerializerApi.DeserializeSpan or SerializerApi.DeserializeSpanRef)
                binaryRead = TimestampRead.Replace("%WIDTH%", shape.Width!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            else if (shape.StatelessRead)
                binaryRead = shape.Kind == EntryKind.FixedEnum ? StatelessRead.Replace("%ENUMCHECK%", EnumCheck) : StatelessRead.Replace("%ENUMCHECK%", string.Empty);
        }
        if (shape.OutlineNonNullRead && api is SerializerApi.DeserializeSpan or SerializerApi.DeserializeSpanRef)
        {
            binaryRead = NullObjectSpanRead + "\n" +
                "                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]\n" +
                LocalRead("ReadNonNull", "ReadOnlySpan<byte>", binaryRead);
        }
        binaryRead = BinarySpanInputCheck + binaryRead;
        string statements = api switch
        {
            SerializerApi.SerializeArray => AllocatingWrite(shape, measured),
            SerializerApi.SerializeBufferWriter => BinaryBufferWriter,
            SerializerApi.SerializeBuffer => RetainedWrite(shape, textRecord),
            SerializerApi.SerializeStream => StreamWrite,
            SerializerApi.DeserializeSpan => ReturnValue(binaryRead, "buffer", requireComplete: requireCompleteBinaryInput),
            SerializerApi.DeserializeSpanRef => binaryRead,
            SerializerApi.DeserializeSequenceRef => SequenceRead,
            SerializerApi.DeserializeSequence => ReturnValue(SequenceRead, "buffer", "global::System.Buffers.ReadOnlySequence<byte>", requireCompleteBinaryInput),
            SerializerApi.DeserializeBuffer => ReturnValue(BinaryBufferRead, "bufferWriter", requireComplete: requireCompleteBinaryInput),
            SerializerApi.DeserializeBufferRef => BinaryBufferRead,
            SerializerApi.DeserializeStream or SerializerApi.DeserializeStreamValue => StreamRead +
                ReturnValue(binaryRead, "data.Span", requireComplete: requireCompleteBinaryInput),
            SerializerApi.SerializeJsonString => JsonStringWrite,
            SerializerApi.SerializeJsonBufferWriter => JsonBufferWriter,
            SerializerApi.SerializeJsonBuffer => JsonBufferWrite,
            SerializerApi.DeserializeJsonElement => JsonElementRead + LocalRead("ReadBytes", "ReadOnlySpan<byte>", JsonSpanRead),
            SerializerApi.DeserializeJsonBytes => ReturnValue(JsonSpanRead, "buffer"),
            SerializerApi.DeserializeJsonChars => ReturnValue(JsonCharacters(), "buffer", "ReadOnlySpan<char>"),
            SerializerApi.DeserializeJsonString => StringCheck + ReturnValue(JsonCharacters(), "buffer.AsSpan()", "ReadOnlySpan<char>"),
            SerializerApi.DeserializeJsonBuffer => ReturnValue(JsonBufferRead, "bufferWriter"),
            SerializerApi.DeserializeJsonBytesRef => JsonSpanRead,
            SerializerApi.DeserializeJsonCharsRef => JsonCharacters(),
            SerializerApi.DeserializeJsonStringRef => StringCheck + "                return ReadCharacters(buffer.AsSpan(), ref value);\n\n" +
                LocalRead("ReadCharacters", "ReadOnlySpan<char>", JsonCharacters()),
            SerializerApi.DeserializeJsonBufferRef => JsonBufferRead,
            _ => LuminPackExceptionHelper.ThrowArgumentOutOfRange<string>(nameof(api)),
        };
        using var body = new PooledTextBuffer(statements.Length + 24);
        body.Append("        {\n");
        for (int start = 0; start < statements.Length;)
        {
            int end = statements.IndexOf('\n', start) + 1;
            int indent = end - start > 4 && statements[start] == ' ' ? 4 : 0;
            body.Append(statements, start + indent, end - start - indent);
            start = end;
        }
        body.Append("        }\n");
        return body.ToString();
    }

    /// <summary>Creates a local read function with the original input boundary and ref semantics.</summary>
    /// <param name="name">The local function name.</param>
    /// <param name="input">The local function's input type.</param>
    /// <param name="body">The statements of the read operation.</param>
    /// <returns>The local function source.</returns>
    private static string LocalRead(string name, string input, string body) =>
        "                static int " + name + "(" + input + " buffer, ref %TYPE% value)\n                {\n" +
        Indent(body) + "                }\n";

    /// <summary>Wraps the existing ref read in the return-value form of the facade.</summary>
    /// <param name="body">The established ref read boundary.</param>
    /// <param name="buffer">The input expression.</param>
    /// <param name="input">The local function's input type when inference is unavailable.</param>
    /// <param name="requireComplete">Whether this binary document must consume the complete input.</param>
    /// <returns>The statements of the return-value read.</returns>
    private static string ReturnValue(string body, string buffer, string? input = null, bool requireComplete = false)
    {
        bool retained = buffer == "bufferWriter";
        string read = "ReadValue(" + buffer + ", ref result)";
        if (requireComplete)
            read = "CheckCompleteBinaryInput(" + read + ", " + buffer + (retained ? ".GetSpan()" : string.Empty) + ".Length)";
        return "                %TYPE% result = default!;\n                " + read + ";\n                return result;\n\n" +
            LocalRead("ReadValue", input ?? (retained ? "LuminBufferWriter" : "ReadOnlySpan<byte>"),
                retained ? body.Replace("bufferWriter", "buffer") : body);
    }

    /// <summary>Converts UTF-16 characters when necessary and passes the resulting bytes to the JSON document reader.</summary>
    /// <returns>The character read boundary and its local byte reader.</returns>
    private static string JsonCharacters() => JsonCharacterRead + "\n" +
        LocalRead("ReadUtf8", "ReadOnlySpan<char>", JsonTranscodedRead) + "\n" +
        LocalRead("ReadBytes", "ReadOnlySpan<byte>", JsonSpanRead);

    /// <summary>Indents a template when it moves into a local function or try block.</summary>
    /// <param name="body">The original template statements.</param>
    /// <param name="padding">The indentation to add before each line.</param>
    /// <returns>The indented statements.</returns>
    private static string Indent(string body, string padding = "    ") =>
        padding + body.TrimEnd('\n').Replace("\n", "\n" + padding) + "\n";

    /// <summary>Selects the established allocating binary write for one closed payload shape.</summary>
    /// <param name="shape">The normalized entry form.</param>
    /// <param name="measured">Whether the record measure is published.</param>
    /// <returns>The write statements.</returns>
    private static string AllocatingWrite(EntryShape shape, bool measured)
    {
        if (shape.Kind == EntryKind.CompoundDirect && shape.AllocatesText && measured)
            return "                return %ALLOCATECOMPOUND%;\n";
        if (shape.AllocatesText && shape.Kind != EntryKind.CompoundDirect)
            return AllocatingTextWrite(shape.Kind);
        if (shape.Kind == EntryKind.RawScalar)
            return RawWrite;
        if (shape.Kind is EntryKind.RawBagRecord or EntryKind.RawQueueRecord or EntryKind.RawBlockingRecord or
            EntryKind.RawStackRecord or EntryKind.RawImmutableRecord or
            EntryKind.StringSequenceRecord or EntryKind.ImmutableStringArrayRecord or EntryKind.StringBagRecord or
            EntryKind.StringQueueRecord or EntryKind.StringBlockingRecord or EntryKind.StringMapRecord)
        {
            string family = shape.Kind switch
            {
                EntryKind.RawBagRecord => "Bag",
                EntryKind.RawQueueRecord => "Queue",
                EntryKind.RawBlockingRecord => "Blocking",
                EntryKind.RawStackRecord => "Stack",
                EntryKind.StringSequenceRecord or EntryKind.ImmutableStringArrayRecord => "StringSequence",
                EntryKind.StringBagRecord => "StringBag",
                EntryKind.StringQueueRecord => "StringQueue",
                EntryKind.StringBlockingRecord => "StringBlocking",
                EntryKind.StringMapRecord => "StringMap",
                _ => "Immutable",
            };
            string argument = shape.Kind == EntryKind.ImmutableStringArrayRecord ?
                "global::System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsArray(value)" : "value";
            return "                if (global::LuminPack.Code.LuminPackCollectionAccess.TryAllocate" + family +
                "Record(" + argument + ") is { } record) return record;\n" +
                "                return Write" + family + "Slow(in value);\n\n                [MethodImpl(MethodImplOptions.NoInlining)]\n" +
                "                static byte[] Write" + family + "Slow(in %TYPE% value)\n                {\n" + Indent(PooledWrite) + "                }\n";
        }
        if (shape.Kind == EntryKind.RawWrapper)
            return RawWrapperWrite.Replace("%ELEMENT%", shape.Element!) + Indent(PooledWrite) + "                }\n";
        if (shape.Kind == EntryKind.RawSequence && shape.RetainedDirect)
            return RawSequenceWrite.Replace("%ELEMENT%", shape.Element!);
        if (shape.Kind is EntryKind.RawList or EntryKind.RawMemory or EntryKind.RawSegment or EntryKind.RawImmutableArray)
            return RawSpanWrite(shape);
        if (FixedRoot(shape) is { } fixedRoot)
        {
            if (shape.Kind is not (EntryKind.RawArray or EntryKind.RawRectangle or EntryKind.BigInteger or EntryKind.BigIntegerWithInt128 or EntryKind.BitArray))
                return fixedRoot.Prepare + "                var buffer = new byte[length];\n" +
                    "                ref byte destination = ref global::System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(buffer);\n" +
                    fixedRoot.Store + "                return buffer;\n";
            return fixedRoot.Prepare +
                "                var buffer = global::LuminPack.Code.LuminPackMarshal.AllocateUninitializedArray<byte>(length);\n" +
                "                ref byte destination = ref global::System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(buffer);\n" +
                fixedRoot.Store + "                return buffer;\n";
        }
        if (shape.Kind == EntryKind.FixedObjectArray)
            return FixedObjectArrayWrite.Replace("%ELEMENTOWNER%", FixedObjectOwner(shape.Element!)) + "\n" +
                "                [MethodImpl(MethodImplOptions.NoInlining)]\n" +
                "                static byte[] WriteOversized(in %TYPE% value)\n                {\n" + Indent(PooledWrite) + "                }\n";
        if (shape.Kind is EntryKind.TimeZoneSnapshot or EntryKind.TimeZoneCatalog)
        {
            const string cache = "global::LuminPack.Code.LuminPackTimeZoneInfoCache";
            bool catalog = shape.Kind == EntryKind.TimeZoneCatalog;
            return TimeZoneSnapshotWrite.Replace("%TIMEZONE_TEXT%", catalog ? cache + ".GetBinaryText(value, out byte marker)" :
                    "value is null ? null : " + cache + ".GetText(value)")
                .Replace("%TIMEZONE_MARKER%", catalog ? "marker, " : string.Empty) + PooledWrite;
        }
        if (shape.Kind == EntryKind.PackedPriorityQueue)
            return PackedPriorityQueueWrite + PooledWrite;
        if (shape.Kind is EntryKind.ExactList or EntryKind.ExactCapturedList or
            EntryKind.ExactHashSet or EntryKind.ExactSmallHashSet)
            return ExactInterfaceWrite(shape);
        string? size = shape.Kind switch
        {
            EntryKind.FixedEnum => "                int directLength = global::System.Runtime.CompilerServices.Unsafe.SizeOf<%TYPE%>();\n",
            EntryKind.NullableDirect => "                int directLength = value.HasValue ? 1 + " +
                (shape.Width?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + shape.Element + ">()") + " : 1;\n",
            EntryKind.FixedWidthRecord => "                int directLength = " + shape.Width!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";\n",
            EntryKind.RawSequence => "                int directLength = checked(sizeof(int) + checked((int)value.Length) * global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + shape.Element + ">());\n",
            EntryKind.FixedRecord or EntryKind.FixedVersionedRecord or EntryKind.DirectRecord or EntryKind.RootString or EntryKind.RootUri or EntryKind.RootCulture
                when measured => MeasureRecord,
            EntryKind.CompoundDirect when measured => MeasureRecord,
            _ => null,
        };
        if (size == null)
            return shape.NullObject
                ? "                if (value is null) return new byte[] { LuminPackCode.NullObject };\n" +
                    "                return WriteNonNull(in value);\n\n" +
                    "                [MethodImpl(MethodImplOptions.NoInlining)]\n" +
                    "                static byte[] WriteNonNull(in %TYPE% value)\n                {\n" + Indent(PooledWrite) + "                }\n"
                : PooledWrite;
        if (shape.Kind == EntryKind.FixedVersionedRecord)
            return size + DirectVersionedWrite;
        bool exact = shape.Kind is EntryKind.FixedEnum or EntryKind.NullableDirect or EntryKind.FixedRecord or EntryKind.FixedWidthRecord;
        if (shape.Kind == EntryKind.CompoundDirect)
            return size + "                var directBuffer = global::LuminPack.Code.LuminPackMarshal.AllocateUninitializedArray<byte>(directLength);\n" +
                DirectWrite.Replace("%WRITE%", "%WRITEDIRECT%") + "                return directBuffer;\n";
        return size + (exact ? "                var directBuffer = new byte[directLength];\n" :
            "                var directBuffer = global::LuminPack.Code.LuminPackMarshal.AllocateUninitializedArray<byte>(directLength);\n") +
            DirectWrite + (exact ? "                return directBuffer;\n" : MeasuredFallback);
    }

    /// <summary>Captures a nullable string or one BCL object's single text member for an allocating UTF-16 write.</summary>
    /// <param name="kind">The closed root with the default built-in text profile.</param>
    /// <returns>The complete write statements.</returns>
    private static string AllocatingTextWrite(EntryKind kind)
    {
        const string allocate = "                return LuminPackWriter.AllocateUtf16Record(";
        if (kind == EntryKind.RootString)
            return allocate + "value, null);\n";

        const string present = "                if (value is null) return new byte[] { LuminPackCode.NullObject };\n";
        const string cache = "global::LuminPack.Code.LuminPackTimeZoneInfoCache";
        if (kind == EntryKind.TimeZoneCatalog)
            return present + "                string? snapshot = " + cache + ".GetBinaryText(value, out byte marker);\n" +
                allocate + "snapshot, marker);\n";
        if (kind == EntryKind.TimeZoneSnapshot)
            return present + allocate + cache + ".GetText(value), 0);\n";
        if (kind == EntryKind.RootUri)
            return present + allocate + "value.OriginalString, 0);\n";

        bool lazy = kind == EntryKind.LazyString;
        string guard = lazy ? "value.IsValueCreated" : "value.GetType() == typeof(global::System.Globalization.CultureInfo)";
        return present + "                if (" + guard + ")\n    " + allocate + (lazy ? "value.Value" : "value.Name") + ", 0);\n" +
            "                return WriteOther(in value);\n\n" +
            "                [MethodImpl(MethodImplOptions.NoInlining)]\n" +
            "                static byte[] WriteOther(in %TYPE% value)\n                {\n" + Indent(PooledWrite) + "                }\n";
    }

    /// <summary>Returns the generated payload root that owns the proven fixed stores.</summary>
    /// <param name="element">The published payload suffix.</param>
    /// <returns>The qualified fixed object owner.</returns>
    private static string FixedObjectOwner(string element) => "LuminPackSerializer.LuminRoots_" + element;

    /// <summary>Describes the bound and address-only stores of a fixed wire record.</summary>
    /// <param name="shape">The analyzed root contract.</param>
    /// <returns>The generated bound and stores, or null for a variable/stateful root.</returns>
    private static (string Prepare, string Store)? FixedRoot(EntryShape shape)
    {
        switch (shape.Kind)
        {
            case EntryKind.RawScalar:
            case EntryKind.FixedEnum:
                return ("                int length = global::System.Runtime.CompilerServices.Unsafe.SizeOf<%TYPE%>();\n",
                    "                LuminPackWriter.Write(ref destination, in value);\n");
            case EntryKind.NullableDirect when shape.Width == null && shape.RetainedDirect:
                return ("                bool present = value.HasValue;\n" +
                    "                int length = present ? 1 + global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + shape.Element + ">() : 1;\n",
                    "                if (present) LuminPackWriter.Write(ref global::System.Runtime.CompilerServices.Unsafe.Add(ref destination, 1), in global::System.Nullable.GetValueRefOrDefaultRef(in value));\n" +
                    "                destination = present ? (byte)0 : LuminPackCode.NullObject;\n");
            case EntryKind.FixedTimestamp:
                return ("                int length = " + shape.Width!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";\n",
                    "                global::LuminPack.Code.LuminPackDateTimeOffset.WriteReserved(ref destination, value);\n");
            case EntryKind.FixedObject:
            case EntryKind.FixedVersion:
                string owner = shape.Kind == EntryKind.FixedObject ? FixedObjectOwner(shape.Element!) : "LuminPackSerializer";
                string width = shape.Kind == EntryKind.FixedObject ? owner + ".FixedRootWidth()" : "17";
                string write = shape.Kind == EntryKind.FixedObject ? "WriteFixedRoot" : "WriteFixedRoot_Version";
                return ("                var record = value;\n                int length = record is null ? 1 : " + width + ";\n",
                    "                if (record is null) destination = LuminPackCode.NullObject;\n" +
                    "                else " + owner + "." + write + "(ref destination, record);\n");
            case EntryKind.BitArray:
                return ("                var bits = value;\n" +
                    "                int bitCount = bits?.Length ?? -1;\n" +
                    "                int length = sizeof(int) + ((bitCount < 0 ? 0 : (int)(((uint)bitCount + 31) >> 5)) * sizeof(int));\n",
                    "                global::LuminPack.Code.LuminPackCollectionAccess.WriteReservedBitArray(ref destination, bits, bitCount);\n");
            case EntryKind.BigIntegerWithInt128:
            {
                using var body = new CodeWriter(0);
                BigIntegerOwnerFile.WritePayload(body,
                    "global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref global::System.Runtime.CompilerServices.Unsafe.Add(ref destination, sizeof(int)), byteCount)");
                return ("                " + BigIntegerOwnerFile.SignedByteCount + "\n" +
                    "                int length = checked(sizeof(int) + byteCount);\n",
                    "                LuminPackWriter.Write(ref destination, byteCount);\n" +
                    Indent(body.Text.Replace("\r\n", "\n"), "                "));
            }
            case EntryKind.BigInteger:
                return ("                int byteCount = value.GetByteCount();\n" +
                    "                int length = checked(sizeof(int) + byteCount);\n",
                    "                LuminPackWriter.Write(ref destination, byteCount);\n" +
                    "                value.TryWriteBytes(global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref global::System.Runtime.CompilerServices.Unsafe.Add(ref destination, sizeof(int)), byteCount), out _);\n");
            case EntryKind.RawRectangle:
                return RawRectangle(shape);
            case EntryKind.RawArray:
                return ("                var items = value;\n" +
                    "                int length = LuminPackWriter.SpanRecordBound<" + shape.Element + ">(items is null, items?.Length ?? 0);\n",
                    "                LuminPackWriter.WriteReservedSpan<" + shape.Element + ">(ref destination, items is null, items);\n");
            default:
                return null;
        }
    }

    /// <summary>Reserves the fixed dimensions and count with the rectangular array's native payload.</summary>
    /// <param name="shape">The native element and width of the marker, dimensions and count.</param>
    /// <returns>Validation and storage for both allocating and retained roots.</returns>
    private static (string Prepare, string Store) RawRectangle(EntryShape shape)
    {
        const string memory = "global::System.Runtime.CompilerServices.Unsafe";
        int header = shape.Width!.Value;
        int rank = (header - 1) / sizeof(int) - 1;
        var axes = Enumerable.Range(0, rank).Select(axis => axis.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string bounds = string.Join(" || ", axes.Select(axis => "items.GetLowerBound(" + axis + ") != 0"));
        string dimensions = string.Concat(axes.Select(axis =>
            "                    LuminPackWriter.Write(ref " + memory + ".Add(ref destination, 1 + sizeof(int) * " + axis + "), items.GetLength(" + axis + "));\n"));
        string size = header.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return ("                var items = value;\n" +
            "                if (items is not null && (" + bounds + "))\n" +
            "                    global::LuminPack.Code.LuminPackExceptionHelper.ThrowNotSupportedException(\"Binary multidimensional arrays require zero lower bounds.\");\n" +
            "                int length = items is null ? 1 : checked(" + size + " + items.Length * " + memory + ".SizeOf<" + shape.Element + ">());\n",
            "                if (items is null) destination = LuminPackCode.NullObject;\n" +
            "                else\n                {\n" +
            "                    destination = 0;\n" + dimensions +
            "                    LuminPackWriter.Write(ref " + memory + ".Add(ref destination, " + size + " - sizeof(int)), items.Length);\n" +
            "                    if (items.Length != 0)\n" +
            "                        global::LuminPack.Code.LuminPackMarshal.CopyBlockUnaligned(ref " + memory + ".Add(ref destination, " + size + "),\n" +
            "                            ref global::LuminPack.Code.LuminPackMarshal.DangerousGetArrayDataReference<" + shape.Element + ">(items), (uint)(length - " + size + "));\n" +
            "                }\n");
    }

    /// <summary>Uses the existing retained window for state-free fixed records and bounded text roots.</summary>
    /// <param name="shape">The analyzed root contract.</param>
    /// <param name="textRecord">The direct text fields whose bounds and stores share the same snapshots.</param>
    /// <returns>The complete retained writer entry with its outlined original path.</returns>
    private static string RetainedWrite(EntryShape shape, PayloadRenderModel? textRecord)
    {
        if (!shape.RetainedDirect)
            return BinaryBufferWrite;
        string hot;
        if (textRecord != null)
            hot = Indent(BinaryEmitter.RetainedTextObject(textRecord), "                ");
        else if (shape.Kind is EntryKind.RawBag or EntryKind.RawBagRecord)
            hot = "                if (global::LuminPack.Code.LuminPackCollectionAccess.TryWriteRetainedBag(writerBuffer, value)) return;\n";
        else if (shape.Kind is EntryKind.RootString or EntryKind.RootUri or EntryKind.RootCulture or EntryKind.LazyString)
        {
            hot = shape.Kind switch
            {
                EntryKind.RootString => RetainedTextRoot,
                EntryKind.RootUri => RetainedTextObject.Replace("%TEXT%", "record.OriginalString").Replace("%EXACT%", string.Empty),
                EntryKind.LazyString => GuardedTextObject("record.Value", "!record.IsValueCreated"),
                _ => GuardedTextObject("record.Name", "record.GetType() != typeof(global::System.Globalization.CultureInfo)"),
            };
        }
        else if (FixedRoot(shape) is { } fixedRoot)
        {
            hot = "                if (writerBuffer is not null)\n                {\n" + Indent(fixedRoot.Prepare) +
                "                    ref byte destination = ref writerBuffer.TryBeginFixedRoot(length);\n" +
                "                    if (!global::System.Runtime.CompilerServices.Unsafe.IsNullRef(ref destination))\n                    {\n" + Indent(Indent(fixedRoot.Store)) +
                "                        writerBuffer.CompleteWrite(length);\n                        return;\n                    }\n                }\n";
        }
        else if (shape.Kind == EntryKind.FixedWidthRecord && shape.Element != null)
            hot = RetainedFixedStorage.Replace("%OWNER%", FixedObjectOwner(shape.Element)).Replace("%WIDTH%",
                shape.Width!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        else if (shape.Kind == EntryKind.BoundedNullableObject)
            hot = RetainedBoundedNullableObject.Replace("%OWNER%", FixedObjectOwner(shape.Element!));
        else if (shape.NullObject)
            hot = RetainedNullRoot;
        else
            return BinaryBufferWrite;
        return hot + "                WriteRootSlow(in value, writerBuffer);\n\n" +
            "                [MethodImpl(MethodImplOptions.NoInlining)]\n" +
            "                static void WriteRootSlow(in %TYPE% value, LuminBufferWriter writerBuffer)\n                {\n" +
            Indent(BinaryBufferWrite) + "                }\n";
    }

    private const string RetainedFixedStorage = """
                if (writerBuffer is not null)
                {
                    ref byte destination = ref writerBuffer.TryBeginFixedRoot(%WIDTH%);
                    if (!global::System.Runtime.CompilerServices.Unsafe.IsNullRef(ref destination))
                    {
                        %OWNER%.WriteFixedStorage(ref destination, in value);
                        writerBuffer.CompleteWrite(%WIDTH%);
                        return;
                    }
                }

    """;

    private const string RetainedBoundedNullableObject = """
                if (writerBuffer is not null)
                {
                    var record = value;
                    ref byte destination = ref writerBuffer.TryBeginFixedRoot(record is null ? 1 : %OWNER%.NullableRootBound());
                    if (!global::System.Runtime.CompilerServices.Unsafe.IsNullRef(ref destination))
                    {
                        int written;
                        if (record is null)
                        {
                            destination = LuminPackCode.NullObject;
                            written = 1;
                        }
                        else
                            written = %OWNER%.WriteBoundedNullableRoot(ref destination, record);
                        writerBuffer.CompleteWrite(written);
                        return;
                    }
                }

    """;

    private const string FixedObjectArrayWrite = """
                        var items = value;
                        if (items is null) return new byte[] { 255, 255, 255, 255 };
                        int width = %ELEMENTOWNER%.FixedRootWidth();
                        long bound = sizeof(int) + (long)items.Length * width;
                        if (bound > Array.MaxLength) return WriteOversized(in value);
                        var buffer = global::LuminPack.Code.LuminPackMarshal.AllocateUninitializedArray<byte>((int)bound);
                        ref byte start = ref global::System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(buffer);
                        LuminPackWriter.Write(ref start, items.Length);
                        ref byte destination = ref global::System.Runtime.CompilerServices.Unsafe.Add(ref start, sizeof(int));
                        foreach (var item in items)
                        {
                            if (item is null)
                            {
                                destination = LuminPackCode.NullObject;
                                destination = ref global::System.Runtime.CompilerServices.Unsafe.Add(ref destination, 1);
                            }
                            else
                            {
                                %ELEMENTOWNER%.WriteFixedRoot(ref destination, item);
                                destination = ref global::System.Runtime.CompilerServices.Unsafe.Add(ref destination, width);
                            }
                        }
                        if (global::System.Runtime.CompilerServices.Unsafe.ByteOffset(ref start, ref destination) != (nint)bound)
                            Array.Resize(ref buffer, (int)global::System.Runtime.CompilerServices.Unsafe.ByteOffset(ref start, ref destination));
                        return buffer;
        """ + "\n";

    private const string RetainedNullRoot = """
                        if (value is null && writerBuffer is not null)
                        {
                            ref byte destination = ref writerBuffer.TryBeginFixedRoot(1);
                            if (!global::System.Runtime.CompilerServices.Unsafe.IsNullRef(ref destination))
                            {
                                destination = LuminPackCode.NullObject;
                                writerBuffer.CompleteWrite(1);
                                return;
                            }
                        }
        """ + "\n";

    private const string RetainedTextRoot = """
                        if (writerBuffer is not null)
                        {
                            var text = value;
                            ref byte destination = ref writerBuffer.TryBeginFixedRoot(LuminPackWriter.Utf16RecordBound(text));
                            if (!global::System.Runtime.CompilerServices.Unsafe.IsNullRef(ref destination))
                            {
                                int written = LuminPackWriter.WriteReservedUtf16Record(ref destination, text);
                                writerBuffer.CompleteWrite(written);
                                return;
                            }
                        }
        """ + "\n";

    /// <summary>Preserves the original writer when the projected text can execute user code.</summary>
    /// <param name="text">The stable framework string after the guard.</param>
    /// <param name="guard">The condition that requires the original writer.</param>
    /// <returns>The retained object write.</returns>
    private static string GuardedTextObject(string text, string guard) =>
        RetainedTextObject.Replace("%TEXT%", text).Replace("%EXACT%",
            "                        if (" + guard + ")\n" +
            "                        {\n                            WriteRootSlow(in value, writerBuffer);\n                            return;\n                        }\n");

    private const string RetainedTextObject = """
                        if (writerBuffer is not null)
                        {
                            var record = value;
                            if (record is null)
                            {
                                ref byte marker = ref writerBuffer.TryBeginFixedRoot(1);
                                if (!global::System.Runtime.CompilerServices.Unsafe.IsNullRef(ref marker))
                                {
                                    marker = LuminPackCode.NullObject;
                                    writerBuffer.CompleteWrite(1);
                                    return;
                                }
                            }
                            else
                            {
        %EXACT%                        string text = %TEXT%;
                                ref byte destination = ref writerBuffer.TryBeginFixedRoot(1 + LuminPackWriter.Utf16RecordBound(text));
                                if (!global::System.Runtime.CompilerServices.Unsafe.IsNullRef(ref destination))
                                {
                                    destination = 0;
                                    int written = LuminPackWriter.WriteReservedUtf16Record(ref global::System.Runtime.CompilerServices.Unsafe.Add(ref destination, 1), text);
                                    writerBuffer.CompleteWrite(1 + written);
                                    return;
                                }
                            }
                        }
        """ + "\n";

    /// <summary>Writes the proven exact interface implementation and keeps the existing pooled entry for other values.</summary>
    /// <param name="shape">The collection or payload shape to use.</param>
    /// <returns>The resulting text.</returns>
    private static string ExactInterfaceWrite(EntryShape shape)
    {
        bool captureList = shape.Kind == EntryKind.ExactCapturedList;
        bool list = shape.Kind == EntryKind.ExactList || captureList;
        string implementation = "global::System.Collections.Generic." + (list ? "List" : "HashSet") + "<" + shape.Element + ">";
        const string marshal = "global::LuminPack.Code.LuminPackMarshal";
        const string listSpan = "var items = " + marshal + ".GetListSpan(exact);\n";
        string capture = captureList ? "                " + listSpan : string.Empty;
        string write = list
            ? (captureList ? string.Empty : "                    " + listSpan) +
              "                    writer.Write<" + shape.Element + ">(items, items.Length);\n"
            : "                    " + marshal + "." + (shape.Kind == EntryKind.ExactSmallHashSet ? "WriteSmallHashSetRaw" : "WriteHashSetRaw") +
              "(ref writer, exact);\n";
        return """
                        var selectedValue = value;
                        if (selectedValue is not null && selectedValue.GetType() == typeof(%IMPLEMENTATION%))
                        {
                            var exact = global::System.Runtime.CompilerServices.Unsafe.As<%IMPLEMENTATION%>(selectedValue);
            %CAPTURE%                int directLength = checked(sizeof(int) + %COUNT% * global::System.Runtime.CompilerServices.Unsafe.SizeOf<%ELEMENT%>());
                            var directBuffer = global::LuminPack.Code.LuminPackMarshal.AllocateUninitializedArray<byte>(directLength);
                            var directSpan = directBuffer.AsSpan();
                            var writer = new LuminPackWriter(ref directSpan);
            """.Replace("%IMPLEMENTATION%", implementation).Replace("%ELEMENT%", shape.Element!)
                .Replace("%CAPTURE%", capture).Replace("%COUNT%", captureList ? "items.Length" : "exact.Count") + "\n" + write +
            """
                            if (writer.Position == directLength)
                                return directBuffer;
                        }
                        return SerializeInterfaceSlow(in selectedValue);

                        [MethodImpl(MethodImplOptions.NoInlining)]
                        static byte[] SerializeInterfaceSlow(in %TYPE% value)
                        {
            """ + "\n" + Indent(PooledWrite) + "                }\n";
    }

    private const string TimeZoneSnapshotWrite = """
                        if (default(%PROFILE%).StringEncoding == LuminPackStringEncoding.UTF16 &&
                            default(%PROFILE%).StringRecording == global::LuminPack.Option.LuminPackStringRecording.Length)
                        {
                            string? snapshot = %TIMEZONE_TEXT%;
                            int length = global::LuminPack.Code.LuminPackTimeZoneInfoCache.Utf16SnapshotRecordLength(snapshot);
                            var buffer = global::LuminPack.Code.LuminPackMarshal.AllocateUninitializedArray<byte>(length);
                            var span = buffer.AsSpan();
                            var writer = new LuminPackWriter(ref span);
                            global::LuminPack.Code.LuminPackTimeZoneInfoCache.WriteTimeZoneText<%PROFILE%>(ref writer, snapshot, %TIMEZONE_MARKER%capacityReserved: true);
                            return buffer;
                        }
        """ + "\n";

    private const string PackedPriorityQueueWrite = """
                        if (global::LuminPack.Code.LuminPackCollectionAccess.TryAllocatePriorityQueueRecord(value) is { } direct)
                            return direct;
        """ + "\n";

    private const string PooledWrite = """
                        var writerBuffer = LuminBufferWriterPool.Rent();
                        try
                        {
                            var writer = new LuminPackWriter(writerBuffer);
                            %WRITE%
                            return FormatterDispatch.CopyWrittenBytes(ref writer);
                        }
                        finally
                        {
                            LuminBufferWriterPool.Return(writerBuffer);
                        }
        """ + "\n";

    private const string BinaryBufferWriter = """
                        if (bufferWriter is null)
                            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(bufferWriter));
                        var writerBuffer = LuminBufferWriterPool.Rent();
                        try
                        {
                            var writer = new LuminPackWriter(writerBuffer);
                            %WRITE%
                            writerBuffer.CompleteWrite(writer.CurrentIndex);
                            var source = writerBuffer.GetSpan();
                            var destination = bufferWriter.GetSpan(source.Length);
                            source.CopyTo(destination);
                            bufferWriter.Advance(source.Length);
                        }
                        finally
                        {
                            LuminBufferWriterPool.Return(writerBuffer);
                        }
        """ + "\n";

    private const string BinaryBufferWrite = """
                        var writer = new LuminPackWriter(writerBuffer);
                        %WRITE%
                        writerBuffer.CompleteWrite(writer.CurrentIndex);
        """ + "\n";

    private const string BinarySpanInputCheck = """
                        LuminPackInputPolicy.CheckInput(buffer.Length, %LIMIT%);
        """ + "\n";

    private const string BinarySpanRead = """
                        var state = LuminPackReaderOptionalState.Lease(ref _threadStaticReaderOptionalState);
                        var reader = new LuminPackReader(ref buffer, state);
                        try
                        {
                            %READ%
                            return reader.Position;
                        }
                        finally
                        {
                            state.Release();
                        }
        """ + "\n";

    private const string NullObjectSpanRead = """
                        if (!buffer.IsEmpty && buffer[0] == global::LuminPack.Code.LuminPackCode.NullObject)
                            return 1;
                        return ReadNonNull(buffer, ref value);
        """ + "\n";

    private const string SequenceRead = """
                        LuminPackInputPolicy.CheckInput(buffer.Length, %LIMIT%);
                        if (!buffer.IsSingleSegment)
                        {
                            var staging = RentSequenceStaging(in buffer);
                            try
                            {
                                staging.LoadSequence(in buffer);
                                var reader = new LuminPackReader(staging);
                                %READ%
                                return reader.Position;
                            }
                            finally
                            {
                                LuminBufferWriterPool.Return(staging);
                            }
                        }

                        {
                            var state = LuminPackReaderOptionalState.Lease(ref _threadStaticReaderOptionalState);
                            try
                            {
                                var single = buffer.FirstSpan;
                                var reader = new LuminPackReader(ref single, state);
                                %READ%
                                return reader.Position;
                            }
                            finally
                            {
                                state.Release();
                            }
                        }
        """ + "\n";

    private const string BinaryBufferRead = """
                        LuminPackInputPolicy.CheckInput(bufferWriter.GetSpan().Length, %LIMIT%);
                        try
                        {
                            var reader = new LuminPackReader(bufferWriter);
                            %READ%
                            return reader.Position;
                        }
                        finally
                        {
                            bufferWriter.ReaderState.ResetOperationState();
                        }
        """ + "\n";

    private const string StreamWrite = """
                        var writerBuffer = LuminBufferWriterPool.Rent();
                        try
                        {
                            WriteValue(in value, writerBuffer);
                            await writerBuffer.WriteToAndResetAsync(stream, cancellationToken).ConfigureAwait(false);
                            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                        }
                        finally
                        {
                            LuminBufferWriterPool.Return(writerBuffer);
                        }

                        static void WriteValue(in %TYPE% value, LuminBufferWriter writerBuffer)
                        {
                            var writer = new LuminPackWriter(writerBuffer);
                            %WRITE%
                            writerBuffer.CompleteWrite(writer.CurrentIndex);
                        }
        """ + "\n";

    private const string StreamRead = """
                        using var data = await global::LuminPack.Utility.LuminPackStreamInput.ReadAsync(stream, %STREAMLIMIT%, cancellationToken).ConfigureAwait(false);
        """ + "\n";

    private const string JsonStringWrite = """
                        var writerBuffer = LuminBufferWriterPool.Rent();
                        try
                        {
                            var writer = new LuminPackJsonWriter(writerBuffer);
                            %WRITE%
                            return FormatterDispatch.DecodeWrittenJson<%PROFILE%>(ref writer);
                        }
                        finally
                        {
                            LuminBufferWriterPool.Return(writerBuffer);
                        }
        """ + "\n";

    private const string JsonBufferWriter = """
                        if (bufferWriter is null)
                            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(bufferWriter));
                        var state = LuminPackWriterOptionalState.Lease(ref _threadStaticWriterOptionalState);
                        LuminPackJsonWriter writer = default;
                        try
                        {
                            writer = new LuminPackJsonWriter(bufferWriter, state, 256);
                            %WRITE%
                            writer.FlushToBufferWriter();
                        }
                        finally
                        {
                            writer.Dispose();
                            state.Release();
                        }
        """ + "\n";

    private const string JsonBufferWrite = """
                        var writer = new LuminPackJsonWriter(writerBuffer);
                        %WRITE%
                        writerBuffer.CompleteWrite(writer.CurrentIndex);
        """ + "\n";

    private const string JsonElementRead = """
                        %TYPE% result = default!;
                        byte[]? rented = null;
                        try
                        {
                            var data = global::LuminPack.LuminJsonElementExtensions.Input(element,
                                default(%PROFILE%).JsonByteCount(1) == 1, %LIMIT_VALUE%, ref rented);
                            ReadBytes(data, ref result);
                            return result;
                        }
                        finally
                        {
                            if (rented != null)
                                ArrayPool<byte>.Shared.Return(rented, true);
                        }

        """ + "\n";

    private const string JsonSpanRead = """
                        LuminPackInputPolicy.CheckInput(buffer.Length, %LIMIT%);
                        var state = LuminPackReaderOptionalState.Lease(ref _threadStaticReaderOptionalState);
                        try
                        {
                            var reader = new LuminPackJsonReader(ref buffer, state);
                            if (!reader.Read<%PROFILE%>())
                                LuminPackExceptionHelper.ThrowFormatException("JSON input does not contain a value");
                            %READ%
                            reader.EnsureEndOfDocument<%PROFILE%>();
                            return reader.CurrentIndex;
                        }
                        finally
                        {
                            state.Release();
                        }
        """ + "\n";

    private const string JsonCharacterRead = """
                        bool utf16 = default(%PROFILE%).JsonByteCount(1) == sizeof(char);
                        if (utf16)
                        {
                            LuminPackInputPolicy.CheckCharacters(buffer, (int)LuminPackStringEncoding.UTF16, %LIMIT%);
                            return ReadBytes(global::System.Runtime.InteropServices.MemoryMarshal.AsBytes(buffer), ref value);
                        }
                        return ReadUtf8(buffer, ref value);
        """ + "\n";

    private const string JsonTranscodedRead = """
                        if (buffer.Length <= 1024)
                        {
                            LuminPackInputPolicy.CheckCharacters(buffer, (int)LuminPackStringEncoding.UTF8, %LIMIT%);
                            Span<byte> span = stackalloc byte[buffer.Length * 3];
                            int length = Encoding.UTF8.GetBytes(buffer, span);
                            return ReadBytes(span.Slice(0, length), ref value);
                        }
                        byte[]? rented = null;
                        try
                        {
                            int written = TranscodeJsonUtf8(buffer, %LIMIT_VALUE%, out rented);
                            return ReadBytes(rented.AsSpan(0, written), ref value);
                        }
                        finally
                        {
                            if (rented is not null)
                                ArrayPool<byte>.Shared.Return(rented);
                        }
        """ + "\n";

    private const string StringCheck = """
                        if (buffer is null)
                            LuminPackExceptionHelper.ThrowArgumentNullException(nameof(buffer));
        """ + "\n";

    private const string JsonBufferRead = """
                        LuminPackInputPolicy.CheckInput(bufferWriter.GetSpan().Length, %LIMIT%);
                        try
                        {
                            var reader = new LuminPackJsonReader(bufferWriter);
                            if (!reader.Read<%PROFILE%>())
                                LuminPackExceptionHelper.ThrowFormatException("JSON input does not contain a value");
                            %READ%
                            reader.EnsureEndOfDocument<%PROFILE%>();
                            return reader.CurrentIndex;
                        }
                        finally
                        {
                            bufferWriter.ReaderState.ResetOperationState();
                        }
        """ + "\n";

    private const string TimestampRead = """
                        if (buffer.Length < %WIDTH%)
                            LuminPackExceptionHelper.ThrowSpanOutOfRange(%WIDTH%);
                        value = global::LuminPack.Code.LuminPackDateTimeOffset.ReadReserved(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(buffer));
                        return %WIDTH%;
        """ + "\n";

    // Only ordinary native primitives can skip the formatter on success. It still owns malformed input.
    private const string NativeNullableRead = """
                        if (!buffer.IsEmpty)
                        {
                            byte marker = buffer[0];
                            if (marker == 0 && buffer.Length > global::System.Runtime.CompilerServices.Unsafe.SizeOf<%ELEMENT%>())
                            {
                                ref byte start = ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(buffer);
                                var item = LuminPackReader.Read<%ELEMENT%>(ref global::System.Runtime.CompilerServices.Unsafe.Add(ref start, 1));
                                if (global::System.Runtime.CompilerServices.Unsafe.SizeOf<global::System.IntPtr>() == 8)
                                {
                                    global::System.Runtime.CompilerServices.Unsafe.AsRef(in global::System.Nullable.GetValueRefOrDefaultRef(in value)) = item;
                                    global::System.Runtime.CompilerServices.Unsafe.As<%TYPE%, bool>(ref value) = true;
                                }
                                else
                                {
                                    value = item;
                                }
                                return 1 + global::System.Runtime.CompilerServices.Unsafe.SizeOf<%ELEMENT%>();
                            }
                            if (marker == global::LuminPack.Code.LuminPackCode.NullObject)
                            {
                                value = default;
                                return 1;
                            }
                        }
                        return ReadNullableSlow(buffer, ref value);
        """ + "\n";

    private const string RawRead = """
                        if (buffer.Length < global::System.Runtime.CompilerServices.Unsafe.SizeOf<%TYPE%>())
                            LuminPackExceptionHelper.ThrowSpanOutOfRange(global::System.Runtime.CompilerServices.Unsafe.SizeOf<%TYPE%>());
                        return %RAWREAD%;
        """ + "\n";

    private const string StatelessRead = """
        %ENUMCHECK%                var reader = new LuminPackReader(ref buffer);
                        %READ%
                        return reader.Position;
        """ + "\n";

    private const string EnumCheck = """
                        if (buffer.Length < global::System.Runtime.CompilerServices.Unsafe.SizeOf<%TYPE%>())
                            LuminPackExceptionHelper.ThrowSpanOutOfRange(global::System.Runtime.CompilerServices.Unsafe.SizeOf<%TYPE%>());
        """ + "\n";

    private const string RawWrite = """
                        var buffer = global::LuminPack.Code.LuminPackMarshal.AllocateUninitializedArray<byte>(global::System.Runtime.CompilerServices.Unsafe.SizeOf<%TYPE%>());
                        LuminPackWriter.Write(ref global::System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(buffer), in value);
                        return buffer;
        """ + "\n";

    private const string RawWrapperWrite = """
                        var source = value;
                        global::System.ReadOnlySpan<%ELEMENT%> items = default;
                        if (source is not null)
                        {
                            var storage = global::LuminPack.Code.LuminPackCollectionAccess.GetSequenceStorage<%ELEMENT%>(source);
                            if (storage is global::System.Collections.Generic.List<%ELEMENT%> list)
                                items = global::LuminPack.Code.LuminPackMarshal.GetListSpan(list);
                            else if (storage is %ELEMENT%[] array)
                                items = array;
                            else
                                return WriteWrapperSlow(in source);
                        }
                        int length = LuminPackWriter.SpanRecordBound<%ELEMENT%>(source is null, items.Length);
                        var buffer = global::LuminPack.Code.LuminPackMarshal.AllocateUninitializedArray<byte>(length);
                        LuminPackWriter.WriteReservedSpan<%ELEMENT%>(ref global::System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(buffer), source is null, items);
                        return buffer;

                        [MethodImpl(MethodImplOptions.NoInlining)]
                        static byte[] WriteWrapperSlow(in %TYPE% value)
                        {
        """ + "\n";

    private const string RawSequenceWrite = """
                        var sequence = value;
                        int count = checked((int)sequence.Length);
                        if (count < 0)
                            global::LuminPack.Code.LuminPackExceptionHelper.ThrowSpanOutOfRange(count);
                        int length = LuminPackWriter.SpanRecordBound<%ELEMENT%>(false, count);
                        var buffer = global::LuminPack.Code.LuminPackMarshal.AllocateUninitializedArray<byte>(length);
                        LuminPackWriter.Write(ref global::System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(buffer), in count);
                        var destination = buffer.AsSpan(sizeof(int));
                        foreach (var memory in sequence)
                        {
                            var bytes = global::System.Runtime.InteropServices.MemoryMarshal.AsBytes(memory.Span);
                            if (bytes.Length > destination.Length)
                                global::LuminPack.Code.LuminPackExceptionHelper.ThrowSpanOutOfRange(checked(length - destination.Length + bytes.Length));
                            bytes.CopyTo(destination);
                            destination = destination.Slice(bytes.Length);
                        }
                        if (!destination.IsEmpty)
                            global::LuminPack.Code.LuminPackExceptionHelper.ThrowSpanOutOfRange(length);
                        return buffer;
        """ + "\n";

    /// <summary>Captures a contiguous scalar root once, preserving each container's default header.</summary>
    /// <param name="shape">The supported framework storage and its element type.</param>
    /// <returns>The allocating binary write statements.</returns>
    private static string RawSpanWrite(EntryShape shape)
    {
        var (isNull, span) = shape.Kind switch
        {
            EntryKind.RawList => ("source is null", "isNull ? default : global::LuminPack.Code.LuminPackMarshal.GetListSpan(source)"),
            EntryKind.RawSegment => ("source.Array is null", "source.AsSpan()"),
            EntryKind.RawImmutableArray => ("source.IsDefault", "source.AsSpan()"),
            _ => ("false", "source.Span"),
        };
        return $$"""
                        var source = value;
                        bool isNull = {{isNull}};
                        global::System.ReadOnlySpan<{{shape.Element}}> items = {{span}};
                        int length = LuminPackWriter.SpanRecordBound<{{shape.Element}}>(isNull, items.Length);
                        var buffer = global::LuminPack.Code.LuminPackMarshal.AllocateUninitializedArray<byte>(length);
                        LuminPackWriter.WriteReservedSpan<{{shape.Element}}>(ref global::System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(buffer), isNull, items);
                        return buffer;
        """ + "\n";
    }

    private const string MeasureRecord = """
                        var directEvaluator = new global::LuminPack.Core.LuminPackEvaluator();
                        var directValue = value;
                        %MEASURE%(ref directEvaluator, ref directValue);
                        int directLength = directEvaluator.Value;
        """ + "\n";

    private const string DirectVersionedWrite = """
                        var directBuffer = new byte[directLength];
                        var directSpan = directBuffer.AsSpan();
                        var state = LuminPackWriterOptionalState.Lease(ref _threadStaticWriterOptionalState);
                        try
                        {
                            var writer = new LuminPackWriter(ref directSpan, state);
                            %WRITE%
                            return directBuffer;
                        }
                        finally
                        {
                            state.Release();
                        }
        """ + "\n";

    private const string DirectWrite = """
                        var directSpan = directBuffer.AsSpan();
                        var writer = new LuminPackWriter(ref directSpan);
                        %WRITE%
        """ + "\n";

    private const string MeasuredFallback = """
                        if (writer.Position == directLength)
                            return directBuffer;
                        var writerBuffer = LuminBufferWriterPool.Rent();
                        try
                        {
                            var fallbackWriter = new LuminPackWriter(writerBuffer);
                            %FALLBACKWRITE%
                            return FormatterDispatch.CopyWrittenBytes(ref fallbackWriter);
                        }
                        finally
                        {
                            LuminBufferWriterPool.Return(writerBuffer);
                        }
        """ + "\n";

}

/// <summary>The published payload and shared formatter roots used by interceptors.</summary>
internal sealed class RootCatalog
{
    private readonly Dictionary<string, RootEntry> _entries;

    /// <summary>The shared root keys by their spelling-independent key.</summary>
    private readonly Dictionary<string, string> _canonical;
    private readonly string? _extension;
    private readonly string _assemblyProfile;
    private readonly string _assemblyJsonReadProfile;
    private readonly HashSet<string>? _checkedFrameworkReads;
    private readonly HashSet<string>? _reusableRectangles;

    /// <summary>Indexes the published roots by payload identity.</summary>
    /// <param name="entries">The payload roots keyed by payload spelling.</param>
    /// <param name="shared">The readable names of the roots that shared owners publish.</param>
    /// <param name="extension">The assembly extension container of the shared owners.</param>
    /// <param name="assemblyProfile">The consuming assembly's compiled default profile.</param>
    /// <param name="assemblyJsonReadProfile">The default profile for JSON reads, including its grammar policy.</param>
    /// <param name="measured">The shared roots with exact record measurements.</param>
    /// <param name="checkedFrameworkReads">Framework owners with a checked binary root.</param>
    /// <param name="reusableRectangles">Closed fixed nullable arrays with a standalone reuse reader.</param>
    internal RootCatalog(IEnumerable<KeyValuePair<string, RootEntry>> entries, IEnumerable<string> shared, string? extension,
        string assemblyProfile, string assemblyJsonReadProfile, IEnumerable<string>? measured = null,
        HashSet<string>? checkedFrameworkReads = null, HashSet<string>? reusableRectangles = null)
    {
        Measured = new HashSet<string>(measured ?? Array.Empty<string>(), StringComparer.Ordinal);
        _extension = extension;
        _assemblyProfile = assemblyProfile;
        _assemblyJsonReadProfile = assemblyJsonReadProfile;
        _checkedFrameworkReads = checkedFrameworkReads;
        _reusableRectangles = reusableRectangles;
        var ordered = shared.OrderBy(name => name, StringComparer.Ordinal).ToArray();
        Shared = new HashSet<string>(ordered, StringComparer.Ordinal);
        _canonical = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in ordered)
            if (!_canonical.ContainsKey(Emitters.GeneratedNames.CanonicalKey(key)))
                _canonical.Add(Emitters.GeneratedNames.CanonicalKey(key), key);
        _entries = new Dictionary<string, RootEntry>(StringComparer.Ordinal);
        foreach (var entry in entries)
            if (!_entries.ContainsKey(entry.Key))
                _entries.Add(entry.Key, entry.Value);
    }

    /// <summary>The readable names of the roots that shared owners publish.</summary>
    private HashSet<string> Shared { get; }

    /// <summary>The readable names of the shared roots that publish their exact record measure.</summary>
    internal HashSet<string> Measured { get; }

    /// <summary>Finds the root a call binds to: the payload's own roots, or the shared owner of a non-packable closed root.</summary>
    /// <param name="call">The closed call.</param>
    /// <returns>The root, or null when the call stays on the generic facade.</returns>
    internal RootEntry? Find(SerializerCallModel call)
    {
        if (_entries.TryGetValue(call.Payload, out RootEntry? root))
            return root;
        // A closed payload binds its closed shared owner, which renders the closed members concretely, as the original binds a
        // closed root. Shared roots are published by payload key: two payloads whose readable names coincide must not bind each
        // other's owner.
        string key = Emitters.GeneratedNames.PayloadKey(call.Payload);
        // A call spells tuples and native integers with C# syntax; the owner requirement spells their metadata names.
        if (!Shared.Contains(key) && _canonical.TryGetValue(Emitters.GeneratedNames.CanonicalKey(call.Payload), out string? published))
            key = published;
        string readable = Emitters.ReadableTypeName.Of(key);
        // A generic Union has no closed owner; its closed uses dispatch through the generic root, as in the original.
        if (call.Definition != null && _entries.TryGetValue(call.Definition, out RootEntry? union) && union.GenericUnion)
            return new RootEntry(readable, union.DeclaredProfile, union.Binary, union.Json, limit: union.Limit,
                jsonReadProfile: union.JsonReadProfile, rootName: union.RootName, rootArguments: call.TypeArguments + ", ");
        if (call.Root != null && _extension != null && Shared.Contains(key))
            return new RootEntry(readable, _assemblyProfile, binary: true, json: true,
                owner: "global::LuminPack.Binary_" + _extension + "_" + readable, jsonReadProfile: _assemblyJsonReadProfile,
                checkedFrameworkRead: _checkedFrameworkReads?.Contains(readable) == true,
                reuseNullableRectangle: _reusableRectangles?.Contains(key) == true);
        // Without a closed owner, a closed generic payload calls its definition's generic roots from an entry named for the closed type.
        if (call.Definition != null && _entries.TryGetValue(call.Definition, out RootEntry? definition) && definition.Owner == null)
            return new RootEntry(readable, definition.DeclaredProfile, definition.Binary, definition.Json, limit: definition.Limit,
                jsonReadProfile: definition.JsonReadProfile, rootName: definition.RootName,
                rootArguments: call.TypeArguments + ", ");
        return null;
    }

}
