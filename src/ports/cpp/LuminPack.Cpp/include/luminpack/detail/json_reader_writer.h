#pragma once

#include <array>
#include <cfenv>
#include <cfloat>
#include <charconv>
#include <cmath>
#include <luminpack/detail/json_number_format.h>
#include <luminpack/detail/unicode.h>

// Included by luminpack.h after the common binary and text declarations.
namespace luminpack
{
enum class json_encoding
{
    utf8,
    utf16
};

/// Limits container depth and the size in bytes of an independent JSON document. Zero disables the depth limit.
struct json_read_options
{
    std::size_t max_depth = 1024;
    std::size_t max_input_bytes = std::numeric_limits<std::size_t>::max();
};

template<json_encoding Encoding>
class basic_json_reader;

template<json_encoding Encoding>
using json_code_unit = std::conditional_t<Encoding == json_encoding::utf8, char, char16_t>;

namespace detail
{
// Plain ASCII is identical in the compact Latin-1 payload and quoted
// UTF-8. Stop at the first control byte, high bit, quote or backslash.
inline std::size_t json_ascii_prefix(std::span<const std::byte> bytes) noexcept
{
    std::size_t i = 0;
    if constexpr (sizeof(void*) == 8)
    {
        constexpr auto ones = 0x0101010101010101ull;
        for (; bytes.size() - i >= 8; i += 8)
        {
            std::uint64_t word;
            std::memcpy(&word, bytes.data() + i, sizeof(word));
            const auto quotes = word ^ (ones * '"');
            const auto slashes = word ^ (ones * '\\');
            const auto hits = (word | (word - ones * 32) | ((quotes - ones) & ~quotes) |
                ((slashes - ones) & ~slashes)) & (ones * 128);
            if (hits != 0)
                return i + std::countr_zero(hits) / 8;
        }
    }
    for (; i < bytes.size(); ++i)
    {
        const auto c = std::to_integer<unsigned>(bytes[i]);
        if (c < 32 || c == '"' || c == '\\' || c >= 128)
            break;
    }
    return i;
}

struct integral_single_record;
struct short_single_field;
inline constexpr auto json_end_of_input = std::uint32_t{0x110000};
std::size_t json_utf8_encoded_length(std::u16string_view name) noexcept;

template<auto Name>
inline constexpr bool ascii_json_property_name = [] {
    for (const auto character : Name.view())
        if (character >= 0x80)
            return false;
    return true;
}();

template<auto Name>
inline constexpr bool plain_json_property_name = [] {
    constexpr auto name = Name.view();
    for (std::size_t index = 0; index < name.size(); ++index)
    {
        const auto character = name[index];
        if (character < 0x20 || character == u'"' || character == u'\\' || low_surrogate(character))
            return false;
        if (high_surrogate(character) && (++index == name.size() || !low_surrogate(name[index])))
            return false;
    }
    return true;
}();

/// A static separator, quoted property name and colon in the document's encoding.
template<json_encoding Encoding, auto Name, char Prefix = ','>
requires plain_json_property_name<Name>
inline constexpr auto json_property_head = [] {
    using unit = json_code_unit<Encoding>;
    constexpr auto length = [] {
        constexpr auto name = Name.view();
        if constexpr (Encoding == json_encoding::utf16)
            return name.size();
        else
        {
            std::size_t bytes = 0;
            for (std::size_t index = 0; index < name.size();)
                bytes += utf8_scalar_width(read_utf16_scalar(name, index));
            return bytes;
        }
    }();
    std::array<unit, length + 4> head{};
    head[0] = static_cast<unit>(Prefix);
    head[1] = static_cast<unit>('"');
    constexpr auto text = Name.view();
    if constexpr (Encoding == json_encoding::utf16)
    {
        for (std::size_t index = 0; index < text.size(); ++index)
            head[index + 2] = text[index];
    }
    else
    {
        auto* target = head.data() + 2;
        for (std::size_t index = 0; index < text.size();)
            store_utf8_scalar(target, read_utf16_scalar(text, index));
    }
    head[length + 2] = static_cast<unit>('"');
    head.back() = static_cast<unit>(':');
    return head;
}();
}

/// A property name borrows unescaped UTF-16 or ASCII storage, or owns a decoded name.
template<json_encoding Encoding>
class json_property_name
{
public:
    [[nodiscard]] bool matches(std::u16string_view expected) const noexcept;

    /// Hashes the decoded property name in its document encoding.
    [[nodiscard]] std::uint64_t encoded_hash() const;

    [[nodiscard]] std::size_t encoded_length() const noexcept
    {
        if (!decoded_)
            return raw_.size() / sizeof(json_code_unit<Encoding>);
        if constexpr (Encoding == json_encoding::utf16)
            return decoded_->size();
        else
            return detail::json_utf8_encoded_length(*decoded_);
    }

    template<auto Name>
    [[nodiscard]] bool matches() const noexcept
    {
        constexpr auto expected = Name.view();
        if (decoded_)
            return *decoded_ == expected;

        if constexpr (expected.empty())
            return raw_.empty();
        else if constexpr (Encoding == json_encoding::utf16)
        {
            constexpr auto width = expected.size() * sizeof(char16_t);
            return raw_.size() == width && std::memcmp(raw_.data(), expected.data(), width) == 0;
        }
        else if constexpr (detail::plain_json_property_name<Name>)
        {
            constexpr const auto& head = detail::json_property_head<Encoding, Name>;
            constexpr auto width = head.size() - 4;
            return raw_.size() == width && std::memcmp(raw_.data(), head.data() + 2, width) == 0;
        }
        else
            return false;
    }

private:
    friend class basic_json_reader<Encoding>;

    explicit json_property_name(std::span<const std::byte> raw) noexcept : raw_(raw) {}
    explicit json_property_name(std::u16string&& decoded) noexcept : decoded_(std::move(decoded)) {}

    std::span<const std::byte> raw_;
    std::optional<std::u16string> decoded_;
};

/// Checked JSON token reader for caller-owned UTF-8 or little-endian UTF-16 bytes.
template<json_encoding Encoding = json_encoding::utf16>
class basic_json_reader
{
public:
    using unit = json_code_unit<Encoding>;

    explicit basic_json_reader(std::span<const std::byte> input, json_read_options options = {});

    explicit basic_json_reader(std::basic_string_view<unit> input, json_read_options options = {})
        : basic_json_reader(std::as_bytes(std::span(input.data(), input.size())), options) {}

    class container
    {
    public:
        container(const container&) = delete;
        container& operator=(const container&) = delete;
        ~container() { --reader_.depth_; }

    private:
        friend class basic_json_reader;
        explicit container(basic_json_reader& reader) noexcept : reader_(reader) {}
        basic_json_reader& reader_;
    };

    /// Holds a validated local cursor for a generated run in the current object.
    class generated_int32_run
    {
    public:
        generated_int32_run(const generated_int32_run&) = delete;
        generated_int32_run& operator=(const generated_int32_run&) = delete;

        /// Reads a complete property head and bounded decimal Int32, leaving this field unread on a miss.
        template<auto Name, bool First>
        [[nodiscard]] bool read(std::int32_t& value) noexcept
        {
            if constexpr (!detail::plain_json_property_name<Name>)
                return false;
            else
            {
                constexpr const auto& head = detail::json_property_head<Encoding, Name>;
                constexpr std::size_t skip = First ? 1 : 0;
                constexpr auto width = (head.size() - skip) * sizeof(unit);
                constexpr auto step = sizeof(unit);
                if (remaining_.size() < step || width > remaining_.size() - step ||
                    std::memcmp(remaining_.data(), head.data() + skip, width) != 0)
                    return false;

                const auto last = remaining_.size() - step;
                auto offset = width;
                auto code = code_at(offset);
                const bool negative = code == '-';
                if (negative)
                {
                    offset += step;
                    if (offset > last)
                        return false;
                    code = code_at(offset);
                }

                const auto first_digit = code - '0';
                if (first_digit > 9)
                    return false;
                std::uint64_t magnitude = first_digit;
                int digits = 1;
                offset += step;
                while (offset <= last)
                {
                    code = code_at(offset);
                    const auto digit = code - '0';
                    if (digit > 9)
                    {
                        if (code != ' ' && code != '\t' && code != '\r' && code != '\n' &&
                            code != ',' && code != ']' && code != '}')
                            return false;
                        break;
                    }
                    if (first_digit == 0 || digits == 10)
                        return false;
                    magnitude = magnitude * 10 + digit;
                    offset += step;
                    ++digits;
                }
                if (magnitude > (negative ? 2147483648ull : 2147483647ull))
                    return false;

                const auto signed_magnitude = static_cast<std::int64_t>(magnitude);
                value = static_cast<std::int32_t>(negative ? -signed_magnitude : signed_magnitude);
                remaining_ = remaining_.subspan(offset);
                return true;
            }
        }

        /// Publishes the matched prefix before the ordinary object reader resumes.
        void complete()
        {
            const auto consumed = initial_size_ - remaining_.size();
            if (consumed == 0)
                return;
            if (reader_.input_.size() - reader_.position_ != initial_size_)
                throw wire_error("The JSON reader moved during a generated Int32 run.");
            reader_.position_ += consumed;
        }

    private:
        friend class basic_json_reader;

        explicit generated_int32_run(basic_json_reader& reader) noexcept
            : reader_(reader), remaining_(reader.input_.subspan(reader.position_)), initial_size_(remaining_.size()) {}

        [[nodiscard]] std::uint32_t code_at(std::size_t offset) const noexcept
        {
            if constexpr (Encoding == json_encoding::utf8)
                return std::to_integer<unsigned char>(remaining_[offset]);
            else
            {
                char16_t code;
                std::memcpy(&code, remaining_.data() + offset, sizeof(code));
                return code;
            }
        }

        basic_json_reader& reader_;
        std::span<const std::byte> remaining_;
        std::size_t initial_size_;
    };

    [[nodiscard]] generated_int32_run begin_generated_int32_run() noexcept
    {
        return generated_int32_run(*this);
    }

    /// Enters an object or array, checking its delimiter and the depth limit.
    [[nodiscard]] container begin(char opening)
    {
        check_depth(depth_ + 1);
        expect(opening);
        ++depth_;
        return container(*this);
    }

    [[nodiscard]] char peek();

    [[nodiscard]] bool consume(char token)
    {
        if (at(position_) <= ' ')
            skip_whitespace();
        if (at(position_) != static_cast<unsigned char>(token))
            return false;
        position_ += sizeof(unit);
        return true;
    }

    void expect(char token)
    {
        if (!consume(token))
            throw wire_error("Unexpected delimiter in LuminPack JSON.");
    }

    [[nodiscard]] bool consume_null()
    {
        const auto code = at(position_);
        return (code == 'n' || code <= ' ') && consume_literal("null");
    }

    [[nodiscard]] bool read_bool();
    [[nodiscard]] char16_t read_character();
    [[nodiscard]] std::u16string read_string();
    [[nodiscard]] json_property_name<Encoding> read_name();
    void skip_value();
    [[nodiscard]] basic_json_reader take_value();
    void require_end();

    /// Matches the complete expected property head within an open object.
    /// The object codec supplies whether a comma is required. A mismatch leaves the cursor unchanged.
    template<auto Name>
    [[nodiscard]] bool try_read_ordered_property(bool first) noexcept
    {
        if constexpr (!detail::plain_json_property_name<Name>)
            return false;
        else
        {
            constexpr const auto& head = detail::json_property_head<Encoding, Name>;
            const auto match = [&]<std::size_t Skip>() {
                constexpr auto width = (head.size() - Skip) * sizeof(unit);
                if (width > input_.size() - position_ ||
                    std::memcmp(input_.data() + position_, head.data() + Skip, width) != 0)
                    return false;
                position_ += width;
                return true;
            };
            return first ? match.template operator()<1>() : match.template operator()<0>();
        }
    }

    template<class T>
    requires scalar<T> && (!std::same_as<T, char16_t>)
    [[nodiscard]] T read_number()
    {
        T number;
        if constexpr (std::floating_point<T>)
        {
            if (try_read_exact_decimal(number))
                return number;
        }
        else
        {
            if (try_read_integer<false>(number))
                return number;
        }
        return parse_checked_number<T>();
    }

private:
    template<class, class, class, class>
    friend struct json_dictionary_codec;
    friend struct detail::integral_single_record;
    friend struct detail::native_transcode_access;

    // Caller proves five accessible UTF-8 bytes. Leave the delimiter to
    // the enclosing field or entry so a longer number retries the full codec.
    static unsigned short_integer(const unsigned char*& p) noexcept
    {
        auto value = *p++ - static_cast<unsigned>('0');
        if (value > 9)
            return 10000;
        if (value != 0)
        {
            for (int i = 1; i < 4; ++i)
            {
                const auto digit = *p - static_cast<unsigned>('0');
                if (digit > 9)
                    break;
                value = value * 10 + digit;
                ++p;
            }
        }
        return value;
    }

    static bool number_end(std::uint32_t code) noexcept
    {
        return code == ',' || code == '}' || code == ']' || code == detail::json_end_of_input ||
            code == ' ' || code == '\t' || code == '\r' || code == '\n';
    }

    // Read only after proving that eight UTF-8 bytes remain. On little-endian
    // targets the first invalid byte sets a high bit in at least one range check.
    static bool eight_digits(const std::byte* input, std::uint64_t& magnitude) noexcept
    {
        std::uint64_t word;
        std::memcpy(&word, input, sizeof(word));
        const auto digits = word - 0x3030303030303030ull;
        if (((digits | (word + 0x4646464646464646ull)) & 0x8080808080808080ull) != 0)
            return false;
        const auto pairs = (digits * 10 + (digits >> 8)) & 0x00ff00ff00ff00ffull;
        const auto quads = (pairs * 100 + (pairs >> 16)) & 0x0000ffff0000ffffull;
        magnitude = (quads & 0xffff) * 10000 + (quads >> 32);
        return true;
    }

    template<bool Quoted, class T>
    bool try_read_integer(T& value) noexcept
    {
        constexpr auto step = sizeof(unit);
        auto cursor = position_;
        if constexpr (Quoted)
        {
            if (at(cursor) != '"')
                return false;
            cursor += step;
        }
        auto code = at(cursor);
        const bool negative = std::is_signed_v<T> && code == '-';
        if (negative)
        {
            cursor += step;
            code = at(cursor);
        }
        if (code - '0' > 9 || (Quoted && negative && code == '0'))
            return false;

        const auto start = cursor;
        std::uint64_t magnitude = 0;
        if constexpr (Encoding == json_encoding::utf8 && sizeof(T) >= 4 && sizeof(void*) == 8)
        {
            if (code != '0' && input_.size() - cursor >= 8 && eight_digits(input_.data() + cursor, magnitude))
                cursor += 8;
        }
        if (cursor == start)
        {
            magnitude = code - '0';
            cursor += step;
        }
        code = at(cursor);
        if (magnitude != 0)
        {
            while (code - '0' <= 9)
            {
                // Nineteen digits always fit. Let from_chars check the full UInt64 range.
                if (cursor - start == 19 * step)
                    return false;
                magnitude = magnitude * 10 + (code - '0');
                cursor += step;
                code = at(cursor);
            }
        }
        if constexpr (Quoted)
        {
            if (code != '"')
                return false;
            cursor += step;
        }
        else if (!number_end(code))
            return false;
        const auto limit = static_cast<std::uint64_t>(std::numeric_limits<T>::max());
        if (magnitude > limit + negative)
            return false;
        value = static_cast<T>(negative ? 0 - magnitude : magnitude);
        position_ = cursor;
        return true;
    }

    // A short decimal is a quotient of two exactly representable integers.
    // A single nearest-mode division then rounds directly to the target precision.
    template<class T>
    bool try_read_exact_decimal(T& result) noexcept
    {
        constexpr auto step = sizeof(unit);
        auto cursor = position_;
        const bool negative = at(cursor) == '-';
        if (negative)
            cursor += step;
        const auto digit = at(cursor) - '0';
        if (digit > 9)
            return false;
        constexpr std::uint64_t bound = std::uint64_t{1} << std::numeric_limits<T>::digits;
        std::uint64_t magnitude = digit;
        cursor += step;
        auto code = at(cursor);
        if (digit != 0)
        {
            while (code - '0' <= 9)
            {
                magnitude = magnitude * 10 + (code - '0');
                if (magnitude > bound)
                    return false;
                cursor += step;
                code = at(cursor);
            }
        }
        std::uint64_t divisor = 1;
#if defined(FE_TONEAREST) && defined(FLT_EVAL_METHOD) && FLT_EVAL_METHOD == 0 && !defined(__FAST_MATH__) && !defined(_M_FP_FAST)
        if (code == '.')
        {
            cursor += step;
            code = at(cursor);
            if (code - '0' > 9)
                return false;
            do
            {
                magnitude = magnitude * 10 + (code - '0');
                divisor *= 10;
                if (magnitude > bound || divisor > bound)
                    return false;
                cursor += step;
                code = at(cursor);
            }
            while (code - '0' <= 9);
            if (std::fegetround() != FE_TONEAREST)
                return false;
        }
#endif
        if (!number_end(code))
            return false;
        T value = static_cast<T>(magnitude);
        if (divisor != 1)
            value /= static_cast<T>(divisor);
        result = negative ? -value : value;
        position_ = cursor;
        return true;
    }

    template<class T>
    [[nodiscard]] T parse_checked_number()
    {
        const auto token = number_token();
        if constexpr (Encoding == json_encoding::utf8)
            return parse_number<T>(std::string_view(reinterpret_cast<const char*>(token.data()), token.size()));
        else
        {
            std::array<char, 128> buffer;
            std::string extra;
            const auto length = token.size() / sizeof(unit);
            const auto target = length <= buffer.size() ? std::span(buffer).first(length) :
                std::span<char>(extra.append(length, '\0').data(), length);
            for (std::size_t index = 0; index < length; ++index)
                target[index] = static_cast<char>(std::to_integer<unsigned char>(token[index * sizeof(unit)]));
            return parse_number<T>(std::string_view(target.data(), target.size()));
        }
    }

    template<class T>
    static T parse_number(std::string_view token)
    {
        const auto* end = token.data() + token.size();
        T value;
        const auto result = std::from_chars(token.data(), end, value);
        if (result.ec != std::errc{} || result.ptr != end)
            throw wire_error("LuminPack JSON number is out of range or has the wrong type.");
        if constexpr (std::floating_point<T>)
        {
            if (!std::isfinite(value))
                throw wire_error("Non-finite LuminPack JSON number.");
        }
        return value;
    }

    [[nodiscard]] std::uint32_t at(std::size_t offset) const noexcept
    {
        if (offset == input_.size())
            return detail::json_end_of_input;
        if constexpr (Encoding == json_encoding::utf8)
            return std::to_integer<unsigned char>(input_[offset]);
        else
        {
            char16_t code;
            std::memcpy(&code, input_.data() + offset, sizeof(code));
            return code;
        }
    }
    [[nodiscard]] std::uint32_t next_unit();
    void skip_whitespace() noexcept;
    [[nodiscard]] bool consume_literal(std::string_view literal);
    [[nodiscard]] std::span<const std::byte> number_token();
    [[nodiscard]] char16_t read_hex_escape();
    template<class Put>
    void read_text(Put&& put);
    template<class Put>
    void read_text_content(Put&& put);
    void check_depth(std::size_t depth) const
    {
        if (max_depth_ != 0 && depth > max_depth_)
            throw wire_error("LuminPack JSON exceeds the configured depth.");
    }

    std::span<const std::byte> input_;
    std::size_t position_ = 0;
    std::size_t depth_ = 0;
    std::size_t max_depth_;
};

/// JSON writer targeting caller-owned UTF-8 or little-endian UTF-16 byte storage.
template<json_encoding Encoding = json_encoding::utf16>
class basic_json_writer
{
    friend struct detail::short_single_field;
    friend struct detail::integral_single_record;
    friend struct detail::native_transcode_access;
    template<class...>
    friend struct json_union_codec;

public:
    using unit = json_code_unit<Encoding>;

    explicit basic_json_writer(std::span<std::byte> output) noexcept : output_(output) {}

    [[nodiscard]] std::span<const std::byte> written() const noexcept { return output_.written(); }
    void token(char value)
    {
        const auto code = static_cast<unit>(static_cast<unsigned char>(value));
        std::memcpy(output_.reserve(sizeof(unit)).data(), &code, sizeof(code));
    }

    void write_null() { ascii("null"); }
    void write_bool(bool value)
    {
        if (value)
            literal("true", u"true");
        else
            literal("false", u"false");
    }

    void write_character(char16_t value);
    void write_string(std::u16string_view value);

    /// Writes an unescaped generated property name and colon with one checked copy.
    template<auto Name>
    void write_property()
    {
        write_ordered_property<Name>(true);
    }

    /// Opens a generated object and writes its first property head.
    template<auto Name>
    void write_opening_property()
    {
        if constexpr (detail::plain_json_property_name<Name>)
        {
            constexpr auto width = detail::json_property_head<Encoding, Name, '{'>.size() * sizeof(unit);
            if (width <= output_.remaining())
            {
                write_property_head<Name, 0, '{'>();
                return;
            }
        }
        token('{');
        write_property<Name>();
    }

    /// Writes the property head including its separator unless this is the first property.
    template<auto Name>
    void write_ordered_property(bool first)
    {
        if constexpr (detail::plain_json_property_name<Name>)
        {
            constexpr auto width = detail::json_property_head<Encoding, Name>.size() * sizeof(unit);
            if constexpr (!detail::ascii_json_property_name<Name>)
            {
                const auto required = first ? width - sizeof(unit) : width;
                if (required > output_.remaining())
                {
                    write_property_separately<Name>(first);
                    return;
                }
            }
            if (first)
                write_property_head<Name, 1>();
            else if (width <= output_.remaining())
                write_property_head<Name, 0>();
            else
            {
                token(',');
                write_property_head<Name, 1>();
            }
        }
        else
            write_property_separately<Name>(first);
    }

    /// Writes a complete generated UTF-8 property head and its integer when the worst-case width fits.
    template<auto Name, char Prefix, class T>
    requires (Encoding == json_encoding::utf8 && (Prefix == '{' || Prefix == ',') &&
        detail::plain_json_property_name<Name> && (std::same_as<T, std::int32_t> || std::same_as<T, std::uint32_t> ||
            std::same_as<T, std::int64_t> || std::same_as<T, std::uint64_t>))
    [[nodiscard]] bool try_write_generated_integer(T value)
    {
        constexpr const auto& head = detail::json_property_head<Encoding, Name, Prefix>;
        constexpr auto width = head.size();
        static_assert(width >= 8 && width <= 16);
        constexpr auto bound = std::numeric_limits<T>::digits10 + 1 + std::is_signed_v<T>;
        constexpr auto capacity = width + bound;
        if (capacity > output_.remaining())
            return false;

        writer next = output_;
        auto reserved = next.reserve(capacity);
        auto* first = reserved.data();
        constexpr auto native_word = sizeof(std::uint64_t);
        constexpr auto tail = width - native_word;
        std::memcpy(first, head.data(), native_word);
        std::memcpy(first + tail, head.data() + tail, native_word);
        const auto written = detail::format_json_integer<false>(first + width, value);
        (void)output_.reserve(width + written);
        return true;
    }

    template<class T>
    requires scalar<T> && (!std::same_as<T, char16_t>)
    void write_number(T value)
    {
        if constexpr (std::floating_point<T>)
        {
            if (!std::isfinite(value))
                throw std::invalid_argument("Non-finite LuminPack JSON number.");
        }
        constexpr auto bound = std::floating_point<T> ? (std::same_as<T, float> ? 24 : 32)
            : std::numeric_limits<T>::digits10 + 1 + std::is_signed_v<T>;
        constexpr auto capacity = bound * sizeof(unit);
        const auto format = [value](std::byte* target) {
            if constexpr (std::integral<T>)
                return detail::format_json_integer<Encoding == json_encoding::utf16>(target, value);
            else if constexpr (Encoding == json_encoding::utf8)
                return detail::format_json_float_utf8(target, value);
            else
                return detail::format_json_float_utf16(target, value);
        };

        if (capacity <= output_.remaining())
        {
            writer next = output_;
            auto target = next.reserve(capacity);
            const auto written = format(target.data()) * sizeof(unit);
            (void)output_.reserve(written);
            return;
        }

        // A short output can still hold a shorter token. Check its exact width before copying.
        std::array<std::byte, capacity> scratch;
        const auto written = format(scratch.data()) * sizeof(unit);
        auto target = output_.reserve(written);
        std::memcpy(target.data(), scratch.data(), written);
    }

private:
    template<auto Name>
    void write_property_separately(bool first)
    {
        if (!first)
            token(',');
        write_string(Name.view());
        token(':');
    }

    template<auto Name, std::size_t Skip, char Prefix = ','>
    void write_property_head()
    {
        constexpr const auto& head = detail::json_property_head<Encoding, Name, Prefix>;
        constexpr auto width = (head.size() - Skip) * sizeof(unit);
        auto target = output_.reserve(width);
        std::memcpy(target.data(), head.data() + Skip, width);
    }

    void ascii(std::string_view value);

    template<std::size_t Size>
    void literal(const char (&text)[Size], const char16_t (&wide)[Size])
    {
        constexpr auto length = (Size - 1) * sizeof(unit);
        auto* target = output_.reserve(length).data();
        if constexpr (Encoding == json_encoding::utf8)
            std::memcpy(target, text, length);
        else
            std::memcpy(target, wide, length);
    }

    writer output_;
};
}
