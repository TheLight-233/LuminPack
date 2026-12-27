using System.Collections.Generic;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared owners of the closed immutable list, set, queue and stack interfaces and concrete types whose
/// element is a string, and of the interfaces whose element is a raw scalar.</summary>
/// <remarks>Known framework instances may select an exact traversal. Interface fallbacks count their enumeration.
/// Readers publish the completed framework collection and return any temporary element storage.</remarks>
internal static partial class ImmutableInterfaceOwnerFile
{
    private const string Namespace = "global::System.Collections.Immutable.";

    private static readonly EnumerableOwnerSpec ListSpec = CreateListSpec(allowStringSetReader: true);

    /// <summary>Selects the projectable element loop when the enclosing read limits individual strings.</summary>
    /// <param name="allowStringSetReader">Whether a helper can own the checked string reads.</param>
    /// <returns>The list and set operations for the current read policy.</returns>
    private static EnumerableOwnerSpec CreateListSpec(bool allowStringSetReader) =>
        new EnumerableOwnerSpec(Write, c => Read(c, Builder, allowStringSetReader), "staged.Add(item);",
            BeforeBuilder, AfterBuilder, readInlining: "NoInlining", outlineJson: true);

    /// <summary>Leaves individual string reads visible to the requesting root's limit projection.</summary>
    /// <param name="set">The shared owner catalog.</param>
    /// <param name="fact">The closed concrete or interface string set.</param>
    /// <returns>The projectable binary read body.</returns>
    internal static string RenderInputRead(SharedFormatterSet set, SequenceOwnerFact fact) =>
        EnumerableOwnerTemplate.Render(set, fact, GeneratedOperations.BinaryRead, CreateListSpec(allowStringSetReader: false));

    private static readonly EnumerableOwnerSpec QueueSpec = new EnumerableOwnerSpec(QueueWrite, c => Read(c, Queue),
        "staged = staged.Enqueue(item);", c => c.W.Line("var staged = " + Namespace + "ImmutableQueue<" + c.Scalar + ">.Empty;"),
        c => c.W.Line("value = staged;"), jsonCount: false, readInlining: "NoInlining", outlineJson: true);

    private static readonly EnumerableOwnerSpec StackSpec = new EnumerableOwnerSpec(StackWrite, c => Read(c, Stack),
        "staged.Add(item);", c => c.W.Line("var staged = new global::System.Collections.Generic.List<" + c.Scalar + ">();"), AfterStack,
        jsonCount: false, readInlining: "NoInlining", outlineJson: true);

    /// <summary>Renders an immutable list or set owner.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string RenderList(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, ListSpec);

    /// <summary>Renders an immutable set owner.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string RenderSet(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, ListSpec);

    /// <summary>Renders an immutable queue owner.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string RenderQueue(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, QueueSpec,
            inlineRawRead: set.FindFormatter(fact.DeclaredType)?.Supports("ImmutableFrontConstruction") == true);

    /// <summary>Renders an immutable stack owner.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string RenderStack(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations) =>
        EnumerableOwnerTemplate.Render(set, fact, operations, StackSpec,
            inlineRawRead: set.FindFormatter(fact.DeclaredType)?.Supports("ImmutableFrontConstruction") == true);

    // Use the outer family, since an element can itself be another immutable collection.
    /// <summary>Handles concrete for <c>ImmutableInterfaceOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <returns>The resulting text.</returns>
    private static string Concrete(EnumerableOwnerContext c)
    {
        int arguments = c.Sequence.IndexOf('<');
        if (arguments < 0)
            return string.Empty;
        return c.Sequence.Substring(0, arguments) switch
        {
            Namespace + "ImmutableSortedSet" => "ImmutableSortedSet",
            Namespace + "ImmutableHashSet" or Namespace + "IImmutableSet" => "ImmutableHashSet",
            Namespace + "ImmutableQueue" or Namespace + "IImmutableQueue" => "ImmutableQueue",
            Namespace + "ImmutableStack" or Namespace + "IImmutableStack" => "ImmutableStack",
            Namespace + "ImmutableList" or Namespace + "IImmutableList" => "ImmutableList",
            _ => string.Empty,
        };
    }

    /// <summary>Handles write for <c>ImmutableInterfaceOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Write(EnumerableOwnerContext c)
    {
        bool hash = WriteTree("ImmutableHashSet", "CopyImmutableHashTree");
        bool sorted = WriteTree("ImmutableSortedSet", "CopyImmutableSortedTree");
        bool list = WriteTree("ImmutableList", "CopyImmutableListTree");
        if (!hash && !sorted && !list)
            c.CountedWrite("value");
        else if (c.Sequence.StartsWith(Namespace + "IImmutable", System.StringComparison.Ordinal))
            c.CountedWriteFallback("value");

        bool WriteTree(string family, string capability)
        {
            if (!c.Supports(capability))
                return false;
            var w = c.W;
            ImmutableTreeTraversal.Select(w, c.Sequence, c.Scalar, family, source =>
            {
                w.Open();
                if (c.RawTreeElements && c.Supports("WriteRaw" + family))
                    w.Line("global::LuminPack.Utility.LuminTreeStorage.WriteRaw" + (family == "ImmutableList" ? "List" : "") +
                        "(ref operationState, " + source + ");");
                else
                {
                    w.Line("operationState.EnsureAdditionalCapacity(sizeof(int));");
                    w.Line("operationState.WriteCollectionHeader(" + source + ".Count);");
                    ImmutableTreeTraversal.Lease(w, source, c.Scalar, c.Supports("CollectionStaging"), () =>
                    {
                        if (c.Text && c.Supports("ImmutableStringRun"))
                            w.Line("operationState.WriteStrings<TLuminProfile>(" + ImmutableTreeTraversal.CapturedSpan + ");");
                        else if (c.ObjectWindow is { } window)
                        {
                            window.Write(w, "operationState", ImmutableTreeTraversal.CapturedSpan, "capturedCount", null);
                            w.Line("else");
                            w.Open();
                            c.CountedWrite(source, payloadOnly: true);
                            w.Close();
                        }
                        else
                            c.CountedWrite(source, payloadOnly: true);
                    });
                    w.Line("operationState.CheckBuffer();");
                }
                w.Line("goto operationComplete_RootWrite;");
                w.Close();
            });
            return true;
        }
    }

    /// <summary>Writes JSON tree.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="set">The shared formatter owners and publication options.</param>
    /// <param name="owner">The type or declaration that owns the operation.</param>
    /// <returns>Whether the input satisfies the write JSON tree check.</returns>
    internal static bool WriteJsonTree(EnumerableOwnerContext c, SharedFormatterSet set, string owner)
    {
        bool hash = Write("ImmutableHashSet", "CopyImmutableHashTree");
        bool sorted = Write("ImmutableSortedSet", "CopyImmutableSortedTree");
        bool list = Write("ImmutableList", "CopyImmutableListTree");
        return (hash || sorted || list) && !c.Sequence.StartsWith(Namespace + "IImmutable", System.StringComparison.Ordinal);

        bool Write(string family, string capability)
        {
            if (!c.Supports(capability))
                return false;
            var w = c.W;
            ImmutableTreeTraversal.Select(w, c.Sequence, c.Scalar, family, source =>
            {
                w.Open();
                ImmutableTreeTraversal.Lease(w, source, c.Scalar, c.Supports("CollectionStaging"), () =>
                {
                    if (JsonNumberRunWriter.TryEmit(w, set, c.Sequence, c.Scalar, ImmutableTreeTraversal.CapturedSpan, readBeforeSeparator: true))
                        return;
                    w.Line("bool isFirst = true;");
                    ImmutableTreeTraversal.Items(w, () =>
                        JsonSequenceElementWriter.Emit(w, set, c.Sequence, c.Scalar, owner, utf8Only: true));
                });
                w.Line("writer.WriteArrayEnd<TLuminProfile>();");
                w.Line("return;");
                w.Close();
            });
            return true;
        }
    }

    /// <summary>Reads JSON tree.</summary>
    /// <param name="set">The formatter owners and runtime capabilities.</param>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="owner">The type or declaration that owns the operation.</param>
    /// <param name="reader">The reader positioned at the input value.</param>
    /// <param name="integerRead">The integer read supplied to <c>ReadJsonTree</c>.</param>
    /// <returns>Whether the input satisfies the read JSON tree check.</returns>
    internal static bool ReadJsonTree(SharedFormatterSet set, EnumerableOwnerContext c, string owner, string reader, string? integerRead)
    {
        bool sorted = c.Supports("BuildOrderedImmutableSortedSet");
        string family = Concrete(c);
        bool linear = family == "ImmutableStack" || c.Supports("ImmutableSpan") && family is "ImmutableList" or "ImmutableQueue";
        if (!sorted && !linear && !c.Supports("BuildFrameworkImmutableHashSet"))
            return false;

        var w = c.W;
        string concrete = Namespace + family + "<" + c.Scalar + ">";
        JsonImmutableIntegerReader.Emit(set, w, c.Sequence, c.Scalar, family);
        bool staging = c.Supports("CollectionStaging");
        string pool = staging ? "global::LuminPack.Utility.LuminStaging<" + c.Scalar + ">" :
            "global::System.Buffers.ArrayPool<" + c.Scalar + ">.Shared";
        string clear = staging ? "count" : "global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + c.Scalar + ">()";
        bool guardedCulture = sorted && c.Text;
        bool textRun = linear && staging && CanSeedText(c, family);
        bool textSet = !linear && c.Text && staging && c.Supports("MatchJsonSpan") && c.Supports("ReadJsonTextSuffix") &&
            c.Supports(sorted ? "CopyImmutableSortedTree" : "CopyImmutableHashTree");
        string weak = "LuminImmutableCandidate<" + concrete + ">.Last";
        if (textSet)
            clear = "global::System.Math.Max(initialized, count)";
        if (textRun || textSet)
        {
            BeginJsonText(c, family, concrete, weak);
            if (family == "ImmutableList")
                clear = "global::System.Math.Max(seeded, count)";
        }
        if (guardedCulture)
        {
            // A custom profile or culture can run user code while the builder compares successive strings.
            const string culture = "global::System.Globalization.CultureInfo";
            w.Line(textSet ? "if (track &&" : "if (global::LuminPack.Core.LuminPackJsonReader.CanStageCollection<TLuminProfile>() &&");
            w.Line("    " + culture + ".CurrentCulture.GetType() == typeof(" + culture + "))");
            w.Open();
        }
        w.Line(ContiguousOwnerFile.ArrayType(c.Scalar) + " items = null;");
        w.Line("int count = 0;");
        w.Line("int capacity = 0;");
        w.Line("ref var first = ref " + c.Memory + ".NullRef<" + c.Scalar + ">();");
        w.Line("try");
        w.Open();
        if (textSet)
            BeginJsonSetLoop(c, reader, owner, pool);
        else if (textRun)
            BeginJsonTextLoop(c, family, reader, owner, pool);
        else
        {
            w.Line("if (reader.Read<TLuminProfile>())");
            w.Open();
            w.Line("do");
            w.Open();
            w.Line("if (reader.CurrentTokenType == " + reader + ".JsonTokenType.ArrayEnd)");
            w.Line("    break;");
            w.Line("if (reader.CurrentTokenType == " + reader + ".JsonTokenType.ObjectEnd)");
            w.Line("    continue;");
            if (family == "ImmutableList" && integerRead != null)
                w.Line(c.Scalar + " item = " + integerRead + ";");
            else
            {
                w.Line(c.Scalar + " item = default!;");
                w.Line(owner + ".Read<TLuminProfile>(ref reader, ref item);");
            }
        }
        w.Line("if (count == capacity)");
        w.Open();
        string initial = textRun && family == "ImmutableList" ? "(same ? candidate!.Count : 16)" : "16";
        w.Line("var larger = " + pool + ".Rent(count == 0 ? " + initial + " : checked(count * 2));");
        w.Line("if (items is not null)");
        w.Open();
        w.Line("global::System.Array.Copy(items, larger, count);");
        w.Line(pool + ".Return(items, " + clear + ");");
        w.Close();
        w.Line("items = larger;");
        w.Line("capacity = larger.Length;");
        w.Line("first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(larger);");
        w.Close();
        w.Line(c.Memory + ".Add(ref first, (nint)(uint)count++) = item;");
        w.Close();
        if (!textRun && !textSet)
        {
            w.Line("while (reader.Read<TLuminProfile>());");
            w.Close();
        }
        w.Line("if (count == 0)");
        w.Open();
        w.Line("value = " + concrete + ".Empty;");
        w.Line("return;");
        w.Close();
        if (textSet)
            FinishJsonSet(w, reader, sorted);
        if (sorted)
        {
            w.Line("var ordered = global::LuminPack.Utility.LuminTreeStorage.CreateOrderedSetIfSupported<" + c.Scalar + ">(items!, count);");
            w.Line("if (ordered is not null)");
            w.Open();
            w.Line("value = ordered;");
            if (textSet)
                w.Line("if (remember) " + weak + ".SetTarget(ordered);");
            w.Line("return;");
            w.Close();
            ImmutableBuilderLifetime.Begin(w, "SortedSet", c.Scalar, c.Supports("ImmutableBuilder"), "sortedBuilder");
            w.Line("int index = 0;");
            w.Line("do");
            w.Open();
            w.Line("sortedBuilder.Add(" + c.Memory + ".Add(ref first, (nint)(uint)index));");
            w.Close();
            w.Line("while (++index < count);");
            w.Line("value = sortedBuilder.ToImmutable();");
            ImmutableBuilderLifetime.End(w, "SortedSet", c.Supports("ImmutableBuilder"), "sortedBuilder");
        }
        else if (linear)
        {
            if (textRun)
                FinishJsonText(c, family, reader, pool, weak);
            if (family == "ImmutableStack")
                BuildStack(c, textRun ? "share ? prefix : count" : "count", textRun);
            else if (textRun && family == "ImmutableQueue" && c.Supports("ImmutableTextQueueConstruction"))
                w.Line("value = global::LuminPack.Code.LuminPackCollectionAccess.CreateImmutableTextQueue(items!, count, prefix, share ? suffix : null);");
            else if (family == "ImmutableQueue" && c.Supports("ImmutableQueueConstruction"))
                w.Line("value = global::LuminPack.Code.LuminPackCollectionAccess.CreateImmutableQueue(items!, count);");
            else if (family == "ImmutableList" && c.Supports("ImmutableListConstruction"))
                w.Line("value = global::LuminPack.Utility.LuminTreeStorage.CreateImmutableList(items!, count);");
            else
                w.Line("value = " + Namespace + family + ".Create(" + c.Marshal + ".CreateReadOnlySpan(ref first, count));");
            if (textRun)
                w.Line("if (remember && reader.CurrentTokenType == " + reader + ".JsonTokenType.ArrayEnd) " + weak + ".SetTarget((" + concrete + ")value);");
        }
        else
            w.Line("value = global::LuminPack.Utility.LuminTreeStorage.CreateFrameworkImmutableHashSet(items!, count);");
        if (textSet)
            w.Line("if (remember) " + weak + ".SetTarget((" + concrete + ")value);");
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line("if (items is not null) " + pool + ".Return(items, " + clear + ");");
        w.Close();
        if (guardedCulture)
        {
            w.Line("return;");
            w.Close();
        }
        return !guardedCulture;
    }

    // The exact framework queue exposes its validated stacks. An arbitrary implementation retains its own enumeration.
    /// <summary>Handles queue write for <c>ImmutableInterfaceOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void QueueWrite(EnumerableOwnerContext c)
    {
        var w = c.W;
        bool traversal = c.Supports("ImmutableQueueTraversal");
        if (traversal)
        {
            ImmutableTreeTraversal.Select(w, c.Sequence, c.Scalar, "ImmutableQueue", source =>
            {
                w.Line("if (global::LuminPack.Code.LuminPackCollectionAccess.TryGetImmutableQueueTraversal(" +
                    source + ", out var forwards, out var backwards, out var reverse))");
                w.Open();
                w.Line("int header = operationState.BeginCollection();");
                w.Line("int written = WriteStack(ref operationState, forwards!);");
                w.Line("written += reverse ? WriteReversed(ref operationState, backwards!) : WriteStack(ref operationState, backwards!);");
                w.Line("operationState.EndCollection(header, written);");
                w.Line("operationState.CheckBuffer();");
                w.Line("goto operationComplete_RootWrite;");
                w.Close();
            });
        }
        c.CountedWrite("value");
        if (traversal)
            ImmutableLinearTraversal.WriteQueueLocals(c);
    }

    /// <summary>Writes exact framework stacks in node order and preserves custom enumerators.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void StackWrite(EnumerableOwnerContext c)
    {
        bool isInterface = c.Sequence.StartsWith(Namespace + "IImmutableStack<", System.StringComparison.Ordinal);
        bool bounded = (c.RawTreeElements || c.Scalar == "bool") && c.Supports("BoundedImmutableRawStack");
        bool text = c.Text && c.Supports("ImmutableStringStackCursor");
        ImmutableTreeTraversal.Select(c.W, c.Sequence, c.Scalar, "ImmutableStack", source =>
        {
            if (bounded)
                WriteBounded(source);
            else if (text)
            {
                ImmutableLinearTraversal.WriteStringStackGuard(c.W);
                c.W.Open();
                WriteBounded(source);
                c.W.Close();
                c.W.Line("else");
                c.W.Open();
                c.CountedWrite(source);
                c.W.Close();
            }
            else
                c.CountedWrite(source);
            if (isInterface)
                c.W.Line("goto operationComplete_RootWrite;");
        });
        if (isInterface && !bounded)
            c.CountedWriteFallback("value");
        else if (isInterface)
        {
            c.W.Open();
            c.CountedWrite("value");
            c.W.Close();
        }

        void WriteBounded(string source)
        {
            c.W.Line("int countPosition = operationState.BeginCollection();");
            string call = text ? "WriteImmutableStringStack(ref operationState, " + source + ")" :
                "WriteImmutableRawStack(ref operationState, " + source + ", true)";
            c.W.Line("int count = global::LuminPack.Code.LuminPackCollectionAccess." + call + ";");
            c.W.Line("operationState.EndCollection(countPosition, count);");
            c.W.Line("operationState.CheckBuffer();");
        }
    }

    /// <summary>Opens a raw immutable tree read with an inline checked hit and an outlined builder.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="sequence">The concrete list or set type.</param>
    /// <param name="scalar">The raw element type.</param>
    /// <param name="remember">Whether this type permits complete payload reuse.</param>
    internal static void BeginTreeRead(CodeWriter w, string sequence, string scalar, bool remember)
    {
        string memory = w.A("Unsafe");
        w.Line(w.Preserve);
        w.Line(w.MethodImpl(remember ? "AggressiveInlining" : "NoInlining"));
        w.Line("internal static void RootRead(");
        w.Line("    scoped ref LuminPackReader reader,");
        w.Line("    scoped ref " + sequence + " value)");
        w.Open();
        w.Line("int length = reader.ReadLength(" + memory + ".SizeOf<" + scalar + ">());");
        w.Line("if (length < 0)");
        w.Open();
        w.Line("value = null;");
        w.Line("return;");
        w.Close();
        w.Blank();
        w.Line("if (length == 0)");
        w.Open();
        w.Line("value = " + sequence + ".Empty;");
        w.Line("return;");
        w.Close();
        if (remember)
        {
            // Keep the reader local to the hot path. The miss handler needs only the
            // complete, checked payload of these callback-free scalar trees.
            w.Blank();
            w.Line("int bytes = checked(length * " + memory + ".SizeOf<" + scalar + ">());");
            w.Line("ref byte first = ref reader.PeekInput(0, out _);");
            w.Line("reader.Advance(bytes);");
            w.Line("var payload = global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref first, bytes);");
            w.Line("if (LuminImmutablePayload.TryMatch<" + sequence + ">(value, payload, out var same, binary: true))");
            w.Open();
            w.Line("value = same;");
            w.Line("return;");
            w.Close();
            w.Line("ReadTreeMiss(payload, ref value, length);");
            w.Close();
            w.Blank();
            w.Line(w.MethodImpl("NoInlining"));
            w.Line("private static void ReadTreeMiss(");
            w.Line("    scoped global::System.ReadOnlySpan<byte> payload,");
            w.Line("    scoped ref " + sequence + " value,");
            w.Line("    int length)");
            w.Open();
            w.Line("var reader = new LuminPackReader(ref payload);");
        }
    }

    /// <summary>Emits the complete payload comparison shared by raw immutable sequence owners.</summary>
    /// <param name="w">The generated writer.</param>
    /// <param name="target">The actual immutable type published by this reader.</param>
    /// <param name="memory">The alias for Unsafe.</param>
    /// <param name="scalar">The checked raw element type.</param>
    /// <param name="isolated">Whether the reader must publish its local state on a hit.</param>
    internal static void TryReadPayload(CodeWriter w, string target, string memory, string scalar, bool isolated = false)
    {
        string reader = isolated ? "operationState" : "reader";
        w.Line("if (LuminImmutablePayload.TryRead<" + target + ">(ref " + reader + ", value, checked(length * " +
            memory + ".SizeOf<" + scalar + ">()), out var same))");
        w.Open();
        w.Line("value = same;");
        w.Line(isolated ? "goto operationComplete_RootRead;" : "return;");
        w.Close();
    }

    /// <summary>Checks a full window and selects the input, an independent copy or an exact immutable hit.</summary>
    /// <param name="w">The generated writer.</param>
    /// <param name="target">The concrete result type.</param>
    /// <param name="memory">The alias for Unsafe.</param>
    /// <param name="scalar">The raw scalar type.</param>
    /// <param name="isolated">Whether the caller has a local reader.</param>
    /// <param name="eager">The count at which new sequences can be admitted on first use, or zero to skip retention.</param>
    /// <param name="stack">Whether a replacement can rebuild the top node with public stack operations.</param>
    /// <param name="rewrap">Whether a queue can share a matched forward chain through its constructor.</param>
    private static void SequenceWindow(CodeWriter w, string target, string memory, string scalar, bool isolated, int eager,
        bool stack = false, bool rewrap = false)
    {
        string reader = isolated ? "operationState" : "reader";
        w.Line("int bytes = checked(length * " + memory + ".SizeOf<" + scalar + ">());");
        if (eager == 0)
        {
            w.Line("ref byte start = ref " + reader + ".PeekInput(0, out _);");
            w.Line(reader + ".Advance(bytes);");
            return;
        }
        if (stack)
        {
            // Short stacks cannot be retained. Build directly from the checked input
            // before materializing the replacement delegate or setting up a snapshot.
            w.Line("if (length < LuminImmutablePayload.MinimumTreeCount)");
            w.Open();
            w.Line("ref byte first = ref " + reader + ".PeekInput(0, out _);");
            w.Line(reader + ".Advance(bytes);");
            w.Line("value = length == 1");
            w.Line("    ? " + target + ".Empty.Push(global::LuminPack.Core.LuminPackReader.Read<" + scalar + ">(ref first))");
            w.Line("    : BuildStack(ref first, bytes);");
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
        w.Line("ref byte origin = ref " + reader + ".PeekInput(0, out _);");
        w.Line(reader + ".Advance(bytes);");
        w.Line("var window = global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref origin, bytes);");
        w.Line("LuminImmutablePayload? snapshot = null;");
        w.Line("if (LuminImmutablePayload.AdmitWindow(window, length, " + memory + ".SizeOf<" + scalar + ">(), " + eager + "))");
        w.Open();
        string rebuild = stack ? ", static source => source.Pop().Push(source.Peek())" :
            rewrap ? ", static source => global::LuminPack.Code.LuminPackCollectionAccess.RewrapImmutableQueue(source)" : "";
        w.Line("window = LuminImmutablePayload.SelectSequence<" + target + ">(");
        w.Line("    window, value, out var completed, out snapshot" + rebuild + ");");
        w.Line("if (completed is not null)");
        w.Open();
        w.Line("value = completed;");
        w.Line(isolated ? "goto operationComplete_RootRead;" : "return;");
        w.Close();
        w.Close();
    }

    /// <summary>Builds the queue from a checked native span without an intermediate pooled array.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="memory">The alias for Unsafe.</param>
    /// <param name="scalar">The raw scalar element.</param>
    /// <param name="isolated">Whether the caller has a local reader.</param>
    /// <param name="front">Whether Core can construct a checked forward chain.</param>
    /// <param name="rewrap">Whether the referenced runtime can rewrap a matched queue.</param>
    internal static void ReadRawQueue(CodeWriter w, string memory, string scalar, bool isolated, bool front, bool rewrap)
    {
        w.Line("if (" + memory + ".SizeOf<global::System.IntPtr>() == 8)");
        w.Open();
        SequenceWindow(w, Namespace + "ImmutableQueue<" + scalar + ">", memory, scalar, isolated, 16, rewrap: rewrap);
        string create = front ? "global::LuminPack.Code.LuminPackCollectionAccess.CreateImmutableQueue" :
            "global::System.Collections.Immutable.ImmutableQueue.Create";
        w.Line("var result = " + create + "<" + scalar + ">(");
        w.Line("    global::System.Runtime.InteropServices.MemoryMarshal.Cast<byte, " + scalar + ">(window));");
        w.Line("snapshot?.PublishSequence(result, bytes);");
        w.Line("value = result;");
        w.Line(isolated ? "goto operationComplete_RootRead;" : "return;");
        w.Close();
    }

    /// <summary>Rebuilds the immutable stack from its complete top-first window.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="target">The concrete immutable stack type.</param>
    /// <param name="memory">The alias for Unsafe.</param>
    /// <param name="scalar">The raw element type.</param>
    /// <param name="remember">Whether this scalar permits byte-exact immutable reuse.</param>
    /// <param name="front">Whether Core can construct a checked forward chain.</param>
    internal static void ReadRawStack(CodeWriter w, string target, string memory, string scalar, bool remember, bool front)
    {
        SequenceWindow(w, target, memory, scalar, isolated: true, eager: remember ? 128 : 0, stack: true);
        if (remember)
            w.Line("ref byte start = ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(window);");
        w.Line("var stack = BuildStack(ref start, bytes);");
        if (remember)
            w.Line("snapshot?.PublishSequence(stack, bytes);");
        w.Line("value = stack;");
        w.Blank();
        w.Line(w.MethodImpl(front ? "AggressiveInlining" : "NoInlining"));
        w.Line("static " + target + " BuildStack(ref byte payload, int offset)");
        w.Open();
        if (front)
        {
            w.Line("var source = global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref payload, offset);");
            w.Line("return global::LuminPack.Code.LuminPackCollectionAccess.CreateImmutableStack(");
            w.Line("    global::System.Runtime.InteropServices.MemoryMarshal.Cast<byte, " + scalar + ">(source));");
            w.Close();
            return;
        }
        w.Line("int width = " + memory + ".SizeOf<" + scalar + ">();");
        w.Line("var result = " + target + ".Empty;");
        w.Line("do");
        w.Open();
        w.Line("offset -= width;");
        w.Line("result = result.Push(global::LuminPack.Core.LuminPackReader.Read<" + scalar + ">(");
        w.Indented(() => w.Line("ref " + memory + ".Add(ref payload, unchecked((nint)(uint)offset))));"));
        w.Close();
        w.Line("while (offset != 0);");
        w.Line("return result;");
        w.Close();
    }

    /// <summary>Handles read for <c>ImmutableInterfaceOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="build">The action used to process build.</param>
    /// <param name="allowStringSetReader">Whether the enclosing policy permits a shared string-set reader.</param>
    private static void Read(EnumerableOwnerContext c, System.Action<EnumerableOwnerContext> build, bool allowStringSetReader = true)
    {
        var w = c.W;
        w.Line("if (length == 0)");
        w.Open();
        w.Line("value = " + Namespace + Concrete(c) + "<" + c.Scalar + ">.Empty;");
        w.Line("goto operationComplete_RootRead;");
        w.Close();
        w.Blank();
        if (c.Text && (c.Supports("BuildFrameworkImmutableHashSet") && c.Supports("CopyImmutableHashTree") &&
                c.Sequence.StartsWith(Namespace + "ImmutableHashSet<", System.StringComparison.Ordinal) ||
            c.Supports("BuildBinaryImmutableSortedSet") && c.Supports("CopyImmutableSortedTree") &&
                c.Sequence.StartsWith(Namespace + "ImmutableSortedSet<", System.StringComparison.Ordinal)))
        {
            CandidateTextSetRead(c, allowStringSetReader);
            return;
        }
        if (c.Supports("BuildBinaryImmutableSortedSet"))
        {
            c.PooledRead(() => w.Line("value = global::LuminPack.Utility.LuminTreeStorage.CreateImmutableSortedSet(pooled, length);"));
            return;
        }
        bool buildHashTree = c.Supports("BuildBinaryImmutableHashSet");
        bool buildFrameworkInterface = c.Sequence.StartsWith(Namespace + "IImmutableSet<", System.StringComparison.Ordinal) &&
            c.Supports("BuildFrameworkImmutableHashSet");
        if (c.Text && buildFrameworkInterface && c.Supports("CopyImmutableHashTree"))
        {
            TextProbeGuard(w);
            w.Line("if (track)");
            w.Open();
            CandidateTextSetRead(c, allowStringSetReader);
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
        string family = Concrete(c);
        if (CanSeedText(c, family))
        {
            ReadLinearText(c, family, build);
            return;
        }
        bool remember = c.RawTreeElements && c.Supports("ImmutableScalarPayload") &&
            (family is "ImmutableList" or "ImmutableQueue" || buildFrameworkInterface);
        if (remember && family == "ImmutableQueue" && c.Supports("ImmutableSpan"))
            ReadRawQueue(w, c.Memory, c.Scalar, isolated: true, front: c.Supports("ImmutableFrontConstruction"),
                rewrap: c.Supports("ImmutableQueueRewrap"));
        if (remember)
            TryReadPayload(w, Namespace + family + "<" + c.Scalar + ">", c.Memory, c.Scalar, isolated: true);
        if (buildHashTree || buildFrameworkInterface)
        {
            if (!remember)
            {
                w.Line("if (length == 1)");
                w.Open();
                w.Line(c.Scalar + " item = default!;");
                c.ReadElement("item");
                w.Line("value = global::System.Collections.Immutable.ImmutableHashSet.Create(item);");
                w.Line("goto operationComplete_RootRead;");
                w.Close();
            }
            if (buildFrameworkInterface)
            {
                c.PooledRead(() =>
                {
                    w.Line("value = global::LuminPack.Utility.LuminTreeStorage.CreateFrameworkImmutableHashSet(pooled, length);");
                    if (remember)
                        w.Line("LuminImmutablePayload.Record(value, pooled, length, tree: true);");
                }, rawBlock: c.RawTreeElements);
                return;
            }
        }
        if (family == "ImmutableStack" && c.RawTreeElements)
        {
            ReadRawStack(w, Namespace + "ImmutableStack<" + c.Scalar + ">", c.Memory, c.Scalar,
                c.Supports("ImmutableScalarPayload"), c.Supports("ImmutableFrontConstruction"));
            return;
        }
        c.PooledRead(() =>
        {
            build(c);
            if (remember)
                w.Line(family == "ImmutableList" ?
                    "LuminImmutablePayload.Record(value, pooled, length, tree: true);" :
                    "LuminImmutablePayload.Record(value, pooled, length);");
        }, rawBlock: remember || family == "ImmutableQueue" && c.RawTreeElements);
    }

    /// <summary>Reads a concrete string set through the weak candidate cache, as the original read did: the destination or the
    /// last completed set is kept when every decoded string is the same instance it already holds (and a sorted set is still in
    /// its comparer's order); otherwise the decoded strings build a new set, which becomes the next candidate.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="allowStringSetReader">Whether an optional helper may consume complete string records.</param>
    private static void CandidateTextSetRead(EnumerableOwnerContext c, bool allowStringSetReader)
    {
        var w = c.W;
        bool sorted = c.Sequence.StartsWith(Namespace + "ImmutableSortedSet<", System.StringComparison.Ordinal);
        string concrete = Namespace + Concrete(c) + "<string>";
        string candidate = "LuminImmutableCandidate<" + concrete + ">";
        string comparer = sorted ? "global::System.Collections.Generic.Comparer<string>.Default" : "global::System.Collections.Generic.EqualityComparer<string>.Default";
        string tree = "global::LuminPack.Utility.LuminTreeStorage";
        bool staging = c.Supports("CollectionStaging");
        string pool = staging ? "global::LuminPack.Utility.LuminStaging<string>" : "global::System.Buffers.ArrayPool<string>.Shared";
        w.Line("var items = " + pool + ".Rent(length);");
        w.Line("try");
        w.Open();
        w.Line("ref string first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(items);");
        bool throughInterface = c.Sequence.StartsWith(Namespace + "IImmutableSet<", System.StringComparison.Ordinal);
        w.Line(throughInterface ? "bool probeFirst = true;" : "bool probeFirst = value is null;");
        w.Line("var candidate = value as " + concrete + ";");
        w.Line("if (value is null)");
        w.Line("    " + candidate + ".Last.TryGetTarget(out candidate);");
        if (allowStringSetReader && !sorted && c.Supports("ImmutableStringSetReader"))
        {
            if (!throughInterface)
                TextProbeGuard(w, minimum: 1);
            w.Line("if (track && " + tree + ".TryReadImmutableStringSet<TLuminProfile>(");
            w.Line("    ref operationState, items, length, candidate, probeFirst) is { } decoded)");
            w.Open();
            w.Line(candidate + ".Last.SetTarget(decoded);");
            w.Line("value = decoded;");
            w.Line("goto operationComplete_RootRead;");
            w.Close();
        }
        w.Line("bool same = candidate is not null &&");
        w.Line("    candidate.Count == length &&");
        w.Line("    object.ReferenceEquals(candidate.KeyComparer, " + comparer + ");");
        w.Line("bool hasPrior = same;");
        w.Line("if (hasPrior && !probeFirst)");
        w.Line("    " + tree + ".CopyTo(candidate!, items);");
        w.Line("int i = 0;");
        w.Line("do");
        w.Open();
        w.Line("ref string slot = ref " + c.Memory + ".Add(ref first, (nint)(uint)i);");
        // A sorted set exposes the first element without renting an enumerator stack.
        string firstItem = sorted ? "candidate!.Min!" : "CandidateFirst(candidate!)";
        w.Line("string prior = hasPrior ? probeFirst && i == 0 ? " + firstItem + " : slot : default!;");
        w.Line("string selected = prior;");
        w.Line("operationState.Read<TLuminProfile>(ref selected);");
        w.Line("if (!object.ReferenceEquals(prior, selected))");
        w.Open();
        w.Line("same = false;");
        if (c.Supports("ReadSetStringTail"))
        {
            // The copied suffix still owns the old string seeds even after the set identity cannot be retained.
            w.Line("if (hasPrior && !probeFirst)");
            w.Open();
            w.Line("slot = selected;");
            w.Line("operationState.ReadStrings<TLuminProfile>(new global::System.Span<string>(items, i + 1, length - i - 1));");
            w.Line("break;");
            w.Close();
        }
        w.Line("if (probeFirst)");
        w.Line("    hasPrior = false;");
        w.Close();
        w.Line("else if (hasPrior && probeFirst && i == 0)");
        w.Line("    " + tree + ".CopyTo(candidate!, items);");
        w.Line("slot = selected;");
        w.Close();
        w.Line("while (++i < length);");
        w.Blank();
        if (sorted)
        {
            w.Line("if (same && length > 1)");
            w.Open();
            w.Line("var comparer = " + comparer + ";");
            w.Line("int i2 = 1;");
            w.Line("do");
            w.Open();
            w.Line("if (comparer.Compare(" + c.Memory + ".Add(ref first, (nint)(uint)(i2 - 1)),");
            w.Line("                     " + c.Memory + ".Add(ref first, (nint)(uint)i2)) >= 0)");
            w.Open();
            w.Line("same = false;");
            w.Line("break;");
            w.Close();
            w.Close();
            w.Line("while (++i2 < length);");
            w.Close();
            w.Blank();
        }
        w.Line("if (same)");
        w.Open();
        w.Line(candidate + ".Last.SetTarget(candidate!);");
        w.Line("value = candidate!;");
        w.Line("goto operationComplete_RootRead;");
        w.Close();
        w.Blank();
        w.Line("var completed = " + tree + (sorted ? ".CreateImmutableSortedSet(items, length);" : ".CreateFrameworkImmutableHashSet(items, length);"));
        w.Line(candidate + ".Last.SetTarget(completed);");
        w.Line("value = completed;");
        w.Close();
        w.Line("finally");
        w.Open();
        w.Line(pool + ".Return(items, " + (staging ? "length" : "true") + ");");
        w.Close();
        if (sorted)
            return;
        w.Blank();
        w.Line("[global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]");
        w.Line("static string CandidateFirst(" + concrete + " candidate2)");
        w.Open();
        w.Line("using var entries = candidate2.GetEnumerator();");
        w.Line("return entries.MoveNext() ? entries.Current : default!;");
        w.Close();
    }

    /// <summary>Handles builder for <c>ImmutableInterfaceOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Builder(EnumerableOwnerContext c)
    {
        var w = c.W;
        w.Blank();
        if (Concrete(c) == "ImmutableList")
        {
            w.Line(c.Supports("ImmutableListConstruction") ?
                "value = global::LuminPack.Utility.LuminTreeStorage.CreateImmutableList(pooled, length);" :
                c.Supports("ImmutableSpan") ?
                "value = global::System.Collections.Immutable.ImmutableList.Create(new global::System.ReadOnlySpan<" + c.Scalar + ">(pooled, 0, length));" :
                "value = global::System.Collections.Immutable.ImmutableList.CreateRange(length == pooled.Length ? " +
                "(global::System.Collections.Generic.IEnumerable<" + c.Scalar + ">)pooled : " +
                "new global::System.ArraySegment<" + c.Scalar + ">(pooled, 0, length));");
            return;
        }
        if (c.Supports("BuildIdentityImmutableHashSet"))
        {
            w.Line("if (global::LuminPack.Utility.LuminTreeStorage.TryCreateIdentityImmutableHashSet(pooled, length, out var identitySet))");
            w.Open();
            w.Line("value = identitySet;");
            w.Line("goto operationComplete_RootRead;");
            w.Close();
            w.Blank();
        }
        if (c.Supports("BuildBinaryImmutableHashSet"))
        {
            w.Line("value = global::LuminPack.Utility.LuminTreeStorage.CreateImmutableHashSet(pooled, length);");
            return;
        }
        string family = Concrete(c).Substring(9);
        ImmutableBuilderLifetime.Begin(w, family, c.Scalar, c.Supports("ImmutableBuilder"), "builder");
        w.Line("ref var first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(pooled);");
        w.Line("int index = 0;");
        w.Line("do");
        w.Open();
        w.Line("builder.Add(" + c.Memory + ".Add(ref first, (nint)(uint)index));");
        w.Close();
        w.Line("while (++index < length);");
        w.Line("value = builder.ToImmutable();");
        ImmutableBuilderLifetime.End(w, family, c.Supports("ImmutableBuilder"), "builder");
    }

    /// <summary>Handles queue for <c>ImmutableInterfaceOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Queue(EnumerableOwnerContext c)
    {
        var w = c.W;
        w.Blank();
        w.Line(c.Supports("ImmutableQueueConstruction") ?
            "value = global::LuminPack.Code.LuminPackCollectionAccess.CreateImmutableQueue(pooled, length);" :
            c.Supports("ImmutableSpan") ?
            "value = global::System.Collections.Immutable.ImmutableQueue.Create(new global::System.ReadOnlySpan<" + c.Scalar + ">(pooled, 0, length));" :
            "value = global::System.Collections.Immutable.ImmutableQueue.CreateRange(length == pooled.Length ? " +
            "(global::System.Collections.Generic.IEnumerable<" + c.Scalar + ">)pooled : " +
            "new global::System.ArraySegment<" + c.Scalar + ">(pooled, 0, length));");
    }

    /// <summary>Handles stack for <c>ImmutableInterfaceOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void Stack(EnumerableOwnerContext c)
    {
        var w = c.W;
        w.Line("ref var first = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(pooled);");
        BuildStack(c, "length");
    }

    /// <summary>Builds stack.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <param name="count">The number of items to process.</param>
    /// <param name="share">Whether a completely verified text suffix is available.</param>
    private static void BuildStack(EnumerableOwnerContext c, string count, bool share = false)
    {
        var w = c.W;
        w.Line("var stack = " + (share ? "share ? suffix! : " : "") + Namespace + "ImmutableStack<" + c.Scalar + ">.Empty;");
        w.Line("int index = " + count + ";");
        w.Line("do");
        w.Open();
        w.Line("stack = stack.Push(" + c.Memory + ".Add(ref first, (nint)(uint)--index));");
        w.Close();
        w.Line("while (index != 0);");
        w.Line("value = stack;");
    }

    /// <summary>Starts the selected immutable builder's JSON lifetime.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void BeforeBuilder(EnumerableOwnerContext c) =>
        ImmutableBuilderLifetime.Begin(c.W, Concrete(c).Substring(9), c.Scalar, c.Supports("ImmutableBuilder"), "staged");

    /// <summary>Publishes the immutable JSON value and returns an optional rental.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void AfterBuilder(EnumerableOwnerContext c)
    {
        c.W.Line("value = staged.ToImmutable();");
        ImmutableBuilderLifetime.End(c.W, Concrete(c).Substring(9), c.Supports("ImmutableBuilder"), "staged");
    }

    /// <summary>Handles after stack for <c>ImmutableInterfaceOwnerFile</c>.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    private static void AfterStack(EnumerableOwnerContext c)
    {
        var w = c.W;
        w.Line("var stack = " + Namespace + "ImmutableStack<" + c.Scalar + ">.Empty;");
        w.Line("int index = staged.Count;");
        w.Line("if (index != 0)");
        w.Open();
        w.Line("do");
        w.Open();
        w.Line("stack = stack.Push(staged[--index]);");
        w.Close();
        w.Line("while (index != 0);");
        w.Close();
        w.Line("value = stack;");
    }
}
