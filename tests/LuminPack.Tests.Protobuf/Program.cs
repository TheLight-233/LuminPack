using LuminPack;
using LuminPack.Attribute;
using LuminPack.Tests.Protobuf;

// The upstream conformance runner exchanges length-prefixed requests and responses over stdio.
// Only the four-byte transport header is outside the generated Protobuf contracts.
using Stream input = Console.OpenStandardInput();
using Stream output = Console.OpenStandardOutput();
Span<byte> header = stackalloc byte[4];
while (input.Read(header[..1]) != 0)
{
    input.ReadExactly(header[1..]);
    int size = header[0] | (header[1] << 8) | (header[2] << 16) | (header[3] << 24);
    if (size is < 0 or > 64 * 1024 * 1024)
        throw new InvalidDataException("Invalid conformance frame size.");
    byte[] frame = new byte[size];
    input.ReadExactly(frame);
    var request = LuminPackSerializer.Deserialize<Request>(frame)!;
    var result = Run(request);
    byte[] reply = LuminPackSerializer.Serialize(result);
    for (int i = 0; i < header.Length; i++)
        header[i] = unchecked((byte)(reply.Length >> (8 * i)));
    output.Write(header);
    output.Write(reply);
    output.Flush();
}

static Response Run(Request request)
{
    if (request.Type == "conformance.FailureSet")
        return new Response { Payload = [] };
    if (request.Type != "protobuf_test_messages.proto3.TestAllTypesProto3" ||
        request.Payload == null || request.OutputFormat != 1)
        return new Response { Skipped = "Only proto3 binary input and output are supported." };

    AllTypes message;
    try
    {
        message = LuminPackSerializer.Deserialize<AllTypes>(request.Payload)!;
    }
    catch (InvalidDataException error)
    {
        return new Response { ParseError = error.Message };
    }
    return new Response { Payload = LuminPackSerializer.Serialize(message) };
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class Request
{
    [LuminPackOrder(1, ProtobufOptional = true)] public byte[]? Payload { get; set; }
    [LuminPackOrder(3)] public int OutputFormat { get; set; }
    [LuminPackOrder(4)] public string? Type { get; set; }
}

[LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Protobuf)]
internal sealed class Response
{
    [LuminPackOrder(1, ProtobufOneOf = "result")] public string? ParseError { get; set; }
    [LuminPackOrder(3, ProtobufOneOf = "result")] public byte[]? Payload { get; set; }
    [LuminPackOrder(5, ProtobufOneOf = "result")] public string? Skipped { get; set; }
}
