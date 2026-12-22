using System.Buffers;
using System.Collections;
using System.Reflection;
using BenchmarkDotNet.Attributes;
using LuminPack.NinoBenchmark.Workloads;
using LuminPack.Utility;
using Nino.Core;

namespace LuminPack.NinoBenchmark;

internal static class FixtureVerification
{
    private static readonly string[] Prefixes = ["LuminPackProtobuf", "ProtobufNet", "MessagePack", "MemoryPack", "LuminPack", "Nino"];

    private static readonly Dictionary<string, string> WorkloadFixtures = new()
    {
        ["MediaContent"] = "MediaContentValue",
        ["StackOverflowPage"] = "StackOverflowPageValue",
        ["RpcCall"] = "RpcCallValue",
        ["ProfileCache"] = "ProfileCacheValue",
        ["EventStream"] = "EventStreamValue",
        ["LogBatch"] = "LogBatchValue",
        ["StateSnapshot"] = "StateSnapshotValue",
        ["LockstepFrames"] = "LockstepFramesValue",
        ["AoiUpdate"] = "AoiUpdateValue",
        ["WorldRegion"] = "WorldRegionValue",
        ["CardBattleLog"] = "CardBattleLogValue",
        ["IdleSave"] = "IdleSaveValue",
    };

    private static readonly Dictionary<string, string> AppDataFixtures = new()
    {
        ["Players"] = "Players",
        ["Zoos"] = "Zoos",
        ["OrderBooks"] = "OrderBooks",
        ["Articles"] = "Articles",
        ["Meshes"] = "Meshes",
        ["SampleSets"] = "SampleSets",
        ["Lookups"] = "Lookups",
        ["Events"] = "Events",
    };

    /// <summary>Checks every benchmark method, including each serializer's payload and retained buffers.</summary>
    /// <param name="benchmarks">The benchmark fixture classes.</param>
    /// <returns>Zero when every method succeeds.</returns>
    internal static int Run(IEnumerable<Type> benchmarks)
    {
        int count = 0;
        Console.WriteLine("Suite,Operation,NinoBytes,LuminPackBytes,LuminPackProtobufBytes,ProtobufNetBytes,MessagePackBytes,MemoryPackBytes");
        foreach (Type type in benchmarks)
        {
            object instance = Activator.CreateInstance(type)!;
            type.GetMethod("Setup")!.Invoke(instance, null);
            try
            {
                const BindingFlags instanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
                var ninoBuffer = (NinoArrayBufferWriter)type.GetField("_ninoBuffer", instanceFields)!.GetValue(instance)!;
                var luminPackBuffer = (LuminBufferWriter)type.GetField("_luminPackBuffer", instanceFields)!.GetValue(instance)!;
                var luminProtobufBuffer = (LuminBufferWriter)type.GetField("_luminProtobufBuffer", instanceFields)!.GetValue(instance)!;
                var protobufNetBuffer = (ArrayBufferWriter<byte>)type.GetField("_protobufNetBuffer", instanceFields)!.GetValue(instance)!;
                var messagePackBuffer = (ArrayBufferWriter<byte>)type.GetField("_messagePackBuffer", instanceFields)!.GetValue(instance)!;
                var memoryPackBuffer = (MemoryPack.Internal.ReusableLinkedArrayBufferWriter)type.GetField("_memoryPackBuffer", instanceFields)!.GetValue(instance)!;
                int ninoCapacity = ninoBuffer.Capacity;
                int luminPackCapacity = luminPackBuffer.DangerousGetBuffer().Length;
                int luminProtobufCapacity = luminProtobufBuffer.DangerousGetBuffer().Length;
                int protobufNetCapacity = protobufNetBuffer.Capacity;
                int messagePackCapacity = messagePackBuffer.Capacity;
                var categories = type.GetMethods().Where(method => method.IsDefined(typeof(BenchmarkAttribute)))
                    .GroupBy(method => method.GetCustomAttribute<BenchmarkCategoryAttribute>()!.Categories.Single())
                    .OrderBy(category => category.Key, StringComparer.Ordinal);
                foreach (var category in categories)
                {
                    string operation = category.Key.EndsWith("Serialize", StringComparison.Ordinal) ? "Serialize" : "Deserialize";
                    string scenario = category.Key[..^operation.Length];
                    bool reads = operation == "Deserialize";
                    MethodInfo nino = category.Single(method => method.GetCustomAttribute<BenchmarkAttribute>()!.Baseline);
                    MethodInfo[] methods = category.ToArray();
                    if (methods.Length != 6 || !nino.Name.StartsWith("Nino", StringComparison.Ordinal))
                        throw new InvalidOperationException($"Expected six serializers in {type.Name}.{category.Key}, found {methods.Length}.");
                    object expectedNative = FixtureValue(type, scenario);
                    object expectedWire = WireValue(type, scenario, expectedNative);
                    var payloads = methods.ToDictionary(method => Prefix(method.Name), method => Payload(type, method, reads));
                    object? baseline = null;
                    if (reads)
                    {
                        for (int pass = 0; pass < 2; pass++)
                        {
                            object? actual = nino.Invoke(instance, null);
                            if (actual == null || pass == 1 && !Same(baseline!, actual, true,
                                    new Dictionary<object, object>(ReferenceEqualityComparer.Instance),
                                    new HashSet<object>(ReferenceEqualityComparer.Instance)))
                                throw new InvalidOperationException($"Fixture verification failed for {type.Name}.{nino.Name} on pass {pass + 1}.");
                            if (pass == 1 && expectedNative is StateSnapshot or IdleSaveV2 && !ReferenceEquals(baseline, actual))
                                throw new InvalidOperationException($"A retained destination was replaced in {type.Name}.{nino.Name}.");
                            baseline = actual;
                        }
                    }
                    foreach (MethodInfo method in methods.Where(method => method != nino).OrderBy(method => Prefix(method.Name), StringComparer.Ordinal))
                    {
                        string prefix = Prefix(method.Name);
                        byte[] payload = payloads[prefix];
                        object? expected = reads ? Expected(type, prefix, scenario, expectedNative, expectedWire, baseline) : null;
                        object? previous = null;
                        for (int pass = 0; pass < 2; pass++)
                        {
                            object? actual = method.Invoke(instance, null);
                            bool valid = !reads
                                ? actual is int size && size == payload.Length &&
                                    Written(prefix, ninoBuffer, luminPackBuffer, luminProtobufBuffer, protobufNetBuffer, messagePackBuffer, memoryPackBuffer).SequenceEqual(payload) &&
                                    ninoBuffer.Capacity == ninoCapacity && luminPackBuffer.DangerousGetBuffer().Length == luminPackCapacity &&
                                    luminProtobufBuffer.DangerousGetBuffer().Length == luminProtobufCapacity &&
                                    protobufNetBuffer.Capacity == protobufNetCapacity && messagePackBuffer.Capacity == messagePackCapacity
                                : expected != null && actual != null && Same(expected, actual, prefix == "LuminPack",
                                    new Dictionary<object, object>(ReferenceEqualityComparer.Instance),
                                    new HashSet<object>(ReferenceEqualityComparer.Instance));
                            if (!valid)
                                throw new InvalidOperationException($"Fixture verification failed for {type.Name}.{method.Name} on pass {pass + 1}.");
                            if (reads && pass != 0 && expectedNative is StateSnapshot or IdleSaveV2 &&
                                prefix == "LuminPack" && !ReferenceEquals(actual, previous))
                                throw new InvalidOperationException($"A retained destination was replaced in {type.Name}.{method.Name}.");
                            previous = actual;
                        }
                    }
                    Console.WriteLine($"{type.Name},{category.Key},{string.Join(",", payloads["Nino"].Length, payloads["LuminPack"].Length, payloads["LuminPackProtobuf"].Length, payloads["ProtobufNet"].Length, payloads["MessagePack"].Length, payloads["MemoryPack"].Length)}");
                    count++;
                }
            }
            finally
            {
                type.GetMethod("Cleanup")!.Invoke(instance, null);
            }
        }

        if (count != 40)
            throw new InvalidOperationException($"Expected 40 benchmark categories, found {count}.");
        Console.Error.WriteLine($"Verified {count} Nino benchmark categories across six serializers, twice each.");
        return 0;
    }

    /// <summary>Determines the prefix that identifies a serializer from its benchmark method name.</summary>
    /// <param name="name">The benchmark method name.</param>
    /// <returns>The serializer prefix.</returns>
    private static string Prefix(string name) => Prefixes.First(prefix => name.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>Gets the expected native fixture value for a scenario.</summary>
    /// <param name="type">The benchmark fixture class.</param>
    /// <param name="scenario">The benchmark category prefix.</param>
    /// <returns>The static fixture value.</returns>
    private static object FixtureValue(Type type, string scenario)
    {
        string field = type.Name == nameof(WorkloadTest) ? WorkloadFixtures[scenario] : AppDataFixtures[scenario];
        return type.GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
    }

    /// <summary>Projects the native fixture into the shared wire contract for the Protobuf readers.</summary>
    /// <param name="type">The benchmark fixture class.</param>
    /// <param name="scenario">The benchmark category prefix.</param>
    /// <param name="native">The native fixture value.</param>
    /// <returns>The wire fixture.</returns>
    private static object WireValue(Type type, string scenario, object native)
    {
        string name = type.Name == nameof(WorkloadTest) ? scenario switch
        {
            "ProfileCache" => "ProfileV2",
            "IdleSave" => "IdleSaveV2",
            _ => scenario,
        } : scenario switch
        {
            "Players" => "PlayerList",
            "Zoos" => "ZooList",
            "OrderBooks" => "OrderBookList",
            "Articles" => "ArticleList",
            "Meshes" => "MeshList",
            "SampleSets" => "SamplesList",
            "Lookups" => "LookupList",
            "Events" => "EventList",
            _ => throw new InvalidOperationException(scenario),
        };
        Type wire = typeof(WorkloadTest).Assembly.GetType("LuminPack.NinoBenchmark.Wire." + name)!;
        return wire.GetMethod("From", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [native])!;
    }

    /// <summary>Selects the expected decoded value for one serializer method.</summary>
    /// <param name="type">The benchmark fixture class.</param>
    /// <param name="prefix">The serializer prefix.</param>
    /// <param name="scenario">The benchmark scenario.</param>
    /// <param name="native">The current native fixture.</param>
    /// <param name="wire">The current wire fixture.</param>
    /// <param name="baseline">The Nino decoded result for the category, when available.</param>
    /// <returns>The expected decoded value.</returns>
    private static object? Expected(Type type, string prefix, string scenario, object native, object wire, object? baseline) => prefix switch
    {
        "Nino" or "LuminPack" => baseline ?? null,
        "LuminPackProtobuf" or "ProtobufNet" => wire,
        "MessagePack" or "MemoryPack" => native,
        _ => throw new InvalidOperationException(prefix),
    };

    /// <summary>Gets the bytes written by a serializer into its retained buffer.</summary>
    /// <param name="prefix">The serializer prefix.</param>
    /// <param name="nino">Nino's writer.</param>
    /// <param name="luminPack">LuminPack native writer.</param>
    /// <param name="luminProtobuf">LuminPack Protobuf writer.</param>
    /// <param name="protobufNet">protobuf-net writer.</param>
    /// <param name="messagePack">MessagePack writer.</param>
    /// <param name="memoryPack">MemoryPack writer.</param>
    /// <returns>The written bytes.</returns>
    private static byte[] Written(string prefix, NinoArrayBufferWriter nino, LuminBufferWriter luminPack,
        LuminBufferWriter luminProtobuf, ArrayBufferWriter<byte> protobufNet, ArrayBufferWriter<byte> messagePack,
        MemoryPack.Internal.ReusableLinkedArrayBufferWriter memoryPack) => prefix switch
    {
        "Nino" => nino.WrittenSpan.ToArray(),
        "LuminPack" => luminPack.GetSpan().ToArray(),
        "LuminPackProtobuf" => luminProtobuf.GetSpan().ToArray(),
        "ProtobufNet" => protobufNet.WrittenSpan.ToArray(),
        "MessagePack" => messagePack.WrittenSpan.ToArray(),
        "MemoryPack" => memoryPack.ToArrayAndReset(),
        _ => throw new InvalidOperationException(prefix),
    };

    /// <summary>Gets the fixture bytes for a timed operation.</summary>
    /// <param name="type">The benchmark fixture class.</param>
    /// <param name="method">The benchmark operation.</param>
    /// <param name="reads">Whether the operation decodes bytes.</param>
    /// <returns>Bytes written before validation or read during the operation.</returns>
    private static byte[] Payload(Type type, MethodInfo method, bool reads)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        string prefix = Prefix(method.Name);
        string operation = reads ? "Deserialize" : "Serialize";
        string scenario = method.Name[(prefix.Length + operation.Length)..];
        if (reads && type.GetField(prefix + scenario + "OldBytes", flags) is { } previous)
            return (byte[])previous.GetValue(null)!;
        FieldInfo? field = type.GetField(prefix + scenario + "Payload", flags) ?? type.GetField(prefix + scenario + "Bytes", flags);
        return (byte[])field!.GetValue(null)!;
    }

    /// <summary>Compares decoded fixture graphs by field and collection contents.</summary>
    /// <param name="expected">The baseline or fixture value.</param>
    /// <param name="actual">The decoded value.</param>
    /// <param name="trackReferences">Whether shared references must keep their identity.</param>
    /// <param name="references">The correspondence between restored reference-tracked objects.</param>
    /// <param name="targets">The tracked objects already matched to a baseline object.</param>
    /// <returns>Whether both values carry the same data.</returns>
    private static bool Same(object? expected, object? actual, bool trackReferences,
        Dictionary<object, object> references, HashSet<object> targets)
    {
        if (ReferenceEquals(expected, actual)) return true;
        if (expected is null || actual is null || expected.GetType() != actual.GetType()) return false;
        Type type = expected.GetType();
        if (expected is DateTime timestamp && actual is DateTime otherTimestamp)
            return timestamp.Ticks == otherTimestamp.Ticks && timestamp.Kind == otherTimestamp.Kind;
        if (expected is string or Guid or decimal || type.IsPrimitive || type.IsEnum)
            return expected.Equals(actual);
        if (trackReferences && expected is Alliance or CardDef)
        {
            if (references.TryGetValue(expected, out object? target))
                return ReferenceEquals(target, actual);
            if (!targets.Add(actual))
                return false;
            references.Add(expected, actual);
        }
        if (expected is IDictionary keys && actual is IDictionary values)
            return keys.Count == values.Count && keys.Keys.Cast<object>()
                .All(key => values.Contains(key) && Same(keys[key], values[key], trackReferences, references, targets));
        if (expected is IEnumerable left && actual is IEnumerable right)
        {
            object?[] leftItems = left.Cast<object?>().ToArray();
            object?[] rightItems = right.Cast<object?>().ToArray();
            return leftItems.Length == rightItems.Length &&
                leftItems.Zip(rightItems).All(pair => Same(pair.First!, pair.Second!, trackReferences, references, targets));
        }
        return type.GetFields(BindingFlags.Public | BindingFlags.Instance)
            .All(field => Same(field.GetValue(expected)!, field.GetValue(actual)!, trackReferences, references, targets));
    }
}
