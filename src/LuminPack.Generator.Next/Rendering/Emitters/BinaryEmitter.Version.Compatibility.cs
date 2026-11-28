using System;
using System.Collections.Generic;

namespace LuminPack.SourceGenerator.Next.Rendering.Emitters;

internal static partial class BinaryEmitter
{
    /// <summary>Checks whether the already framed payload needs its operation profile.</summary>
    /// <param name="model">The exact payload being decoded.</param>
    /// <returns>Whether to retain the profile parameter on the cold decoder.</returns>
    internal static bool ExactVersionUsesProfile(PayloadRenderModel model) =>
        model.TypeParameters.Length != 0 || !Array.TrueForAll(model.Members, static member => member.IsFixed);

    /// <summary>Publishes the alternate-aware cache only for binary receivers linked to another emitted codec.</summary>
    /// <param name="model">The receiving model.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="family">The observed open and closed readers.</param>
    /// <param name="schema">The current schema's qualified name.</param>
    private static void EmitVersionPairCache(PayloadRenderModel model, CodeWriter w, GeneratedVersionPairs.Family family, string schema)
    {
        string cache = VersionCore + "LuminPackVersionMapCache";
        w.Blank();
        w.Line("internal static class Compatible");
        w.Open();
        w.Line("internal static bool Matches(ulong schema, global::System.ReadOnlySpan<byte> descriptors) =>");
        w.Indented(() => w.Line("schema == " + schema + ".Schema && global::System.MemoryExtensions.SequenceEqual(descriptors, " +
            schema + ".Descriptors);"));
        if (model.TypeParameters.Length == 0)
        {
            var receiver = family.Closed.Find(entry => entry.Type == model.GlobalName);
            w.Line("internal static readonly " + cache + " Cache = new " + cache + "(SlotOf, " +
                family.ClosedSchema(receiver.Argument) + ".Compatible.Matches);");
        }
        else
        {
            w.Line("internal static readonly " + cache + " Cache = CreateCache();");
            w.Line("private static " + cache + " CreateCache()");
            w.Open();
            foreach (var receiver in family.Closed)
                w.Line("if (typeof(" + family.Parameter + ") == typeof(" + receiver.Argument + ")) return new " + cache +
                    "(SlotOf, " + receiver.Schema + ".Compatible.Matches);");
            w.Line("return " + schema + ".Cache;");
            w.Close();
        }
        w.Close();
    }

    /// <summary>Branches to the alternate typed payload after its exact map was proved.</summary>
    /// <param name="model">The primary reader.</param>
    /// <param name="w">The source writer.</param>
    /// <param name="family">The observed compatible receivers.</param>
    /// <param name="body">The root's existing mapped branch.</param>
    private static void AppendAlternateVersionRead(PayloadRenderModel model, CodeWriter w, GeneratedVersionPairs.Family family, List<string> body)
    {
        const string root = "global::LuminPack.LuminPackSerializer.LuminRoots_";
        body.Add("if (map.IsExactAlternate)");
        body.Add("{");
        if (model.TypeParameters.Length == 0)
        {
            var receiver = family.Closed.Find(entry => entry.Type == model.GlobalName);
            body.Add(root + family.Readable + ".ReadExactVersion<" + receiver.Argument + ", " + Profile + ">(ref reader, ref value);");
            body.Add("return;");
        }
        else
        {
            foreach (var receiver in family.Closed)
            {
                body.Add("if (typeof(" + family.Parameter + ") == typeof(" + receiver.Argument + "))");
                body.Add("{");
                string profile = receiver.ExactUsesProfile ? "<" + Profile + ">" : string.Empty;
                body.Add(root + receiver.Readable + ".ReadExactVersion" + profile + "(ref reader, ref " +
                    "global::LuminPack.Code.LuminPackMarshal.As<" + model.GlobalName + "?, " + receiver.Type + "?>(ref value));");
                body.Add("return;");
                body.Add("}");
            }
            body.Add(w.A("LuminPackExceptionHelper") + ".ThrowFormatException(\"Unknown alternate version-tolerant payload codec.\");");
        }
        body.Add("}");
    }
}
