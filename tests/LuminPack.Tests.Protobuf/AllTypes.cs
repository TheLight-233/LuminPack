using LuminPack.Attribute;
using Encoding = LuminPack.Attribute.LuminPackProtobufEncoding;

namespace LuminPack.Tests.Protobuf;

// Binary equivalents of TestAllTypesProto3 and its dependencies in protobuf v37.1.
// Keep fields explicit so dropping a known type cannot silently turn the whole test into a byte relay.
// https://github.com/protocolbuffers/protobuf/blob/v37.1/src/google/protobuf/test_messages_proto3.proto

internal enum Mode { Zero, One, Two, Negative = -1 }

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class AllTypes
{
    [LuminPackOrder(1)] public int OptionalInt32 { get; set; }
    [LuminPackOrder(2)] public long OptionalInt64 { get; set; }
    [LuminPackOrder(3)] public uint OptionalUint32 { get; set; }
    [LuminPackOrder(4)] public ulong OptionalUint64 { get; set; }
    [LuminPackOrder(5, ProtobufEncoding = Encoding.ZigZag)] public int OptionalSint32 { get; set; }
    [LuminPackOrder(6, ProtobufEncoding = Encoding.ZigZag)] public long OptionalSint64 { get; set; }
    [LuminPackOrder(7, ProtobufEncoding = Encoding.Fixed)] public uint OptionalFixed32 { get; set; }
    [LuminPackOrder(8, ProtobufEncoding = Encoding.Fixed)] public ulong OptionalFixed64 { get; set; }
    [LuminPackOrder(9, ProtobufEncoding = Encoding.Fixed)] public int OptionalSfixed32 { get; set; }
    [LuminPackOrder(10, ProtobufEncoding = Encoding.Fixed)] public long OptionalSfixed64 { get; set; }
    [LuminPackOrder(11)] public float OptionalFloat { get; set; }
    [LuminPackOrder(12)] public double OptionalDouble { get; set; }
    [LuminPackOrder(13)] public bool OptionalBool { get; set; }
    [LuminPackOrder(14)] public string? OptionalString { get; set; }
    [LuminPackOrder(15)] public byte[]? OptionalBytes { get; set; }
    [LuminPackOrder(18)] public NestedMessage? OptionalNestedMessage { get; set; }
    [LuminPackOrder(19)] public ForeignMessage? OptionalForeignMessage { get; set; }
    [LuminPackOrder(21)] public Mode OptionalNestedEnum { get; set; }
    [LuminPackOrder(22)] public Mode OptionalForeignEnum { get; set; }
    [LuminPackOrder(23)] public Mode OptionalAliasedEnum { get; set; }
    [LuminPackOrder(24)] public string? OptionalStringPiece { get; set; }
    [LuminPackOrder(25)] public string? OptionalCord { get; set; }
    [LuminPackOrder(27)] public AllTypes? RecursiveMessage { get; set; }

    [LuminPackOrder(31)] public List<int>? RepeatedInt32 { get; set; }
    [LuminPackOrder(32)] public List<long>? RepeatedInt64 { get; set; }
    [LuminPackOrder(33)] public List<uint>? RepeatedUint32 { get; set; }
    [LuminPackOrder(34)] public List<ulong>? RepeatedUint64 { get; set; }
    [LuminPackOrder(35, ProtobufEncoding = Encoding.ZigZag)] public List<int>? RepeatedSint32 { get; set; }
    [LuminPackOrder(36, ProtobufEncoding = Encoding.ZigZag)] public List<long>? RepeatedSint64 { get; set; }
    [LuminPackOrder(37, ProtobufEncoding = Encoding.Fixed)] public List<uint>? RepeatedFixed32 { get; set; }
    [LuminPackOrder(38, ProtobufEncoding = Encoding.Fixed)] public List<ulong>? RepeatedFixed64 { get; set; }
    [LuminPackOrder(39, ProtobufEncoding = Encoding.Fixed)] public List<int>? RepeatedSfixed32 { get; set; }
    [LuminPackOrder(40, ProtobufEncoding = Encoding.Fixed)] public List<long>? RepeatedSfixed64 { get; set; }
    [LuminPackOrder(41)] public List<float>? RepeatedFloat { get; set; }
    [LuminPackOrder(42)] public List<double>? RepeatedDouble { get; set; }
    [LuminPackOrder(43)] public List<bool>? RepeatedBool { get; set; }
    [LuminPackOrder(44)] public List<string>? RepeatedString { get; set; }
    [LuminPackOrder(45)] public List<byte[]>? RepeatedBytes { get; set; }
    [LuminPackOrder(48)] public List<NestedMessage>? RepeatedNestedMessage { get; set; }
    [LuminPackOrder(49)] public List<ForeignMessage>? RepeatedForeignMessage { get; set; }
    [LuminPackOrder(51)] public List<Mode>? RepeatedNestedEnum { get; set; }
    [LuminPackOrder(52)] public List<Mode>? RepeatedForeignEnum { get; set; }
    [LuminPackOrder(54)] public List<string>? RepeatedStringPiece { get; set; }
    [LuminPackOrder(55)] public List<string>? RepeatedCord { get; set; }

    [LuminPackOrder(75)] public List<int>? PackedInt32 { get; set; }
    [LuminPackOrder(76)] public List<long>? PackedInt64 { get; set; }
    [LuminPackOrder(77)] public List<uint>? PackedUint32 { get; set; }
    [LuminPackOrder(78)] public List<ulong>? PackedUint64 { get; set; }
    [LuminPackOrder(79, ProtobufEncoding = Encoding.ZigZag)] public List<int>? PackedSint32 { get; set; }
    [LuminPackOrder(80, ProtobufEncoding = Encoding.ZigZag)] public List<long>? PackedSint64 { get; set; }
    [LuminPackOrder(81, ProtobufEncoding = Encoding.Fixed)] public List<uint>? PackedFixed32 { get; set; }
    [LuminPackOrder(82, ProtobufEncoding = Encoding.Fixed)] public List<ulong>? PackedFixed64 { get; set; }
    [LuminPackOrder(83, ProtobufEncoding = Encoding.Fixed)] public List<int>? PackedSfixed32 { get; set; }
    [LuminPackOrder(84, ProtobufEncoding = Encoding.Fixed)] public List<long>? PackedSfixed64 { get; set; }
    [LuminPackOrder(85)] public List<float>? PackedFloat { get; set; }
    [LuminPackOrder(86)] public List<double>? PackedDouble { get; set; }
    [LuminPackOrder(87)] public List<bool>? PackedBool { get; set; }
    [LuminPackOrder(88)] public List<Mode>? PackedNestedEnum { get; set; }

    [LuminPackOrder(89, ProtobufPacked = false)] public List<int>? UnpackedInt32 { get; set; }
    [LuminPackOrder(90, ProtobufPacked = false)] public List<long>? UnpackedInt64 { get; set; }
    [LuminPackOrder(91, ProtobufPacked = false)] public List<uint>? UnpackedUint32 { get; set; }
    [LuminPackOrder(92, ProtobufPacked = false)] public List<ulong>? UnpackedUint64 { get; set; }
    [LuminPackOrder(93, ProtobufPacked = false, ProtobufEncoding = Encoding.ZigZag)] public List<int>? UnpackedSint32 { get; set; }
    [LuminPackOrder(94, ProtobufPacked = false, ProtobufEncoding = Encoding.ZigZag)] public List<long>? UnpackedSint64 { get; set; }
    [LuminPackOrder(95, ProtobufPacked = false, ProtobufEncoding = Encoding.Fixed)] public List<uint>? UnpackedFixed32 { get; set; }
    [LuminPackOrder(96, ProtobufPacked = false, ProtobufEncoding = Encoding.Fixed)] public List<ulong>? UnpackedFixed64 { get; set; }
    [LuminPackOrder(97, ProtobufPacked = false, ProtobufEncoding = Encoding.Fixed)] public List<int>? UnpackedSfixed32 { get; set; }
    [LuminPackOrder(98, ProtobufPacked = false, ProtobufEncoding = Encoding.Fixed)] public List<long>? UnpackedSfixed64 { get; set; }
    [LuminPackOrder(99, ProtobufPacked = false)] public List<float>? UnpackedFloat { get; set; }
    [LuminPackOrder(100, ProtobufPacked = false)] public List<double>? UnpackedDouble { get; set; }
    [LuminPackOrder(101, ProtobufPacked = false)] public List<bool>? UnpackedBool { get; set; }
    [LuminPackOrder(102, ProtobufPacked = false)] public List<Mode>? UnpackedNestedEnum { get; set; }

    [LuminPackOrder(56)] public Dictionary<int, int>? MapInt32Int32 { get; set; }
    [LuminPackOrder(57)] public Dictionary<long, long>? MapInt64Int64 { get; set; }
    [LuminPackOrder(58)] public Dictionary<uint, uint>? MapUint32Uint32 { get; set; }
    [LuminPackOrder(59)] public Dictionary<ulong, ulong>? MapUint64Uint64 { get; set; }
    [LuminPackOrder(60, ProtobufKeyEncoding = Encoding.ZigZag, ProtobufEncoding = Encoding.ZigZag)] public Dictionary<int, int>? MapSint32Sint32 { get; set; }
    [LuminPackOrder(61, ProtobufKeyEncoding = Encoding.ZigZag, ProtobufEncoding = Encoding.ZigZag)] public Dictionary<long, long>? MapSint64Sint64 { get; set; }
    [LuminPackOrder(62, ProtobufKeyEncoding = Encoding.Fixed, ProtobufEncoding = Encoding.Fixed)] public Dictionary<uint, uint>? MapFixed32Fixed32 { get; set; }
    [LuminPackOrder(63, ProtobufKeyEncoding = Encoding.Fixed, ProtobufEncoding = Encoding.Fixed)] public Dictionary<ulong, ulong>? MapFixed64Fixed64 { get; set; }
    [LuminPackOrder(64, ProtobufKeyEncoding = Encoding.Fixed, ProtobufEncoding = Encoding.Fixed)] public Dictionary<int, int>? MapSfixed32Sfixed32 { get; set; }
    [LuminPackOrder(65, ProtobufKeyEncoding = Encoding.Fixed, ProtobufEncoding = Encoding.Fixed)] public Dictionary<long, long>? MapSfixed64Sfixed64 { get; set; }
    [LuminPackOrder(66)] public Dictionary<int, float>? MapInt32Float { get; set; }
    [LuminPackOrder(67)] public Dictionary<int, double>? MapInt32Double { get; set; }
    [LuminPackOrder(68)] public Dictionary<bool, bool>? MapBoolBool { get; set; }
    [LuminPackOrder(69)] public Dictionary<string, string>? MapStringString { get; set; }
    [LuminPackOrder(70)] public Dictionary<string, byte[]>? MapStringBytes { get; set; }
    [LuminPackOrder(71)] public Dictionary<string, NestedMessage>? MapStringNestedMessage { get; set; }
    [LuminPackOrder(72)] public Dictionary<string, ForeignMessage>? MapStringForeignMessage { get; set; }
    [LuminPackOrder(73)] public Dictionary<string, Mode>? MapStringNestedEnum { get; set; }
    [LuminPackOrder(74)] public Dictionary<string, Mode>? MapStringForeignEnum { get; set; }

    [LuminPackOrder(111, ProtobufOneOf = "choice")] public uint? OneofUint32 { get; set; }
    [LuminPackOrder(112, ProtobufOneOf = "choice")] public NestedMessage? OneofNestedMessage { get; set; }
    [LuminPackOrder(113, ProtobufOneOf = "choice")] public string? OneofString { get; set; }
    [LuminPackOrder(114, ProtobufOneOf = "choice")] public byte[]? OneofBytes { get; set; }
    [LuminPackOrder(115, ProtobufOneOf = "choice")] public bool? OneofBool { get; set; }
    [LuminPackOrder(116, ProtobufOneOf = "choice")] public ulong? OneofUint64 { get; set; }
    [LuminPackOrder(117, ProtobufOneOf = "choice")] public float? OneofFloat { get; set; }
    [LuminPackOrder(118, ProtobufOneOf = "choice")] public double? OneofDouble { get; set; }
    [LuminPackOrder(119, ProtobufOneOf = "choice")] public Mode? OneofEnum { get; set; }
    [LuminPackOrder(120, ProtobufOneOf = "choice")] public Mode? OneofNullValue { get; set; }

    [LuminPackOrder(201)] public BoolValue? OptionalBoolWrapper { get; set; }
    [LuminPackOrder(202)] public Int32Value? OptionalInt32Wrapper { get; set; }
    [LuminPackOrder(203)] public Int64Value? OptionalInt64Wrapper { get; set; }
    [LuminPackOrder(204)] public UInt32Value? OptionalUint32Wrapper { get; set; }
    [LuminPackOrder(205)] public UInt64Value? OptionalUint64Wrapper { get; set; }
    [LuminPackOrder(206)] public FloatValue? OptionalFloatWrapper { get; set; }
    [LuminPackOrder(207)] public DoubleValue? OptionalDoubleWrapper { get; set; }
    [LuminPackOrder(208)] public StringValue? OptionalStringWrapper { get; set; }
    [LuminPackOrder(209)] public BytesValue? OptionalBytesWrapper { get; set; }

    [LuminPackOrder(211)] public List<BoolValue>? RepeatedBoolWrapper { get; set; }
    [LuminPackOrder(212)] public List<Int32Value>? RepeatedInt32Wrapper { get; set; }
    [LuminPackOrder(213)] public List<Int64Value>? RepeatedInt64Wrapper { get; set; }
    [LuminPackOrder(214)] public List<UInt32Value>? RepeatedUint32Wrapper { get; set; }
    [LuminPackOrder(215)] public List<UInt64Value>? RepeatedUint64Wrapper { get; set; }
    [LuminPackOrder(216)] public List<FloatValue>? RepeatedFloatWrapper { get; set; }
    [LuminPackOrder(217)] public List<DoubleValue>? RepeatedDoubleWrapper { get; set; }
    [LuminPackOrder(218)] public List<StringValue>? RepeatedStringWrapper { get; set; }
    [LuminPackOrder(219)] public List<BytesValue>? RepeatedBytesWrapper { get; set; }

    [LuminPackOrder(301)] public Duration? OptionalDuration { get; set; }
    [LuminPackOrder(302)] public Timestamp? OptionalTimestamp { get; set; }
    [LuminPackOrder(303)] public FieldMask? OptionalFieldMask { get; set; }
    [LuminPackOrder(304)] public Struct? OptionalStruct { get; set; }
    [LuminPackOrder(305)] public Any? OptionalAny { get; set; }
    [LuminPackOrder(306)] public Value? OptionalValue { get; set; }
    [LuminPackOrder(307)] public Mode OptionalNullValue { get; set; }
    [LuminPackOrder(308)] public Empty? OptionalEmpty { get; set; }

    [LuminPackOrder(311)] public List<Duration>? RepeatedDuration { get; set; }
    [LuminPackOrder(312)] public List<Timestamp>? RepeatedTimestamp { get; set; }
    [LuminPackOrder(313)] public List<FieldMask>? RepeatedFieldmask { get; set; }
    [LuminPackOrder(324)] public List<Struct>? RepeatedStruct { get; set; }
    [LuminPackOrder(315)] public List<Any>? RepeatedAny { get; set; }
    [LuminPackOrder(316)] public List<Value>? RepeatedValue { get; set; }
    [LuminPackOrder(317)] public List<ListValue>? RepeatedListValue { get; set; }
    [LuminPackOrder(318)] public List<Empty>? RepeatedEmpty { get; set; }

    [LuminPackOrder(401)] public int Fieldname1 { get; set; }
    [LuminPackOrder(402)] public int FieldName2 { get; set; }
    [LuminPackOrder(403)] public int FieldName3 { get; set; }
    [LuminPackOrder(404)] public int FieldName4 { get; set; }
    [LuminPackOrder(405)] public int Field0name5 { get; set; }
    [LuminPackOrder(406)] public int Field0Name6 { get; set; }
    [LuminPackOrder(407)] public int FieldName7 { get; set; }
    [LuminPackOrder(408)] public int FieldName8 { get; set; }
    [LuminPackOrder(409)] public int FieldName9 { get; set; }
    [LuminPackOrder(410)] public int FieldName10 { get; set; }
    [LuminPackOrder(411)] public int FIELDNAME11 { get; set; }
    [LuminPackOrder(412)] public int FIELDName12 { get; set; }
    [LuminPackOrder(413)] public int FieldName13 { get; set; }
    [LuminPackOrder(414)] public int FieldName14 { get; set; }
    [LuminPackOrder(415)] public int FieldName15 { get; set; }
    [LuminPackOrder(416)] public int FieldName16 { get; set; }
    [LuminPackOrder(417)] public int FieldName17 { get; set; }
    [LuminPackOrder(418)] public int FieldName18 { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class BoolValue
{
    [LuminPackOrder(1)] public bool Value { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class Int32Value
{
    [LuminPackOrder(1)] public int Value { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class Int64Value
{
    [LuminPackOrder(1)] public long Value { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class UInt32Value
{
    [LuminPackOrder(1)] public uint Value { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class UInt64Value
{
    [LuminPackOrder(1)] public ulong Value { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class FloatValue
{
    [LuminPackOrder(1)] public float Value { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class DoubleValue
{
    [LuminPackOrder(1)] public double Value { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class StringValue
{
    [LuminPackOrder(1)] public string? Value { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class BytesValue
{
    [LuminPackOrder(1)] public byte[]? Value { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class Timestamp
{
    [LuminPackOrder(1)] public long Seconds { get; set; }
    [LuminPackOrder(2)] public int Nanos { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class Duration
{
    [LuminPackOrder(1)] public long Seconds { get; set; }
    [LuminPackOrder(2)] public int Nanos { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class FieldMask
{
    [LuminPackOrder(1)] public List<string>? Paths { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class Any
{
    [LuminPackOrder(1)] public string? TypeUrl { get; set; }
    [LuminPackOrder(2)] public byte[]? Value { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class Empty
{
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class Struct
{
    [LuminPackOrder(1)] public Dictionary<string, Value>? Fields { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class Value
{
    [LuminPackOrder(1, ProtobufOneOf = "kind")] public Mode? Null { get; set; }
    [LuminPackOrder(2, ProtobufOneOf = "kind")] public double? Number { get; set; }
    [LuminPackOrder(3, ProtobufOneOf = "kind")] public string? Text { get; set; }
    [LuminPackOrder(4, ProtobufOneOf = "kind")] public bool? Boolean { get; set; }
    [LuminPackOrder(5, ProtobufOneOf = "kind")] public Struct? Object { get; set; }
    [LuminPackOrder(6, ProtobufOneOf = "kind")] public ListValue? Items { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class ListValue
{
    [LuminPackOrder(1)] public List<Value>? Items { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class NestedMessage
{
    [LuminPackOrder(1)] public int A { get; set; }
    [LuminPackOrder(2)] public AllTypes? Parent { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class ForeignMessage
{
    [LuminPackOrder(1)] public int C { get; set; }
    public LuminPackProtobufUnknownFields Unknown { get; set; }
}
