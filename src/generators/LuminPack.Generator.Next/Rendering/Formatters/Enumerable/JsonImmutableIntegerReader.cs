using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Publishes complete integer runs through verified immutable sequence and set factories.</summary>
internal static class JsonImmutableIntegerReader
{
    /// <summary>Selects a callback-free construction that does not retain or mutate the decoded buffer.</summary>
    /// <param name="set">The available formatter owners and runtime signatures.</param>
    /// <param name="w">The generated source writer.</param>
    /// <param name="collection">The public concrete or interface type.</param>
    /// <param name="scalar">The exact integer element spelling.</param>
    /// <param name="family">The immutable implementation returned by the owner.</param>
    internal static void Emit(SharedFormatterSet set, CodeWriter w, string collection, string scalar, string family)
    {
        if (!JsonIntegerRunReader.Supports(set, collection, scalar) ||
            set.FindFormatter(collection) is not { } formatter || !formatter.Supports("ImmutableScalarPayload"))
            return;
        const string tree = "global::LuminPack.Utility.LuminTreeStorage.";
        const string access = "global::LuminPack.Code.LuminPackCollectionAccess.";
        string? factory = family switch
        {
            "ImmutableList" when formatter.Supports("ImmutableListConstruction") => tree + "CreateImmutableList",
            "ImmutableQueue" when formatter.Supports("ImmutableQueueConstruction") => access + "CreateImmutableQueue",
            "ImmutableHashSet" when formatter.Supports("BuildFrameworkImmutableHashSet") => tree + "CreateFrameworkImmutableHashSet",
            "ImmutableSortedSet" when formatter.Supports("BuildBinaryImmutableSortedSet") => tree + "CreateImmutableSortedSet",
            _ => null,
        };
        bool useSpan = family is "ImmutableQueue" or "ImmutableList" && formatter.Supports("ImmutableSpan");
        if (factory == null && !useSpan && family != "ImmutableStack")
            return;
        string type = "global::System.Collections.Immutable." + family + "<" + scalar + ">";
        JsonIntegerRunReader.Lease(w, scalar, () =>
        {
            string minimum = family == "ImmutableStack" ? "128" : "16";
            w.Line("if (runCount >= " + minimum + " && LuminImmutablePayload.TryMatch<" + type + ">(value,");
            w.Line("    global::System.Runtime.InteropServices.MemoryMarshal.AsBytes(run), out var priorRun))");
            w.Open();
            w.Line("value = priorRun;");
            w.Line("return;");
            w.Close();
            if (family == "ImmutableStack")
            {
                w.Line("var runStack = " + type + ".Empty;");
                w.Line("for (int i = runCount - 1; i >= 0; i--)");
                w.Indented(() => w.Line("runStack = runStack.Push(run[i]);"));
                w.Line("value = runStack;");
            }
            else if (factory != null)
                w.Line("value = " + factory + "(runBuffer, runCount);");
            else
                w.Line("value = global::System.Collections.Immutable." + family + ".Create(run);");
            if (family == "ImmutableStack")
                w.Line("if (runCount >= 128) LuminImmutablePayload.Record(value, runBuffer, runCount);");
            else
                w.Line("LuminImmutablePayload.Record(value, runBuffer, runCount);");
        });
    }
}
