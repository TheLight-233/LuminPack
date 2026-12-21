namespace LuminPack.Attribute;

/// <summary>Specifies the source-generated serialization layout for a LuminPack type.</summary>
public enum GeneratorType : byte
{
    /// <summary>Uses the default representation for the declared type.</summary>
    Default = 0,

    /// <summary>Identifies binary record members by name so their schema can evolve.</summary>
    Version = 1,

    /// <summary>
    /// The source generator emits no formatter for the type. The user implements static
    /// Serialize/Deserialize methods (optionally SerializeJson/DeserializeJson) and the
    /// generator automatically registers them on first use of the serializer.
    /// </summary>
    Custom = 4,

    /// <summary>Uses a Protobuf message with explicit field numbers for binary operations.</summary>
    Protobuf = 5,
}

/// <summary>Selects the Protobuf encoding of an integer field or repeated integer element.</summary>
public enum LuminPackProtobufEncoding : byte
{
    /// <summary>Uses the Protobuf default for the CLR type, including int32 and int64 for signed integers.</summary>
    Default = 0,

    /// <summary>Uses sint32 or sint64.</summary>
    ZigZag = 1,

    /// <summary>Uses fixed32, fixed64, sfixed32 or sfixed64.</summary>
    Fixed = 2,
}
