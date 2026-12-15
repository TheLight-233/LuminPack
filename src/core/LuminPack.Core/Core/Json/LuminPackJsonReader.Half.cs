#if NET8_0_OR_GREATER
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using LuminPack.Option;

namespace LuminPack.Core
{
    public ref partial struct LuminPackJsonReader
    {
        /// <summary>Reads a complete JSON number into a binary16 value.</summary>
        /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
        /// <returns>The decoded value.</returns>
        /// <remarks>Built-in profiles reject overflow. Custom profiles retain their Single codec.</remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Half ReadHalf<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            if (!CanReadExactHalf<TOptions>())
                return (Half)Read<float, TOptions>();

            if (CurrentTokenType is not (JsonTokenType.String or JsonTokenType.Number or JsonTokenType.True or JsonTokenType.False or JsonTokenType.Null or JsonTokenType.PropertyName) && !Read<TOptions>())
                LuminPackExceptionHelper.ThrowFormatException("JSON input does not contain a value.");
            int start = Position;
            float single = ReadFloat<TOptions>();
            uint bits = BitConverter.SingleToUInt32Bits(single);
            uint magnitude = bits & 0x7FFF_FFFF;
            const uint FirstMidpoint = 0x3300_0000; // 2^-25
            const uint FirstNormal = 0x3880_0000; // 2^-14
            const uint OverflowMidpoint = 0x477F_F000; // 65,520
            if (magnitude < FirstMidpoint ||
                (unchecked(magnitude - FirstNormal) < OverflowMidpoint - FirstNormal && (magnitude & 0x1FFF) != 0x1000))
            {
                CompleteValue();
                // Below the first midpoint only the sign survives. A normal value here cannot be a tie,
                // so subtract the bias difference (127 - 15) and round away the 13 excess fraction bits.
                // A carry from the fraction into the exponent is part of the binary16 representation.
                uint sign = (bits >> 16) & 0x8000;
                uint rounded = magnitude < FirstMidpoint ? 0 : (magnitude - (112u << 23) + 0x1000u) >> 13;
                return BitConverter.UInt16BitsToHalf((ushort)(sign | rounded));
            }

            return CompleteHalfBoundary<TOptions>(single, magnitude, start);
        }

        /// <summary>Completes a value near a rounding boundary or outside the normal finite range.</summary>
        /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
        /// <param name="single">The original Single result.</param>
        /// <param name="magnitude">The absolute Single bits.</param>
        /// <param name="start">The validated token's start position.</param>
        /// <returns>The exact binary16 result.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private Half CompleteHalfBoundary<TOptions>(float single, uint magnitude, int start) where TOptions : struct, ILuminPackOptions
        {
            Half value = IsHalfRoundingBoundary(magnitude) ? ParseHalfToken<TOptions>(start, Position) : (Half)single;
            if (!Half.IsFinite(value))
            {
                Position = start;
                LuminPackExceptionHelper.ThrowFormatException("JSON number overflows the target type");
            }

            CompleteValue();
            return value;
        }

        /// <summary>Identifies Single values that lie on an exact binary16 rounding boundary.</summary>
        /// <param name="bits">The absolute Single bits.</param>
        /// <returns>Whether an exact binary16 parse can round to a different side.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsHalfRoundingBoundary(uint bits)
        {
            // Every binary16 midpoint is a representable Single, including the overflow boundary.
            // A correctly rounded Single at any other value identifies the side of the midpoint.
            int exponent = (int)(bits >> 23);
            if (exponent >= 113)
                return exponent <= 142 && (bits & 0x1FFF) == 0x1000;
            if (exponent < 102)
                return false;

            // Subnormals use one fixed 2^-24 spacing. Include the implicit leading bit at 2^-25.
            int discarded = 126 - exponent;
            uint mask = (1U << discarded) - 1;
            return ((bits | 0x0080_0000) & mask) == (1U << (discarded - 1));
        }

        /// <summary>Parses a complete, already validated JSON number at binary16 precision.</summary>
        /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
        /// <param name="start">The first byte of the token.</param>
        /// <param name="end">The position immediately following the token.</param>
        /// <returns>The exact binary16 result.</returns>
        private Half ParseHalfToken<TOptions>(int start, int end) where TOptions : struct, ILuminPackOptions
        {
            Half value;
            bool parsed = default(TOptions).JsonByteCount(1) == 1
                ? Half.TryParse(Buffer.Slice(start, end - start), NumberStyles.Float, NumberFormatInfo.InvariantInfo, out value)
                : Half.TryParse(NumberChars(start, end), NumberStyles.Float, NumberFormatInfo.InvariantInfo, out value);
            if (!parsed)
            {
                Position = start;
                LuminPackExceptionHelper.ThrowFormatException("Invalid JSON floating-point number");
            }

            return value;
        }

        /// <summary>Identifies built-in codecs without changing custom Single callbacks.</summary>
        /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
        /// <returns>Whether Half can be parsed directly.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CanReadExactHalf<TOptions>() where TOptions : struct, ILuminPackOptions =>
            CanReadQuotedScalarToken<TOptions>() ||
            typeof(TOptions) == typeof(LuminPackUtf8VarIntOptions) || typeof(TOptions) == typeof(LuminPackUtf16VarIntOptions) ||
            typeof(TOptions) == typeof(LuminPackFixedOptions<LuminPackUtf8VarIntOptions>) ||
            typeof(TOptions) == typeof(LuminPackFixedOptions<LuminPackUtf16VarIntOptions>);
    }
}
#endif
