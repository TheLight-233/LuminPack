using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

/// <summary>Spells JSON name-table identifiers and computes the hashes their dispatch uses.</summary>
/// <remarks>The JSON emitter groups names by length for small tables or sparse length buckets, and by XXH3 otherwise. Both the member suffix
/// and the hash are part of the generated lookup, so they must remain identical across generators.</remarks>
internal static class JsonNames
{
    /// <summary>Spells a member's table suffix, keeping a leading <c>U_</c> from colliding with the UTF-8 prefix.</summary>
    /// <param name="name">The member name.</param>
    /// <returns>The table suffix.</returns>
    internal static string MemberSuffix(string name) => name.TrimStart('U').StartsWith("_", System.StringComparison.Ordinal) ||
        // A field cannot share the name of its name-table class.
        name is "Utf8" or "Utf16" or "Utf8Head" or "Utf16Head" ? "U" + name : name;

    /// <summary>Groups accepted names and writes the unordered lookup switch in their original order.</summary>
    /// <param name="writer">The generated source writer.</param>
    /// <param name="candidates">Current names, followed by their aliases and any reference metadata.</param>
    /// <param name="utf8">Whether the input span contains UTF-8 bytes.</param>
    /// <param name="tabbedReturn">Whether to preserve the reference lookup's tab in nested return lines.</param>
    internal static void WriteLookupSwitch(CodeWriter writer, IEnumerable<(string Name, int Index, string Table)> candidates,
        bool utf8, bool tabbedReturn = false)
    {
        var names = candidates.Select(item => (item.Name, item.Index, item.Table,
            Bytes: utf8 ? Encoding.UTF8.GetBytes(item.Name) : null)).ToArray();
        bool small = names.Length <= 8 || JsonNameDispatch.HasSmallBuckets(names.Select(item => item.Bytes?.Length ?? item.Name.Length));
        var groups = names.GroupBy(item => small ? (ulong)(item.Bytes?.Length ?? item.Name.Length)
            : item.Bytes is { } bytes ? ComputeUtf8BytesHash(bytes) : ComputeUtf16Hash(item.Name));
        writer.Line(small ? "switch (name.Length)" : "switch (" + JsonNameDispatch.HashExpression(utf8) + ")");
        writer.Open();
        foreach (var group in groups)
        {
            writer.Line("case " + group.Key.ToString(CultureInfo.InvariantCulture) + (small ? ":" : "UL:"));
            writer.Indented(() =>
            {
                foreach (var item in group)
                {
                    string condition = JsonNameComparison.Condition(utf8, item.Name, item.Bytes, item.Table);
                    writer.Line("if (" + condition + ")");
                    string result = "return " + item.Index.ToString(CultureInfo.InvariantCulture) + ";";
                    if (tabbedReturn)
                        writer.Line("\t" + result);
                    else
                        writer.IndentedLine(result);
                }
                writer.Line("break;");
            });
        }
        writer.Close();
    }

    /// <summary>Computes the XxHash3 of a UTF-8 name.</summary>
    /// <param name="bytes">The encoded name.</param>
    /// <returns>The 64-bit hash.</returns>
    internal static ulong ComputeUtf8BytesHash(byte[] bytes)
    {
        return global::LuminPack.Internal.XxHash3Algorithm.Compute(
            ref System.Runtime.InteropServices.MemoryMarshal.GetReference(new System.ReadOnlySpan<byte>(bytes)), (uint)bytes.Length);
    }

    /// <summary>Computes the XxHash3 of a UTF-16 name's bytes.</summary>
    /// <param name="text">The name.</param>
    /// <returns>The 64-bit hash.</returns>
    internal static ulong ComputeUtf16Hash(string text)
    {
        return global::LuminPack.Internal.XxHash3Algorithm.Compute(
            ref System.Runtime.CompilerServices.Unsafe.As<char, byte>(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(System.MemoryExtensions.AsSpan(text))),
            (uint)text.Length * sizeof(char));
    }
}
