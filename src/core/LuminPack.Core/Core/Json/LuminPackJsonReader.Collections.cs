using System.Buffers;
using System.Buffers.Text;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Code;
using LuminPack.Option;
using LuminPack.Utility;

namespace LuminPack.Core
{
    public ref partial struct LuminPackJsonReader
    {
        /// <summary>Counts validated array elements without advancing this reader or reading application values.</summary>
        /// <returns>The number of elements in the current array.</returns>
        public int CountArrayElements() => CountArrayElements<LuminPackDefaultOptions>();

        /// <summary>Counts array elements with the selected document profile without advancing this reader.</summary>
        /// <typeparam name="TOptions">The stateless JSON profile.</typeparam>
        /// <returns>The number of complete elements in the current array.</returns>
        [MethodImpl(LuminPackJit.Optimized)]
        public int CountArrayElements<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            if (LuminPackMarshal.ConstantStringProfile<TOptions>() && !default(TOptions).TracksJsonGrammar() &&
                Depth < 192 && DeepContainerKinds is null)
            {
                int count = 0;
#if NET8_0_OR_GREATER
                int next = 0;
                if (CurrentTokenType == JsonTokenType.ArrayStart && TryReadCurrentChar<TOptions>(out char head))
                {
                    if (head == ']')
                        return 0;
                    if ((uint)(head - '0') <= 9u || head == '-')
                    {
                        bool complete = default(TOptions).JsonByteCount(1) == 1
                            ? TryCountPlainIntegerArray<byte>(out count, out next)
                            : TryCountPlainIntegerArray<char>(out count, out next);
                        if (complete)
                            return count;
                    }
                }
#endif
                var scan = this;
#if NET8_0_OR_GREATER
                if (count != 0)
                {
                    // Resume the trusted tokenizer at the end of the last verified number.
                    scan.Position = next;
                    scan.CurrentTokenType = JsonTokenType.Number;
                }
#endif
                return scan.CountArrayElementsCore<TOptions>(count);
            }

            return CountArrayElementsWithGrammarStorage<TOptions>();
        }

        /// <summary>Isolates mutable deep grammar storage for profiles that may need it.</summary>
        /// <typeparam name="TOptions">The original document profile.</typeparam>
        /// <param name="prefix">Values already verified before the current lookahead position.</param>
        /// <returns>The number of complete elements in the current array.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int CountArrayElementsWithGrammarStorage<TOptions>(int prefix = 0) where TOptions : struct, ILuminPackOptions
        {
            var scan = this;
            // Deep grammar storage is mutable; a lookahead must own its copy.
            scan._pooledLookahead = true;
            scan.DeepContainerKinds = null;
            try
            {
                if (DeepContainerKinds is not null)
                {
                    scan.DeepContainerKinds = ArrayPool<byte>.Shared.Rent(DeepContainerKinds.Length);
                    new ReadOnlySpan<byte>(DeepContainerKinds).CopyTo(scan.DeepContainerKinds);
                }
                return scan.CountArrayElementsCore<TOptions>(prefix);
            }
            finally
            {
                if (scan.DeepContainerKinds is not null)
                    ArrayPool<byte>.Shared.Return(scan.DeepContainerKinds);
            }
        }

        /// <summary>Counts complete values on the isolated reader with the original tokenizer and nesting checks.</summary>
        /// <typeparam name="TOptions">The original document profile.</typeparam>
        /// <param name="count">The number of values already verified in the prefix.</param>
        /// <returns>The number of complete elements in the current array.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int CountArrayElementsCore<TOptions>(int count = 0) where TOptions : struct, ILuminPackOptions
        {
            if (count == 0)
                TryConsumeArrayStart<TOptions>();
#if NET8_0_OR_GREATER
            if (count == 0 && CurrentTokenType == JsonTokenType.ArrayStart && Depth is > 0 and <= 62 &&
                (LuminPackMarshal.ConstantStringProfile<TOptions>() ||
                 IsBuiltInStrictJson<TOptions>() && GrammarState == JsonStateValueOrEnd) &&
                TryReadCurrentChar<TOptions>(out char head) && head == '{' && !IsCurrentContainerObject())
            {
                bool complete = default(TOptions).JsonByteCount(1) == 1
                    ? TryCountObjectRun<TOptions, byte>(out count)
                    : TryCountObjectRun<TOptions, char>(out count);
                if (complete)
                    return count;
            }
#endif

            while (Read<TOptions>())
            {
                JsonTokenType token = CurrentTokenType;
                if (token == JsonTokenType.ArrayEnd)
                    return count;

                if (token is JsonTokenType.ObjectStart or JsonTokenType.ArrayStart)
                    SkipContainer<TOptions>(counting: true);
                else if (token == JsonTokenType.String)
                    SkipStringToken<TOptions>(counting: true);
                else
                    SkipScalarToken<TOptions>();

                count = checked(count + 1);
            }
            LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON array");
            return 0;
        }

#if NET8_0_OR_GREATER
        /// <summary>Counts a plain integer prefix without copying the reader.</summary>
        /// <typeparam name="TCodeUnit">The UTF-8 byte or UTF-16 character.</typeparam>
        /// <param name="count">The number of verified integer tokens.</param>
        /// <param name="next">The cursor after the closing bracket on success or the end of the verified prefix on failure.</param>
        /// <returns>Whether a closing bracket follows the verified prefix.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private readonly bool TryCountPlainIntegerArray<TCodeUnit>(out int count, out int next)
            where TCodeUnit : unmanaged => TryCountPlainIntegerArray<TCodeUnit>(Position, out count, out next);

        /// <summary>Checks a sequence of integers at the beginning of an array or an array-valued property.</summary>
        /// <typeparam name="TCodeUnit">The UTF-8 byte or UTF-16 character.</typeparam>
        /// <param name="position">The byte offset just after the opening bracket.</param>
        /// <param name="count">The number of verified integer tokens.</param>
        /// <param name="next">The cursor after the closing bracket on success or the end of the verified prefix on failure.</param>
        /// <returns>Whether the verified integers end at the closing bracket.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private readonly bool TryCountPlainIntegerArray<TCodeUnit>(int position, out int count, out int next)
            where TCodeUnit : unmanaged
        {
            int step = Unsafe.SizeOf<TCodeUnit>();
            int limit = Buffer.Length - step;
            count = 0;
            next = position;

            ref byte source = ref MemoryMarshal.GetReference(Buffer);
            while ((uint)position <= (uint)limit && limit >= 0 &&
                TryScanPlainNumber(ref Unsafe.Add(ref source, (nint)(uint)position), Buffer.Length - position, step, out int width))
            {
                count++;
                next = position + width;
                position = next;
                int delimiter = ReadNonWhitespaceCodeUnit(ref source, ref position, limit, step);
                if (delimiter == ']')
                {
                    next = position + step;
                    return true;
                }
                if (delimiter != ',')
                    return false;
                position += step;
                _ = ReadNonWhitespaceCodeUnit(ref source, ref position, limit, step);
            }
            return false;
        }

        /// <summary>Peeks past JSON whitespace inside the checked input range.</summary>
        /// <param name="source">The complete input window.</param>
        /// <param name="position">The absolute byte offset.</param>
        /// <param name="limit">The last complete code-unit position.</param>
        /// <param name="step">The code-unit width.</param>
        /// <returns>The next code unit, or minus one if exhausted.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int ReadNonWhitespaceCodeUnit(ref byte source, ref int position, int limit, int step)
        {
            while (position <= limit)
            {
                int unit = LoadPlainNumberCodeUnit(ref source, position, step);
                if (unit is not (' ' or '\t' or '\r' or '\n'))
                    return unit;
                position += step;
            }
            return -1;
        }
#endif

        /// <summary>Attempts to consume array start and reports whether it succeeded.</summary>
        /// <returns>Whether the requested condition or operation succeeded.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryConsumeArrayStart()
        {
            return TryConsumeArrayStart<LuminPackDefaultOptions>();
        }

        /// <summary>Performs the consume array end step for the current operation.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ConsumeArrayEnd()
        {
            ConsumeArrayEnd<LuminPackDefaultOptions>();
        }

        /// <summary>Attempts to consume array start and reports whether it succeeded.</summary>
        /// <returns>Whether the requested condition or operation succeeded.</returns>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public bool TryConsumeArrayStart<TOptions>()
            where TOptions : struct, ILuminPackOptions
        {
            if (CurrentTokenType == JsonTokenType.ArrayStart)
                return true;
            if (Read<TOptions>() && CurrentTokenType == JsonTokenType.ArrayStart)
                return true;
            LuminPackExceptionHelper.ThrowInvalidOperationException("Expected JSON array");
            return false;
        }

        /// <summary>Performs the consume array end step for the current operation.</summary>
        /// <typeparam name = "TOptions">The stateless serialization profile specialized by the runtime compiler.</typeparam>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public void ConsumeArrayEnd<TOptions>()
            where TOptions : struct, ILuminPackOptions
        {
            if (!Read<TOptions>() || CurrentTokenType != JsonTokenType.ArrayEnd)
                LuminPackExceptionHelper.ThrowFormatException("Expected the end of a JSON array");
        }
    }
}
