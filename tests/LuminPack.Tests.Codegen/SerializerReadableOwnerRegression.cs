extern alias ModelBasedAnalyzer;

using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

/// <summary>Checks distinct static owners for equally flattened namespace paths.</summary>
internal static class SerializerReadableOwnerRegression
{
    private const string Dotted = """
        using LuminPack.Attribute;
        namespace App.Services { [LuminPackable] public sealed class Item { public int Number; } }
        namespace Outside { [LuminPackable] public sealed class Item { public long Number; } }
        """;

    private const string Flat = """
        using LuminPack.Attribute;
        namespace AppServices { [LuminPackable] public sealed class Item { public int Number; } }
        """;

    private const string Call = """
        using System;
        using LuminPack;
        public static partial class Entry
        {
            public static void METHOD()
            {
                var value = new TYPE { Number = NUMBER };
                byte[] bytes = LuminPackSerializer.Serialize(value);
                TYPE copy = null!;
                if (Convert.ToHexString(bytes) != "WIRE" || LuminPackSerializer.Deserialize(bytes.AsSpan(), ref copy) != bytes.Length || copy.Number != NUMBER)
                    throw new InvalidOperationException("Incorrect concrete binary operation.");
                string json = LuminPackSerializer.SerializeJson(value);
                copy = null!;
                LuminPackSerializer.DeserializeJson(json, ref copy);
                if (json != "{\"Number\":NUMBER}" || copy.Number != NUMBER)
                    throw new InvalidOperationException("Incorrect concrete JSON operation.");
            }
        }
        """;

    /// <summary>Builds both search orders, edits a prior publication, and runs the public round trips.</summary>
    /// <param name="references">The platform and runtime references.</param>
    internal static void Run(MetadataReference[] references)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols:
            ["NET5_0_OR_GREATER", "NET8_0_OR_GREATER", "NET9_0_OR_GREATER"]);
        var dotted = CSharpSyntaxTree.ParseText(Dotted, parse, "Dotted.cs");
        var flat = CSharpSyntaxTree.ParseText(Flat, parse, "Flat.cs");
        var firstCall = CSharpSyntaxTree.ParseText(Specialize("Dotted", "App.Services.Item", "107", "016B000000"), parse, "DottedCall.cs");
        var secondCall = CSharpSyntaxTree.ParseText(Specialize("Flat", "AppServices.Item", "109", "016D000000"), parse, "FlatCall.cs");
        var single = CSharpCompilation.Create("ReadableOwner", [dotted, firstCall], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        var combined = single.AddSyntaxTrees(flat, secondCall);
        GeneratorDriver retained = NewDriver();
        retained = retained.RunGeneratorsAndUpdateCompilation(single, out var initial, out _);
        Require(Owners(initial).Contains("AppServicesItemFormatter", StringComparer.Ordinal), "A unique readable name changed.");
        retained = retained.RunGeneratorsAndUpdateCompilation(combined, out var output, out _);
        string[] names = Owners(output);
        Require(names.Length == 2 && names.Distinct(StringComparer.Ordinal).Count() == 2 &&
            !names.Contains("AppServicesItemFormatter", StringComparer.Ordinal), "Flattened names still share one formatter.");
        NewDriver().RunGeneratorsAndUpdateCompilation(combined.RemoveAllSyntaxTrees().AddSyntaxTrees(flat, secondCall, dotted, firstCall),
            out var reversed, out _);
        Require(names.SequenceEqual(Owners(reversed)), "Owner disambiguation changed with syntax tree order.");
        retained = retained.RunGeneratorsAndUpdateCompilation(single, out var removed, out _);
        Require(Owners(initial).SequenceEqual(Owners(removed)), "Removing the collision did not restore the old owner name.");
        retained.RunGeneratorsAndUpdateCompilation(combined, out var restored, out _);
        Require(names.SequenceEqual(Owners(restored)), "Restoring the colliding declaration changed the retained owner names.");

        using var image = new MemoryStream();
        var emit = output.Emit(image);
        Require(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        Type entry = Assembly.Load(image.ToArray()).GetType("Entry")!;
        entry.GetMethod("Dotted")!.Invoke(null, null);
        entry.GetMethod("Flat")!.Invoke(null, null);
        Console.WriteLine("Passed colliding readable owners, exact wire and incremental restoration.");

        /// <summary>Creates a Next driver for one fixture.</summary>
        /// <returns>A generator driver without prior state.</returns>
        GeneratorDriver NewDriver() => CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
    }

    /// <summary>Collects the relevant owners after checking the generated consumer compilation.</summary>
    /// <param name="output">The generated consumer.</param>
    /// <returns>The sorted formatter names associated with the colliding namespace paths.</returns>
    private static string[] Owners(Compilation output)
    {
        Require(!output.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error),
            string.Join(Environment.NewLine, output.GetDiagnostics()));
        var serializer = output.GetTypeByMetadataName("LuminPack.LuminPackSerializer")!;
        Require(serializer.GetTypeMembers("OutsideItemFormatter").Length == 1, "An unrelated qualified owner changed.");
        return serializer.GetTypeMembers().Where(member => member.Name.StartsWith("AppServicesItem", StringComparison.Ordinal) &&
                member.Name.EndsWith("Formatter", StringComparison.Ordinal))
            .Select(member => member.Name).Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>Spells one concrete caller with an exact binary and JSON fixture value.</summary>
    /// <param name="method">The emitted test entry.</param>
    /// <param name="type">The fully qualified payload.</param>
    /// <param name="number">The serialized member value.</param>
    /// <param name="wire">The expected binary representation.</param>
    /// <returns>The concrete test entry source.</returns>
    private static string Specialize(string method, string type, string number, string wire) => Call.Replace("METHOD", method)
        .Replace("TYPE", type).Replace("NUMBER", number).Replace("WIRE", wire);

    /// <summary>Reports an owner collision or a serializer regression.</summary>
    /// <param name="condition">The expected invariant.</param>
    /// <param name="message">The diagnostic detail.</param>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
