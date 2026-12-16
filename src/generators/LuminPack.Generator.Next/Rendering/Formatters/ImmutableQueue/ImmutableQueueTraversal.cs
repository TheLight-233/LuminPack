#nullable disable
using System.Collections.Generic;
using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Emits the shared two-stack traversal used by immutable queue roots and inline members.</summary>
internal static class ImmutableQueueTraversal
{
    /// <summary>Writes a nonnull queue using the caller's isolated operation states.</summary>
    /// <param name="body">The generated statements.</param>
    /// <param name="element">The scalar element type.</param>
    /// <param name="local">The nonnull queue expression.</param>
    /// <param name="w">The source writer and alias resolver.</param>
    /// <param name="firstAlias">The first stack's Boolean alias.</param>
    /// <param name="secondAlias">The second stack's Boolean alias.</param>
    /// <param name="thirdAlias">The enumerator fallback's Boolean alias.</param>
    /// <param name="checkedAlias">The checked buffer fallback's Boolean alias.</param>
    /// <param name="bounded">Whether Core provides the checked raw stack writer.</param>
    internal static void Write(List<string> body, string element, string local, CodeWriter w, string firstAlias,
        string secondAlias, string thirdAlias, string checkedAlias, bool bounded = false)
    {
        bool boolean = element == "bool";
        body.Add("if (global::LuminPack.Code.LuminPackCollectionAccess.TryGetImmutableQueueTraversal(" + local +
            ", out var forwards, out var backwards, out var reverse))");
        body.Add("{");
        body.Add("int countPosition = operationState.BeginCollection();");
        body.Add("int count = 0;");
        WriteStack("forwards", "forwardItem", firstAlias);
        body.Add("if (reverse)");
        body.Add("{");
        body.Add("operationState.CopyTo(ref operationStateFallback);");
        body.Add("count += WriteReversed(ref operationStateFallback, backwards!);");
        body.Add("operationStateFallback.CopyTo(ref operationState);");
        body.Add("}");
        body.Add("else");
        body.Add("{");
        WriteStack("backwards", "backwardItem", secondAlias);
        body.Add("}");
        body.Add("operationState.EndCollection(countPosition, count);");
        body.Add("operationState.CheckBuffer();");
        body.Add("}");
        body.Add("else");
        body.Add("{");
        body.Add("int fallbackCountPosition = operationState.BeginCollection();");
        body.Add("int fallbackCount = 0;");
        body.Add("foreach (var queuedItem in " + local + ")");
        body.Add("{");
        body.Add("operationState.CheckBuffer();");
        body.Add("operationState.EnsureAdditionalCapacity(" + w.A("Unsafe") + ".SizeOf<" + element + ">());");
        body.Add("fallbackCount++;");
        body.Add("var itemCopy = queuedItem;");
        body.Add(boolean
            ? "ref readonly bool " + thirdAlias + " = ref itemCopy;"
            : "operationState.Write(in itemCopy);");
        if (boolean)
            body.Add("operationState.Write(in " + thirdAlias + ");");
        body.Add("}");
        body.Add("operationState.EndCollection(fallbackCountPosition, fallbackCount);");
        body.Add("operationState.CheckBuffer();");
        body.Add("}");
        body.Add(w.MethodImpl("NoInlining"));
        body.Add("static int WriteReversed(ref " + w.A("LuminPackWriter") + " reverseWriter, global::System.Collections.Immutable.ImmutableStack<" +
            element + "> stack)");
        body.Add("{");
        body.Add("var items = global::LuminPack.Code.LuminPackCollectionAccess.RentImmutableQueueReversal(stack, out int reversedCount);");
        body.Add("try");
        body.Add("{");
        body.Add("var reversed = new global::System.ReadOnlySpan<" + element + ">(items, 0, reversedCount);");
        body.Add("long reversedBytes = reversed.Length * (long)" + w.A("Unsafe") + ".SizeOf<" + element + ">();");
        body.Add("if (reverseWriter.RecordRoom() >= reversedBytes)");
        body.Add("{");
        body.Add("ref var first = ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(reversed);");
        body.Add("reverseWriter.Write(ref " + w.A("Unsafe") + ".As<" + element + ", byte>(ref first), (int)reversedBytes);");
        body.Add("}");
        body.Add("else");
        body.Add("{");
        body.Add("foreach (var reversedItem in reversed)");
        body.Add("{");
        body.Add("reverseWriter.CheckBuffer();");
        body.Add("reverseWriter.EnsureAdditionalCapacity(" + w.A("Unsafe") + ".SizeOf<" + element + ">());");
        body.Add("var reversedCopy = reversedItem;");
        body.Add(boolean
            ? "ref readonly bool " + checkedAlias + " = ref reversedCopy;"
            : "reverseWriter.Write(in reversedCopy);");
        if (boolean)
            body.Add("reverseWriter.Write(in " + checkedAlias + ");");
        body.Add("}");
        body.Add("}");
        body.Add("return reversedCount;");
        body.Add("}");
        body.Add("finally");
        body.Add("{");
        body.Add("global::System.Buffers.ArrayPool<" + element + ">.Shared.Return(items, " +
            "global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<" + element + ">());");
        body.Add("}");
        body.Add("}");

        void WriteStack(string source, string item, string alias)
        {
            if (bounded)
            {
                body.Add("count += global::LuminPack.Code.LuminPackCollectionAccess.WriteImmutableRawStack(ref operationState, " +
                    source + "!, true);");
                return;
            }
            body.Add("for (var node = " + source + "!; !node.IsEmpty; node = node.Pop())");
            body.Add("{");
            body.Add("var " + item + " = node.Peek();");
            body.Add("operationState.CheckBuffer();");
            body.Add("operationState.EnsureAdditionalCapacity(" + w.A("Unsafe") + ".SizeOf<" + element + ">());");
            body.Add("count++;");
            if (boolean)
                body.Add("ref readonly bool " + alias + " = ref " + item + ";");
            body.Add("operationState.Write(in " + (boolean ? alias : item) + ");");
            body.Add("}");
        }
    }
}
