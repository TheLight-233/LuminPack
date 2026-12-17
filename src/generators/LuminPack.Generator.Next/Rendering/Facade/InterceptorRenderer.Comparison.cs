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
        var helpers = new Dictionary<FormatterStorageModel, string>();
        var fallback = new List<(string Type, string Method)>();
        using var w = new CodeWriter(0);
        int index = 0;
        foreach (var group in comparisons.GroupBy(item => item.Payload).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            BinaryComparison item = group.First();
            string collection = item.Collection ? "true" : "false";
            string method = "CompareBinary" + (index++).ToString(CultureInfo.InvariantCulture);
            string call;
            if (item.Storage == ComparisonStorage.Packed)
            {
                call = core + "Packed(left, right, " + item.Layout.WireSize.ToString(CultureInfo.InvariantCulture) + ", " + collection + ")";
            }
            else
            {
                bool tagged = item.Storage == ComparisonStorage.Tagged;
                if (!helpers.TryGetValue(item.Layout, out string? helper))
                {
                    helper = "BinaryFields" + helpers.Count.ToString(CultureInfo.InvariantCulture);
                    helpers.Add(item.Layout, helper);
                    w.Line("private static class " + helper);
                    w.Open();
                    FormatterStorageEmitter.Support(w, item.Layout);
                    string layout = FormatterStorageEmitter.Layout(item.Layout);
                    w.Line("internal static bool Match(" + inputs + (tagged ? "" : ", bool collection") + ") =>");
                    w.IndentedLine(core + (tagged ? "Tagged<" + layout + ">(left, right);" :
                        "Native<" + item.Layout.Type + ", " + layout + ">(left, right, collection);"));
                    w.Close();
                    w.Blank();
                }
                call = helper + ".Match(left, right" + (tagged ? "" : ", " + collection) + ")";
            }
            foreach (string site in group.Select(entry => entry.Location).Distinct().OrderBy(site => site, StringComparer.Ordinal))
            {
                if (site.Length == 0)
                    fallback.Add((item.Payload, method));
                else
                    w.Line(site);
            }
            w.Line("internal static bool " + method + "(" + inputs + ") =>");
            w.IndentedLine(call + ";");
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
    }
}
