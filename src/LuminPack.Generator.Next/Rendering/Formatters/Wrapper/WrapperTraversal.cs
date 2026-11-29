#nullable disable
using System.Collections.Generic;
using System.Globalization;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Emits the shared write and read statements of the list-backed object-model wrapper collections.</summary>
internal static class WrapperTraversal
{
    /// <summary>Writes a nonnull wrapper through the caller's isolated operation state.</summary>
    /// <param name="body">The generated statements.</param>
    /// <param name="element">The scalar element type.</param>
    /// <param name="local">The nonnull wrapper expression.</param>
    /// <param name="exactArray">Whether proven array backing may write through the root's bulk record path.</param>
    /// <remarks>A wrapper over a plain list or a proven array in a bounded output window writes one contiguous block.
    /// Other backing collections are counted while they are enumerated.</remarks>
    internal static void Write(List<string> body, string element, string local, bool exactArray = false)
    {
        // A string element has no contiguous raw storage, so the wrapper is counted while it is enumerated.
        if (element == "string")
        {
            InterfaceTraversal.Counted(body, element, local);
            return;
        }
        body.Add("int wrapperDepth = 0;");
        body.Add("var wrapperList = global::LuminPack.Code.LuminPackCollectionAccess.GetUnderlyingIList(" + local + ", ref wrapperDepth);");
        body.Add("if (wrapperList != null)");
        body.Add("{");
        body.Add("global::System.ReadOnlySpan<" + element + "> wrapperItems = global::LuminPack.Code.LuminPackMarshal.GetListSpan(wrapperList, wrapperList.Count);");
        body.Add("operationState.Write<" + element + ">(wrapperItems, wrapperItems.Length);");
        body.Add("operationState.CheckBuffer();");
        body.Add("}");
        body.Add("else");
        body.Add("{");
        if (exactArray)
        {
            body.Add("if (global::LuminPack.Code.LuminPackCollectionAccess.GetSequenceStorage<" + element + ">(" + local + ") is " +
                ContiguousOwnerFile.ArrayType(element) + " backingArray && operationState.Position >= 0 &&");
            body.Add("    operationState.RecordRoom() >= sizeof(int) + (long)backingArray.Length * global::System.Runtime.CompilerServices.Unsafe.SizeOf<" + element + ">())");
            body.Add("{");
            body.Add("var items = global::LuminPack.Code.LuminPackMarshal.CreateReadOnlySpan(ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(backingArray), backingArray.Length);");
            body.Add("if (!global::System.MemoryExtensions.Overlaps(global::System.Runtime.InteropServices.MemoryMarshal.AsBytes(items), operationState.Buffer))");
            body.Add("{");
            body.Add("operationState.Write<" + element + ">(items, items.Length);");
            body.Add("goto operationComplete_RootWrite;");
            body.Add("}");
            body.Add("}");
        }
        body.Add("int wrapperPosition = operationState.BeginCollection();");
        body.Add("int wrapperCount = 0;");
        body.Add("foreach (var wrapperItem in " + local + ")");
        body.Add("{");
        body.Add("operationState.CheckBuffer();");
        body.Add("wrapperCount++;");
        body.Add("var wrapperValue = wrapperItem;");
        // A Boolean element writes through a read-only alias, as the legacy element write does.
        if (element == "bool")
        {
            body.Add("ref readonly bool wrapperFlag = ref wrapperValue;");
            body.Add("operationState.Write(in wrapperFlag);");
        }
        else
            body.Add("operationState.Write(in wrapperValue);");
        body.Add("}");
        body.Add("");
        body.Add("operationState.EndCollection(wrapperPosition, wrapperCount);");
        body.Add("operationState.CheckBuffer();");
        body.Add("}");
    }

    /// <summary>Writes a nonnull collection builder's logical backing-array range.</summary>
    /// <param name="body">The generated statements.</param>
    /// <param name="element">The scalar element type.</param>
    /// <param name="type">The closed builder type.</param>
    /// <param name="local">The nonnull builder expression.</param>
    internal static void WriteBuilder(List<string> body, string element, string type, string local)
    {
        if (element == "string")
        {
            InterfaceTraversal.Counted(body, element, local);
            return;
        }
        body.Add("var builderView = global::LuminPack.Code.LuminPackMarshal.As<" + type + ", global::LuminPack.Code.ReadOnlyCollectionBuilderView<" +
            element + ">>(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in " + local + "));");
        body.Add("var builderItems = new global::System.ReadOnlySpan<" + element + ">(builderView.items, 0, " + local + ".Count);");
        body.Add("operationState.Write<" + element + ">(builderItems, builderItems.Length);");
        body.Add("operationState.CheckBuffer();");
    }

    /// <summary>Reads the payload block of <c>length</c> raw elements into a span.</summary>
    /// <param name="c">The owner context.</param>
    /// <param name="span">The destination span expression.</param>
    internal static void ReadSpan(EnumerableOwnerContext c, string span) => c.ReadBlock(span);

    /// <summary>Renders a wrapper owner whose binary write is the shared wrapper write.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="fact">The closed sequence owner.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <param name="spec">The family algorithms.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, SequenceOwnerFact fact, GeneratedOperations operations,
        EnumerableOwnerSpec spec) => EnumerableOwnerTemplate.Render(set, fact, operations, spec);

    /// <summary>Emits the shared wrapper write for an owner root.</summary>
    /// <param name="c">The owner context.</param>
    internal static void WriteRoot(EnumerableOwnerContext c)
    {
        if (WriteStringStorage(c))
            return;
        if (c.Forwarded)
        {
            c.WrapperWrite("value");
            return;
        }
        if (c.Payload != null)
        {
            c.CountedWrite("value");
            return;
        }
        var lines = new List<string>();
        Write(lines, c.Scalar, "value", c.Supports("WrapperArrayWrite"));
        foreach (string line in lines)
        {
            switch (line)
            {
                case "{":
                    c.W.Open();
                    break;
                case "}":
                    c.W.Close();
                    break;
                default:
                    c.W.Line(line);
                    break;
            }
        }
    }

    /// <summary>Emits the checked JSON storage writer and its completed-array exit where available.</summary>
    /// <param name="c">The owner context.</param>
    internal static void WriteJsonIntegers(EnumerableOwnerContext c)
    {
        if (!c.Supports("WriteWrappedIntegers") || GenericFormatterReuse.Real(c.Scalar) is not ("int" or "long"))
            return;

        var w = c.W;
        w.Line("if (global::LuminPack.Code.LuminPackCollectionAccess.TryWriteWrappedIntegers<TLuminProfile, " + c.Scalar + ">(ref writer, value))");
        w.Open();
        w.Line("writer.WriteArrayEnd<TLuminProfile>();");
        w.Line("return;");
        w.Close();
    }

    /// <summary>Emits the concrete sequence loops selected by an exact wrapper with known backing storage.</summary>
    /// <param name="c">The owner context.</param>
    /// <param name="elementOwner">The compiled element formatter.</param>
    internal static void WriteJsonStorage(EnumerableOwnerContext c, string elementOwner)
    {
        var w = c.W;
        if (c.Supports("WrapperBuilderTraversal"))
        {
            w.Line("if (global::LuminPack.Code.LuminPackCollectionAccess.TryGetBuilderTraversal(value, out var builderTraversal))");
            w.Open();
            w.Line("bool isFirstBuilderItem = true;");
            w.Line("while (builderTraversal.MoveNext(out var item))");
            w.Open();
            WriteElement("!isFirstBuilderItem");
            w.Line("isFirstBuilderItem = false;");
            w.Close();
            Complete();
            w.Close();
        }
        if (!c.Supports("WrapperJsonStorage") ||
            c.Supports("WriteWrappedIntegers") && GenericFormatterReuse.Real(c.Scalar) is "int" or "long")
            return;

        w.Line("var wrapperStorage = global::LuminPack.Code.LuminPackCollectionAccess.GetSequenceStorage<" + c.Scalar + ">(value);");
        w.Line("if (wrapperStorage is global::System.Collections.Generic.List<" + c.Scalar + "> wrapperList)");
        w.Open();
        w.Line("bool first = true;");
        // The concrete enumerator checks List's version before obtaining the next item, including after the last write.
        w.Line("foreach (var item in wrapperList)");
        w.Open();
        WriteElement("!first");
        w.Line("first = false;");
        w.Close();
        Complete();
        w.Close();
        w.Line("if (wrapperStorage is " + ContiguousOwnerFile.ArrayType(c.Scalar) + " wrapperArray)");
        w.Open();
        w.Line("int count = wrapperArray.Length;");
        w.Line("if (count != 0)");
        w.Open();
        w.Line("ref var firstItem = ref global::LuminPack.Code.LuminPackMarshal.GetNotNullArrayReference(wrapperArray);");
        w.Line("int index = 0;");
        w.Line("do");
        w.Open();
        w.Line("var item = global::System.Runtime.CompilerServices.Unsafe.Add(ref firstItem, (nint)(uint)index);");
        WriteElement("index != 0");
        w.Close();
        w.Line("while (++index < count);");
        w.Close();
        Complete();
        w.Close();

        void WriteElement(string separate)
        {
            w.Line("if (" + separate + ") writer.WriteByteRaw<TLuminProfile>((byte)',');");
            w.Line("writer.SetFirstElement(true);");
            w.Line(elementOwner + ".Write<TLuminProfile>(ref writer, item);");
        }

        void Complete()
        {
            w.Line("writer.WriteArrayEnd<TLuminProfile>();");
            w.Line("return;");
        }
    }

    /// <summary>Emits the builder write for an owner root.</summary>
    /// <param name="c">The owner context.</param>
    internal static void WriteBuilderRoot(EnumerableOwnerContext c)
    {
        if (WriteStringStorage(c))
            return;
        if (c.Forwarded)
        {
            c.BuilderWrite("value");
            return;
        }
        if (c.Payload != null)
        {
            c.CountedWrite("value");
            return;
        }
        var lines = new List<string>();
        WriteBuilder(lines, c.Scalar, c.Sequence, "value");
        foreach (string line in lines)
            c.W.Line(line);
    }

    /// <summary>Writes string storage.</summary>
    /// <param name="c">The case or formatter context in scope.</param>
    /// <returns>Whether the input satisfies the write string storage check.</returns>
    private static bool WriteStringStorage(EnumerableOwnerContext c)
    {
        if (!c.Text)
            return false;
        bool batch = c.Supports("WriteWrappedStrings");
        bool exactStorage = c.Supports("WrapperJsonStorage");
        if (!batch && !exactStorage)
            return false;
        if (batch)
        {
            c.W.Line("if (global::LuminPack.Code.LuminPackCollectionAccess.TryWriteWrappedStrings<TLuminProfile>(ref operationState, value))");
            c.W.Line("    goto operationComplete_RootWrite;");
        }
        if (exactStorage || c.Supports("WrapperBuilderTraversal"))
        {
            WriteCountedStrings(c);
            return true;
        }
        var lines = new List<string>();
        InterfaceTraversal.Counted(lines, c.Scalar, "value");
        foreach (var line in lines)
            c.W.Line(line);
        return true;
    }

    /// <summary>Writes each string through its original formatter while enumerating recognized storage without boxing.</summary>
    /// <param name="c">The wrapper owner context.</param>
    private static void WriteCountedStrings(EnumerableOwnerContext c)
    {
        var w = c.W;
        w.Line("int position = operationState.BeginCollection();");
        w.Line("int count = 0;");
        if (c.Supports("WrapperBuilderTraversal"))
        {
            w.Line("if ((typeof(TLuminProfile) == typeof(global::LuminPack.Option.LuminPackUtf8LengthOptions) ||");
            w.Line("     typeof(TLuminProfile) == typeof(global::LuminPack.Option.LuminPackUtf8TokenOptions) ||");
            w.Line("     typeof(TLuminProfile) == typeof(global::LuminPack.Option.LuminPackUtf16TokenOptions) ||");
            w.Line("     typeof(TLuminProfile) == typeof(global::LuminPack.Option.LuminPackUtf8VarIntOptions) ||");
            w.Line("     typeof(TLuminProfile) == typeof(global::LuminPack.Option.LuminPackUtf16VarIntOptions)) &&");
            w.Line("    global::LuminPack.Code.LuminPackCollectionAccess.TryGetBuilderTraversal(value, out var traversal))");
            w.Open();
            w.Line("while (traversal.MoveNext(out var item))");
            w.Open();
            WriteElement();
            w.Close();
            w.Close();
        }
        else
        {
            w.Line("var storage = global::LuminPack.Code.LuminPackCollectionAccess.GetSequenceStorage<string>(value);");
            w.Line("if (storage is string[] array)");
            Loop("array");
            w.Line("else if (storage is global::System.Collections.Generic.List<string> list)");
            Loop("list");
        }
        w.Line("else");
        Loop("value");
        w.Line("operationState.EndCollection(position, count);");
        w.Line("operationState.CheckBuffer();");

        void Loop(string source)
        {
            w.Open();
            w.Line("foreach (var item in " + source + ")");
            w.Open();
            WriteElement();
            w.Close();
            w.Close();
        }

        void WriteElement()
        {
            w.Line("count++;");
            w.Line("operationState.Write<TLuminProfile>(item);");
        }
    }

    /// <summary>Emits insertion after the element formatter and checks the target's current subscribers.</summary>
    /// <param name="c">The owner context.</param>
    /// <param name="target">The observable target local.</param>
    internal static void AppendObservable(EnumerableOwnerContext c, string target) =>
        c.W.Line(c.Supports("AppendObservable") ?
            "global::LuminPack.Code.LuminPackCollectionAccess.AppendObservable(" + target + ", item);" :
            target + ".Add(item);");

    /// <summary>Gets the optional capacity expression for a newly owned backing collection.</summary>
    /// <param name="c">The owner context.</param>
    /// <param name="minimum">The minimum remaining input code units before taking the hint.</param>
    /// <returns>A constructor argument, or the empty string for the original constructor.</returns>
    internal static string JsonCapacity(EnumerableOwnerContext c, int minimum = 10) =>
        c.Supports("WrapperJsonCapacity") ? "reader.GetArrayCapacityHint<TLuminProfile>(" +
            minimum.ToString(CultureInfo.InvariantCulture) + ")" : "";

    /// <summary>Creates a fresh JSON wrapper or clears the original through its public operation.</summary>
    /// <param name="c">The owner context.</param>
    /// <param name="fresh">The statements that create the fresh result.</param>
    internal static void PrepareJson(EnumerableOwnerContext c, System.Action fresh)
    {
        var w = c.W;
        w.Line("if (value is null)");
        w.Open();
        fresh();
        w.Close();
        w.Line("else");
        w.Indented(() => w.Line("value.Clear();"));
    }

    /// <summary>Sizes the constructor-owned list of a fresh observable result when the hint and storage APIs are present.</summary>
    /// <param name="c">The owner context.</param>
    /// <param name="target">The fresh observable target local.</param>
    internal static void SizeObservableJson(EnumerableOwnerContext c, string target)
    {
        string capacity = JsonCapacity(c);
        if (capacity.Length == 0 || !c.Supports("WrapperJsonStorage"))
            return;
        c.W.Line("int capacity = " + capacity + ";");
        c.W.Line("if (capacity > 0 && global::LuminPack.Code.LuminPackCollectionAccess.GetSequenceStorage<" + c.Scalar +
            ">(" + target + ") is global::System.Collections.Generic.List<" + c.Scalar + "> backing)");
        c.W.Indented(() => c.W.Line("backing.Capacity = capacity;"));
    }
}
