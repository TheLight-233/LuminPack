extern alias ModelBasedAnalyzer;

using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ModelBasedGenerator = ModelBasedAnalyzer::LuminPack.SourceGenerator.LuminPackSourceGenerator;

internal static partial class SerializerAssemblyOptionsRegression
{
    private const string FacadeInitializer = """
        namespace LuminPack
        {
            public static partial class LuminPackSerializer
            {
                public static readonly int StartupValue = Entry.Startup();
            }
        }
        """;

    /// <summary>Checks deferred table lookup through compiled callers and existing facade initialization boundaries.</summary>
    /// <param name="references">The platform and runtime metadata references.</param>
    private static void VerifyDeferredRegistration(MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Runtime.CompilerServices;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Option;
            REGISTER_OPTION

            [LuminPackable]
            public sealed class Item { public int Value; }

            public static class Entry
            {
                public static byte[] Direct() => LuminPackSerializer.Serialize(new Item { Value = 17 });
                public static byte[] Open<T>(T value) => LuminPackSerializer.Serialize<T>(value);
                public static byte[] Explicit<T>(T value) => LuminPackSerializer.Serialize<T, LuminPackUtf16LengthOptions>(value);
                public static int Startup() => STARTUP;
                MODULE_INITIALIZER
            }
            """;
        const string external = """
            using System;
            using LuminPack;
            using LuminPack.Option;
            public static class External
            {
                public static bool Verify()
                {
                    var source = new Item { Value = 17 };
                    var direct = Entry.Direct();
                    byte[] declared = LuminPackSerializer.Serialize<Item>(source);
                    byte[] explicitProfile = LuminPackSerializer.Serialize<Item, LuminPackUtf16LengthOptions>(source);
                    return direct.AsSpan().SequenceEqual(declared) && direct.AsSpan().SequenceEqual(explicitProfile) &&
                        LuminPackSerializer.Deserialize<Item>(declared).Value == 17 &&
                        LuminPackSerializer.Deserialize<Item, LuminPackUtf16LengthOptions>(explicitProfile).Value == 17;
                }
            }
            """;
        var parse = Parse.WithFeatures([new KeyValuePair<string, string>("InterceptorsNamespaces", "LuminPack")]);
        foreach (bool enabled in new[] { true, false })
        {
            var compilation = CreateBound("FacadeExecution" + enabled, Script(enabled, "0", """
                [ModuleInitializer]
                internal static void Initialize()
                {
                    if (Direct().Length != 5)
                        throw new InvalidOperationException("The module initializer lost its concrete formatter.");
                }
                """));
            GeneratorDriver driver = CSharpGeneratorDriver.Create([new ModelBasedGenerator().AsSourceGenerator()], parseOptions: parse);
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out _);
            string? registry = driver.GetRunResult().Results.Single().GeneratedSources
                .FirstOrDefault(item => item.HintName.EndsWith("CustomFormatterRegistry.g.cs", StringComparison.Ordinal)).SourceText?.ToString();
            Require(enabled
                ? registry != null && registry.Contains("static LuminPackSerializer() => _generatedFormattersReady = true", StringComparison.Ordinal) &&
                    registry.Contains("private static class DeclaredGeneratedFormatters", StringComparison.Ordinal)
                : registry == null, "The default or disabled facade generated the wrong registration storage.");
            byte[] image = Emit(generated);
            var context = new AssemblyLoadContext(compilation.AssemblyName!, isCollectible: true);
            try
            {
                var assembly = context.LoadFromStream(new MemoryStream(image));
                Require(((byte[])assembly.GetType("Entry")!.GetMethod("Direct")!.Invoke(null, null)!).Length == 5,
                    "A module initializer or concrete write lost its formatter.");
                if (enabled)
                {
                    byte[] dependent = Emit(Create("FacadeExternalCaller", external,
                        [.. references, MetadataReference.CreateFromImage(image)]));
                    Require((bool)context.LoadFromStream(new MemoryStream(dependent)).GetType("External")!
                        .GetMethod("Verify")!.Invoke(null, null)!, "An external call lost a declared or explicit profile.");
                }
                else
                    Require(!assembly.GetType("LuminPack.LuminPackSerializer")!.GetMethods()
                        .Any(method => method.Name == "Register"), "The disabled facade published a registration method.");
            }
            finally { context.Unload(); }
        }

        var cases = new (string Name, string Startup, Type? Failure)[]
        {
            ("Declared", "Open(new Item { Value = 17 }).Length", typeof(NullReferenceException)),
            ("Explicit", "Explicit(new Item { Value = 17 }).Length", null),
            ("Thrown", "throw new InvalidOperationException()", typeof(InvalidOperationException)),
        };
        foreach (var (name, startup, failure) in cases)
        foreach (bool separateGenerator in new[] { false, true })
        {
            string fixture = Script(true, startup, "");
            var compilation = CreateBound("FacadeReentry" + name + separateGenerator,
                separateGenerator ? fixture : fixture + FacadeInitializer);
            ISourceGenerator generator = new ModelBasedGenerator().AsSourceGenerator();
            GeneratorDriver driver = CSharpGeneratorDriver.Create(separateGenerator ? [generator, new FacadePartialGenerator()] : [generator],
                parseOptions: parse);
            driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out _);
            var context = new AssemblyLoadContext(compilation.AssemblyName!, isCollectible: true);
            try
            {
                Assembly assembly = context.LoadFromStream(new MemoryStream(Emit(generated)));
                try
                {
                    assembly.GetType("Entry")!.GetMethod("Direct")!.Invoke(null, null);
                    Require(failure == null && (int)assembly.GetType("LuminPack.LuminPackSerializer")!
                        .GetField("StartupValue")!.GetValue(null)! == 5, "The initializer did not use the existing explicit fallback.");
                }
                catch (TargetInvocationException error)
                {
                    Require(failure != null && error.InnerException is TypeInitializationException initialization &&
                        initialization.InnerException?.GetType() == failure, "Facade reentry changed the original initialization failure.");
                }
            }
            finally { context.Unload(); }
        }

        static string Script(bool enabled, string startup, string initializer) => source
            .Replace("REGISTER_OPTION", enabled ? "" : "[assembly: LuminPackGeneratorOptions(LuminPackRegisterMode.Disabled)]", StringComparison.Ordinal)
            .Replace("STARTUP", startup, StringComparison.Ordinal)
            .Replace("MODULE_INITIALIZER", initializer, StringComparison.Ordinal);

        CSharpCompilation CreateBound(string name, string fixture) => CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText(fixture, parse, name + ".cs")], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, optimizationLevel: OptimizationLevel.Release));
    }

    private sealed class FacadePartialGenerator : ISourceGenerator
    {
        /// <inheritdoc/>
        public void Initialize(GeneratorInitializationContext context) { }

        /// <inheritdoc/>
        public void Execute(GeneratorExecutionContext context) => context.AddSource("FacadeExtension.g.cs", FacadeInitializer);
    }
}
