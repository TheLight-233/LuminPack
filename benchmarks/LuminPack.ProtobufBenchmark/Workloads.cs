extern alias Fixtures;
using System.Buffers;
using System.Collections;
using System.Reflection;
using Google.Protobuf;
using Fixtures::LuminPack.NinoBenchmark.Workloads;
using LuminPack.Utility;

namespace LuminPack.ProtobufBenchmark;

/// <summary>Pairs the original native benchmark with matching generated messages and pre-sized writers.</summary>
internal sealed class Workloads : IDisposable
{
    private readonly WorkloadTest native = new();
    private readonly LuminBufferWriter wireBuffer = CreateBuffer();
    private readonly LuminBufferWriter referenceBuffer = CreateBuffer();
    internal readonly List<Operation> Operations = new();

    internal sealed record Operation(string Name, string Kind, int NativeBytes, int WireBytes, int ReferenceBytes, Func<int>[] Calls);
    private delegate void Update<T>(byte[] bytes, ref T target);

    /// <summary>Uses the exact seeded objects, payloads and native methods of WorkloadTest.</summary>
    public Workloads()
    {
        native.Setup();
        Add("MediaContent", Wire.MediaContent.From(Source<MediaContent>("MediaContentValue")), Reference.MediaContent.Parser,
            native.LuminPackSerializeMediaContent, _ => native.LuminPackDeserializeMediaContent(),
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.MediaContent>(b)!);
        Add("StackOverflowPage", Wire.StackOverflowPage.From(Source<StackOverflowPage>("StackOverflowPageValue")), Reference.StackOverflowPage.Parser,
            native.LuminPackSerializeStackOverflowPage, _ => native.LuminPackDeserializeStackOverflowPage(),
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.StackOverflowPage>(b)!);
        Add("RpcCall", Wire.RpcCall.From(Source<RpcCall>("RpcCallValue")), Reference.RpcCall.Parser,
            native.LuminPackSerializeRpcCall, _ => native.LuminPackDeserializeRpcCall(),
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.RpcCall>(b)!);
        Add("ProfileCache", Wire.ProfileV2.From(Source<ProfileV2>("ProfileCacheValue")), Reference.ProfileV2.Parser,
            native.LuminPackSerializeProfileCache, _ => native.LuminPackDeserializeProfileCache(),
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.ProfileV2>(b)!,
            ((Reference.ProfileV1)Project(Wire.ProfileV1.From(Source<ProfileV1>("ProfileCacheOld")), typeof(Reference.ProfileV1))).ToByteArray());
        Add("EventStream", Wire.EventStream.From(Source<EventStream>("EventStreamValue")), Reference.EventStream.Parser,
            native.LuminPackSerializeEventStream, _ => native.LuminPackDeserializeEventStream(),
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.EventStream>(b)!);
        Add("LogBatch", Wire.LogBatch.From(Source<LogBatch>("LogBatchValue")), Reference.LogBatch.Parser,
            native.LuminPackSerializeLogBatch, _ => native.LuminPackDeserializeLogBatch(),
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.LogBatch>(b)!);
        Add("StateSnapshot", Wire.StateSnapshot.From(Source<StateSnapshot>("StateSnapshotValue")), Reference.StateSnapshot.Parser,
            native.LuminPackSerializeStateSnapshot, bytes => Fixtures::LuminPack.LuminPackSerializer.Deserialize<StateSnapshot>(bytes)!,
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.StateSnapshot>(b)!,
            reuse: native.LuminPackDeserializeStateSnapshot, update: static (byte[] b, ref Wire.StateSnapshot x) => LuminPackSerializer.Deserialize(b, ref x!),
            reset: Reset);
        Add("LockstepFrames", Wire.LockstepFrames.From(Source<LockstepFrames>("LockstepFramesValue")), Reference.LockstepFrames.Parser,
            native.LuminPackSerializeLockstepFrames, _ => native.LuminPackDeserializeLockstepFrames(),
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.LockstepFrames>(b)!);
        Add("AoiUpdate", Wire.AoiUpdate.From(Source<AoiUpdate>("AoiUpdateValue")), Reference.AoiUpdate.Parser,
            native.LuminPackSerializeAoiUpdate, _ => native.LuminPackDeserializeAoiUpdate(),
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.AoiUpdate>(b)!);
        Add("WorldRegion", Wire.WorldRegion.From(Source<WorldRegion>("WorldRegionValue")), Reference.WorldRegion.Parser,
            native.LuminPackSerializeWorldRegion, _ => native.LuminPackDeserializeWorldRegion(),
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.WorldRegion>(b)!);
        Add("CardBattleLog", Wire.CardBattleLog.From(Source<CardBattleLog>("CardBattleLogValue")), Reference.CardBattleLog.Parser,
            native.LuminPackSerializeCardBattleLog, _ => native.LuminPackDeserializeCardBattleLog(),
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.CardBattleLog>(b)!);
        Add("IdleSave", Wire.IdleSaveV2.From(Source<IdleSaveV2>("IdleSaveValue")), Reference.IdleSaveV2.Parser,
            native.LuminPackSerializeIdleSave, bytes => Fixtures::LuminPack.LuminPackSerializer.Deserialize<IdleSaveV2>(bytes)!,
            static (x, w) => LuminPackSerializer.Serialize(x, w), static b => LuminPackSerializer.Deserialize<Wire.IdleSaveV2>(b)!,
            ((Reference.IdleSaveV1)Project(Wire.IdleSaveV1.From(Source<IdleSaveV1>("IdleSaveOld")), typeof(Reference.IdleSaveV1))).ToByteArray(),
            reuse: native.LuminPackDeserializeIdleSave, update: static (byte[] b, ref Wire.IdleSaveV2 x) => LuminPackSerializer.Deserialize(b, ref x!),
            reset: Reset);
    }

    /// <summary>Gets an original benchmark value before timing, including old-schema inputs.</summary>
    /// <typeparam name="T">The field type.</typeparam>
    /// <param name="name">The original fixture field.</param>
    /// <returns>The shared read-only fixture.</returns>
    private static T Source<T>(string name) => (T)typeof(WorkloadTest)
        .GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    /// <summary>Reserves the same initial capacity as the original workload.</summary>
    /// <returns>A retained output buffer.</returns>
    private static LuminBufferWriter CreateBuffer()
    {
        var writer = new LuminBufferWriter(true);
        _ = ((IBufferWriter<byte>)writer).GetSpan(1 << 20);
        return writer;
    }

    /// <summary>Validates independent output and current/previous-schema reads before registering timed delegates.</summary>
    /// <typeparam name="T">The ordinary LuminPack message.</typeparam>
    /// <typeparam name="TRef">The protoc message.</typeparam>
    /// <param name="name">The workload name.</param>
    /// <param name="value">The projected fixture.</param>
    /// <param name="parser">The Google.Protobuf parser.</param>
    /// <param name="nativeWrite">Original retained writer.</param>
    /// <param name="nativeRead">Original fresh read.</param>
    /// <param name="write">Concrete generated write call.</param>
    /// <param name="read">Concrete generated fresh read.</param>
    /// <param name="old">Previous wire version, when applicable.</param>
    /// <param name="reuse">Original retained read.</param>
    /// <param name="update">Wire retained read.</param>
    /// <param name="reset">Clears merge state on the protoc root before each retained read.</param>
    private void Add<T, TRef>(string name, T value, MessageParser<TRef> parser, Func<int> nativeWrite,
        Func<byte[], object> nativeRead, Action<T, LuminBufferWriter> write, Func<byte[], T> read, byte[]? old = null,
        Func<object>? reuse = null, Update<T>? update = null, Action<TRef>? reset = null)
        where T : class where TRef : class, IMessage<TRef>, new()
    {
        var reference = (TRef)Project(value, typeof(TRef));
        int Write()
        {
            wireBuffer.ResetWrittenCount();
            write(value, wireBuffer);
            return wireBuffer.CurrentIndex;
        }
        int GoogleWrite()
        {
            referenceBuffer.ResetWrittenCount();
            reference.WriteTo(referenceBuffer);
            return referenceBuffer.CurrentIndex;
        }
        int size = Write();
        int referenceSize = GoogleWrite();
        // IdleSave contains two zero map keys. Google omits their default key fields.
        bool exact = wireBuffer.GetSpan().SequenceEqual(referenceBuffer.GetSpan());
        if (!reference.Equals(parser.ParseFrom(wireBuffer.GetSpan())) ||
            (!exact && (name != "IdleSave" || size != referenceSize + 4)))
            throw new InvalidOperationException($"{name} has mismatched Protobuf writers.");
        byte[] input = old ?? referenceBuffer.GetSpan().ToArray();
        byte[] original = Source<byte[]>("LuminPack" + name + (old == null ? "Payload" : "OldBytes"));
        var expected = parser.WithDiscardUnknownFields(true).ParseFrom(input);
        void Validate(T decoded)
        {
            if (!expected.Equals(Project(decoded, typeof(TRef))))
                throw new InvalidOperationException($"{name} did not decode to the reference message.");
        }
        var actual = read(input);
        Validate(actual);
        if (old == null)
        {
            wireBuffer.ResetWrittenCount();
            write(actual, wireBuffer);
            if (!reference.Equals(parser.ParseFrom(wireBuffer.GetSpan())))
                throw new InvalidOperationException($"{name} failed the reverse round trip.");
        }
        Operations.Add(new(name, "Write", nativeWrite(), size, referenceSize, [nativeWrite, Write, GoogleWrite]));
        Operations.Add(new(name, "Fresh", original.Length, input.Length, input.Length,
            [() => Consume(nativeRead(original)), () => Consume(read(input)), () => Consume(parser.ParseFrom(input))]));
        if (reuse == null || update == null || reset == null)
            return;
        T current = read(input);
        var retained = current;
        var merged = new TRef();
        int Reuse()
        {
            update(input, ref current);
            return Consume(current);
        }
        int GoogleReuse()
        {
            reset(merged);
            merged.MergeFrom(input.AsSpan());
            return Consume(merged);
        }
        for (int i = 0; i < 2; i++)
        {
            Reuse();
            GoogleReuse();
            Validate(current);
            if (!ReferenceEquals(retained, current) || !merged.Equals(expected))
                throw new InvalidOperationException($"{name} retained read appended stale values.");
        }
        Operations.Add(new(name, "Reuse", original.Length, input.Length, input.Length, [() => Consume(reuse()), Reuse, GoogleReuse]));
    }

    /// <summary>Builds the independent protoc graph directly from the projected fields outside timing.</summary>
    /// <param name="source">A scalar, collection element or ordinary message.</param>
    /// <param name="target">The protoc field type.</param>
    /// <returns>The corresponding value for the generated Google.Protobuf class.</returns>
    private static object Project(object source, Type target)
    {
        if (target.IsInstanceOfType(source)) return source;
        if (source is byte[] bytes) return ByteString.CopyFrom(bytes);
        object message = Activator.CreateInstance(target)!;
        if (target.GetProperty("As" + source.GetType().Name) is { } branch)
        {
            branch.SetValue(message, Project(source, branch.PropertyType));
            return message;
        }
        foreach (var field in source.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (field.GetValue(source) is not { } item) continue;
            var property = target.GetProperty(field.Name)!;
            if (item is IDictionary map)
            {
                var destination = (IDictionary)property.GetValue(message)!;
                foreach (DictionaryEntry pair in map) destination.Add(pair.Key, pair.Value);
            }
            else if (item is IEnumerable list and not string and not byte[])
            {
                var destination = (IList)property.GetValue(message)!;
                var element = property.PropertyType.GenericTypeArguments[0];
                foreach (object entry in list) destination.Add(Project(entry, element));
            }
            else property.SetValue(message, Project(item, property.PropertyType));
        }
        return message;
    }

    /// <summary>Retains a read result until the call finishes without boxing scalar counters.</summary>
    /// <param name="value">The decoded root.</param>
    /// <returns>A consumed operation count.</returns>
    private static int Consume(object value)
    {
        GC.KeepAlive(value);
        return 1;
    }

    /// <summary>Restores default values before merging a snapshot into the same root.</summary>
    /// <param name="value">The retained snapshot.</param>
    private static void Reset(Reference.StateSnapshot value)
    {
        value.Tick = value.AckedInputTick = 0;
        value.Entities.Clear();
    }

    /// <summary>Restores default values before merging the previous save into the same root.</summary>
    /// <param name="value">The retained save.</param>
    private static void Reset(Reference.IdleSaveV2 value)
    {
        value.PlayerId = value.SavedAt = value.PrestigeCount = 0;
        value.Gold = value.Gems = value.LifetimeEarnings = value.PrestigeMultiplier = 0;
        value.Resources.Clear();
        value.Buildings.Clear();
        value.Upgrades.Clear();
        value.Stats.Clear();
        value.Achievements.Clear();
        value.Offline = null;
    }

    /// <summary>Releases all retained output storage.</summary>
    public void Dispose()
    {
        native.Cleanup();
        wireBuffer.Dispose();
        referenceBuffer.Dispose();
    }
}
