using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Formatters;
using LuminPack.SourceGenerator.Next.Pipeline;

namespace LuminPack.SourceGenerator.Next.Rendering.Facade;

internal static partial class InterceptorRenderer
{
    /// <summary>Shares document boundaries across payloads while binding their exact root operations at compile time.</summary>
    private sealed class DocumentFormatters
    {
        private readonly DocumentStrategies _strategies;
        private readonly Dictionary<(string Type, string? Owner, string Name, string Arguments, string Readable, bool Checked, bool ReusableRectangle), int> _roots = new();
        private readonly Dictionary<string, int> _owners = new(StringComparer.Ordinal);
        private readonly DocumentFamily _binary = new(false);
        private readonly DocumentFamily _json = new(true);

        /// <summary>Initializes the document binder.</summary>
        /// <param name="strategies">The available direct formatter operations.</param>
        internal DocumentFormatters(DocumentStrategies strategies) => _strategies = strategies;

        /// <summary>Writes a call to the shared boundary for an eligible entry shape.</summary>
        /// <param name="output">The interceptor source.</param>
        /// <param name="call">The closed facade call.</param>
        /// <param name="root">The matching generated root.</param>
        /// <param name="profile">The effective options type.</param>
        /// <param name="shape">The specialized entry shape.</param>
        /// <param name="body">The established document boundary.</param>
        /// <returns>Whether the entry was bound.</returns>
        internal bool TryWrite(StringBuilder output, SerializerCallModel call, RootEntry root, string profile, EntryShape shape, string body)
        {
            string? arguments = call.Api switch
            {
                SerializerApi.SerializeArray when shape.Kind == EntryKind.Pooled => "in value",
                SerializerApi.SerializeBufferWriter => "in value, bufferWriter",
                SerializerApi.DeserializeSpan when shape.Kind != EntryKind.RawScalar &&
                    (shape.Kind != EntryKind.FixedTimestamp || !shape.StatelessRead) => "buffer",
                SerializerApi.DeserializeSpanRef when shape.Kind != EntryKind.RawScalar &&
                    (shape.Kind != EntryKind.FixedTimestamp || !shape.StatelessRead) => "buffer, ref value",
                SerializerApi.DeserializeBuffer or SerializerApi.DeserializeJsonBuffer => "bufferWriter",
                SerializerApi.DeserializeBufferRef or SerializerApi.DeserializeJsonBufferRef => "bufferWriter, ref value",
                SerializerApi.DeserializeSequence or SerializerApi.DeserializeSequenceRef => call.Api == SerializerApi.DeserializeSequence ? "in buffer" : "buffer, ref value",
                SerializerApi.SerializeJsonString => "value",
                SerializerApi.SerializeJsonBufferWriter => "value, bufferWriter",
                SerializerApi.DeserializeJsonBytes or SerializerApi.DeserializeJsonChars or SerializerApi.DeserializeJsonString => "buffer",
                SerializerApi.DeserializeJsonBytesRef or SerializerApi.DeserializeJsonCharsRef or SerializerApi.DeserializeJsonStringRef => "buffer, ref value",
                _ => null,
            };
            if (arguments == null)
                return false;
            DocumentFamily family = call.Json ? _json : _binary;
            string method = family.Entry(call.Api, call.Writes, root, body);
            string target = Target(call, root, "TOptions");
            string? formatter = _strategies.Find(target, call.Json);
            if (formatter == null)
            {
                var key = (call.Payload, root.Owner, root.RootName, root.RootArguments, root.Readable, root.CheckedFrameworkRead,
                    root.ReusesNullableRectangle(call.Api));
                if (!_roots.TryGetValue(key, out int id))
                {
                    id = _roots.Count;
                    _roots.Add(key, id);
                }
                formatter = root.Readable + "Formatter";
                bool reserved = _owners.TryGetValue(formatter, out int owner) && owner != id;
                if (reserved || _strategies.Implements(formatter, call.Json, call.Writes))
                    formatter = "DocumentFormatter" + id.ToString(CultureInfo.InvariantCulture);
                else
                    _owners[formatter] = id;
                family.Bind(formatter, call, target);
            }
            FormatterModel? direct = call.ExactArrayBufferWriter ? call.Binding.RawSlice : null;
            if (direct != null)
                family.AppendRawSliceEntry(output, direct);
            else
                output.Append("            => ");
            output.Append(method).Append('<').Append(call.Payload).Append(", ").Append(formatter)
                .Append(", ").Append(profile).Append(">(").Append(arguments).Append(");\n");
            if (direct != null)
                output.Append("        }\n");
            output.Append('\n');
            return true;
        }

        /// <summary>Publishes both sets of document boundaries.</summary>
        /// <param name="sources">The generated source contributions.</param>
        internal void Publish(List<GeneratedSource> sources)
        {
            _binary.Publish(sources);
            _json.Publish(sources);
        }
    }

    /// <summary>Owns the document methods and the stateless formatter bindings used in one format.</summary>
    private sealed class DocumentFamily
    {
        private static readonly string CharacterRead = DocumentBody(SerializerApi.DeserializeJsonChars, EntryShape.Pooled, false, false);
        private static readonly string CharacterReadRef = DocumentBody(SerializerApi.DeserializeJsonCharsRef, EntryShape.Pooled, false, false);
        private readonly bool _json;
        private readonly Dictionary<(SerializerApi Api, string Body, bool FrameworkLimit, int? Limit), string> _entries = new();
        private readonly SortedDictionary<string, (string Type, string? Read, string? Write)> _bindings = new(StringComparer.Ordinal);
        private readonly StringBuilder _methods = new();
        private bool _rawSlice;

        /// <summary>Creates the publication for one wire format.</summary>
        /// <param name="json">Whether to implement JSON document operations.</param>
        internal DocumentFamily(bool json) => _json = json;

        /// <summary>Writes the guarded direct path before the existing shared document call.</summary>
        /// <param name="output">The closed interceptor body.</param>
        /// <param name="formatter">The proven raw slice shape.</param>
        internal void AppendRawSliceEntry(StringBuilder output, FormatterModel formatter)
        {
            _rawSlice = true;
            output.Append("        {\n")
                .Append("            if (bufferWriter is global::System.Buffers.ArrayBufferWriter<byte> direct)\n")
                .Append("            {\n                WriteRawBufferSlice<").Append(formatter.Arguments[0].Type).Append(">(direct, ");
            if (formatter.Definition == GenericIdentity.ArraySegment)
                output.Append("value.AsSpan(), value.Array is null");
            else
                output.Append("value.Span, false");
            output.Append(");\n                return;\n            }\n            ");
        }

        private const string RawBufferSlice = """
                [MethodImpl(MethodImplOptions.NoInlining)]
                private static void WriteRawBufferSlice<T>(global::System.Buffers.ArrayBufferWriter<byte> writer,
                    scoped global::System.ReadOnlySpan<T> items, bool isNull) where T : unmanaged
                {
                    var payload = global::System.Runtime.InteropServices.MemoryMarshal.AsBytes(items);
                    int length = checked(sizeof(int) + payload.Length);
                    var destination = writer.GetSpan(length);
                    // The source can alias the destination, including the bytes reserved for the count.
                    payload.CopyTo(destination.Slice(sizeof(int), payload.Length));
                    LuminPackWriter.Write(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(destination), isNull ? LuminPackCode.NullCollection : items.Length);
                    writer.Advance(length);
                }

        """;

        /// <summary>Interns a boundary with its frozen input policy.</summary>
        /// <param name="api">The intercepted facade overload.</param>
        /// <param name="writes">Whether the operation writes the document.</param>
        /// <param name="root">The payload policy and operation.</param>
        /// <param name="body">The generated boundary template.</param>
        /// <returns>The generic entry method name.</returns>
        internal string Entry(SerializerApi api, bool writes, RootEntry root, string body)
        {
            bool checksInput = body.IndexOf("%LIMIT", StringComparison.Ordinal) >= 0;
            var key = (api, body, checksInput && root.Owner != null, checksInput && root.Owner == null ? root.Limit : null);
            if (_entries.TryGetValue(key, out string name))
                return name;
            name = "Document" + api + _entries.Count.ToString(CultureInfo.InvariantCulture);
            _entries.Add(key, name);
            string? characters = api switch
            {
                SerializerApi.DeserializeJsonString => Entry(SerializerApi.DeserializeJsonChars, false, root, CharacterRead),
                SerializerApi.DeserializeJsonStringRef => Entry(SerializerApi.DeserializeJsonCharsRef, false, root, CharacterReadRef),
                _ => null,
            };
            string contract = Contract(writes);
            _methods.Append("        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n        private static ")
                .Append(Signature(api, "TValue", name + "<TValue, TFormatter, TLuminProfile>")).Append('\n')
                .Append("            where TFormatter : struct, ").Append(contract).Append("<TValue>\n")
                .Append("            where TLuminProfile : struct, ILuminPackOptions\n");
            if (characters != null)
            {
                _methods.Append("        {\n            if (buffer is null)\n                LuminPackExceptionHelper.ThrowArgumentNullException(nameof(buffer));\n")
                    .Append("            return ").Append(characters).Append("<TValue, TFormatter, TLuminProfile>(buffer.AsSpan()")
                    .Append(api == SerializerApi.DeserializeJsonStringRef ? ", ref value);\n" : ");\n").Append("        }\n");
            }
            else
            {
                string operation = writes ? "Write" : "Read";
                AppendBody(_methods, Limits(body, "TValue", root), "TValue", "TLuminProfile", string.Empty,
                    "default(TFormatter)." + operation + "<TLuminProfile>", string.Empty, null);
            }
            _methods.Append('\n');
            return name;
        }

        /// <summary>Implements an exact root operation when no existing strategy has its semantics.</summary>
        /// <param name="formatter">The closed owner that implements this document direction.</param>
        /// <param name="call">The typed read or write operation.</param>
        /// <param name="target">The closed root with a forwarded options parameter.</param>
        internal void Bind(string formatter, SerializerCallModel call, string target)
        {
            _bindings.TryGetValue(formatter, out var binding);
            _bindings[formatter] = call.Writes ? (call.Payload, binding.Read, target) : (call.Payload, target, binding.Write);
        }

        /// <summary>Appends one concrete interface implementation to a closed document formatter.</summary>
        /// <param name="text">The generated source.</param>
        /// <param name="type">The closed payload type.</param>
        /// <param name="target">The exact state operation for this document direction.</param>
        /// <param name="write">Whether the operation writes.</param>
        private void AppendOperation(StringBuilder text, string type, string target, bool write)
        {
            string operation = write ? "Write" : "Read";
            string state = (_json ? "LuminPackJson" : "LuminPack") + (write ? "Writer" : "Reader");
            text.Append("            [MethodImpl(MethodImplOptions.AggressiveInlining)]\n            void ")
                .Append(Contract(write)).Append('<').Append(type).Append(">.").Append(operation).Append("<TOptions>(scoped ref ").Append(state).Append(" state, ")
                .Append(write ? "in " : "scoped ref ").Append(type).Append(" value)\n")
                .Append("                => ").Append(target).Append(write ? "(ref state, in value);\n" : "(ref state, ref value);\n");
        }

        /// <summary>Selects the existing reader or writer interface.</summary>
        /// <param name="write">Whether the operation writes.</param>
        /// <returns>The interface name.</returns>
        private string Contract(bool write) => (_json ? "ILuminPackJson" : "ILuminPack") + (write ? "Writer" : "Reader");

        /// <summary>Publishes the shared methods and the required closed bindings.</summary>
        /// <param name="sources">The generated source contributions.</param>
        internal void Publish(List<GeneratedSource> sources)
        {
            if (_entries.Count == 0)
                return;
            var text = new StringBuilder(Header).Append(FacadeOpen).Append(_methods);
            if (_rawSlice)
                text.Append(RawBufferSlice).Append('\n');
            foreach (var entry in _bindings)
            {
                var (type, read, write) = entry.Value;
                text.Append("        internal readonly partial struct ").Append(entry.Key).Append(" : ");
                if (read != null)
                    text.Append(Contract(false)).Append('<').Append(type).Append('>');
                if (write != null)
                {
                    if (read != null)
                        text.Append(", ");
                    text.Append(Contract(true)).Append('<').Append(type).Append('>');
                }
                text.Append("\n        {\n");
                if (read != null)
                    AppendOperation(text, type, read, false);
                if (write != null)
                    AppendOperation(text, type, write, true);
                text.Append("        }\n\n");
            }
            text.Append("    }\n}\n");
            sources.Add(new GeneratedSource("LuminPackGen.DocumentFormatters.g.cs", text.ToString(), _json ? GenerationKind.Json : GenerationKind.Binary));
        }
    }
}
