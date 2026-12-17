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
    /// <summary>Binds direct comparisons to storage descriptors without retaining any serialization entry.</summary>
    /// <param name="output">The opened serializer facade.</param>
    /// <param name="comparisons">The comparison calls collected from this compilation.</param>
    private static void Comparisons(StringBuilder output, IReadOnlyList<BinaryComparison> comparisons)
    {
        const string inputs = "global::System.ReadOnlySpan<byte> left, global::System.ReadOnlySpan<byte> right";
        const string core = "global::LuminPack.Utility.LuminBinaryComparison.";
        const string cursor = core + "Cursor";
        var layouts = new Dictionary<ComparisonShape, (string Name, bool Direct, bool Nested)>();
        var parts = new Dictionary<ComparisonShape, string>();
        var fallback = new List<(string Type, string Method)>();
        using var w = new CodeWriter(0);
        int index = 0;
        foreach (var group in comparisons.GroupBy(item => item.Payload).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            BinaryComparison item = group.First();
            string method = "CompareBinary" + Number(index++);
            ComparisonShape shape = item.Shape;
            string call;
            bool direct = shape.DirectBlock != null;
            if (shape.DirectBlock is { } block)
            {
                string collection = shape == block ? "false" : "true";
                call = block.Storage == ComparisonStorage.Packed
                    ? core + "Packed(left, right, " + Number(block.Layout!.WireSize) + ", " + collection + ")"
                    : Layout(block, true) + ".Match(left, right" + (block.Storage == ComparisonStorage.Tagged ? "" : ", " + collection) + ")";
            }
            else
                call = Consume(shape);
            foreach (string site in group.Select(entry => entry.Location).Distinct().OrderBy(site => site, StringComparer.Ordinal))
            {
                if (site.Length == 0)
                    fallback.Add((item.Payload, method));
                else
                    w.Line(site);
            }
            w.Line("internal static bool " + method + "(" + inputs + ")" + (direct ? " =>" : ""));
            if (direct)
                w.IndentedLine(call + ";");
            else
            {
                w.Open();
                w.Line("var cursor = new " + cursor + "(left, right);");
                w.Line("return " + call + " && cursor.Complete;");
                w.Close();
            }
            w.Blank();
        }

        foreach (var pair in layouts)
        {
            var layout = pair.Key.Layout!;
            bool tagged = pair.Key.Storage == ComparisonStorage.Tagged;
            w.Line("private static class " + pair.Value.Name);
            w.Open();
            FormatterStorageEmitter.Support(w, layout);
            string operation = (tagged ? "Tagged<" : "Native<" + layout.Type + ", ") + FormatterStorageEmitter.Layout(layout) + ">";
            if (pair.Value.Direct)
            {
                w.Line("internal static bool Match(" + inputs + (tagged ? "" : ", bool collection") + ") =>");
                w.IndentedLine(core + operation + "(left, right" + (tagged ? "" : ", collection") + ");");
            }
            if (pair.Value.Nested)
            {
                w.Line("internal static bool Consume(ref " + cursor + " cursor, int count) =>");
                w.IndentedLine("cursor." + operation + "(count);");
            }
            w.Close();
            w.Blank();
        }

        if (fallback.Count != 0)
        {
            w.Line("static partial void TryBinaryEquals<T>(" + inputs + ", ref bool? result)");
            w.Open();
            foreach (var entry in fallback)
            {
                w.Line("if (typeof(T) == typeof(" + entry.Type + "))");
                w.Open();
                w.Line("result = " + entry.Method + "(left, right);");
                w.Line("return;");
                w.Close();
            }
            w.Close();
        }
        output.Append(Indent(Indent(w.Text)));

        static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

        static bool Empty(ComparisonShape shape) => shape.Storage == ComparisonStorage.Packed && shape.Layout!.WireSize == 0 ||
            shape.Storage == ComparisonStorage.Compound && shape.Children.All(Empty);

        string Layout(ComparisonShape shape, bool direct)
        {
            if (!layouts.TryGetValue(shape, out var item))
                item = ("BinaryFields" + Number(layouts.Count), false, false);
            layouts[shape] = (item.Name, item.Direct || direct, item.Nested || !direct);
            return item.Name;
        }

        // Publish each composite once, even when several roots or fields have the same wire shape.
        string Consume(ComparisonShape shape, string count = "1")
        {
            if (shape.Storage == ComparisonStorage.Packed)
                return "cursor.Packed(" + Number(shape.Layout!.WireSize) + ", " + count + ")";
            if (shape.Layout != null)
                return Layout(shape, false) + ".Consume(ref cursor, " + count + ")";
            if (shape.Strings is { } strings)
                return "cursor.Text(global::LuminPack.Option.LuminPackStringEncoding." +
                    (strings.Encoding == StringEncoding.Utf8 ? "UTF8" : "UTF16") +
                    ", global::LuminPack.Option.LuminPackStringRecording." + strings.Recording + ")";
            if (parts.TryGetValue(shape, out string? existing))
                return existing + "(ref cursor)";

            string name = "CompareFields" + Number(parts.Count);
            parts.Add(shape, name);
            bool sequence = shape.Storage is ComparisonStorage.Sequence or ComparisonStorage.Queue;
            bool bulk = sequence && shape.Children.Length == 1 && shape.Children[0].Layout != null;
            bool empty = shape.Children.All(Empty);
            string body = empty ? "true" :
                string.Join(" && ", shape.Children.Select(child => Consume(child, bulk ? "count" : "1")));
            w.Line("private static bool " + name + "(ref " + cursor + " cursor)");
            w.Open();
            if (sequence)
            {
                w.Line(shape.Storage == ComparisonStorage.Queue ? "int count = cursor.QueueCount();" :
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
            else if (shape.Storage == ComparisonStorage.Record)
            {
                w.Line("int present = cursor.Header(" + Number(shape.Header) + ");");
                w.Line("if (present != 1) return present == 0;");
            }
            else if (shape.Storage == ComparisonStorage.ValueRecord)
                w.Line("if (cursor.Header(" + Number(shape.Header) + ") != 1) return false;");
            w.Line("return " + body + ";");
            w.Close();
            w.Blank();
            return name + "(ref cursor)";
        }
    }
}
