package luminpack;

import java.lang.invoke.MethodHandles;
import java.lang.invoke.VarHandle;
import java.math.BigDecimal;
import java.math.BigInteger;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** Small checked JSON codec used by manifests and the wire projection. */
final class Json {
    private static final char[] HEX = "0123456789abcdef".toCharArray();

    static final VarHandle WORD = MethodHandles.byteArrayViewVarHandle(long[].class, ByteOrder.LITTLE_ENDIAN);
    static final VarHandle HALF = MethodHandles.byteArrayViewVarHandle(int[].class, ByteOrder.LITTLE_ENDIAN);

    private Json() {}

    record Name(String token) {}
    record Opaque(Object value) {}

    static Name name(String text) {
        var result = new StringBuilder(text.length() + 3);
        quote(result, text);
        return new Name(result.append(':').toString());
    }

    static Object parse(String text, int maximumDepth) {
        var reader = new Reader(text, maximumDepth);
        Object value = reader.value(0);
        reader.space();
        if (reader.position != text.length()) throw failure("Trailing bytes after LuminPack JSON");
        return value;
    }

    static String write(Object value, int maximumDepth) {
        var result = new StringBuilder();
        write(result, value, 0, maximumDepth);
        return result.toString();
    }

    static void write(StringBuilder output, Object value, int depth, int limit) {
        write(output, value, depth, limit, new NumericOutput());
    }

    private static void write(StringBuilder output, Object value, int depth, int limit, NumericOutput numbers) {
        if (value instanceof Opaque opaque) write(output, opaque.value, depth, limit, null);
        else if (value == null) output.append("null");
        else if (value instanceof Boolean bool) output.append(bool);
        else if (value instanceof String text) quote(output, text);
        else if (value instanceof Map<?, ?> map) {
            if (depth >= limit) throw failure("LuminPack JSON depth limit exceeded");
            output.append('{');
            boolean first = true;
            for (var entry : map.entrySet()) {
                if (!first) output.append(',');
                first = false;
                if (entry.getKey() instanceof Name known) output.append(known.token());
                else if (entry.getKey() instanceof String key) {
                    quote(output, key);
                    output.append(':');
                } else throw failure("Invalid JSON property name");
                write(output, entry.getValue(), depth + 1, limit, numbers);
            }
            output.append('}');
        } else if (value instanceof List<?> list) {
            if (depth >= limit) throw failure("LuminPack JSON depth limit exceeded");
            output.append('[');
            for (int index = 0; index < list.size(); index++) {
                if (index > 0) output.append(',');
                write(output, list.get(index), depth + 1, limit, numbers);
            }
            output.append(']');
        } else if (value instanceof Number number) {
            if (numbers == null || !numbers.write(output, number)) writeOpaqueNumber(output, number);
        } else throw failure("Unsupported LuminPack JSON value " + value.getClass().getName());
    }

    private static final class NumericOutput {
        private final byte[] buffer = new byte[JsonNumberFormatter.MAX_BYTES];
        private final JsonNumberFormatter formatter = new JsonNumberFormatter();

        boolean write(StringBuilder output, Number value) {
            int written;
            if (value instanceof Float number) written = formatter.floating(buffer, 0, number);
            else if (value instanceof Double number) written = formatter.floating(buffer, 0, number);
            else if (value instanceof Integer || value instanceof Short || value instanceof Byte)
                written = JsonNumberFormatter.signed32(buffer, 0, value.intValue());
            else if (value instanceof Long) written = JsonNumberFormatter.signed64(buffer, 0, value.longValue());
            else if (value instanceof BigInteger number && number.signum() >= 0 && number.bitLength() <= 64)
                written = JsonNumberFormatter.unsigned64(buffer, 0, number.longValue());
            else return false;
            for (int i = 0; i < written; i++) output.append((char) buffer[i]);
            return true;
        }
    }

    private static void writeOpaqueNumber(StringBuilder output, Number value) {
        if (value instanceof Float number) {
            if (!Float.isFinite(number)) throw failure("LuminPack JSON cannot encode a non-finite float");
            int bits = Float.floatToRawIntBits(number);
            int exponent = (bits >>> 23) & 0xff;
            boolean legacyRange = exponent >= 95 && exponent <= 159;
            if (!writeSmallIntegral(output, number, bits < 0, legacyRange, 16_777_216.0))
                output.append(general(Float.toString(number), 9, legacyRange));
        } else if (value instanceof Double number) {
            if (!Double.isFinite(number)) throw failure("LuminPack JSON cannot encode a non-finite double");
            long bits = Double.doubleToRawLongBits(number);
            int exponent = (int) ((bits >>> 52) & 0x7ff);
            boolean legacyRange = exponent >= 991 && exponent <= 1055;
            if (!writeSmallIntegral(output, number, bits < 0, legacyRange, 9_007_199_254_740_992.0))
                output.append(general(Double.toString(number), 17, legacyRange));
        } else output.append(value);
    }

    private static boolean writeSmallIntegral(StringBuilder output, double value, boolean negative, boolean legacyRange, double limit) {
        if (value == 0) {
            output.append(negative ? "-0" : "0");
            return true;
        }
        if (!legacyRange || Math.abs(value) >= limit || (long) value != value) return false;
        output.append((long) value);
        return true;
    }

    private static String general(String input, int precision, boolean legacyRange) {
        BigDecimal value = new BigDecimal(input).stripTrailingZeros();
        if (value.signum() == 0) return input.startsWith("-") ? "-0" : "0";
        int exponent = value.precision() - value.scale() - 1;
        if ((legacyRange && value.scale() <= precision) || (exponent >= -4 && exponent < precision))
            return value.toPlainString();
        String digits = value.unscaledValue().abs().toString();
        String sign = value.signum() < 0 ? "-" : "";
        String fraction = digits.length() == 1 ? "" : "." + digits.substring(1);
        int magnitude = Math.abs(exponent);
        return sign + digits.charAt(0) + fraction + 'E' + (exponent < 0 ? '-' : '+')
            + (magnitude < 10 ? "0" : "") + magnitude;
    }

    private static void quote(StringBuilder output, String text) {
        output.append('"');
        for (int index = 0; index < text.length(); index++) {
            char c = text.charAt(index);
            switch (c) {
                case '"' -> output.append("\\\"");
                case '\\' -> output.append("\\\\");
                case '\b' -> output.append("\\b");
                case '\t' -> output.append("\\t");
                case '\n' -> output.append("\\n");
                case '\f' -> output.append("\\f");
                case '\r' -> output.append("\\r");
                default -> {
                    if (Character.isHighSurrogate(c) && index + 1 < text.length()
                        && Character.isLowSurrogate(text.charAt(index + 1))) output.append(c).append(text.charAt(++index));
                    else if (c < 32 || Character.isSurrogate(c)) {
                        output.append("\\u").append(HEX[c >>> 12]).append(HEX[(c >>> 8) & 15])
                            .append(HEX[(c >>> 4) & 15]).append(HEX[c & 15]);
                    } else output.append(c);
                }
            }
        }
        output.append('"');
    }

    private static IllegalArgumentException failure(String message) { return new IllegalArgumentException(message + '.'); }

    static final class Reader {
        private final String text;
        private final byte[] ascii;
        private final int length;
        private final int maximumDepth;
        private int position;

        Reader(String text, int maximumDepth) {
            this.text = text;
            ascii = null;
            length = text.length();
            this.maximumDepth = maximumDepth;
        }

        // Only used after checking the complete UTF-8 document for ASCII.
        Reader(byte[] ascii, int maximumDepth) {
            this.ascii = ascii;
            text = null;
            length = ascii.length;
            this.maximumDepth = maximumDepth;
        }

        String document() {
            return ascii == null ? text : slice(0, length);
        }

        private char at(int index) {
            return ascii == null ? text.charAt(index) : (char) ascii[index];
        }

        private String slice(int start, int end) {
            return ascii == null ? text.substring(start, end) :
                new String(ascii, start, end - start, StandardCharsets.ISO_8859_1);
        }

        private StringBuilder append(StringBuilder result, int start, int end) {
            if (ascii == null) return result.append(text, start, end);
            for (int i = start; i < end; i++) result.append((char) ascii[i]);
            return result;
        }

        int position() { return position; }

        void position(int value) { position = value; }

        boolean atEnd() { return position == length; }

        void checkDepth(int depth) {
            if (depth >= maximumDepth) throw failure("LuminPack JSON depth limit exceeded");
        }

        boolean matchField(Schema.Field field, boolean first) {
            if (ascii == null) return match(first ? field.jsonName.token() : field.nextJsonToken);
            byte[] head = first ? field.firstJsonHead : field.nextJsonHead;
            int n = head.length;
            if (length - position < n) return false;
            // Two possibly overlapping loads cover both ends of the token.
            // Every loaded byte is within the token and the checked input.
            if (n >= 8 && n <= 16) {
                long firstDiff = (long) WORD.get(ascii, position) ^ (long) WORD.get(head, 0);
                long lastDiff = (long) WORD.get(ascii, position + n - 8) ^ (long) WORD.get(head, n - 8);
                if ((firstDiff | lastDiff) != 0) return false;
            } else if (n >= 4 && n < 8) {
                int firstDiff = (int) HALF.get(ascii, position) ^ (int) HALF.get(head, 0);
                int lastDiff = (int) HALF.get(ascii, position + n - 4) ^ (int) HALF.get(head, n - 4);
                if ((firstDiff | lastDiff) != 0) return false;
            } else if (!Arrays.equals(ascii, position, position + n, head, 0, n)) return false;
            position += n;
            return true;
        }

        boolean match(String token) {
            if (ascii != null) {
                if (length - position < token.length()) return false;
                for (int i = 0; i < token.length(); i++)
                    if (ascii[position + i] != token.charAt(i)) return false;
            } else if (!text.startsWith(token, position)) return false;
            position += token.length();
            return true;
        }

        boolean consumeNull() {
            space();
            return !atEnd() && at(position) == 'n' && match("null");
        }

        boolean next(char token) {
            space();
            return !atEnd() && at(position) == token;
        }

        void space() {
            while (position < length) {
                char c = at(position);
                if (c != ' ' && c != '\t' && c != '\r' && c != '\n') return;
                position++;
            }
        }

        boolean consume(char c) {
            if (position == length || at(position) != c) return false;
            position++;
            return true;
        }

        void expect(char c) {
            space();
            if (!consume(c)) throw failure("Expected JSON token " + c);
        }

        Object value(int depth) {
            space();
            if (position == length) throw failure("Truncated LuminPack JSON");
            return switch (at(position)) {
                case '[' -> array(depth);
                case '{' -> object(depth);
                case '"' -> string();
                case 't' -> literal("true", Boolean.TRUE);
                case 'f' -> literal("false", Boolean.FALSE);
                case 'n' -> literal("null", null);
                default -> number();
            };
        }

        private Object literal(String literal, Object value) {
            if (!match(literal)) throw failure("Invalid LuminPack JSON literal");
            return value;
        }

        private Map<String, Object> object(int depth) {
            checkDepth(depth);
            position++;
            var map = new LinkedHashMap<String, Object>();
            space();
            if (consume('}')) return map;
            do {
                space();
                String name = string();
                expect(':');
                map.put(name, value(depth + 1));
                space();
            } while (consume(','));
            expect('}');
            return map;
        }

        private List<Object> array(int depth) {
            checkDepth(depth);
            position++;
            var values = new ArrayList<Object>();
            space();
            if (consume(']')) return values;
            do {
                values.add(value(depth + 1));
                space();
            } while (consume(','));
            expect(']');
            return values;
        }

        String string() {
            if (!consume('"')) throw failure("Expected a JSON string");
            int start = position;
            StringBuilder result = null;
            int cursor = position;
            if (ascii != null) {
                // Leave the first group containing a quote, escape or control
                // character to the scalar reader, including any false positives.
                while (cursor <= length - Long.BYTES) {
                    long word = (long) WORD.get(ascii, cursor);
                    long quote = word ^ 0x2222222222222222L;
                    long escape = word ^ 0x5c5c5c5c5c5c5c5cL;
                    long special = (word - 0x2020202020202020L) | (quote - 0x0101010101010101L)
                        | (escape - 0x0101010101010101L);
                    if ((special & 0x8080808080808080L) != 0) break;
                    cursor += Long.BYTES;
                }
            }
            while (cursor < length) {
                int index = cursor;
                char character = at(cursor++);
                if (character == '"') {
                    position = cursor;
                    if (result == null) return slice(start, index);
                    return append(result, start, index).toString();
                }
                if (character < 32) throw failure("Unescaped control character in JSON string");
                if (character == '\\') {
                    if (result == null) result = new StringBuilder();
                    position = cursor;
                    append(result, start, index).append(escaped());
                    start = cursor = position;
                }
            }
            throw failure("Unterminated JSON string");
        }

        private char escaped() {
            if (position == length) throw failure("Truncated JSON escape");
            return switch (at(position++)) {
                case '"' -> '"';
                case '\\' -> '\\';
                case '/' -> '/';
                case 'b' -> '\b';
                case 'f' -> '\f';
                case 'n' -> '\n';
                case 'r' -> '\r';
                case 't' -> '\t';
                case 'u' -> unicode();
                default -> throw failure("Invalid JSON escape");
            };
        }

        private char unicode() {
            if (length - position < 4) throw failure("Truncated JSON Unicode escape");
            int code = 0;
            for (int index = 0; index < 4; index++) {
                char character = at(position++);
                int digit = character <= 127 ? Character.digit(character, 16) : -1;
                if (digit < 0) throw failure("Invalid JSON Unicode escape");
                code = code * 16 + digit;
            }
            return (char) code;
        }

        private boolean digit() {
            return position < length && at(position) >= '0' && at(position) <= '9';
        }

        private void digits() {
            if (!digit()) throw failure("Invalid LuminPack JSON number");
            do position++; while (digit());
        }

        // At most 18 digits fit regardless of sign. Larger magnitudes, fractions
        // and exponents stay on the exact conversion path.
        private long shortInteger(boolean quoted) {
            int cursor = position;
            int end = length;
            if (quoted && (cursor == end || at(cursor++) != '"')) return Long.MIN_VALUE;
            boolean negative = cursor < end && at(cursor) == '-';
            if (negative) cursor++;
            if (cursor == end) return Long.MIN_VALUE;
            int first = at(cursor++) - '0';
            if (first < 0 || first > 9 || (quoted && negative && first == 0)) return Long.MIN_VALUE;
            long value = first;
            if (first != 0) {
                int limit = cursor + Math.min(17, end - cursor);
                if (ascii != null && limit - cursor >= 8) {
                    long word = (long) WORD.get(ascii, cursor);
                    long digits = word - 0x3030303030303030L;
                    if (((digits | (word + 0x4646464646464646L)) & 0x8080808080808080L) == 0) {
                        long pairs = (digits * 10 + (digits >>> 8)) & 0x00ff00ff00ff00ffL;
                        long quads = (pairs * 100 + (pairs >>> 16)) & 0x0000ffff0000ffffL;
                        value = first * 100_000_000L + (quads & 0xffff) * 10_000 + (quads >>> 32);
                        cursor += 8;
                    }
                }
                while (cursor < limit) {
                    int digit = at(cursor) - '0';
                    if (digit < 0 || digit > 9) break;
                    value = value * 10 + digit;
                    cursor++;
                }
            }
            if (quoted) {
                if (cursor == end || at(cursor++) != '"') return Long.MIN_VALUE;
            } else if (cursor < end) {
                char c = at(cursor);
                if (c == '.' || c == 'e' || c == 'E' || c >= '0' && c <= '9') return Long.MIN_VALUE;
            }
            position = cursor;
            return negative ? -value : value;
        }

        // Long.MIN_VALUE is outside the 18-digit fast path. On a miss the
        // property reader still owns the opening quote and the complete key.
        long integerKey() {
            return shortInteger(true);
        }

        // The enclosing record or array checks the delimiter.
        long signedInteger() {
            space();
            long integer = shortInteger(false);
            return integer == Long.MIN_VALUE ? Schema.longValue(value(0)) : integer;
        }

        // For at most seven significant digits and six decimal places both operands
        // are exact even in binary32. A binary64 quotient can safely narrow here:
        // a non-midpoint ratio is at least 1/(2^24 * 10^6) from a single midpoint
        // relative to its binade, outside binary64 rounding error.
        double shortDecimal() {
            space();
            int cursor = position;
            boolean negative = cursor < length && at(cursor) == '-';
            if (negative) cursor++;
            if (cursor == length) return Double.NaN;
            int start = cursor;
            int coefficient = at(cursor++) - '0';
            if (coefficient < 0 || coefficient > 9) return Double.NaN;
            if (coefficient != 0) {
                while (cursor < length) {
                    int digit = at(cursor) - '0';
                    if (digit < 0 || digit > 9) break;
                    if (cursor - start >= 7) return Double.NaN;
                    coefficient = coefficient * 10 + digit;
                    cursor++;
                }
            }
            double value = coefficient;
            if (cursor < length && at(cursor) == '.') {
                int fraction = ++cursor;
                int scale = 1;
                while (cursor < length) {
                    int digit = at(cursor) - '0';
                    if (digit < 0 || digit > 9) break;
                    if (cursor - start > 7 || cursor - fraction >= 6) return Double.NaN;
                    coefficient = coefficient * 10 + digit;
                    scale *= 10;
                    cursor++;
                }
                if (cursor == fraction) return Double.NaN;
                value = (double) coefficient / scale;
            }
            if (cursor < length) {
                char c = at(cursor);
                if (c == 'e' || c == 'E' || (c >= '0' && c <= '9')) return Double.NaN;
            }
            position = cursor;
            return negative ? -value : value;
        }

        private Number number() {
            int start = position;
            consume('-');
            if (!consume('0')) digits();
            boolean decimal = consume('.');
            if (decimal) digits();
            if (consume('e') || consume('E')) {
                decimal = true;
                if (!consume('+')) consume('-');
                digits();
            }
            String number = slice(start, position);
            if (decimal) {
                BigDecimal value = new BigDecimal(number);
                return value.signum() == 0 && number.charAt(0) == '-' ? -0.0 : value;
            }
            if (number.equals("-0")) return -0.0;
            try { return Long.valueOf(number); }
            catch (NumberFormatException ignored) { return new BigInteger(number); }
        }
    }
}
