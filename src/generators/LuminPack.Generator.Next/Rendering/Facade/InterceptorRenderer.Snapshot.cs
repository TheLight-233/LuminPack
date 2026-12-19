using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using LuminPack.SourceGenerator.Next.Model;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;
using LuminPack.SourceGenerator.Next.Rendering.Formatters;

namespace LuminPack.SourceGenerator.Next.Rendering.Facade;

internal static partial class InterceptorRenderer
{
    /// <summary>Binds snapshot hashes to storage descriptors without retaining any serialization entry.</summary>
    /// <param name="output">The opened serializer facade.</param>
    /// <param name="snapshots">The snapshot calls collected from this compilation.</param>
    private static void Snapshots(StringBuilder output, IReadOnlyList<BinarySnapshot> snapshots)
    {
        const string input = "global::System.ReadOnlySpan<byte> record";
        const string core = "global::LuminPack.Utility.LuminBinaryHash.";
        const string cursor = core + "Cursor";
        var layouts = new Dictionary<SnapshotShape, (string Name, bool Nested, bool Compressed)>();
        var parts = new Dictionary<SnapshotShape, string>();
        var recursive = new Dictionary<string, string>(StringComparer.Ordinal);
        var tracked = new Dictionary<string, int>(StringComparer.Ordinal);
        var fallback = new List<(string Type, string Method)>();
        using var w = new CodeWriter(0);
        int index = 0;
        foreach (var group in snapshots.GroupBy(item => item.Payload).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            BinarySnapshot item = group.First();
            string method = "HashBinary" + Number(index++);
            string call = Consume(item.Shape);
            foreach (string site in group.Select(entry => entry.Location).Distinct().OrderBy(site => site, StringComparer.Ordinal))
            {
                if (site.Length == 0)
                    fallback.Add((item.Payload, method));
                else
                    w.Line(site);
            }
            w.Line("internal static ulong " + method + "(" + input + ")");
            w.Open();
            w.Line("var cursor = new " + cursor + "(record);");
            w.Line("bool valid = " + call + ";");
            w.Line("return cursor.Finish(valid);");
            w.Close();
            w.Blank();
        }

        foreach (var pair in layouts)
        {
            var layout = pair.Key.Layout!;
            bool tagged = pair.Key.Storage == SnapshotStorage.Tagged;
            w.Line("private static class " + pair.Value.Name);
            w.Open();
            FormatterStorageEmitter.Support(w, layout);
            string operation = (tagged ? "Tagged<" : "Native<" + layout.Type + ", ") + FormatterStorageEmitter.Layout(layout) + ">";
            if (pair.Value.Nested)
            {
                w.Line("internal static bool Consume(ref " + cursor + " cursor, int count) =>");
                w.IndentedLine("cursor." + operation + "(count);");
            }
            if (pair.Value.Compressed)
            {
                w.Line("internal static bool Compressed(ref " + cursor + " cursor) =>");
                w.IndentedLine("cursor.Compressed<" + layout.Type + ", " + FormatterStorageEmitter.Layout(layout) + ">();");
            }
            w.Close();
            w.Blank();
        }

        if (fallback.Count != 0)
        {
            w.Line("static partial void TryBinaryHash<T>(" + input + ", ref ulong? result)");
            w.Open();
            foreach (var entry in fallback)
            {
                w.Line("if (typeof(T) == typeof(" + entry.Type + "))");
                w.Open();
                w.Line("result = " + entry.Method + "(record);");
                w.Line("return;");
                w.Close();
            }
            w.Close();
        }
        output.Append(Indent(Indent(w.Text)));

        static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

        static bool Empty(SnapshotShape shape) => shape.Storage == SnapshotStorage.Packed && shape.Layout!.WireSize == 0 ||
            shape.Storage == SnapshotStorage.Compound && shape.Children.All(Empty);

        string Layout(SnapshotShape shape, bool compressed = false)
        {
            if (!layouts.TryGetValue(shape, out var item))
                item = ("BinaryFields" + Number(layouts.Count), false, false);
            layouts[shape] = (item.Name, item.Nested || !compressed, item.Compressed || compressed);
            return item.Name;
        }

        // Publish each composite once, even when several roots or fields have the same wire shape.
        string Consume(SnapshotShape shape, string count = "1")
        {
            if (shape.Storage == SnapshotStorage.Recursive)
                return "(global::System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack() && " +
                    recursive[shape.Target!] + "(ref cursor))";
            if (shape.Storage == SnapshotStorage.Compressed)
            {
                var block = shape.Children[0];
                return block.Storage == SnapshotStorage.Packed
                    ? "cursor.Compressed(" + Number(block.Layout!.WireSize) + ")"
                    : Layout(block, compressed: true) + ".Compressed(ref cursor)";
            }
            if (shape.Storage == SnapshotStorage.Packed)
                return "cursor.Packed(" + Number(shape.Layout!.WireSize) + ", " + count + ")";
            if (shape.Layout != null)
                return Layout(shape) + ".Consume(ref cursor, " + count + ")";
            if (shape.Strings is { } strings)
                return "cursor.Text(global::LuminPack.Option.LuminPackStringEncoding." +
                    (strings.Encoding == StringEncoding.Utf8 ? "UTF8" : "UTF16") +
                    ", global::LuminPack.Option.LuminPackStringRecording." + strings.Recording + ")";
            if (parts.TryGetValue(shape, out string? existing))
                return existing + "(ref cursor)";

            string name = "HashFields" + Number(parts.Count);
            parts.Add(shape, name);
            if (shape.Target != null)
                recursive[shape.Target] = name;
            if (shape.Storage == SnapshotStorage.Union)
            {
                string[] cases = shape.Children.Select(child => Consume(child)).ToArray();
                w.Line("private static bool " + name + "(ref " + cursor + " cursor)");
                w.Open();
                bool indexed = shape.Tags.Length == 0;
                w.Line(indexed ? "switch (cursor.CompilerUnion())" : "switch (cursor.Union())");
                w.Open();
                w.Line(indexed ? "case -2: return true;" : "case 0: return true;");
                for (int i = 0; i < cases.Length; i++)
                {
                    string tag = indexed ? Number(i) : "0x" + shape.Tags[i].ToString("X8", CultureInfo.InvariantCulture) + "u";
                    w.Line("case " + tag + ": return " + cases[i] + ";");
                }
                w.Line("default: return false;");
                w.Close();
                w.Close();
                w.Blank();
                return name + "(ref cursor)";
            }
            bool sequence = shape.Storage is SnapshotStorage.Sequence or SnapshotStorage.Queue;
            bool bulk = sequence && shape.Children.Length == 1 && shape.Children[0].Layout != null;
            bool empty = shape.Children.All(Empty);
            string[] children = shape.Children.Select(child => Consume(child, bulk ? "count" : "1")).ToArray();
            string body = empty ? "true" : string.Join(" && ", children);
            if (shape.VersionProfile >= 0)
            {
                w.Line("private static class " + name + "Schema");
                w.Open();
                w.Line("internal static readonly " + core + "VersionTable Table = new " + core + "VersionTable(new ulong[]");
                w.Open();
                foreach (ulong word in shape.Descriptors)
                    w.Line("0x" + word.ToString("X16", CultureInfo.InvariantCulture) + "UL,");
                string aliases = string.Concat(shape.Aliases.Select(value => ", " + value.ToString(CultureInfo.InvariantCulture) + "u"));
                w.Close(aliases + ");");
                w.Close();
                w.Blank();
            }
            w.Line("private static bool " + name + "(ref " + cursor + " cursor)");
            w.Open();
            if (shape.TrackedType != null)
            {
                if (!tracked.TryGetValue(shape.TrackedType, out int id))
                    tracked.Add(shape.TrackedType, id = tracked.Count);
                w.Line("int reference = cursor.Reference(" + Number(id) + ");");
                w.Line("if (reference <= 0) return reference == 0;");
                if (shape.VersionProfile < 0)
                    w.Line("if (reference != " + Number(shape.Header + 1) + ") return false;");
            }
            if (sequence)
            {
                w.Line(shape.Storage == SnapshotStorage.Queue ? "int count = cursor.QueueCount();" :
                    "int count = cursor.Count(" + Number(shape.Header) + ");");
                if (empty)
                    body = "count >= 0";
                else if (!bulk)
                {
                    w.Line("if (count < 0) return false;");
                    w.Line("for (int i = 0; i < count; i++)");
                    w.Open();
                    w.Line("if (!(" + body + ")) return false;");
                    w.Close();
                    body = "true";
                }
            }
            else if (shape.Storage == SnapshotStorage.SizedField)
                body = "cursor.EnterField(out var scope) && " + body + " && cursor.ExitField(scope)";
            else if (shape.Storage == SnapshotStorage.FixedNullable)
            {
                w.Line("int present = cursor.Header(0);");
                w.Line("if (present != 1) return present == 0 && cursor.Padding(" + Number(shape.Header) + ");");
            }
            else if (shape.Storage is SnapshotStorage.Record or SnapshotStorage.ValueRecord)
            {
                string marker = shape.VersionProfile < 0 ? "cursor.Header(" + Number(shape.Header) + ")" :
                    "cursor.Version(" + Number(shape.VersionProfile) + ", " + name + "Schema.Table, out var map)";
                w.Line("int present = " + marker + ";");
                w.Line("if (present != 1) return " + (shape.Storage == SnapshotStorage.Record ? "present == 0" : "false") + ";");
                if (shape.VersionProfile >= 0)
                {
                    w.Line("int fields = map?.Count ?? " + Number(children.Length) + ";");
                    if (shape.TrackedType != null)
                        w.Line("if (reference != fields + 1) return false;");
                    w.Line("for (int i = 0; i < fields; i++)");
                    w.Open();
                    w.Line("switch (map == null ? i : map.GetSlot(i))");
                    w.Open();
                    for (int i = 0; i < children.Length; i++)
                        w.Line("case " + Number(i) + ": if (!(" + children[i] + ")) return false; break;");
                    w.Line("default: return false;");
                    w.Close();
                    w.Close();
                    body = "true";
                }
            }
            w.Line("return " + body + ";");
            w.Close();
            w.Blank();
            return name + "(ref cursor)";
        }
    }
}
