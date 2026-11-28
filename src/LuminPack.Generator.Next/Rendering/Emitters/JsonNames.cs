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
    /// <summary>Keeps a name's serialized bytes and table location for one rendered JSON file.</summary>
    internal readonly struct AcceptedName(string name, int index, string suffix, bool separateTable = false)
    {
        internal readonly string Name = name;
        internal readonly int Index = index;
        internal readonly string Suffix = suffix;
        internal readonly byte[] Utf8 = Encoding.UTF8.GetBytes(name);

        /// <summary>Spells the name table used by the selected lookup.</summary>
        /// <param name="utf8">Whether the lookup receives UTF-8 bytes.</param>
        /// <returns>The table member holding this name.</returns>
        internal string Table(bool utf8) =>
            (separateTable ? "LuminPackOldNames." : "") + (utf8 ? "Utf8." : "Utf16.") + Suffix;
    }

    /// <summary>Spells a member's table suffix, keeping a leading <c>U_</c> from colliding with the UTF-8 prefix.</summary>
    /// <param name="name">The member name.</param>
    /// <returns>The table suffix.</returns>
    internal static string MemberSuffix(string name) => name.TrimStart('U').StartsWith("_", System.StringComparison.Ordinal) ||
        // A field cannot share the name of its name-table class.
        name is "Utf8" or "Utf16" or "Utf8Head" or "Utf16Head" ? "U" + name : name;

    /// <summary>Groups accepted names and writes the unordered lookup switch in their original order.</summary>
    /// <param name="writer">The generated source writer.</param>
    /// <param name="names">The accepted names in their original dispatch order.</param>
    /// <param name="utf8">Whether the input span contains UTF-8 bytes.</param>
    /// <param name="tabbedReturn">Whether to preserve the reference lookup's tab in nested return lines.</param>
    internal static void WriteLookupSwitch(CodeWriter writer, AcceptedName[] names,
        bool utf8, bool tabbedReturn = false)
    {
        bool small = names.Length <= 8 || JsonNameDispatch.HasSmallBuckets(names.Select(item => utf8 ? item.Utf8.Length : item.Name.Length));
        var groups = names.GroupBy(item => small ? (ulong)(utf8 ? item.Utf8.Length : item.Name.Length)
            : utf8 ? ComputeUtf8BytesHash(item.Utf8) : ComputeUtf16Hash(item.Name));
        writer.Line(small ? "switch (name.Length)" : "switch (" + JsonNameDispatch.HashExpression(utf8) + ")");
        writer.Open();
        foreach (var group in groups)
        {
            writer.Line("case " + group.Key.ToString(CultureInfo.InvariantCulture) + (small ? ":" : "UL:"));
            writer.Indented(() =>
            {
                foreach (var item in group)
                {
                    string condition = JsonNameComparison.Condition(utf8, item.Name, item.Utf8, item.Table(utf8));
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
