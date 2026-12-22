// Adapted from the Nino benchmark suite. See LICENSE.Nino.txt.
using System.Buffers;
using BenchmarkDotNet.Attributes;
using LuminPack;
using LuminPack.Utility;
using MemoryPack;
using MessagePack;
using W = LuminPack.NinoBenchmark.Wire;

#nullable disable
namespace LuminPack.NinoBenchmark.AppData;

public partial class AppDataTest
{
    private LuminBufferWriter _luminProtobufBuffer;
    private ArrayBufferWriter<byte> _protobufNetBuffer = new(BenchmarkBuffers.Capacity);
    private ArrayBufferWriter<byte> _messagePackBuffer = new(BenchmarkBuffers.Capacity);
    private MemoryPack.Internal.ReusableLinkedArrayBufferWriter _memoryPackBuffer = MemoryPack.Internal.ReusableLinkedArrayBufferWriterPool.Rent();

    private static W.PlayerList WirePlayers;
    private static W.ZooList WireZoos;
    private static W.OrderBookList WireOrderBooks;
    private static W.ArticleList WireArticles;
    private static W.MeshList WireMeshes;
    private static W.SamplesList WireSampleSets;
    private static W.LookupList WireLookups;
    private static W.EventList WireEvents;
    private static byte[] LuminPackProtobufPlayersPayload;
    private static byte[] ProtobufNetPlayersPayload;
    private static byte[] MessagePackPlayersPayload;
    private static byte[] MemoryPackPlayersPayload;
    private static byte[] LuminPackProtobufZoosPayload;
    private static byte[] ProtobufNetZoosPayload;
    private static byte[] MessagePackZoosPayload;
    private static byte[] MemoryPackZoosPayload;
    private static byte[] LuminPackProtobufOrderBooksPayload;
    private static byte[] ProtobufNetOrderBooksPayload;
    private static byte[] MessagePackOrderBooksPayload;
    private static byte[] MemoryPackOrderBooksPayload;
    private static byte[] LuminPackProtobufArticlesPayload;
    private static byte[] ProtobufNetArticlesPayload;
    private static byte[] MessagePackArticlesPayload;
    private static byte[] MemoryPackArticlesPayload;
    private static byte[] LuminPackProtobufMeshesPayload;
    private static byte[] ProtobufNetMeshesPayload;
    private static byte[] MessagePackMeshesPayload;
    private static byte[] MemoryPackMeshesPayload;
    private static byte[] LuminPackProtobufSampleSetsPayload;
    private static byte[] ProtobufNetSampleSetsPayload;
    private static byte[] MessagePackSampleSetsPayload;
    private static byte[] MemoryPackSampleSetsPayload;
    private static byte[] LuminPackProtobufLookupsPayload;
    private static byte[] ProtobufNetLookupsPayload;
    private static byte[] MessagePackLookupsPayload;
    private static byte[] MemoryPackLookupsPayload;
    private static byte[] LuminPackProtobufEventsPayload;
    private static byte[] ProtobufNetEventsPayload;
    private static byte[] MessagePackEventsPayload;
    private static byte[] MemoryPackEventsPayload;

    /// <summary>Encodes the shared and per-library fixtures before timing.</summary>
    private static partial void InitializeComparison()
    {
        WirePlayers = W.PlayerList.From(Players);
        LuminPackProtobufPlayersPayload = BenchmarkBuffers.Serialize(WirePlayers, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetPlayersPayload = SerializeProtobuf(WirePlayers);
        MessagePackPlayersPayload = MessagePackSerializer.Serialize(Players);
        MemoryPackPlayersPayload = MemoryPackSerializer.Serialize(Players);
        WireZoos = W.ZooList.From(Zoos);
        LuminPackProtobufZoosPayload = BenchmarkBuffers.Serialize(WireZoos, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetZoosPayload = SerializeProtobuf(WireZoos);
        MessagePackZoosPayload = MessagePackSerializer.Serialize(Zoos);
        MemoryPackZoosPayload = MemoryPackSerializer.Serialize(Zoos);
        WireOrderBooks = W.OrderBookList.From(OrderBooks);
        LuminPackProtobufOrderBooksPayload = BenchmarkBuffers.Serialize(WireOrderBooks, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetOrderBooksPayload = SerializeProtobuf(WireOrderBooks);
        MessagePackOrderBooksPayload = MessagePackSerializer.Serialize(OrderBooks);
        MemoryPackOrderBooksPayload = MemoryPackSerializer.Serialize(OrderBooks);
        WireArticles = W.ArticleList.From(Articles);
        LuminPackProtobufArticlesPayload = BenchmarkBuffers.Serialize(WireArticles, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetArticlesPayload = SerializeProtobuf(WireArticles);
        MessagePackArticlesPayload = MessagePackSerializer.Serialize(Articles);
        MemoryPackArticlesPayload = MemoryPackSerializer.Serialize(Articles);
        WireMeshes = W.MeshList.From(Meshes);
        LuminPackProtobufMeshesPayload = BenchmarkBuffers.Serialize(WireMeshes, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetMeshesPayload = SerializeProtobuf(WireMeshes);
        MessagePackMeshesPayload = MessagePackSerializer.Serialize(Meshes);
        MemoryPackMeshesPayload = MemoryPackSerializer.Serialize(Meshes);
        WireSampleSets = W.SamplesList.From(SampleSets);
        LuminPackProtobufSampleSetsPayload = BenchmarkBuffers.Serialize(WireSampleSets, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetSampleSetsPayload = SerializeProtobuf(WireSampleSets);
        MessagePackSampleSetsPayload = MessagePackSerializer.Serialize(SampleSets);
        MemoryPackSampleSetsPayload = MemoryPackSerializer.Serialize(SampleSets);
        WireLookups = W.LookupList.From(Lookups);
        LuminPackProtobufLookupsPayload = BenchmarkBuffers.Serialize(WireLookups, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetLookupsPayload = SerializeProtobuf(WireLookups);
        MessagePackLookupsPayload = MessagePackSerializer.Serialize(Lookups);
        MemoryPackLookupsPayload = MemoryPackSerializer.Serialize(Lookups);
        WireEvents = W.EventList.From(Events);
        LuminPackProtobufEventsPayload = BenchmarkBuffers.Serialize(WireEvents, (v, w) => LuminPackSerializer.Serialize(v, w));
        ProtobufNetEventsPayload = SerializeProtobuf(WireEvents);
        MessagePackEventsPayload = MessagePackSerializer.Serialize(Events);
        MemoryPackEventsPayload = MemoryPackSerializer.Serialize(Events);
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
    [Benchmark, BenchmarkCategory("PlayersSerialize")]
    public int LuminPackProtobufSerializePlayers()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WirePlayers, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("PlayersSerialize")]
    public int ProtobufNetSerializePlayers()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WirePlayers);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("PlayersSerialize")]
    public int MessagePackSerializePlayers()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, Players);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("PlayersSerialize")]
    public int MemoryPackSerializePlayers()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, Players);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("PlayersDeserialize")]
    public W.PlayerList LuminPackProtobufDeserializePlayers() =>
        LuminPackSerializer.Deserialize<W.PlayerList>(LuminPackProtobufPlayersPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("PlayersDeserialize")]
    public W.PlayerList ProtobufNetDeserializePlayers() =>
        ProtoBuf.Serializer.Deserialize<W.PlayerList>(ProtobufNetPlayersPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("PlayersDeserialize")]
    public Player[] MessagePackDeserializePlayers() =>
        MessagePackSerializer.Deserialize<Player[]>(MessagePackPlayersPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("PlayersDeserialize")]
    public Player[] MemoryPackDeserializePlayers() =>
        MemoryPackSerializer.Deserialize<Player[]>(MemoryPackPlayersPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ZoosSerialize")]
    public int LuminPackProtobufSerializeZoos()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireZoos, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ZoosSerialize")]
    public int ProtobufNetSerializeZoos()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireZoos);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ZoosSerialize")]
    public int MessagePackSerializeZoos()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, Zoos);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ZoosSerialize")]
    public int MemoryPackSerializeZoos()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, Zoos);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("ZoosDeserialize")]
    public W.ZooList LuminPackProtobufDeserializeZoos() =>
        LuminPackSerializer.Deserialize<W.ZooList>(LuminPackProtobufZoosPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("ZoosDeserialize")]
    public W.ZooList ProtobufNetDeserializeZoos() =>
        ProtoBuf.Serializer.Deserialize<W.ZooList>(ProtobufNetZoosPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("ZoosDeserialize")]
    public Zoo[] MessagePackDeserializeZoos() =>
        MessagePackSerializer.Deserialize<Zoo[]>(MessagePackZoosPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("ZoosDeserialize")]
    public Zoo[] MemoryPackDeserializeZoos() =>
        MemoryPackSerializer.Deserialize<Zoo[]>(MemoryPackZoosPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("OrderBooksSerialize")]
    public int LuminPackProtobufSerializeOrderBooks()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireOrderBooks, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("OrderBooksSerialize")]
    public int ProtobufNetSerializeOrderBooks()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireOrderBooks);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("OrderBooksSerialize")]
    public int MessagePackSerializeOrderBooks()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, OrderBooks);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("OrderBooksSerialize")]
    public int MemoryPackSerializeOrderBooks()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, OrderBooks);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("OrderBooksDeserialize")]
    public W.OrderBookList LuminPackProtobufDeserializeOrderBooks() =>
        LuminPackSerializer.Deserialize<W.OrderBookList>(LuminPackProtobufOrderBooksPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("OrderBooksDeserialize")]
    public W.OrderBookList ProtobufNetDeserializeOrderBooks() =>
        ProtoBuf.Serializer.Deserialize<W.OrderBookList>(ProtobufNetOrderBooksPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("OrderBooksDeserialize")]
    public OrderBook[] MessagePackDeserializeOrderBooks() =>
        MessagePackSerializer.Deserialize<OrderBook[]>(MessagePackOrderBooksPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("OrderBooksDeserialize")]
    public OrderBook[] MemoryPackDeserializeOrderBooks() =>
        MemoryPackSerializer.Deserialize<OrderBook[]>(MemoryPackOrderBooksPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ArticlesSerialize")]
    public int LuminPackProtobufSerializeArticles()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireArticles, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ArticlesSerialize")]
    public int ProtobufNetSerializeArticles()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireArticles);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ArticlesSerialize")]
    public int MessagePackSerializeArticles()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, Articles);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("ArticlesSerialize")]
    public int MemoryPackSerializeArticles()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, Articles);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("ArticlesDeserialize")]
    public W.ArticleList LuminPackProtobufDeserializeArticles() =>
        LuminPackSerializer.Deserialize<W.ArticleList>(LuminPackProtobufArticlesPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("ArticlesDeserialize")]
    public W.ArticleList ProtobufNetDeserializeArticles() =>
        ProtoBuf.Serializer.Deserialize<W.ArticleList>(ProtobufNetArticlesPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("ArticlesDeserialize")]
    public Article[] MessagePackDeserializeArticles() =>
        MessagePackSerializer.Deserialize<Article[]>(MessagePackArticlesPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("ArticlesDeserialize")]
    public Article[] MemoryPackDeserializeArticles() =>
        MemoryPackSerializer.Deserialize<Article[]>(MemoryPackArticlesPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("MeshesSerialize")]
    public int LuminPackProtobufSerializeMeshes()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireMeshes, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("MeshesSerialize")]
    public int ProtobufNetSerializeMeshes()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireMeshes);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("MeshesSerialize")]
    public int MessagePackSerializeMeshes()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, Meshes);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("MeshesSerialize")]
    public int MemoryPackSerializeMeshes()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, Meshes);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("MeshesDeserialize")]
    public W.MeshList LuminPackProtobufDeserializeMeshes() =>
        LuminPackSerializer.Deserialize<W.MeshList>(LuminPackProtobufMeshesPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("MeshesDeserialize")]
    public W.MeshList ProtobufNetDeserializeMeshes() =>
        ProtoBuf.Serializer.Deserialize<W.MeshList>(ProtobufNetMeshesPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("MeshesDeserialize")]
    public Mesh[] MessagePackDeserializeMeshes() =>
        MessagePackSerializer.Deserialize<Mesh[]>(MessagePackMeshesPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("MeshesDeserialize")]
    public Mesh[] MemoryPackDeserializeMeshes() =>
        MemoryPackSerializer.Deserialize<Mesh[]>(MemoryPackMeshesPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("SampleSetsSerialize")]
    public int LuminPackProtobufSerializeSampleSets()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireSampleSets, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("SampleSetsSerialize")]
    public int ProtobufNetSerializeSampleSets()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireSampleSets);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("SampleSetsSerialize")]
    public int MessagePackSerializeSampleSets()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, SampleSets);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("SampleSetsSerialize")]
    public int MemoryPackSerializeSampleSets()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, SampleSets);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("SampleSetsDeserialize")]
    public W.SamplesList LuminPackProtobufDeserializeSampleSets() =>
        LuminPackSerializer.Deserialize<W.SamplesList>(LuminPackProtobufSampleSetsPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("SampleSetsDeserialize")]
    public W.SamplesList ProtobufNetDeserializeSampleSets() =>
        ProtoBuf.Serializer.Deserialize<W.SamplesList>(ProtobufNetSampleSetsPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("SampleSetsDeserialize")]
    public Samples[] MessagePackDeserializeSampleSets() =>
        MessagePackSerializer.Deserialize<Samples[]>(MessagePackSampleSetsPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("SampleSetsDeserialize")]
    public Samples[] MemoryPackDeserializeSampleSets() =>
        MemoryPackSerializer.Deserialize<Samples[]>(MemoryPackSampleSetsPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LookupsSerialize")]
    public int LuminPackProtobufSerializeLookups()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireLookups, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LookupsSerialize")]
    public int ProtobufNetSerializeLookups()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireLookups);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LookupsSerialize")]
    public int MessagePackSerializeLookups()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, Lookups);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("LookupsSerialize")]
    public int MemoryPackSerializeLookups()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, Lookups);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("LookupsDeserialize")]
    public W.LookupList LuminPackProtobufDeserializeLookups() =>
        LuminPackSerializer.Deserialize<W.LookupList>(LuminPackProtobufLookupsPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("LookupsDeserialize")]
    public W.LookupList ProtobufNetDeserializeLookups() =>
        ProtoBuf.Serializer.Deserialize<W.LookupList>(ProtobufNetLookupsPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("LookupsDeserialize")]
    public Lookup[] MessagePackDeserializeLookups() =>
        MessagePackSerializer.Deserialize<Lookup[]>(MessagePackLookupsPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("LookupsDeserialize")]
    public Lookup[] MemoryPackDeserializeLookups() =>
        MemoryPackSerializer.Deserialize<Lookup[]>(MemoryPackLookupsPayload);

    /// <summary>Writes the fixture with LuminPack Protobuf into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("EventsSerialize")]
    public int LuminPackProtobufSerializeEvents()
    {
        _luminProtobufBuffer.ResetWrittenCount();
        LuminPackSerializer.Serialize(WireEvents, _luminProtobufBuffer);
        return _luminProtobufBuffer.CurrentIndex;
    }

    /// <summary>Writes the fixture with protobuf-net into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("EventsSerialize")]
    public int ProtobufNetSerializeEvents()
    {
        _protobufNetBuffer.ResetWrittenCount();
        ProtoBuf.Serializer.Serialize(_protobufNetBuffer, WireEvents);
        return _protobufNetBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MessagePack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("EventsSerialize")]
    public int MessagePackSerializeEvents()
    {
        _messagePackBuffer.ResetWrittenCount();
        MessagePackSerializer.Serialize(_messagePackBuffer, Events);
        return _messagePackBuffer.WrittenCount;
    }

    /// <summary>Writes the fixture with MemoryPack into a reusable buffer.</summary>
    /// <returns>The written byte count.</returns>
    [Benchmark, BenchmarkCategory("EventsSerialize")]
    public int MemoryPackSerializeEvents()
    {
        _memoryPackBuffer.Reset();
        MemoryPackSerializer.Serialize(_memoryPackBuffer, Events);
        return _memoryPackBuffer.TotalWritten;
    }

    /// <summary>Reads a fresh message with the generated Protobuf reader.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("EventsDeserialize")]
    public W.EventList LuminPackProtobufDeserializeEvents() =>
        LuminPackSerializer.Deserialize<W.EventList>(LuminPackProtobufEventsPayload);

    /// <summary>Reads a fresh message from the shared payload with protobuf-net.</summary>
    /// <returns>The decoded wire message.</returns>
    [Benchmark, BenchmarkCategory("EventsDeserialize")]
    public W.EventList ProtobufNetDeserializeEvents() =>
        ProtoBuf.Serializer.Deserialize<W.EventList>(ProtobufNetEventsPayload.AsSpan());

    /// <summary>Reads a fresh fixture with MessagePack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("EventsDeserialize")]
    public Event[] MessagePackDeserializeEvents() =>
        MessagePackSerializer.Deserialize<Event[]>(MessagePackEventsPayload);

    /// <summary>Reads a fresh fixture with MemoryPack.</summary>
    /// <returns>The decoded fixture.</returns>
    [Benchmark, BenchmarkCategory("EventsDeserialize")]
    public Event[] MemoryPackDeserializeEvents() =>
        MemoryPackSerializer.Deserialize<Event[]>(MemoryPackEventsPayload);
}
