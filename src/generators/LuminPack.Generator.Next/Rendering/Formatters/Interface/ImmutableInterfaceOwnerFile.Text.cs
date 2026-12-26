using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

internal static partial class ImmutableInterfaceOwnerFile
{
    /// <summary>Requires an exact immutable traversal that does not force the queue's lazy reversal.</summary>
    /// <param name="c">The closed sequence owner.</param>
    /// <param name="family">The concrete immutable sequence family.</param>
    /// <returns>Whether the reader can use strings from an immutable sequence as seeds.</returns>
    private static bool CanSeedText(EnumerableOwnerContext c, string family) =>
        c.Text && (family == "ImmutableStack" || family == "ImmutableList" && c.Supports("CopyImmutableListTree") ||
            family == "ImmutableQueue" && c.Supports("ImmutableQueueTraversal"));

    /// <summary>Chooses a candidate only when the built-in JSON codec can retain equal UTF-16 strings.</summary>
    /// <param name="c">The closed sequence owner.</param>
    /// <param name="family">The concrete immutable sequence family.</param>
    /// <param name="concrete">The exact framework type that a successful read would publish.</param>
    /// <param name="weak">The weak reference shared by this type's concrete and interface readers.</param>
    private static void BeginJsonText(EnumerableOwnerContext c, string family, string concrete, string weak)
    {
        var w = c.W;
        if (family == "ImmutableList")
            w.Line("int seeded = 0;");
        w.Line("bool track = global::LuminPack.Core.LuminPackJsonReader.CanStageCollection<TLuminProfile>(includeTokens: true) &&");
        w.Line("    default(TLuminProfile).JsonByteCount(1) == sizeof(char);");
        w.Line("var candidate = track ? value as " + concrete + " : null;");
        w.Line("if (track && value is null) " + weak + ".TryGetTarget(out candidate);");
        if (family == "ImmutableQueue")
        {
            w.Line(Namespace + "ImmutableStack<string>? remaining = null;");
            w.Line("if (candidate is not null && global::LuminPack.Code.LuminPackCollectionAccess.TryGetImmutableQueueTraversal(");
            w.Line("    candidate, out var front, out var back, out _) && back!.IsEmpty)");
            w.Indented(() => w.Line("remaining = front;"));
        }
        else if (family == "ImmutableStack")
            w.Line("var remaining = candidate;");
        // Bound speculative list storage by the reference staging slot limit.
        if (family == "ImmutableList")
            w.Line("bool same = candidate is { Count: >= 16 and <= 4096 };");
        else
            w.Line("bool same = remaining is not null;");
    }

    /// <summary>Decodes a string against a matching prefix and switches to fresh reads after the first difference.</summary>
    /// <param name="c">The closed sequence owner.</param>
    /// <param name="family">The concrete immutable sequence family.</param>
    /// <param name="owner">The generated string reader.</param>
    /// <param name="pool">The staging owner for the JSON element buffer.</param>
    private static void ReadJsonTextItem(EnumerableOwnerContext c, string family, string owner, string pool)
    {
        var w = c.W;
        w.Line("string item;");
        w.Line(family == "ImmutableList" ? "if (same && count < candidate!.Count)" : "if (same && !remaining!.IsEmpty)");
        w.Open();
        if (family == "ImmutableList")
            w.Line("string? prior = count == 0 ? candidate[0] : items![count];");
        else
        {
            w.Line("string? prior = remaining.Peek();");
            w.Line("remaining = remaining.Pop();");
        }
        w.Line("item = prior!;");
        w.Line(owner + ".Read<TLuminProfile>(ref reader, ref item);");
        w.Line("same = global::System.Object.ReferenceEquals(prior, item);");
        if (family == "ImmutableList")
        {
            w.Line("if (same && count == 0)");
            w.Open();
            w.Line("items = " + pool + ".Rent(candidate.Count);");
            // Even an early close or failed suffix must clear all references copied into the lease.
            w.Line("seeded = candidate.Count;");
            w.Line("capacity = items.Length;");
            w.Line("first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(items);");
            w.Line("global::LuminPack.Utility.LuminTreeStorage.CopyTo(candidate, items);");
            w.Close();
        }
        w.Close();
        w.Line("else");
        w.Open();
        w.Line("same = false;");
        w.Line("item = default!;");
        w.Line(owner + ".Read<TLuminProfile>(ref reader, ref item);");
        w.Close();
    }

    /// <summary>Checks immutable string seeds in wire order before constructing a replacement sequence.</summary>
    /// <param name="c">The closed sequence owner and writer.</param>
    /// <param name="family">The concrete immutable sequence family.</param>
    /// <param name="build">The existing staged construction path.</param>
    private static void ReadLinearText(EnumerableOwnerContext c, string family, System.Action<EnumerableOwnerContext> build)
    {
        var w = c.W;
        string target = Namespace + family + "<string>";
        string cache = "LuminImmutableCandidate<" + target + ">.Last";
        bool list = family == "ImmutableList";
        bool queue = family == "ImmutableQueue";
        TextProbeGuard(w);
        c.PooledRead(() =>
        {
            build(c);
            w.Line("if (track) " + cache + ".SetTarget((" + target + ")value);");
        }, fill: () =>
        {
            w.Line("int filled = 0;");
            w.Line("if (track)");
            w.Open();
            w.Line("var candidate = value as " + target + ";");
            w.Line("if (value is null) " + cache + ".TryGetTarget(out candidate);");
            if (queue)
            {
                // Probing a read candidate must not initialize its lazy reversal.
                w.Line("if (candidate is not null && global::LuminPack.Code.LuminPackCollectionAccess.TryGetImmutableQueueTraversal(");
                w.Line("    candidate, out var front, out var back, out _) && back!.IsEmpty)");
            }
            else
                w.Line(list ? "if (candidate is not null && candidate.Count == length)" : "if (candidate is not null)");
            w.Open();
            if (list)
                ReadListCandidate(w, cache);
            else
            {
                w.Line("bool same = true;");
                w.Line("var remaining = " + (queue ? "front!" : "candidate") + ";");
                w.Line("while (filled < length && !remaining.IsEmpty)");
                w.Open();
                w.Line("string? prior = remaining.Peek();");
                w.Line("remaining = remaining.Pop();");
                w.Line("string? decoded = operationState.Read<TLuminProfile>(prior);");
                w.Line("pooled[filled++] = decoded!;");
                w.Line("if (!global::System.Object.ReferenceEquals(prior, decoded))");
                w.Open();
                w.Line("same = false;");
                w.Line("break;");
                w.Close();
                w.Close();
                w.Line("if (same && filled == length && remaining.IsEmpty)");
                w.Open();
                w.Line("value = candidate;");
                w.Line("goto operationComplete_RootRead;");
                w.Close();
            }
            w.Close();
            w.Close();
            bool slots = list && c.Supports("ReadImmutableListStrings");
            if (slots)
            {
                w.Line("if (track)");
                w.Open();
                w.Line("var tail = new global::System.Span<string?>(pooled, filled, length - filled);");
                // A second mismatch in the first three records bypasses the tree copy.
                w.Line("if (filled <= 3) tail.Clear();");
                w.Line("operationState.ReadStrings<TLuminProfile>(tail);");
                w.Close();
                w.Line("else");
                w.Open();
            }
            w.Line("for (; filled < length; filled++)");
            w.Indented(() => w.Line("pooled[filled] = operationState.Read<TLuminProfile>((string?)null);"));
            if (slots)
                w.Close();
        });
    }

    /// <summary>Retains a verified list or shares its unmodified branches after one replacement.</summary>
    /// <param name="w">The destination formatter writer.</param>
    /// <param name="cache">The completed list's weak reference.</param>
    private static void ReadListCandidate(CodeWriter w, string cache)
    {
        // Probe a short prefix before copying the tree, so one common slot cannot trigger a full copy.
        w.Line("int changed = -1;");
        Probe(prefix: true);
        w.Line("if (filled == 3)");
        w.Open();
        w.Line("string? replacement = changed < 0 ? null : pooled[changed];");
        w.Line("global::LuminPack.Utility.LuminTreeStorage.CopyTo(candidate, pooled);");
        w.Line("if (changed >= 0) pooled[changed] = replacement!;");
        Probe(prefix: false);
        w.Close();
        w.Line("if (filled == length)");
        w.Open();
        w.Line("if (changed < 0)");
        w.Indented(() => w.Line("value = candidate;"));
        w.Line("else");
        w.Open();
        w.Line("var updated = candidate.SetItem(changed, pooled[changed]);");
        w.Line("value = updated;");
        w.Line(cache + ".SetTarget(updated);");
        w.Close();
        w.Line("goto operationComplete_RootRead;");
        w.Close();
        // The second replacement has already been decoded when the loop breaks.
        w.Line("filled++;");

        void Probe(bool prefix)
        {
            w.Line("for (; filled < " + (prefix ? "3" : "length") + "; filled++)");
            w.Open();
            w.Line("string? prior = " + (prefix ? "candidate" : "pooled") + "[filled];");
            w.Line("string? decoded = operationState.Read<TLuminProfile>(prior);");
            if (prefix)
                w.Line("pooled[filled] = decoded!;");
            w.Line("if (!global::System.Object.ReferenceEquals(prior, decoded))");
            w.Open();
            if (!prefix)
                w.Line("pooled[filled] = decoded!;");
            w.Line("if (changed >= 0) break;");
            w.Line("changed = filled;");
            w.Close();
            w.Close();
        }
    }

    /// <summary>Limits comparisons against a previous result to built-in binary text profiles.</summary>
    /// <param name="w">The destination formatter writer.</param>
    /// <param name="minimum">The minimum number of entries for the selected family.</param>
    internal static void TextProbeGuard(CodeWriter w, int minimum = 16)
    {
        const string options = "global::LuminPack.Option.";
        const string match = "typeof(TLuminProfile) == typeof(" + options;
        w.Line("bool track = length >= " + minimum.ToString(System.Globalization.CultureInfo.InvariantCulture) + " && (" + match + "LuminPackUtf16LengthOptions) || " + match + "LuminPackUtf8LengthOptions) ||");
        w.Line("    " + match + "LuminPackUtf16TokenOptions) || " + match + "LuminPackUtf8TokenOptions) ||");
        w.Line("    " + match + "LuminPackUtf16VarIntOptions) || " + match + "LuminPackUtf8VarIntOptions) ||");
        w.Line("    " + match + "LuminPackDefaultOptions) ||");
        w.Line("    " + match + "LuminPackFixedOptions<" + options + "LuminPackUtf16LengthOptions>) ||");
        w.Line("    " + match + "LuminPackFixedOptions<" + options + "LuminPackDefaultOptions>));");
    }
}
