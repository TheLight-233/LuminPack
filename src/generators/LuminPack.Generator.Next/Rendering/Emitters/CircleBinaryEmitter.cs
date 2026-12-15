#nullable disable
using System.Collections.Generic;
using System.Globalization;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

/// <summary>Wraps a positional or version-tolerant record with its operation's object identity.</summary>
internal static class CircleBinaryEmitter
{
    /// <summary>Writes null and back references inline and forwards a first occurrence to its record body.</summary>
    /// <param name="model">The tracked declaration.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="record">The generated first-occurrence write entry.</param>
    /// <returns>The generated reference write statements.</returns>
    internal static List<string> WriteHeader(PayloadRenderModel model, CodeWriter w, string record)
    {
        var body = new List<string> { "var value = input;" };
        body.Add("if (value is null)");
        body.Add("{");
        body.Add("writer.EnsureAdditionalCapacity(1);");
        body.Add("writer.Cursor = " + w.A("LuminPackCode") + ".NullObject;");
        body.Add("writer.Advance(1);");
        body.Add("return;");
        body.Add("}");
        body.Add("");
        body.Add("int reference = writer.OptionState.TrackReference(value);");
        body.Add("if (reference < 0)");
        body.Add("{");
        body.Add("writer.WriteObjectReferenceId((uint)~reference);");
        body.Add("return;");
        body.Add("}");
        body.AddRange(model.WriteBefore);
        body.Add(record + "(ref writer, value, reference);");
        return body;
    }

    /// <summary>Writes the member-count marker and explicit identifier of a first occurrence.</summary>
    /// <param name="model">The declaration that supplies the member-count marker.</param>
    /// <param name="body">The receiving record body.</param>
    /// <param name="room">The capacity needed before reserving the next record segment.</param>
    internal static void PrependNewHeader(PayloadRenderModel model, List<string> body, string room)
    {
        string count = model.Members.Length.ToString(CultureInfo.InvariantCulture);
        body.InsertRange(0, new[]
        {
            "writer.EnsureAdditionalCapacity(" + room + ");",
            "if (global::System.BitConverter.IsLittleEndian && (uint)reference <= 127)",
            "\twriter.Write((ushort)(" + count + " | (reference << 8)));",
            "else",
            "{",
            "writer.WriteObjectHeader(" + count + ");",
            "writer.WriteVarInt((uint)reference);",
            "}",
        });
    }

    /// <summary>Resolves a back reference through the checked inlined header from the reference writer and reader.</summary>
    /// <param name="model">The expected tracked type.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="record">The generated first-occurrence read entry.</param>
    /// <returns>The generated reference read statements.</returns>
    internal static List<string> ReadHeader(PayloadRenderModel model, CodeWriter w, string record)
    {
        var body = new List<string>();
        body.Add("reader.EnsureReadable(1);");
        body.Add("if (reader.PeekInput(1, out _) == " + w.A("LuminPackCode") + ".ReferenceId)");
        body.Add("{");
        body.Add("reader.Advance(1);");
        body.Add("value = " + w.A("LuminPackInputPolicy") + ".ReadReference<" + model.GlobalName +
            ">(reader.OptionState.GetObjectReference(reader.ReadVarIntUInt32()));");
        body.Add("return;");
        body.Add("}");
        body.Add(record + "(ref reader, ref value);");
        return body;
    }

    /// <summary>Registers an instance before reading members so that a cycle can resolve that instance.</summary>
    /// <param name="model">The modeled read and construction policy.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="body">The receiving first-occurrence read body.</param>
    /// <param name="record">The generated record read entry.</param>
    internal static void ReadNewRecord(PayloadRenderModel model, CodeWriter w, List<string> body, string record)
    {
        string exceptions = w.A("LuminPackExceptionHelper");
        body.Add("if (!reader.TryReadObjectHead(out byte marker))");
        body.Add("{");
        body.Add("value = null;");
        body.Add("return;");
        body.Add("}");
        body.Add("if (marker > 249)");
        body.Add("\t" + exceptions + ".ThrowFormatException(\"Invalid object reference header.\");");
        body.Add("uint id = reader.ReadVarIntUInt32();");

        if (model.Version == null)
        {
            if (model.SequenceBase == null)
            {
                body.Add("reader.EnsureReadable(1);");
                body.Add("if (reader.PeekInput(1, out _) == " + w.A("LuminPackCode") + ".NullObject)");
            }
            else
            {
                body.Add("reader.EnsureReadable(4);");
                body.Add("if (" + w.A("LuminPackReader") + ".Read<int>(ref reader.PeekInput(4, out _)) == -1)");
            }
            body.Add("\t" + exceptions + ".ThrowFormatException(\"A reference definition must contain a non-null record.\");");
        }

        int depth = model.Limits?.Depth ?? int.MaxValue;
        bool enterDepth = model.Recursive && depth != int.MaxValue;
        string policy = w.A("LuminPackInputPolicy");
        if (enterDepth)
        {
            body.Add("try");
            body.Add("{");
            body.Add(policy + ".EnterDepth(ref reader, " + depth.ToString(CultureInfo.InvariantCulture) + ");");
        }
        body.Add("var instance = value;");
        body.Add("if (instance is null || !reader.OptionState.ClaimReference(id, instance))");
        body.Add("{");
        if (model.RentByRef)
        {
            body.Add("ref var rented = ref " + model.Rent + ";");
            body.Add("instance = rented;");
        }
        else
            AddNewInstance(body, model, "instance");
        body.Add("reader.OptionState.AddObjectReference(id, instance);");
        body.Add("}");
        foreach (string callback in model.ReadBefore)
            body.Add(BinaryEmitter.CallbackReceiver(callback, "instance"));
        body.Add(record + "(ref reader, ref instance);");
        body.Add("value = instance;");
        if (enterDepth)
        {
            body.Add("}");
            body.Add("finally");
            body.Add("{");
            body.Add(policy + ".ExitDepth(ref reader);");
            body.Add("}");
        }
    }

    /// <summary>Emits shell construction through the selected pool or constructor.</summary>
    /// <param name="body">The statements preceding reference registration.</param>
    /// <param name="model">The tracked class declaration.</param>
    /// <param name="receiver">The variable receiving the shell.</param>
    internal static void AddNewInstance(List<string> body, PayloadRenderModel model, string receiver)
    {
        if (model.Rent == null && model.ConstructorArguments is { } arguments)
        {
            for (int index = 0; index < arguments.Length; index++)
                if (arguments[index].ByReference)
                    body.Add(arguments[index].BindingType + " " + PayloadEmitter.ConstructorArgumentName(model.TypeParameters, index) + " = default!;");
        }
        body.Add(receiver + " = " + (model.Rent ?? model.ReferenceConstruction) + ";");
    }
}
