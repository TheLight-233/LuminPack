using LuminPack;
using LuminPack.Utility;
using StrictUtf8 = LuminPack.Option.LuminPackOptions<LuminPack.Option.LuminPackUtf8LengthOptions, LuminPack.Option.LuminPackGeneralFormat,
    LuminPack.Option.LuminPackDefaultDepth, LuminPack.Option.LuminPackStrictJson>;

namespace LuminPackBenchmark;

/// <summary>Provides the native comparison probe with generated operations from the save model's assembly.</summary>
public static class CharacterSaveJson
{
    /// <summary>Deserializes the complete polymorphic save from strict UTF-8 JSON.</summary>
    /// <param name="data">The JSON document also passed to yyjson.</param>
    /// <param name="target">The destination graph.</param>
    /// <returns>The number of input bytes consumed.</returns>
    public static int Read(byte[] data, ref CharacterSaveData target) =>
        LuminPackSerializer.DeserializeJson<CharacterSaveData, StrictUtf8>(data, ref target);

    /// <summary>Serializes the complete polymorphic save into a reusable UTF-8 output.</summary>
    /// <param name="value">The save graph.</param>
    /// <param name="output">The current output buffer.</param>
    public static void Write(CharacterSaveData value, LuminBufferWriter output) =>
        LuminPackSerializer.SerializeJson<CharacterSaveData, StrictUtf8>(value, output);
}
