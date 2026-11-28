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
            if (LuminPackMarshal.ConstantStringProfile<TOptions>() && !default(TOptions).TracksJsonGrammar())
            {
#if NET8_0_OR_GREATER
                if (CurrentTokenType == JsonTokenType.ArrayStart && TryReadCurrentChar<TOptions>(out char head))
                {
                    if (head == ']')
                        return 0;
                    if ((uint)(head - '0') <= 9u || head == '-')
                    {
                        if (TryCountPlainIntegerArray(default(TOptions).JsonByteCount(1), out int count, out int next))
                            return count;
                        if (count != 0)
                        {
                            // The trusted tokenizer would be at the end of the last number.
                            // Resume there on a local reader without scanning the prefix again.
                            var tail = this;
                            tail.Position = next;
                            tail.CurrentTokenType = JsonTokenType.Number;
                            return tail.CountArrayTail<TOptions>(count);
                        }
                    }
                }
#endif
                var scan = this;
                return scan.CountArrayElementsCore<TOptions>();
            }

            return CountArrayElementsWithGrammarStorage<TOptions>();
        }

        /// <summary>Isolates mutable deep grammar storage for profiles that may need it.</summary>
        /// <typeparam name="TOptions">The original document profile.</typeparam>
        /// <returns>The number of complete elements in the current array.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int CountArrayElementsWithGrammarStorage<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            var scan = this;
            // Deep grammar storage is mutable; a lookahead must own its copy.
            scan._pooledLookahead = true;
            scan.DeepContainerKinds = null;
            try
            {
                if (default(TOptions).TracksJsonGrammar() && DeepContainerKinds is not null)
                {
                    scan.DeepContainerKinds = ArrayPool<byte>.Shared.Rent(DeepContainerKinds.Length);
                    new ReadOnlySpan<byte>(DeepContainerKinds).CopyTo(scan.DeepContainerKinds);
                }
                return scan.CountArrayElementsCore<TOptions>();
            }
            finally
            {
                if (scan.DeepContainerKinds is not null)
                    ArrayPool<byte>.Shared.Return(scan.DeepContainerKinds);
            }
        }

        /// <summary>Counts complete values on the isolated reader with the original tokenizer and nesting checks.</summary>
        /// <typeparam name="TOptions">The original document profile.</typeparam>
        /// <returns>The number of complete elements in the current array.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int CountArrayElementsCore<TOptions>() where TOptions : struct, ILuminPackOptions
        {
            TryConsumeArrayStart<TOptions>();
            return CountArrayTail<TOptions>(0);
        }

        /// <summary>Counts complete values after the verified prefix.</summary>
        /// <typeparam name="TOptions">The original document profile.</typeparam>
        /// <param name="count">The number of values already counted.</param>
        /// <returns>The complete array length.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int CountArrayTail<TOptions>(int count) where TOptions : struct, ILuminPackOptions
        {
            while (Read<TOptions>())
            {
                JsonTokenType token = CurrentTokenType;
                if (token == JsonTokenType.ArrayEnd)
                    return count;

                if (token is JsonTokenType.ObjectStart or JsonTokenType.ArrayStart)
                    SkipContainer<TOptions>();
                else
                    SkipScalarToken<TOptions>();

                count = checked(count + 1);
            }
            LuminPackExceptionHelper.ThrowFormatException("Unterminated JSON array");
            return 0;
        }

#if NET8_0_OR_GREATER
        /// <summary>Counts a plain integer prefix without copying the reader.</summary>
        /// <param name="step">The selected code-unit width.</param>
        /// <param name="count">The number of verified integer tokens.</param>
        /// <param name="next">The cursor just after the last verified integer.</param>
        /// <returns>Whether a closing bracket follows the verified prefix.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private readonly bool TryCountPlainIntegerArray(int step, out int count, out int next)
        {
            int position = Position;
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
                    return true;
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
