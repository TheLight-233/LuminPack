using LuminPack.SourceGenerator.Next.Rendering.Emitters;

namespace LuminPack.SourceGenerator.Next.Rendering.Formatters;

/// <summary>Renders the shared binary and JSON formatter owner of <c>System.Numerics.BigInteger</c>.</summary>
/// <remarks>The binary record is the signed little-endian two's-complement payload behind its byte count; the JSON form
/// stores the invariant decimal text.</remarks>
internal static class BigIntegerOwnerFile
{
    /// <summary>Renders the file.</summary>
    /// <param name="set">The required owners and the extension container.</param>
    /// <param name="operations">The operations requested for this owner.</param>
    /// <returns>The complete source.</returns>
    internal static string Render(SharedFormatterSet set, GeneratedOperations operations) =>
        SpecialOwnerFile.Render(set, operations, "BigInteger", "global::System.Numerics.BigInteger", false, BinaryWrite,
            (w, c) => BinaryRead(w, c, set), (w, c) => JsonWrite(w, c, set), (w, c) => JsonRead(w, c, set));

    /// <summary>The signed wire needs one sign bit beyond the minimal two's-complement bit length.</summary>
    internal const string SignedByteCount = "int byteCount = checked((int)(value.GetBitLength() >> 3) + 1);";

    /// <summary>Writes a short signed value through a local word, copying only the measured prefix.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="payload">An exact, reserved span after the byte count.</param>
    internal static void WritePayload(CodeWriter w, string payload)
    {
        w.Line("var payload = " + payload + ";");
        w.Line("if (global::System.Runtime.CompilerServices.Unsafe.SizeOf<global::System.IntPtr>() == 8 && byteCount <= 16)");
        w.Open();
        w.Line("global::System.Int128 storage = default;");
        w.Line("var digits = global::System.Runtime.InteropServices.MemoryMarshal.AsBytes(global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref storage, 1));");
        w.Line("var word = (global::System.Int128)value;");
        w.Line("global::LuminPack.Core.LuminPackWriter.Write(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(digits), global::System.BitConverter.IsLittleEndian ? word : global::System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(word));");
        w.Line("global::LuminPack.Code.LuminPackMarshal.CopyBlockUnaligned(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(payload), ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(digits), (uint)byteCount);");
        w.Close();
        w.Line("else value.TryWriteBytes(payload, out _);");
    }

    /// <summary>Handles binary write for <c>BigIntegerOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="context">The context in scope for the operation.</param>
    private static void BinaryWrite(CodeWriter w, SpecialOwnerContext context)
    {
        if (context.Supports("CanWriteBinaryBigInteger"))
        {
            bool shortValues = context.Supports("CanWriteShortBigInteger");
            w.Line(shortValues ? SignedByteCount : "int byteCount = value.GetByteCount();");
            w.Line("var record = writer.Reserve(writer.Position, checked(sizeof(int) + byteCount));");
            w.Line("global::LuminPack.Core.LuminPackWriter.Write(ref global::System.Runtime.InteropServices.MemoryMarshal.GetReference(record), byteCount);");
            if (shortValues)
                WritePayload(w, "record.Slice(sizeof(int))");
            else
                w.Line("value.TryWriteBytes(record.Slice(sizeof(int)), out _);");
            w.Line("writer.Advance(sizeof(int) + byteCount);");
            w.Line("writer.CheckBuffer();");
        }
        else
        {
            w.Line("var payload = value.ToByteArray();");
            w.Line("writer.Write<byte>(payload, payload.Length);");
        }
    }

    /// <summary>Handles binary read for <c>BigIntegerOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="context">The context in scope for the operation.</param>
    /// <param name="set">The shared formatter owners and publication options.</param>
    private static void BinaryRead(CodeWriter w, SpecialOwnerContext context, SharedFormatterSet set)
    {
        w.Line("if (!reader.TryReadCollectionHead(out int length))");
        w.Open();
        w.Line("value = default;");
        w.Line("return;");
        w.Close();
        w.Blank();
        if (set.Options is { Net8: true, PointerCursor: false, SpanCursor: false })
        {
            // The one-byte minimum passed to TryReadCollectionHead already bounds the entire byte payload.
            w.Line("var payload = global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref reader.Cursor, length);");
        }
        else
        {
            w.Line("reader.EnsureCollectionPayload(reader.Position, length);");
            w.Line("var payload = reader.Buffer.Slice(reader.Position, length);");
        }
        w.Line(set.FindFormatter("global::System.Numerics.BigInteger")?.Supports("CanReadBinaryBigInteger") == true ?
            "global::LuminPack.Code.LuminPackMarshal.ReadBigInteger(payload, out value);" :
            "value = new global::System.Numerics.BigInteger(payload);");
        w.Line("reader.Advance(length);");
    }

    /// <summary>Handles JSON write for <c>BigIntegerOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="context">The context in scope for the operation.</param>
    /// <param name="set">The shared formatter owners and publication options.</param>
    private static void JsonWrite(CodeWriter w, SpecialOwnerContext context, SharedFormatterSet set)
    {
        w.Line(set.FindFormatter("global::System.Numerics.BigInteger")?.Supports("CanWriteJsonBigInteger") == true ?
            "writer.WriteBigInteger<" + context.Profile + ">(value);" :
            "writer.Write<" + context.Profile + ">(value.ToString(global::System.Globalization.CultureInfo.InvariantCulture));");
    }

    /// <summary>Handles JSON read for <c>BigIntegerOwnerFile</c>.</summary>
    /// <param name="w">The generated source writer.</param>
    /// <param name="context">The context in scope for the operation.</param>
    /// <param name="set">The shared formatter owners and publication options.</param>
    private static void JsonRead(CodeWriter w, SpecialOwnerContext context, SharedFormatterSet set)
    {
        if (set.FindFormatter("global::System.Numerics.BigInteger")?.Supports("CanReadJsonBigInteger") == true)
        {
            w.Line("value = reader.ReadBigInteger<" + context.Profile + ">();");
            return;
        }
        w.Line("var str = reader.Read<string, " + context.Profile + ">();");
        w.Line("value = global::System.Numerics.BigInteger.Parse(str, global::System.Globalization.CultureInfo.InvariantCulture);");
    }
}
