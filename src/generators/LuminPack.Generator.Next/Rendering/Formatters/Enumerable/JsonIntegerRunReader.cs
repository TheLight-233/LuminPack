using System;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Shares checked JSON integer array staging across exact built-in scalar collections.</summary>
internal static class JsonIntegerRunReader
{
    /// <summary>Rejects a container already selected as a primitive numeric element.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="scalar">The actual element or its shared formatter placeholder.</param>
    internal static void RejectNestedNumber(CodeWriter w, string scalar)
    {
        // A standalone scalar read can select the next token after a container opener.
        // The collection loop has already selected an element and must not enter another rank.
        string type = GenericFormatterReuse.Real(scalar);
        bool integer = type is "sbyte" or "byte" or "short" or "ushort" or "int" or "uint" or "long" or "ulong";
        if (!integer && type is not ("float" or "double" or "decimal"))
            return;

        string token = w.A("LuminPackJsonReader") + ".JsonTokenType.";
        string expected = integer ? "an integer" : "a numeric";
        w.Line("if (reader.CurrentTokenType == " + token + "ArrayStart || reader.CurrentTokenType == " + token + "ObjectStart)");
        w.Indented(() => w.Line(w.A("LuminPackExceptionHelper") + ".ThrowFormatException(\"Expected " + expected + " array element.\");"));
    }

    /// <summary>Checks the selected element contract and the referenced reader.</summary>
    /// <param name="set">The framework formatter set.</param>
    /// <param name="collection">The exact collection type.</param>
    /// <param name="scalar">The element spelling.</param>
    /// <returns>Whether the runtime can stage this collection.</returns>
    internal static bool Supports(SharedFormatterSet set, string collection, string scalar) =>
        (GenericFormatterReuse.Real(scalar) is "int" or "long" or "uint" or "ulong" or "short" or "ushort" or "byte" or "sbyte") &&
        set.FindFormatter(GenericFormatterReuse.Real(scalar)) is { Definition: FormatterDefinitions.Scalar, Underlying: null } &&
        set.FindFormatter(collection)?.Supports("ReadJsonIntegerRun") == true;

    /// <summary>Bounds the optional local integer storage to 256 bytes with a known element width.</summary>
    /// <param name="set">The active formatter set.</param>
    /// <param name="collection">The collection owner.</param>
    /// <param name="scalar">The element spelling in the generated source.</param>
    /// <returns>The local slot count, or zero for the existing lease.</returns>
    internal static int LocalSlots(SharedFormatterSet set, string collection, string scalar)
    {
        if (set.Options is not { Net8: true, Unity: false, CSharpVersion: >= 1100 } ||
            set.FindFormatter(collection)?.Supports("ReadJsonLocalIntegers") != true)
            return 0;
        return scalar switch
        {
            "int" or "uint" or "short" or "ushort" or "byte" or "sbyte" => 64,
            "long" or "ulong" => 32,
            _ => 0
        };
    }

    /// <summary>Publishes a complete array with the owner's exact storage and version behavior.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="set">The framework formatter set.</param>
    /// <param name="collection">The exact collection type.</param>
    /// <param name="scalar">The element spelling.</param>
    /// <param name="shape">The contiguous storage contract.</param>
    internal static void Emit(CodeWriter w, SharedFormatterSet set, string collection, string scalar, ContiguousShape shape)
    {
        bool commitList = shape == ContiguousShape.List && set.FindFormatter(collection)?.Supports("JsonListCommit") == true;
        if (Supports(set, collection, scalar))
            Lease(w, scalar, () => Publish(w, collection, scalar, shape, commitList), localSlots: LocalSlots(set, collection, scalar));
        else if (GenericFormatterReuse.Real(scalar) is "float" or "double" &&
            set.FindFormatter(collection)?.Supports("ReadJsonFloatingPointRun") == true &&
            set.FindFormatter(GenericFormatterReuse.Real(scalar)) is { Definition: FormatterDefinitions.Scalar, Underlying: null })
        {
            if (shape == ContiguousShape.Array && set.FindFormatter(collection)?.Supports("ReadJsonFreshFloatingPointArray") == true)
            {
                w.Line("if (value is null && reader.TryReadFreshFloatingPointArray<TLuminProfile, " + scalar + ">(out var complete))");
                w.Open();
                w.Line("value = complete;");
                w.Line("return;");
                w.Close();
            }
            Lease(w, scalar, () => Publish(w, collection, scalar, shape, commitList), operation: "TryRentFloatingPointArray");
        }
        else if (set.FindFormatter(collection)?.Supports("ReadJsonPrimitiveRun") == true)
        {
            var element = set.FindFormatter(GenericFormatterReuse.Real(scalar));
            if (element is { Definition: GenericIdentity.Nullable, Arguments.Length: 1 })
                element = set.FindFormatter(element.Arguments[0].Type);
            if (element is { Definition: FormatterDefinitions.Scalar, Underlying: null })
                Lease(w, scalar, () => Publish(w, collection, scalar, shape, commitList), operation: "TryRentPrimitiveArray");
        }
    }

    /// <summary>Publishes an ordinary contiguous collection from the validated lease.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="collection">The closed collection type.</param>
    /// <param name="scalar">The element spelling.</param>
    /// <param name="shape">The destination storage contract.</param>
    /// <param name="commitList">Whether the runtime supports a complete list commit.</param>
    private static void Publish(CodeWriter w, string collection, string scalar, ContiguousShape shape, bool commitList)
    {
        switch (shape)
        {
            case ContiguousShape.Array:
                w.Line("if (value is not null && value.Length == runCount && value.GetType() == typeof(" + collection + "))");
                w.Indented(() => w.Line("run.CopyTo(value);"));
                w.Line("else");
                w.Indented(() => w.Line("value = run.ToArray();"));
                break;
            case ContiguousShape.ImmutableArray:
                const string bytes = "global::System.Runtime.InteropServices.MemoryMarshal.AsBytes";
                if (GenericIdentity.NullableScalar(GenericFormatterReuse.Real(scalar)) != null)
                    w.Line("if (value.IsDefault || !global::System.MemoryExtensions.SequenceEqual(value.AsSpan(), run, global::System.Collections.Generic.EqualityComparer<" + scalar + ">.Default))");
                else
                    w.Line("if (value.IsDefault || !global::System.MemoryExtensions.SequenceEqual(" + bytes + "(value.AsSpan()), " + bytes + "(run)))");
                w.Indented(() => w.Line("value = global::System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(run.ToArray());"));
                break;
            case ContiguousShape.List:
                if (commitList)
                {
                    w.Line("value = global::LuminPack.Code.LuminPackMarshal.CommitJsonList(value, run);");
                    break;
                }
                w.Line("if (value is null || value.GetType() != typeof(" + collection + "))");
                w.Indented(() => w.Line("value = new " + collection + "(runCount);"));
                w.Line("run.CopyTo(global::LuminPack.Code.LuminPackMarshal.GetListSpan(value, runCount));");
                break;
            case ContiguousShape.Memory:
                w.Line("if (global::LuminPack.Code.LuminPackMarshal.TryGetExactArray(value, out var runStorage, out var offset, out var size) && size == runCount)");
                w.Indented(() => w.Line("run.CopyTo(new global::System.Span<" + scalar + ">(runStorage, offset, size));"));
                w.Line("else");
                w.Indented(() => w.Line("value = new " + collection + "(run.ToArray());"));
                break;
            case ContiguousShape.ArraySegment:
                w.Line("if (value.Array is { } runStorage && runStorage.GetType() == typeof(" + scalar + "[]) && value.Count == runCount)");
                w.Indented(() => w.Line("run.CopyTo(new global::System.Span<" + scalar + ">(runStorage, value.Offset, runCount));"));
                w.Line("else");
                w.Indented(() => w.Line("value = new " + collection + "(run.ToArray());"));
                break;
            case ContiguousShape.ReadOnlyMemory:
            case ContiguousShape.ReadOnlySequence:
                w.Line("value = new " + collection + "(run.ToArray());");
                break;
        }
    }

    /// <summary>Emits the staged array and its unconditional return on success or failure.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="scalar">The exact element spelling.</param>
    /// <param name="publish">Emits publication of the checked elements.</param>
    /// <param name="guard">A runtime restriction to check before consuming the input.</param>
    /// <param name="profile">The profile parameter in the generated reader.</param>
    /// <param name="operation">The verified runtime entry point.</param>
    /// <param name="localSlots">Number of private integer slots available before the lease, or zero.</param>
    internal static void Lease(CodeWriter w, string scalar, Action publish, string guard = "", string profile = "TLuminProfile",
        string operation = "TryRentIntegerArray", int localSlots = 0)
    {
        string arguments = "<" + profile + ", " + scalar + ">";
        if (localSlots != 0)
        {
            w.Line("global::System.Span<" + scalar + "> localRun = stackalloc " + scalar + "[" + localSlots + "];");
            w.Line(scalar + "[] runBuffer = null!;");
            w.Line("if (" + guard + "(reader.TryReadLocalIntegerRun" + arguments + "(localRun, out int runCount) ||");
            w.Line("    reader." + operation + arguments + "(out runBuffer, out runCount)))");
        }
        else
            w.Line("if (" + guard + "reader." + operation + arguments + "(out var runBuffer, out int runCount))");
        w.Open();
        w.Line("try");
        w.Open();
        string span = "global::System.ReadOnlySpan<" + scalar + ">";
        if (localSlots != 0)
            w.Line(span + " run = runBuffer is null ? localRun.Slice(0, runCount) : new " + span + "(runBuffer, 0, runCount);");
        else
            w.Line("var run = new " + span + "(runBuffer, 0, runCount);");
        publish();
        w.Line("return;");
        w.Close();
        w.Line("finally");
        w.Open();
        string release = "global::System.Buffers.ArrayPool<" + scalar + ">.Shared.Return(runBuffer);";
        w.Line(localSlots != 0 ? "if (runBuffer is not null) " + release : release);
        w.Close();
        w.Close();
    }
}
