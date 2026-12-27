namespace LuminPack.Utility;

/// <summary>Chooses the writer. Readers identify the format and coding mode from the frame itself.</summary>
public enum LuminCompression : byte
{
    /// <summary>Use LUM3 with packed length planes and selective entropy coding.</summary>
    Turbo = 0,
    /// <summary>Write a LUM2 frame for consumers that only understand LUM2.</summary>
    Lum2 = 1,
    /// <summary>Use LUM3 with a single greedy match stream.</summary>
    Fast = 2,
    /// <summary>Use LUM3 with entropy coding of profitable command planes.</summary>
    Balanced = 3,
    /// <summary>Use LUM3 with more match probes and a lower entropy savings threshold.</summary>
    Compact = 4
}
