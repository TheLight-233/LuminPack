using System.Runtime.CompilerServices;

namespace LuminPack.Core;

public ref partial struct LuminPackJsonReader
{
    /// <summary>Decodes four ASCII hex digits in a bounded little-endian byte or UTF-16 window.</summary>
    /// <param name="source">First digit.</param><param name="step">Bytes per code unit.</param>
    /// <param name="value">Decoded 16-bit value.</param><returns>Whether all four digits are valid.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryReadHexQuad(ref byte source, int step, out uint value)
    {
        value = 0;
        uint text = Unsafe.ReadUnaligned<uint>(ref source);
        if (step == 2)
        {
            uint upper = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, 4));
            if (((text | upper) & 0xFF00FF00u) != 0)
                return false;
            text = (text & 255) | ((text >> 8) & 0xFF00u) | ((upper & 255) << 16) | ((upper & 0xFF0000u) << 8);
        }

        // ASCII leaves a spare bit per byte. The two sums differ in that bit
        // exactly inside each half-open interval, with no carry between lanes.
        const uint High = 0x80808080u;
        if ((text & High) != 0)
            return false;
        uint digits = ((text + 0x50505050u) ^ (text + 0x46464646u)) & High;
        uint folded = text | 0x20202020u;
        uint letters = ((folded + 0x1F1F1F1Fu) ^ (folded + 0x19191919u)) & High;
        if ((digits | letters) != High)
            return false;

        uint nibbles = (text & 0x0F0F0F0Fu) + (letters >> 7) * 9;
        uint pairs = ((nibbles & 0x000F000Fu) << 4) | ((nibbles >> 8) & 0x000F000Fu);
        value = ((pairs & 255) << 8) | (pairs >> 16);
        return true;
    }
}
