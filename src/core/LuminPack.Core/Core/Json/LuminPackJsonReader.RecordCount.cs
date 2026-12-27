#if NET8_0_OR_GREATER
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Option;

namespace LuminPack.Core
{
    public ref partial struct LuminPackJsonReader
    {
        /// <summary>Verifies compact objects and nulls on the private lookahead, within the inline container depth.</summary>
        /// <typeparam name="TOptions">The built-in document profile.</typeparam>
        /// <typeparam name="TCodeUnit">The UTF-8 byte or UTF-16 character.</typeparam>
        /// <param name="count">The number of complete elements before the first unrecognized separator or value.</param>
        /// <returns>Whether the run ends at the closing array bracket.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TryCountObjectRun<TOptions, TCodeUnit>(out int count)
            where TOptions : struct, ILuminPackOptions
            where TCodeUnit : unmanaged
        {
            int step = Unsafe.SizeOf<TCodeUnit>();
            int limit = Buffer.Length - step;
            int position = Position;
            // Only complete elements can move the fallback cursor. Keep their separator for Read.
            int resume = position;
            ref byte source = ref MemoryMarshal.GetReference(Buffer);
            count = 0;
            default(TOptions).CheckJsonDepth(Depth + 1);
            var last = JsonTokenType.ObjectEnd;
            while (position <= limit)
            {
                int unit = LoadPlainNumberCodeUnit(ref source, position, step);
                if (unit == '{')
                {
                    position += step;
                    if (!TrySkipCompactRecord<TOptions, TCodeUnit>(ref position, ref source, limit))
                        break;
                    last = JsonTokenType.ObjectEnd;
                }
                else if (unit == 'n')
                {
                    position = ScanRecordKeywordEnd<TOptions>(position, unit);
                    last = JsonTokenType.Null;
                }
                else
                    break;

                ++count;
                resume = position;
                if (position > limit)
                    break;
                int delimiter = LoadPlainNumberCodeUnit(ref source, position, step);
                if (delimiter == ']')
                    return true;
                if (delimiter != ',')
                    break;
                position += step;
            }
            if (count != 0)
            {
                Position = resume;
                CurrentTokenType = last;
                if (default(TOptions).TracksJsonGrammar())
                    GrammarState = JsonStateAfterValue;
            }
            return false;
        }

        /// <summary>Checks field names, separators, scalar values and integer arrays up to the matching brace.</summary>
        /// <typeparam name="TOptions">The built-in document profile.</typeparam>
        /// <typeparam name="TCodeUnit">The UTF-8 byte or UTF-16 character.</typeparam>
        /// <param name="position">The byte offset after the opening brace, advanced past the record on success.</param>
        /// <param name="source">The beginning of the input buffer.</param>
        /// <param name="limit">The last position with a complete code unit.</param>
        /// <returns>Whether the record was verified in full.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TrySkipCompactRecord<TOptions, TCodeUnit>(ref int position, ref byte source, int limit)
            where TOptions : struct, ILuminPackOptions
            where TCodeUnit : unmanaged
        {
            int step = Unsafe.SizeOf<TCodeUnit>();
            // Only object values can stay open. Integer arrays close in their own scanner.
            int nested = 0;
            if (position <= limit && LoadPlainNumberCodeUnit(ref source, position, step) == '}')
            {
                position += step;
                return true;
            }
            while (position <= limit && LoadPlainNumberCodeUnit(ref source, position, step) == '"')
            {
                position = ScanRecordStringEnd<TOptions>(position, step);
                if (position > limit - step ||
                    LoadPlainNumberCodeUnit(ref source, position, step) != ':')
                    return false;
                position += step;
                int head = LoadPlainNumberCodeUnit(ref source, position, step);
                if (head == '"')
                    position = ScanRecordStringEnd<TOptions>(position, step);
                else if (head == '[')
                {
                    default(TOptions).CheckJsonDepth(Depth + nested + 2);
                    position += step;
                    if (position <= limit && LoadPlainNumberCodeUnit(ref source, position, step) == ']')
                        position += step;
                    else if (!TryCountPlainIntegerArray<TCodeUnit>(position, out _, out position))
                        return false;
                }
                else if ((uint)(head - '0') <= 9 || head == '-')
                {
                    if (TryScanPlainNumber(ref Unsafe.Add(ref source, (nint)(uint)position),
                            Buffer.Length - position, step, out int width))
                        position += width;
                    else
                        position = ScanRecordNumberEnd<TOptions>(position);
                }
                else if (head == '{')
                {
                    if (Depth + nested >= 62)
                        return false;
                    default(TOptions).CheckJsonDepth(Depth + nested + 2);
                    position += step;
                    if (position <= limit && LoadPlainNumberCodeUnit(ref source, position, step) == '}')
                        position += step;
                    else
                    {
                        ++nested;
                        continue;
                    }
                }
                else if (head is 'n' or 't' or 'f')
                    position = ScanRecordKeywordEnd<TOptions>(position, head);
                else
                    return false;

            ReadDelimiter:
                if (position > limit)
                    return false;
                int delimiter = LoadPlainNumberCodeUnit(ref source, position, step);
                position += step;
                if (delimiter == '}')
                {
                    if (nested == 0)
                        return true;
                    --nested;
                    goto ReadDelimiter;
                }
                if (delimiter != ',')
                    return false;
            }
            return false;
        }

        /// <summary>Checks a quoted field name or scalar without materializing its contents.</summary>
        /// <typeparam name="TOptions">The built-in document profile.</typeparam>
        /// <param name="position">The opening quote offset.</param>
        /// <param name="step">The code-unit width in bytes.</param>
        /// <returns>The byte offset after the checked token.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ScanRecordStringEnd<TOptions>(int position, int step) where TOptions : struct, ILuminPackOptions
        {
            var text = Buffer.Slice(position + step);
            int length;
            if (step == 1)
            {
                length = FindUtf8StringSpecial(text, out bool ascii);
                if (length < 0 || text[length] != '"')
                    return ScanRecordEscapedEnd<TOptions>(position);
                if (!ascii)
                    default(TOptions).ValidateJsonUtf8(text.Slice(0, length));
            }
            else
            {
                var chars = MemoryMarshal.Cast<byte, char>(text);
                length = LuminPackJsonStringScan.IndexOfSpecial(chars);
                if (length < 0 || chars[length] != '"')
                    return ScanRecordEscapedEnd<TOptions>(position);
            }
            return position + (length + 2) * step;
        }

        /// <summary>Uses the counting reader for escapes, controls and missing closing quotes.</summary>
        /// <typeparam name="TOptions">The built-in document profile.</typeparam>
        /// <param name="position">The opening quote offset.</param>
        /// <returns>The byte offset after the checked token.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ScanRecordEscapedEnd<TOptions>(int position) where TOptions : struct, ILuminPackOptions
        {
            var literal = this;
            literal.Position = position;
            literal.CurrentTokenType = JsonTokenType.String;
            literal.SkipStringToken<TOptions>(counting: true);
            return literal.Position;
        }

        /// <summary>Validates fractions, exponents and malformed numbers with the original scanner.</summary>
        /// <typeparam name="TOptions">The built-in document profile.</typeparam>
        /// <param name="position">The offset of the first sign or digit.</param>
        /// <returns>The byte offset after the checked token.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ScanRecordNumberEnd<TOptions>(int position) where TOptions : struct, ILuminPackOptions =>
            ScanJsonNumber<TOptions>(position).End;

        /// <summary>Checks a null or Boolean with the existing literal reader.</summary>
        /// <typeparam name="TOptions">The built-in document profile.</typeparam>
        /// <param name="position">The offset of the first code unit.</param>
        /// <param name="head">The first code unit of the literal.</param>
        /// <returns>The byte offset after the checked token.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ScanRecordKeywordEnd<TOptions>(int position, int head) where TOptions : struct, ILuminPackOptions
        {
            var literal = this;
            literal.Position = position;
            if (head == 'n')
                literal.ReadNull<TOptions>();
            else
                literal.ReadBoolean<TOptions>();
            return literal.Position;
        }
    }
}
#endif
