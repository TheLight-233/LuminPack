// Adapted from the Nino benchmark suite. See LICENSE.Nino.txt.
using System.Buffers;
using BenchmarkDotNet.Attributes;
using LuminPack;
using LuminPack.Utility;
using MemoryPack;
using MessagePack;
using W = LuminPack.NinoBenchmark.Wire;

#nullable disable
namespace LuminPack.NinoBenchmark.Workloads;

public partial class WorkloadTest
{
    private LuminBufferWriter _luminProtobufBuffer;
    private ArrayBufferWriter<byte> _protobufNetBuffer = new(BenchmarkBuffers.Capacity);
    private ArrayBufferWriter<byte> _messagePackBuffer = new(BenchmarkBuffers.Capacity);
    private MemoryPack.Internal.ReusableLinkedArrayBufferWriter _memoryPackBuffer = MemoryPack.Internal.ReusableLinkedArrayBufferWriterPool.Rent();

    private static W.MediaContent WireMediaContent;
    private static W.StackOverflowPage WireStackOverflowPage;
    private static W.RpcCall WireRpcCall;
    private static W.ProfileV2 WireProfileCache;
    private static W.EventStream WireEventStream;
    private static W.LogBatch WireLogBatch;
    private static W.StateSnapshot WireStateSnapshot;
    private static W.LockstepFrames WireLockstepFrames;
    private static W.AoiUpdate WireAoiUpdate;
    private static W.WorldRegion WireWorldRegion;
    private static W.CardBattleLog WireCardBattleLog;
    private static W.IdleSaveV2 WireIdleSave;
    private static byte[] LuminPackProtobufMediaContentPayload;
    private static byte[] ProtobufNetMediaContentPayload;
    private static byte[] MessagePackMediaContentPayload;
    private static byte[] MemoryPackMediaContentPayload;
    private static byte[] LuminPackProtobufStackOverflowPagePayload;
    private static byte[] ProtobufNetStackOverflowPagePayload;
    private static byte[] MessagePackStackOverflowPagePayload;
    private static byte[] MemoryPackStackOverflowPagePayload;
    private static byte[] LuminPackProtobufRpcCallPayload;
    private static byte[] ProtobufNetRpcCallPayload;
    private static byte[] MessagePackRpcCallPayload;
    private static byte[] MemoryPackRpcCallPayload;
    private static byte[] LuminPackProtobufProfileCachePayload;
    private static byte[] ProtobufNetProfileCachePayload;
    private static byte[] MessagePackProfileCachePayload;
    private static byte[] MemoryPackProfileCachePayload;
    private static byte[] LuminPackProtobufEventStreamPayload;
    private static byte[] ProtobufNetEventStreamPayload;
    private static byte[] MessagePackEventStreamPayload;
    private static byte[] MemoryPackEventStreamPayload;
    private static byte[] LuminPackProtobufLogBatchPayload;
    private static byte[] ProtobufNetLogBatchPayload;
    private static byte[] MessagePackLogBatchPayload;
    private static byte[] MemoryPackLogBatchPayload;
    private static byte[] LuminPackProtobufStateSnapshotPayload;
    private static byte[] ProtobufNetStateSnapshotPayload;
    private static byte[] MessagePackStateSnapshotPayload;
    private static byte[] MemoryPackStateSnapshotPayload;
    private static byte[] LuminPackProtobufLockstepFramesPayload;
    private static byte[] ProtobufNetLockstepFramesPayload;
    private static byte[] MessagePackLockstepFramesPayload;
    private static byte[] MemoryPackLockstepFramesPayload;
    private static byte[] LuminPackProtobufAoiUpdatePayload;
    private static byte[] ProtobufNetAoiUpdatePayload;
    private static byte[] MessagePackAoiUpdatePayload;
    private static byte[] MemoryPackAoiUpdatePayload;
    private static byte[] LuminPackProtobufWorldRegionPayload;
    private static byte[] ProtobufNetWorldRegionPayload;
    private static byte[] MessagePackWorldRegionPayload;
    private static byte[] MemoryPackWorldRegionPayload;
    private static byte[] LuminPackProtobufCardBattleLogPayload;
    private static byte[] ProtobufNetCardBattleLogPayload;
    private static byte[] MessagePackCardBattleLogPayload;
    private static byte[] MemoryPackCardBattleLogPayload;
    private static byte[] LuminPackProtobufIdleSavePayload;
    private static byte[] ProtobufNetIdleSavePayload;
    private static byte[] MessagePackIdleSavePayload;
    private static byte[] MemoryPackIdleSavePayload;

    /// <summary>Encodes the shared and per-library fixtures before timing.</summary>
    private static partial void InitializeComparison()
    {
        WireMediaContent = W.MediaContent.From(MediaContentValue);
        LuminPackProtobufMediaContentPayload = BenchmarkBuffers.Serialize(WireMediaContent, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetMediaContentPayload = SerializeProtobuf(WireMediaContent);
        MessagePackMediaContentPayload = MessagePackSerializer.Serialize(MediaContentValue);
        MemoryPackMediaContentPayload = MemoryPackSerializer.Serialize(MediaContentValue);
        WireStackOverflowPage = W.StackOverflowPage.From(StackOverflowPageValue);
        LuminPackProtobufStackOverflowPagePayload = BenchmarkBuffers.Serialize(WireStackOverflowPage, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetStackOverflowPagePayload = SerializeProtobuf(WireStackOverflowPage);
        MessagePackStackOverflowPagePayload = MessagePackSerializer.Serialize(StackOverflowPageValue);
        MemoryPackStackOverflowPagePayload = MemoryPackSerializer.Serialize(StackOverflowPageValue);
        WireRpcCall = W.RpcCall.From(RpcCallValue);
        LuminPackProtobufRpcCallPayload = BenchmarkBuffers.Serialize(WireRpcCall, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetRpcCallPayload = SerializeProtobuf(WireRpcCall);
        MessagePackRpcCallPayload = MessagePackSerializer.Serialize(RpcCallValue);
        MemoryPackRpcCallPayload = MemoryPackSerializer.Serialize(RpcCallValue);
        WireProfileCache = W.ProfileV2.From(ProfileCacheValue);
        LuminPackProtobufProfileCachePayload = BenchmarkBuffers.Serialize(WireProfileCache, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetProfileCachePayload = SerializeProtobuf(WireProfileCache);
        MessagePackProfileCachePayload = MessagePackSerializer.Serialize(ProfileCacheValue);
        MemoryPackProfileCachePayload = MemoryPackSerializer.Serialize(ProfileCacheValue);
        WireEventStream = W.EventStream.From(EventStreamValue);
        LuminPackProtobufEventStreamPayload = BenchmarkBuffers.Serialize(WireEventStream, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetEventStreamPayload = SerializeProtobuf(WireEventStream);
        MessagePackEventStreamPayload = MessagePackSerializer.Serialize(EventStreamValue);
        MemoryPackEventStreamPayload = MemoryPackSerializer.Serialize(EventStreamValue);
        WireLogBatch = W.LogBatch.From(LogBatchValue);
        LuminPackProtobufLogBatchPayload = BenchmarkBuffers.Serialize(WireLogBatch, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetLogBatchPayload = SerializeProtobuf(WireLogBatch);
        MessagePackLogBatchPayload = MessagePackSerializer.Serialize(LogBatchValue);
        MemoryPackLogBatchPayload = MemoryPackSerializer.Serialize(LogBatchValue);
        WireStateSnapshot = W.StateSnapshot.From(StateSnapshotValue);
        LuminPackProtobufStateSnapshotPayload = BenchmarkBuffers.Serialize(WireStateSnapshot, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetStateSnapshotPayload = SerializeProtobuf(WireStateSnapshot);
        MessagePackStateSnapshotPayload = MessagePackSerializer.Serialize(StateSnapshotValue);
        MemoryPackStateSnapshotPayload = MemoryPackSerializer.Serialize(StateSnapshotValue);
        WireLockstepFrames = W.LockstepFrames.From(LockstepFramesValue);
        LuminPackProtobufLockstepFramesPayload = BenchmarkBuffers.Serialize(WireLockstepFrames, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetLockstepFramesPayload = SerializeProtobuf(WireLockstepFrames);
        MessagePackLockstepFramesPayload = MessagePackSerializer.Serialize(LockstepFramesValue);
        MemoryPackLockstepFramesPayload = MemoryPackSerializer.Serialize(LockstepFramesValue);
        WireAoiUpdate = W.AoiUpdate.From(AoiUpdateValue);
        LuminPackProtobufAoiUpdatePayload = BenchmarkBuffers.Serialize(WireAoiUpdate, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetAoiUpdatePayload = SerializeProtobuf(WireAoiUpdate);
        MessagePackAoiUpdatePayload = MessagePackSerializer.Serialize(AoiUpdateValue);
        MemoryPackAoiUpdatePayload = MemoryPackSerializer.Serialize(AoiUpdateValue);
        WireWorldRegion = W.WorldRegion.From(WorldRegionValue);
        LuminPackProtobufWorldRegionPayload = BenchmarkBuffers.Serialize(WireWorldRegion, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetWorldRegionPayload = SerializeProtobuf(WireWorldRegion);
        MessagePackWorldRegionPayload = MessagePackSerializer.Serialize(WorldRegionValue);
        MemoryPackWorldRegionPayload = MemoryPackSerializer.Serialize(WorldRegionValue);
        WireCardBattleLog = W.CardBattleLog.From(CardBattleLogValue);
        LuminPackProtobufCardBattleLogPayload = BenchmarkBuffers.Serialize(WireCardBattleLog, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetCardBattleLogPayload = SerializeProtobuf(WireCardBattleLog);
        MessagePackCardBattleLogPayload = MessagePackSerializer.Serialize(CardBattleLogValue);
        MemoryPackCardBattleLogPayload = MemoryPackSerializer.Serialize(CardBattleLogValue);
        WireIdleSave = W.IdleSaveV2.From(IdleSaveValue);
        LuminPackProtobufIdleSavePayload = BenchmarkBuffers.Serialize(WireIdleSave, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetIdleSavePayload = SerializeProtobuf(WireIdleSave);
        MessagePackIdleSavePayload = MessagePackSerializer.Serialize(IdleSaveValue);
        MemoryPackIdleSavePayload = MemoryPackSerializer.Serialize(IdleSaveValue);
    }

    /// <summary>Allocates reusable writer storage for the additional serializers.</summary>
    partial void SetupComparison()
    {
        _luminProtobufBuffer = BenchmarkBuffers.Create();
    }

    /// <summary>Releases the additional writer storage.</summary>
    partial void CleanupComparison()
    {
        _luminProtobufBuffer.Dispose();
        _memoryPackBuffer.Reset();
    }

    /// <summary>Writes a message with protobuf-net into a retained buffer.</summary>
    /// <typeparam name="T">The shared Protobuf contract.</typeparam>
    /// <param name="value">The fixture to encode.</param>
    /// <returns>The encoded bytes.</returns>
    private static byte[] SerializeProtobuf<T>(T value)
    {
        var buffer = new ArrayBufferWriter<byte>(BenchmarkBuffers.Capacity);
        ProtoBuf.Serializer.Serialize(buffer, value);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("MediaContentSerialize")]
    public int LuminPackProtobufSerializeMediaContent()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireMediaContent, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("MediaContentSerialize")]
    public int ProtobufNetSerializeMediaContent()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireMediaContent);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("MediaContentSerialize")]
    public int MessagePackSerializeMediaContent()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, MediaContentValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("MediaContentSerialize")]
    public int MemoryPackSerializeMediaContent()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, MediaContentValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("MediaContentDeserialize")]
    public W.MediaContent LuminPackProtobufDeserializeMediaContent() =>
        LuminPackSerializer.Deserialize<W.MediaContent>(LuminPackProtobufMediaContentPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("MediaContentDeserialize")]
    public W.MediaContent ProtobufNetDeserializeMediaContent() =>
        ProtoBuf.Serializer.Deserialize<W.MediaContent>(ProtobufNetMediaContentPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("MediaContentDeserialize")]
    public MediaContent MessagePackDeserializeMediaContent() =>
        MessagePackSerializer.Deserialize<MediaContent>(MessagePackMediaContentPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("MediaContentDeserialize")]
    public MediaContent MemoryPackDeserializeMediaContent() =>
        MemoryPackSerializer.Deserialize<MediaContent>(MemoryPackMediaContentPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("StackOverflowPageSerialize")]
    public int LuminPackProtobufSerializeStackOverflowPage()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireStackOverflowPage, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("StackOverflowPageSerialize")]
    public int ProtobufNetSerializeStackOverflowPage()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireStackOverflowPage);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("StackOverflowPageSerialize")]
    public int MessagePackSerializeStackOverflowPage()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, StackOverflowPageValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("StackOverflowPageSerialize")]
    public int MemoryPackSerializeStackOverflowPage()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, StackOverflowPageValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("StackOverflowPageDeserialize")]
    public W.StackOverflowPage LuminPackProtobufDeserializeStackOverflowPage() =>
        LuminPackSerializer.Deserialize<W.StackOverflowPage>(LuminPackProtobufStackOverflowPagePayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("StackOverflowPageDeserialize")]
    public W.StackOverflowPage ProtobufNetDeserializeStackOverflowPage() =>
        ProtoBuf.Serializer.Deserialize<W.StackOverflowPage>(ProtobufNetStackOverflowPagePayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("StackOverflowPageDeserialize")]
    public StackOverflowPage MessagePackDeserializeStackOverflowPage() =>
        MessagePackSerializer.Deserialize<StackOverflowPage>(MessagePackStackOverflowPagePayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("StackOverflowPageDeserialize")]
    public StackOverflowPage MemoryPackDeserializeStackOverflowPage() =>
        MemoryPackSerializer.Deserialize<StackOverflowPage>(MemoryPackStackOverflowPagePayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("RpcCallSerialize")]
    public int LuminPackProtobufSerializeRpcCall()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireRpcCall, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("RpcCallSerialize")]
    public int ProtobufNetSerializeRpcCall()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireRpcCall);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("RpcCallSerialize")]
    public int MessagePackSerializeRpcCall()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, RpcCallValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("RpcCallSerialize")]
    public int MemoryPackSerializeRpcCall()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, RpcCallValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("RpcCallDeserialize")]
    public W.RpcCall LuminPackProtobufDeserializeRpcCall() =>
        LuminPackSerializer.Deserialize<W.RpcCall>(LuminPackProtobufRpcCallPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("RpcCallDeserialize")]
    public W.RpcCall ProtobufNetDeserializeRpcCall() =>
        ProtoBuf.Serializer.Deserialize<W.RpcCall>(ProtobufNetRpcCallPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("RpcCallDeserialize")]
    public RpcCall MessagePackDeserializeRpcCall() =>
        MessagePackSerializer.Deserialize<RpcCall>(MessagePackRpcCallPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("RpcCallDeserialize")]
    public RpcCall MemoryPackDeserializeRpcCall() =>
        MemoryPackSerializer.Deserialize<RpcCall>(MemoryPackRpcCallPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ProfileCacheSerialize")]
    public int LuminPackProtobufSerializeProfileCache()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireProfileCache, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ProfileCacheSerialize")]
    public int ProtobufNetSerializeProfileCache()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireProfileCache);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ProfileCacheSerialize")]
    public int MessagePackSerializeProfileCache()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, ProfileCacheValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ProfileCacheSerialize")]
    public int MemoryPackSerializeProfileCache()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, ProfileCacheValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("ProfileCacheDeserialize")]
    public W.ProfileV2 LuminPackProtobufDeserializeProfileCache() =>
        LuminPackSerializer.Deserialize<W.ProfileV2>(LuminPackProtobufProfileCachePayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("ProfileCacheDeserialize")]
    public W.ProfileV2 ProtobufNetDeserializeProfileCache() =>
        ProtoBuf.Serializer.Deserialize<W.ProfileV2>(ProtobufNetProfileCachePayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("ProfileCacheDeserialize")]
    public ProfileV2 MessagePackDeserializeProfileCache() =>
        MessagePackSerializer.Deserialize<ProfileV2>(MessagePackProfileCachePayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("ProfileCacheDeserialize")]
    public ProfileV2 MemoryPackDeserializeProfileCache() =>
        MemoryPackSerializer.Deserialize<ProfileV2>(MemoryPackProfileCachePayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("EventStreamSerialize")]
    public int LuminPackProtobufSerializeEventStream()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireEventStream, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("EventStreamSerialize")]
    public int ProtobufNetSerializeEventStream()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireEventStream);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("EventStreamSerialize")]
    public int MessagePackSerializeEventStream()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, EventStreamValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("EventStreamSerialize")]
    public int MemoryPackSerializeEventStream()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, EventStreamValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("EventStreamDeserialize")]
    public W.EventStream LuminPackProtobufDeserializeEventStream() =>
        LuminPackSerializer.Deserialize<W.EventStream>(LuminPackProtobufEventStreamPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("EventStreamDeserialize")]
    public W.EventStream ProtobufNetDeserializeEventStream() =>
        ProtoBuf.Serializer.Deserialize<W.EventStream>(ProtobufNetEventStreamPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("EventStreamDeserialize")]
    public EventStream MessagePackDeserializeEventStream() =>
        MessagePackSerializer.Deserialize<EventStream>(MessagePackEventStreamPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("EventStreamDeserialize")]
    public EventStream MemoryPackDeserializeEventStream() =>
        MemoryPackSerializer.Deserialize<EventStream>(MemoryPackEventStreamPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LogBatchSerialize")]
    public int LuminPackProtobufSerializeLogBatch()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireLogBatch, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LogBatchSerialize")]
    public int ProtobufNetSerializeLogBatch()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireLogBatch);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LogBatchSerialize")]
    public int MessagePackSerializeLogBatch()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, LogBatchValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LogBatchSerialize")]
    public int MemoryPackSerializeLogBatch()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, LogBatchValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("LogBatchDeserialize")]
    public W.LogBatch LuminPackProtobufDeserializeLogBatch() =>
        LuminPackSerializer.Deserialize<W.LogBatch>(LuminPackProtobufLogBatchPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("LogBatchDeserialize")]
    public W.LogBatch ProtobufNetDeserializeLogBatch() =>
        ProtoBuf.Serializer.Deserialize<W.LogBatch>(ProtobufNetLogBatchPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("LogBatchDeserialize")]
    public LogBatch MessagePackDeserializeLogBatch() =>
        MessagePackSerializer.Deserialize<LogBatch>(MessagePackLogBatchPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("LogBatchDeserialize")]
    public LogBatch MemoryPackDeserializeLogBatch() =>
        MemoryPackSerializer.Deserialize<LogBatch>(MemoryPackLogBatchPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("StateSnapshotSerialize")]
    public int LuminPackProtobufSerializeStateSnapshot()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireStateSnapshot, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("StateSnapshotSerialize")]
    public int ProtobufNetSerializeStateSnapshot()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireStateSnapshot);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("StateSnapshotSerialize")]
    public int MessagePackSerializeStateSnapshot()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, StateSnapshotValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("StateSnapshotSerialize")]
    public int MemoryPackSerializeStateSnapshot()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, StateSnapshotValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("StateSnapshotDeserialize")]
    public W.StateSnapshot LuminPackProtobufDeserializeStateSnapshot() =>
        LuminPackSerializer.Deserialize<W.StateSnapshot>(LuminPackProtobufStateSnapshotPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("StateSnapshotDeserialize")]
    public W.StateSnapshot ProtobufNetDeserializeStateSnapshot() =>
        ProtoBuf.Serializer.Deserialize<W.StateSnapshot>(ProtobufNetStateSnapshotPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("StateSnapshotDeserialize")]
    public StateSnapshot MessagePackDeserializeStateSnapshot() =>
        MessagePackSerializer.Deserialize<StateSnapshot>(MessagePackStateSnapshotPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("StateSnapshotDeserialize")]
    public StateSnapshot MemoryPackDeserializeStateSnapshot() =>
        MemoryPackSerializer.Deserialize<StateSnapshot>(MemoryPackStateSnapshotPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LockstepFramesSerialize")]
    public int LuminPackProtobufSerializeLockstepFrames()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireLockstepFrames, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LockstepFramesSerialize")]
    public int ProtobufNetSerializeLockstepFrames()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireLockstepFrames);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LockstepFramesSerialize")]
    public int MessagePackSerializeLockstepFrames()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, LockstepFramesValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LockstepFramesSerialize")]
    public int MemoryPackSerializeLockstepFrames()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, LockstepFramesValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("LockstepFramesDeserialize")]
    public W.LockstepFrames LuminPackProtobufDeserializeLockstepFrames() =>
        LuminPackSerializer.Deserialize<W.LockstepFrames>(LuminPackProtobufLockstepFramesPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("LockstepFramesDeserialize")]
    public W.LockstepFrames ProtobufNetDeserializeLockstepFrames() =>
        ProtoBuf.Serializer.Deserialize<W.LockstepFrames>(ProtobufNetLockstepFramesPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("LockstepFramesDeserialize")]
    public LockstepFrames MessagePackDeserializeLockstepFrames() =>
        MessagePackSerializer.Deserialize<LockstepFrames>(MessagePackLockstepFramesPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("LockstepFramesDeserialize")]
    public LockstepFrames MemoryPackDeserializeLockstepFrames() =>
        MemoryPackSerializer.Deserialize<LockstepFrames>(MemoryPackLockstepFramesPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("AoiUpdateSerialize")]
    public int LuminPackProtobufSerializeAoiUpdate()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireAoiUpdate, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("AoiUpdateSerialize")]
    public int ProtobufNetSerializeAoiUpdate()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireAoiUpdate);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("AoiUpdateSerialize")]
    public int MessagePackSerializeAoiUpdate()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, AoiUpdateValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("AoiUpdateSerialize")]
    public int MemoryPackSerializeAoiUpdate()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, AoiUpdateValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("AoiUpdateDeserialize")]
    public W.AoiUpdate LuminPackProtobufDeserializeAoiUpdate() =>
        LuminPackSerializer.Deserialize<W.AoiUpdate>(LuminPackProtobufAoiUpdatePayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("AoiUpdateDeserialize")]
    public W.AoiUpdate ProtobufNetDeserializeAoiUpdate() =>
        ProtoBuf.Serializer.Deserialize<W.AoiUpdate>(ProtobufNetAoiUpdatePayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("AoiUpdateDeserialize")]
    public AoiUpdate MessagePackDeserializeAoiUpdate() =>
        MessagePackSerializer.Deserialize<AoiUpdate>(MessagePackAoiUpdatePayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("AoiUpdateDeserialize")]
    public AoiUpdate MemoryPackDeserializeAoiUpdate() =>
        MemoryPackSerializer.Deserialize<AoiUpdate>(MemoryPackAoiUpdatePayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("WorldRegionSerialize")]
    public int LuminPackProtobufSerializeWorldRegion()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireWorldRegion, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("WorldRegionSerialize")]
    public int ProtobufNetSerializeWorldRegion()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireWorldRegion);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("WorldRegionSerialize")]
    public int MessagePackSerializeWorldRegion()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, WorldRegionValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("WorldRegionSerialize")]
    public int MemoryPackSerializeWorldRegion()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, WorldRegionValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("WorldRegionDeserialize")]
    public W.WorldRegion LuminPackProtobufDeserializeWorldRegion() =>
        LuminPackSerializer.Deserialize<W.WorldRegion>(LuminPackProtobufWorldRegionPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("WorldRegionDeserialize")]
    public W.WorldRegion ProtobufNetDeserializeWorldRegion() =>
        ProtoBuf.Serializer.Deserialize<W.WorldRegion>(ProtobufNetWorldRegionPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("WorldRegionDeserialize")]
    public WorldRegion MessagePackDeserializeWorldRegion() =>
        MessagePackSerializer.Deserialize<WorldRegion>(MessagePackWorldRegionPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("WorldRegionDeserialize")]
    public WorldRegion MemoryPackDeserializeWorldRegion() =>
        MemoryPackSerializer.Deserialize<WorldRegion>(MemoryPackWorldRegionPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("CardBattleLogSerialize")]
    public int LuminPackProtobufSerializeCardBattleLog()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireCardBattleLog, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("CardBattleLogSerialize")]
    public int ProtobufNetSerializeCardBattleLog()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireCardBattleLog);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("CardBattleLogSerialize")]
    public int MessagePackSerializeCardBattleLog()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, CardBattleLogValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("CardBattleLogSerialize")]
    public int MemoryPackSerializeCardBattleLog()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, CardBattleLogValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("CardBattleLogDeserialize")]
    public W.CardBattleLog LuminPackProtobufDeserializeCardBattleLog() =>
        LuminPackSerializer.Deserialize<W.CardBattleLog>(LuminPackProtobufCardBattleLogPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("CardBattleLogDeserialize")]
    public W.CardBattleLog ProtobufNetDeserializeCardBattleLog() =>
        ProtoBuf.Serializer.Deserialize<W.CardBattleLog>(ProtobufNetCardBattleLogPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("CardBattleLogDeserialize")]
    public CardBattleLog MessagePackDeserializeCardBattleLog() =>
        MessagePackSerializer.Deserialize<CardBattleLog>(MessagePackCardBattleLogPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("CardBattleLogDeserialize")]
    public CardBattleLog MemoryPackDeserializeCardBattleLog() =>
        MemoryPackSerializer.Deserialize<CardBattleLog>(MemoryPackCardBattleLogPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("IdleSaveSerialize")]
    public int LuminPackProtobufSerializeIdleSave()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireIdleSave, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("IdleSaveSerialize")]
    public int ProtobufNetSerializeIdleSave()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireIdleSave);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("IdleSaveSerialize")]
    public int MessagePackSerializeIdleSave()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, IdleSaveValue);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("IdleSaveSerialize")]
    public int MemoryPackSerializeIdleSave()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, IdleSaveValue);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("IdleSaveDeserialize")]
    public W.IdleSaveV2 LuminPackProtobufDeserializeIdleSave() =>
        LuminPackSerializer.Deserialize<W.IdleSaveV2>(LuminPackProtobufIdleSavePayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("IdleSaveDeserialize")]
    public W.IdleSaveV2 ProtobufNetDeserializeIdleSave() =>
        ProtoBuf.Serializer.Deserialize<W.IdleSaveV2>(ProtobufNetIdleSavePayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("IdleSaveDeserialize")]
    public IdleSaveV2 MessagePackDeserializeIdleSave() =>
        MessagePackSerializer.Deserialize<IdleSaveV2>(MessagePackIdleSavePayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("IdleSaveDeserialize")]
    public IdleSaveV2 MemoryPackDeserializeIdleSave() =>
        MemoryPackSerializer.Deserialize<IdleSaveV2>(MemoryPackIdleSavePayload);
}
