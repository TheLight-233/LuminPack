#if LUMINPACK_GENERATOR_NEXT
namespace LuminPackBenchmark;

/// <summary>Checks the actual benchmark methods during setup, outside the measured loop.</summary>
internal static class ProtobufVerification
{
    /// <summary>Requires identical bytes for these seeded fixtures and checks both readers against the original.</summary>
    /// <typeparam name="T">The shared message declaration for this fixture.</typeparam>
    /// <param name="input">The retained protobuf-net payload used by both timed readers.</param>
    /// <param name="generated">The retained LuminPack output.</param>
    /// <param name="luminRead">The generated read of the protobuf-net payload.</param>
    /// <param name="netRead">The protobuf-net read of the same payload.</param>
    /// <param name="encode">The statically bound LuminPack writer.</param>
    internal static void Check<T>(byte[] input, ReadOnlySpan<byte> generated, T luminRead, T netRead, Func<T, byte[]> encode)
    {
        if (input.Length == 0 || !generated.SequenceEqual(input))
            throw new InvalidDataException($"The Protobuf writers produced different bytes for {typeof(T).Name}.");
        if (!generated.SequenceEqual(encode(luminRead)) || !generated.SequenceEqual(encode(netRead)))
            throw new InvalidDataException($"A Protobuf reader failed to round-trip {typeof(T).Name}.");
    }
}
#endif
