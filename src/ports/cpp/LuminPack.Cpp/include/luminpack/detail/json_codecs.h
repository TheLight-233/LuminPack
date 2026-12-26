#pragma once

// Use luminpack.h to include the public JSON codecs alongside the binary codecs.
namespace luminpack
{
/// The JSON representation of a closed binary scalar, string, sequence, or map codec.
template<class Binary>
struct json_codec;

template<scalar T>
struct json_codec<scalar_codec<T>>
{
    using value_type = T;

    static T read(auto& input)
    {
        if constexpr (std::same_as<T, char16_t>)
        {
            if constexpr (requires { input.read_character(); })
                return input.read_character();
            else
            {
                const auto text = input.read_string();
                if (text.size() != 1)
                    throw wire_error("Expected one UTF-16 code unit in a LuminPack JSON character.");
                return text.front();
            }
        }
        else
            return input.template read_number<T>();
    }

    static void write(auto& output, T value)
    {
        if constexpr (std::same_as<T, char16_t>)
        {
            if constexpr (requires { output.write_character(value); })
                output.write_character(value);
            else
                output.write_string(std::u16string_view(&value, 1));
        }
        else
            output.write_number(value);
    }
};

/// The CLR native integer JSON formatter parses a 64-bit number before the native-width conversion.
template<class T>
requires (std::same_as<T, std::intptr_t> || std::same_as<T, std::uintptr_t>)
struct json_native_integer_codec
{
    using value_type = T;
    using wide_type = std::conditional_t<std::is_signed_v<T>, std::int64_t, std::uint64_t>;

    static T read(auto& input) { return static_cast<T>(input.template read_number<wide_type>()); }
    static void write(auto& output, T value) { output.write_number(static_cast<wide_type>(value)); }
};

template<>
struct json_codec<boolean_codec>
{
    using value_type = bool;
    static bool read(auto& input) { return input.read_bool(); }
    static void write(auto& output, bool value) { output.write_bool(value); }
};

template<class T>
requires std::is_enum_v<T> && scalar<std::underlying_type_t<T>>
struct json_codec<enum_codec<T>>
{
    using value_type = T;
    using underlying = std::underlying_type_t<T>;

    static T read(auto& input) { return static_cast<T>(input.template read_number<underlying>()); }
    static void write(auto& output, T value) { output.write_number(static_cast<underlying>(value)); }
};

/// Represents JSON null independently of the wrapped value.
template<class Inner>
struct json_optional_codec
{
    using value_type = std::optional<typename Inner::value_type>;

    static value_type read(auto& input)
    {
        if (input.consume_null())
            return std::nullopt;
        return Inner::read(input);
    }

    static void write(auto& output, const value_type& value)
    {
        if (value)
            Inner::write(output, *value);
        else
            output.write_null();
    }
};

struct json_string_codec
{
    using value_type = std::u16string;
    static value_type read(auto& input) { return input.read_string(); }
    static void write(auto& output, std::u16string_view value) { output.write_string(value); }
};

template<string_profile Profile>
struct json_codec<string_codec<Profile>> : json_optional_codec<json_string_codec>
{
};

template<string_profile Profile>
struct json_codec<required_codec<string_codec<Profile>>> : json_string_codec
{
};

/// A JSON array of elements encoded by a concrete JSON codec.
template<class Element>
struct json_list_codec
{
    using element_codec = Element;
    using element_type = typename Element::value_type;
    using value_type = std::optional<std::vector<element_type>>;

    static value_type read(auto& input)
    {
        value_type result;
        read_into(input, result);
        return result;
    }

    static void read_into(auto& input, value_type& destination)
    {
        if (input.consume_null())
        {
            destination.reset();
            return;
        }
        const auto container = input.begin('[');
        auto& values = destination ? *destination : destination.emplace();
        values.clear();
        if (input.consume(']'))
            return;
        do
            values.emplace_back(Element::read(input));
        while (input.consume(','));
        input.expect(']');
    }

    static void write(auto& output, const value_type& value)
    {
        if (!value)
        {
            output.write_null();
            return;
        }
        write_elements(output, *value);
    }

    static void write_elements(auto& output, const std::vector<element_type>& value)
    {
        output.token('[');
        bool first = true;
        for (const auto& item : value)
        {
            if (!std::exchange(first, false))
                output.token(',');
            Element::write(output, item);
        }
        output.token(']');
    }
};

template<class Element>
struct json_codec<list_codec<Element>> : json_list_codec<json_codec<Element>>
{
};

namespace detail
{
template<class Key>
inline constexpr bool json_integer_key = false;

template<scalar T>
inline constexpr bool json_integer_key<json_codec<scalar_codec<T>>> = std::integral<T> && !std::same_as<T, char16_t>;

template<class T>
T read_integer_key(std::u16string_view text)
{
    char digits[20];
    if (text.empty() || text.size() > sizeof digits ||
        (text.size() > 1 && (text[0] == u'0' || text.starts_with(u"-0"))))
        throw wire_error("Invalid LuminPack JSON integer key.");
    for (std::size_t i = 0; i < text.size(); ++i)
    {
        if (text[i] > 127)
            throw wire_error("Invalid LuminPack JSON integer key.");
        digits[i] = static_cast<char>(text[i]);
    }
    T value{};
    const auto end = digits + text.size();
    const auto result = std::from_chars(digits, end, value);
    if (result.ec != std::errc{} || result.ptr != end)
        throw wire_error("Invalid LuminPack JSON integer key.");
    return value;
}
}

template<class Key, class Value>
struct json_pair_codec;

/// String and fixed-width integer keys use object properties. Other keys use named entries.
template<class Key, class Value, class Hash = detail::key_hash<typename Key::value_type>,
    class Equal = detail::key_equal<typename Key::value_type>>
struct json_dictionary_codec
{
    using key_type = typename Key::value_type;
    using dictionary_type = std::unordered_map<key_type, typename Value::value_type, Hash, Equal>;
    using value_type = std::optional<dictionary_type>;
    static constexpr bool string_keys = std::same_as<key_type, std::u16string> ||
        std::same_as<key_type, std::optional<std::u16string>>;
    static constexpr bool integer_keys = detail::json_integer_key<Key>;
    static constexpr bool properties = string_keys || integer_keys;

    static value_type read(auto& input)
    {
        value_type result;
        read_into(input, result);
        return result;
    }

private:
    // Commit one complete property at a time. A longer number, an escaped
    // name or a non-ASCII key resumes ordinary parsing at that property.
    static bool read_integer_prefix(basic_json_reader<json_encoding::utf8>& input, auto& entries)
    {
        // Four key digits, four value digits, two quotes, a colon and a delimiter.
        while (input.input_.size() - input.position_ >= 12)
        {
            const auto tail = input.input_.subspan(input.position_);
            const auto* start = reinterpret_cast<const unsigned char*>(tail.data());
            if (*start != '"')
                break;

            auto* cursor = start + 1;
            unsigned number = 0;
            if constexpr (integer_keys)
            {
                number = input.short_integer(cursor);
                if (number >= 10000)
                    break;
            }
            else
            {
                // Keep room for the closing quote, colon, four digits and
                // delimiter. Bound lookahead even for an unterminated key.
                const auto name = tail.subspan(1, std::min<std::size_t>(tail.size() - 8, 16));
                cursor += detail::json_ascii_prefix(name);
            }
            if (cursor[0] != '"' || cursor[1] != ':')
                break;
            const auto* end = cursor;
            cursor += 2;
            const auto value = input.short_integer(cursor);
            if (value >= 10000 || (*cursor != ',' && *cursor != '}'))
                break;
            const bool complete = *cursor == '}';
            input.position_ += static_cast<std::size_t>(cursor - start);
            const auto mapped = static_cast<typename Value::value_type>(value);
            if constexpr (integer_keys)
                entries.insert_or_assign(static_cast<key_type>(number), mapped);
            else
                entries.insert_or_assign(key_type(start + 1, end), mapped);
            ++input.position_;
            if (complete)
                return true;
        }
        return false;
    }

public:
    static void read_into(auto& input, value_type& destination)
    {
        read_map(input, destination);
    }

private:
    friend struct detail::native_transcode_access;

    template<class Map>
    static void read_map(auto& input, std::optional<Map>& destination)
    {
        if (input.consume_null())
        {
            destination.reset();
            return;
        }

        auto& entries = destination ? *destination : destination.emplace();
        entries.clear();
        if constexpr (properties)
        {
            if (input.peek() == '{')
            {
                const auto container = input.begin('{');
                if (input.consume('}'))
                    return;
                if constexpr (((integer_keys && sizeof(key_type) >= 2) || std::same_as<key_type, std::u16string>) &&
                    detail::json_integer_key<Value> && sizeof(typename Value::value_type) >= 2 &&
                    std::same_as<Hash, detail::key_hash<key_type>> &&
                    std::same_as<Equal, detail::key_equal<key_type>> &&
                    std::same_as<std::remove_cvref_t<decltype(input)>, basic_json_reader<json_encoding::utf8>>)
                {
                    if (read_integer_prefix(input, entries))
                        return;
                }
                do
                {
                    auto key = [&] {
                        if constexpr (integer_keys)
                        {
                            key_type result;
                            if constexpr (requires { input.template try_read_integer<true>(result); })
                            {
                                if (input.template try_read_integer<true>(result))
                                    return result;
                            }
                            return detail::read_integer_key<key_type>(input.read_string());
                        }
                        else
                            return input.read_string();
                    }();
                    input.expect(':');
                    entries.insert_or_assign(std::move(key), Value::read(input));
                }
                while (input.consume(','));
                input.expect('}');
                return;
            }
        }

        const auto container = input.begin('[');
        if (input.consume(']'))
            return;
        do
        {
            auto [key, value] = json_pair_codec<Key, Value>::read_entry(input);
            if (detail::is_null_key(key))
                throw wire_error("Null key in a LuminPack JSON dictionary.");
            entries.insert_or_assign(std::move(key), std::move(value));
        }
        while (input.consume(','));
        input.expect(']');
    }

public:
    static void write(auto& output, const value_type& value)
    {
        if (value)
            write_entries(output, *value);
        else
            output.write_null();
    }

    /// Writes entries in traversal order.
    static void write_entries(auto& output, const auto& entries)
    {
        output.token(properties ? '{' : '[');
        bool first = true;
        for (const auto& [key, value] : entries)
        {
            if (detail::is_null_key(key))
                throw std::invalid_argument("Null key in a LuminPack JSON dictionary.");
            if (!std::exchange(first, false))
                output.token(',');
            if constexpr (properties)
            {
                if constexpr (integer_keys)
                    output.token('"');
                Key::write(output, key);
                if constexpr (integer_keys)
                    output.token('"');
                output.token(':');
                Value::write(output, value);
            }
            else
                json_pair_codec<Key, Value>::write_fields(output, key, value);
        }
        output.token(properties ? '}' : ']');
    }
};

template<class Key, class Value, class Hash, class Equal>
struct json_codec<dictionary_codec<Key, Value, Hash, Equal>>
    : json_dictionary_codec<json_codec<Key>, json_codec<Value>, Hash, Equal>
{
};

/// Compile-time C# property name, also suitable for former-name aliases.
template<std::size_t Size>
struct json_name
{
    char16_t units[Size];

    constexpr json_name(const char16_t (&text)[Size]) noexcept
    {
        for (std::size_t index = 0; index < Size; ++index)
            units[index] = text[index];
    }

    [[nodiscard]] constexpr std::u16string_view view() const noexcept { return {units, Size - 1}; }
};

namespace detail
{
struct short_single_field
{
    template<auto Name, bool First>
    static bool write(basic_json_writer<json_encoding::utf8>& output, float value)
    {
        // Match the short decimal test from format_float, including the
        // Single round trip and the bound of six significant digits.
        const auto bits = std::bit_cast<std::uint32_t>(value);
        if (bits >= std::bit_cast<std::uint32_t>(10000.0f))
            return false;
        const auto scaled = static_cast<unsigned>(static_cast<double>(value) * 100.0 + 0.5);
        const auto candidate = static_cast<float>(static_cast<double>(scaled) * 0.01);
        if (std::bit_cast<std::uint32_t>(candidate) != bits || scaled >= 1000000u)
            return false;
        const auto whole = scaled / 100u;
        const auto tail = scaled - whole * 100u;
        const auto digits = 1u + (whole >= 10) + (whole >= 100) + (whole >= 1000);
        const auto fraction = tail == 0 ? 0u : 2u + (tail % 10 != 0);
        constexpr auto& head = json_property_head<json_encoding::utf8, Name, First ? '{' : ','>;
        static_assert(head.size() >= 4);
        const auto width = head.size() + digits + fraction;
        if (width > output.output_.remaining())
            return false;
        const auto field = output.output_.reserve(width);
        auto* point = field.data() + head.size() + digits;
        // The property head covers the unused high digits of the padded quad.
        store_json_digit_quad<false>(point - 4, whole);
        std::memcpy(field.data(), head.data(), head.size());
        if (fraction)
        {
            *point = std::byte{'.'};
            if (fraction == 3)
                store_json_digit_pair<false>(point + 1, tail);
            else
                *(point + 1) = static_cast<std::byte>('0' + tail / 10);
        }
        return true;
    }
};
}

/// Names and aliases describe JSON properties independently of binary member framing.
template<json_name Name, auto Field, class Codec, json_name... FormerNames>
struct json_record_member
{
    static bool try_read_ordered(auto& input, auto& object, bool first)
        requires requires { input.template try_read_ordered_property<Name>(first); }
    {
        if (!input.template try_read_ordered_property<Name>(first))
            return false;
        read_value(input, object);
        return true;
    }

    static bool read_if(auto& input, const auto& key, auto& object)
    {
        if (!key.matches(Name.view()) && !(key.matches(FormerNames.view()) || ...))
            return false;
        read_value(input, object);
        return true;
    }

    static void write(auto& output, const auto& object, bool& first)
    {
        if constexpr (can_write_single<decltype(output), decltype((object.*Field))>)
        {
            if (!first && detail::short_single_field::write<Name, false>(output, object.*Field))
                return;
        }
        const bool initial = std::exchange(first, false);
        if constexpr (requires { output.template write_ordered_property<Name>(initial); })
            output.template write_ordered_property<Name>(initial);
        else
        {
            if (!initial)
                output.token(',');
            output.template write_property<Name>();
        }
        Codec::write(output, object.*Field);
    }

    static void write_opening(auto& output, const auto& object)
        requires requires { output.template write_opening_property<Name>(); }
    {
        if constexpr (can_write_single<decltype(output), decltype((object.*Field))>)
        {
            if (detail::short_single_field::write<Name, true>(output, object.*Field))
                return;
        }
        output.template write_opening_property<Name>();
        Codec::write(output, object.*Field);
    }

private:
    template<class, class...>
    friend struct json_record_body;

    template<class Output, class Value>
    static constexpr bool can_write_single = std::same_as<Output, basic_json_writer<json_encoding::utf8>&> &&
        std::same_as<Codec, json_codec<scalar_codec<float>>> && std::same_as<Value, const float&> &&
        detail::plain_json_property_name<Name>;

    static constexpr auto ordered_name = Name.view();

    static void read_value(auto& input, auto& object)
    {
        object.*Field = Codec::read(input);
    }

    static constexpr bool accepts_name(std::u16string_view key) noexcept
    {
        return key == ordered_name || ((key == FormerNames.view()) || ...);
    }
};

namespace detail
{
template<class Member>
struct single_field
{
    static constexpr bool supported = false;
};

template<json_name Name, class T, float T::*Field, json_name... Former>
struct single_field<json_record_member<Name, Field, json_codec<scalar_codec<float>>, Former...>>
{
    static constexpr bool supported = plain_json_property_name<Name>;
    static constexpr auto name = Name;
    static constexpr auto field = Field;
};

// Short records of plain Singles often contain integral coordinates. Stage
// only complete, canonical nonnegative groups. A miss leaves the cursor and
// the object unchanged for the ordinary member codecs (including signed zero).
struct integral_single_record
{
    template<class T, class... Members>
    static constexpr bool supported = sizeof...(Members) >= 2 && sizeof...(Members) <= 16 &&
        std::is_trivially_copyable_v<T> && (single_field<Members>::supported && ...);

    template<class Stream, template<json_encoding> class Codec>
    static constexpr bool standard = std::same_as<Stream, Codec<json_encoding::utf8>> ||
        std::same_as<Stream, Codec<json_encoding::utf16>>;

    template<class... Members, json_encoding Encoding, class T, std::size_t... I>
    static bool read(basic_json_reader<Encoding>& input, T& object, std::index_sequence<I...>)
    {
        const auto start = input.position_;
        std::array<float, sizeof...(I)> values;
        if constexpr (Encoding == json_encoding::utf8)
        {
            // Each head includes a comma. The first comma is omitted after
            // begin('{'), leaving one byte for the final closing brace.
            constexpr auto width = ((json_property_head<Encoding, single_field<Members>::name>.size() + 4) + ...);
            if (width > input.input_.size() - start)
                return false;
            const auto* begin = reinterpret_cast<const unsigned char*>(input.input_.data() + start);
            auto* cursor = begin;
            if (!(read_short<single_field<Members>::name, I == 0>(cursor, values[I]) && ...) || *cursor != '}')
                return false;
            input.position_ = start + static_cast<std::size_t>(cursor - begin) + 1;
        }
        else if (!(read_field<single_field<Members>::name, I == 0>(input, values[I]) && ...) || !input.consume('}'))
        {
            input.position_ = start;
            return false;
        }
        ((object.*single_field<Members>::field = values[I]), ...);
        return true;
    }

    template<class... Members, json_encoding Encoding, class T, std::size_t... I>
    static bool write(basic_json_writer<Encoding>& output, const T& object, std::index_sequence<I...>)
    {
        constexpr auto width = sizeof(json_code_unit<Encoding>);
        constexpr auto fields = ((json_property_head<Encoding, single_field<Members>::name>.size() + 4) + ...);
        constexpr auto capacity = width * (fields + 1);
        if (capacity > output.output_.remaining())
            return false;
        std::array<unsigned, sizeof...(I)> values;
        if (!(load(object.*single_field<Members>::field, values[I]) && ...))
            return false;
        auto window = output.output_;
        auto* start = window.reserve(capacity).data();
        auto* next = start;
        ((next = write_field<Encoding, single_field<Members>::name, I == 0 ? '{' : ','>(next, values[I])), ...);
        store_json_digit<Encoding == json_encoding::utf16>(next, '}');
        (void)output.output_.reserve(static_cast<std::size_t>(next - start) + width);
        return true;
    }

private:
    template<auto Name, bool First>
    static bool read_short(const unsigned char*& cursor, float& value) noexcept
    {
        constexpr auto& head = json_property_head<json_encoding::utf8, Name>;
        constexpr auto skip = First ? 1 : 0;
        constexpr auto size = head.size() - skip;
        if (std::memcmp(cursor, head.data() + skip, size) != 0)
            return false;
        cursor += size;
        // The next head or closing brace must follow the last digit exactly.
        const auto n = basic_json_reader<json_encoding::utf8>::short_integer(cursor);
        value = static_cast<float>(n);
        return n < 10000;
    }

    template<auto Name, bool First, json_encoding Encoding>
    static bool read_field(basic_json_reader<Encoding>& input, float& value) noexcept
    {
        if (!input.template try_read_ordered_property<Name>(First))
            return false;
        constexpr auto step = sizeof(json_code_unit<Encoding>);
        auto pos = input.position_;
        const auto digit = input.at(pos) - '0';
        if (digit > 9)
            return false;
        auto n = digit;
        pos += step;
        if (digit != 0)
        {
            for (unsigned i = 1; i < 4; ++i)
            {
                const auto next = input.at(pos) - '0';
                if (next > 9)
                    break;
                n = n * 10 + next;
                pos += step;
            }
        }
        input.position_ = pos;
        value = static_cast<float>(n);
        return true;
    }

    static bool load(float value, unsigned& n) noexcept
    {
        // Exclude the sign bit, infinities and NaNs before converting to unsigned.
        if (std::bit_cast<std::uint32_t>(value) >= std::bit_cast<std::uint32_t>(10000.0f))
            return false;
        n = static_cast<unsigned>(value);
        return static_cast<float>(n) == value;
    }

    template<json_encoding Encoding, auto Name, char Prefix>
    static std::byte* write_field(std::byte* p, unsigned n) noexcept
    {
        constexpr auto& key = json_property_head<Encoding, Name, Prefix>;
        constexpr auto width = sizeof(json_code_unit<Encoding>);
        constexpr auto size = key.size() * width;
        static_assert(key.size() >= 4);
        const auto digits = 1 + (n >= 10) + (n >= 100) + (n >= 1000);
        auto* end = p + size + digits * width;
        // Store a padded quad ending at the exact token boundary. The
        // property head then covers any leading zeroes within this field.
        store_json_digit_quad<Encoding == json_encoding::utf16>(end - 4 * width, n);
        std::memcpy(p, key.data(), size);
        return end;
    }
};

/// Binds one member whose managed UTF-8 writer emits an integer in the same window as its property head.
template<json_name Name, auto Field, class Codec, json_name... FormerNames>
struct generated_json_integer_member : json_record_member<Name, Field, Codec, FormerNames...>
{
    using member = json_record_member<Name, Field, Codec, FormerNames...>;

    static void write(auto& output, const auto& object, bool& first)
    {
        if constexpr (requires { output.template try_write_generated_integer<Name, ','>(object.*Field); })
        {
            if (!first && output.template try_write_generated_integer<Name, ','>(object.*Field))
                return;
        }
        member::write(output, object, first);
    }

    static void write_opening(auto& output, const auto& object)
        requires requires { member::write_opening(output, object); }
    {
        if constexpr (requires { output.template try_write_generated_integer<Name, '{'>(object.*Field); })
        {
            if (output.template try_write_generated_integer<Name, '{'>(object.*Field))
                return;
        }
        member::write_opening(output, object);
    }
};
}

/// A non-null JSON object, including a Union case body or value-type DTO.
template<class T, class... Members>
struct json_record_body
{
    using value_type = T;

    static T read(auto& input)
    {
        return read_with_lookup<void>(input);
    }

    static void write(auto& output, const T& value)
    {
        output.token('{');
        bool first = true;
        (Members::write(output, value, first), ...);
        output.token('}');
    }

protected:
    template<class Lookup>
    static T read_with_lookup(auto& input)
    {
        using reader_type = std::remove_reference_t<decltype(input)>;
        const auto container = input.begin('{');
        T result{};
        bool first = true;
        std::size_t next_property = 0;
        if constexpr (!std::same_as<Lookup, void> && can_read_ordered_names<reader_type>())
        {
            // The canonical prefix has a known call target for every field. Commit each match
            // so a late alias, unknown property or duplicate resumes at the same cursor.
            if constexpr (requires { Lookup::read_int32_runs(input, result, next_property, first); })
                Lookup::read_int32_runs(input, result, next_property, first);
            else if constexpr (detail::integral_single_record::supported<T, Members...> &&
                detail::integral_single_record::standard<reader_type, basic_json_reader>)
            {
                if (detail::integral_single_record::read<Members...>(input, result,
                    std::index_sequence_for<Members...>{}))
                    return result;
            }
            [&]<std::size_t... Index>(std::index_sequence<Index...>)
            {
                ((next_property == Index && Members::try_read_ordered(input, result, first) &&
                    (++next_property, first = false, true)), ...);
            }(std::index_sequence_for<Members...>{});
            if (next_property == sizeof...(Members) && input.consume('}'))
                return result;
        }
        for (;;)
        {
            if constexpr (can_read_ordered_names<reader_type>())
            {
                if constexpr (requires { Lookup::read_int32_runs(input, result, next_property, first); })
                    Lookup::read_int32_runs(input, result, next_property, first);
                using read_member = bool (*)(reader_type&, T&, bool);
                static constexpr std::array<read_member, sizeof...(Members)> ordered{
                    &read_ordered<Members, reader_type>...
                };
                if (next_property < ordered.size() && ordered[next_property](input, result, first))
                {
                    ++next_property;
                    first = false;
                    continue;
                }
            }

            if (first)
            {
                if (input.consume('}'))
                    return result;
            }
            else if (!input.consume(','))
            {
                input.expect('}');
                return result;
            }

            const auto name = input.read_name();
            input.expect(':');
            next_property = 0;
            if constexpr (requires { Lookup::find(name); })
            {
                using read_member = void (*)(reader_type&, T&);
                static constexpr std::array<read_member, sizeof...(Members)> values{
                    &Members::template read_value<reader_type, T>...
                };
                const auto property = Lookup::find(name);
                if (property < values.size())
                {
                    values[property](input, result);
                    next_property = property + 1;
                }
            }
            else if (!((++next_property, static_cast<bool>(Members::read_if(input, name, result))) || ...))
                next_property = 0;
            if (next_property == 0)
                input.skip_value();
            first = false;
        }
    }

private:
    friend struct detail::native_transcode_access;

    template<class Member, class Input>
    static constexpr bool can_read_ordered = requires(Input& input, T& value) {
        { Member::try_read_ordered(input, value, true) } -> std::same_as<bool>;
        { Member::ordered_name } -> std::convertible_to<std::u16string_view>;
        { Member::accepts_name(Member::ordered_name) } -> std::same_as<bool>;
    };

    template<class Input>
    static consteval bool can_read_ordered_names()
    {
        if constexpr (sizeof...(Members) == 0 || !(can_read_ordered<Members, Input> && ...))
            return false;
        else
        {
            const std::array<std::u16string_view, sizeof...(Members)> names{Members::ordered_name...};
            const std::array<bool (*)(std::u16string_view), sizeof...(Members)> accepts{&Members::accepts_name...};
            // Manual record contracts may share a name. Preserve the first matching member.
            for (std::size_t index = 1; index < names.size(); ++index)
                for (std::size_t earlier = 0; earlier < index; ++earlier)
                    if (accepts[earlier](names[index]))
                        return false;
            return true;
        }
    }

    template<class Member, class Input>
    static bool read_ordered(Input& input, T& value, bool first)
    {
        return Member::try_read_ordered(input, value, first);
    }
};

/// A generated object with compiled fallback name lookup.
template<class T, class Lookup, class... Members>
struct json_lookup_record_body : json_record_body<T, Members...>
{
    static T read(auto& input)
    {
        return json_record_body<T, Members...>::template read_with_lookup<Lookup>(input);
    }

    static void write(auto& output, const T& value)
    {
        if constexpr (sizeof...(Members) == 0)
            body::write(output, value);
        else
            write_members<Members...>(output, value);
    }

private:
    using body = json_record_body<T, Members...>;

    template<class First, class... Rest>
    static void write_members(auto& output, const T& value)
    {
        if constexpr (detail::integral_single_record::supported<T, Members...> &&
            detail::integral_single_record::standard<std::remove_reference_t<decltype(output)>, basic_json_writer>)
        {
            if (detail::integral_single_record::write<Members...>(output, value, std::index_sequence_for<Members...>{}))
                return;
        }
        if constexpr (requires { First::write_opening(output, value); })
        {
            First::write_opening(output, value);
            [[maybe_unused]] bool first = false;
            (Rest::write(output, value, first), ...);
            output.token('}');
        }
        else
            body::write(output, value);
    }
};

/// JSON object codec for a nullable class DTO.
namespace detail
{
template<class Element>
struct self_list_json_items
{
    using value_type = std::vector<typename Element::value_type>;
    static value_type read(auto& input)
    {
        auto values = json_list_codec<Element>::read(input);
        if (!values) throw wire_error("Null collection in a reference definition.");
        return std::move(*values);
    }

    static void write(auto& output, const value_type& values) { json_list_codec<Element>::write_elements(output, values); }
};

template<class T, class Items>
struct self_list_json_body
{
    using value_type = T;
    static T read(auto& input)
    {
        T result;
        result.items = Items::read(input);
        return result;
    }
    static void write(auto& output, const T& value) { Items::write(output, value.items); }
};
}

/// Validates the inherited List<T> when its JSON property is present.
template<class Codec>
struct collection_base_json
{
    using value_type = typename Codec::value_type;

    static value_type read(auto& input)
    {
        auto value = Codec::read(input);
        if (!value) throw wire_error("Null LuminPack collection base.");
        return value;
    }

    static void write(auto& output, const value_type& value)
    {
        if (!value) throw wire_error("Null LuminPack collection base.");
        Codec::write(output, value);
    }
};

template<class T, class... Members>
using json_record_codec = json_optional_codec<json_record_body<T, Members...>>;

/// An ordinary Version case accepts the managed nullable object payload inside its Union envelope.
template<class Body>
struct json_version_union_payload : Body
{
    static constexpr bool nullable_union_case = true;

    static std::optional<typename Body::value_type> read_union_case(auto& input)
    {
        return json_optional_codec<Body>::read(input);
    }
};

/// Binds app-owned JSON methods matching a Custom wire representation.
template<class T, auto Read, auto Write>
struct json_custom_codec
{
    using value_type = T;
    static T read(auto& input) { return Read(input); }
    static void write(auto& output, const T& value) { Write(output, value); }
};

/// An application specializes this for an exported Custom identity and supplies its binary and optional JSON codec types.
template<json_name Identity>
struct custom_binding;

namespace detail
{
template<class T, class Codec = void>
struct registered_custom_json_codec
{
    using value_type = T;

    template<json_encoding Encoding>
    static T read(basic_json_reader<Encoding>& input)
    {
        if constexpr (Encoding == json_encoding::utf16 && !std::same_as<Codec, void>)
            return Codec::read(input);
        else
            throw wire_error("No Custom JSON formatter is registered for this encoding.");
    }

    template<json_encoding Encoding>
    static void write(basic_json_writer<Encoding>& output, const T& value)
    {
        if constexpr (Encoding == json_encoding::utf16 && !std::same_as<Codec, void>)
            Codec::write(output, value);
        else
            throw wire_error("No Custom JSON formatter is registered for this encoding.");
    }
};

inline constexpr auto json_union_type_name = json_name{u"$type"};
inline constexpr auto json_union_value_name = json_name{u"$value"};

// The opening delimiter, discriminator, unsigned hash and value head are fixed.
template<json_encoding Encoding, std::uint32_t Hash>
inline constexpr auto json_union_head = [] {
    constexpr auto& type = json_property_head<Encoding, json_union_type_name, '{'>;
    constexpr auto& value = json_property_head<Encoding, json_union_value_name>;
    constexpr auto width = [] {
        unsigned size = 1;
        for (auto number = Hash; number >= 10; number /= 10)
            ++size;
        return size;
    }();
    using unit = json_code_unit<Encoding>;
    std::array<unit, type.size() + width + value.size()> result{};
    std::copy(type.begin(), type.end(), result.begin());
    auto number = Hash;
    for (unsigned i = 0; i < width; ++i)
    {
        result[type.size() + width - i - 1] = static_cast<unit>('0' + number % 10);
        number /= 10;
    }
    std::copy(value.begin(), value.end(), result.begin() + type.size() + width);
    return result;
}();

template<auto Name>
bool matches_json_union_name(const auto& name)
{
    if constexpr (requires { name.template matches<Name>(); })
        return name.template matches<Name>();
    else
        return name.matches(Name.view());
}

template<class Value, class ReadCase>
Value read_json_union_envelope(auto& input, ReadCase read_case)
{
    if (input.consume_null())
        return {};
    const auto container = input.begin('{');
    std::optional<std::uint32_t> hash;
    std::optional<std::remove_reference_t<decltype(input)>> deferred;
    Value result;
    if (input.consume('}'))
        throw wire_error("Incomplete LuminPack JSON Union.");
    // Commit only the recognized prefix. Unknown or repeated names resume the usual checks.
    if constexpr (requires {
        input.template try_read_ordered_property<json_union_type_name>(true);
        input.template try_read_ordered_property<json_union_value_name>(false);
    })
    {
        if (input.template try_read_ordered_property<json_union_type_name>(true))
        {
            hash = input.template read_number<std::uint32_t>();
            if (input.template try_read_ordered_property<json_union_value_name>(false))
                result = read_case(input, *hash);
            if (input.consume('}'))
            {
                if (!result)
                    throw wire_error("LuminPack JSON Union has no payload.");
                return result;
            }
            input.expect(',');
        }
    }
    do
    {
        const auto name = input.read_name();
        input.expect(':');
        if (matches_json_union_name<json_union_type_name>(name))
        {
            if (hash)
                throw wire_error("Duplicate LuminPack JSON Union type.");
            hash = input.template read_number<std::uint32_t>();
        }
        else if (matches_json_union_name<json_union_value_name>(name))
        {
            if (deferred || result)
                throw wire_error("Duplicate LuminPack JSON Union payload.");
            if (hash)
                result = read_case(input, *hash);
            else
                deferred.emplace(input.take_value());
        }
        else
            input.skip_value();
    }
    while (input.consume(','));
    input.expect('}');
    if (!hash)
        throw wire_error("LuminPack JSON Union has no case type.");
    if (deferred)
    {
        result = read_case(*deferred, *hash);
        deferred->require_end();
    }
    if (!result)
        throw wire_error("LuminPack JSON Union has no payload.");
    return result;
}

template<class Value, class ReadCase>
Value read_nullable_json_union_envelope(auto& input, ReadCase read_case)
{
    auto result = read_json_union_envelope<std::optional<Value>>(input, read_case);
    return result ? std::move(*result) : Value{};
}
}

/// Next-generated JSON case hashes select their concrete object codecs.
template<class... Cases>
struct json_union_codec
{
    using variant_type = std::variant<typename Cases::value_type...>;
    using value_type = std::optional<variant_type>;

    static value_type read(auto& input)
    {
        if constexpr ((detail::nullable_union_case<typename Cases::codec> || ...))
        {
            return detail::read_nullable_json_union_envelope<value_type>(input, [](auto& payload, std::uint32_t hash)
            {
                return std::optional<value_type>(std::in_place, read_case(payload, hash, indices{}));
            });
        }
        else
        {
            return detail::read_json_union_envelope<value_type>(input, [](auto& payload, std::uint32_t hash)
            {
                return read_case(payload, hash, indices{});
            });
        }
    }

    static void write(auto& output, const value_type& value)
    {
        if (!value)
        {
            output.write_null();
            return;
        }
        if (!write_case(output, *value, indices{}))
            throw std::invalid_argument("LuminPack JSON Union does not have an active case.");
    }

private:
    using cases = std::tuple<Cases...>;
    using indices = std::index_sequence_for<Cases...>;

    template<std::size_t Index>
    static bool read_if(auto& input, std::uint32_t hash, value_type& result)
    {
        using item = std::tuple_element_t<Index, cases>;
        if (hash != item::hash)
            return false;
        using codec = typename item::codec;
        if constexpr (detail::nullable_union_case<codec>)
        {
            if (auto value = codec::read_union_case(input))
                result.emplace(std::in_place_index<Index>, std::move(*value));
        }
        else
            result.emplace(std::in_place_index<Index>, codec::read(input));
        return true;
    }

    template<std::size_t... Index>
    static value_type read_case(auto& input, std::uint32_t hash, std::index_sequence<Index...>)
    {
        value_type result;
        if (!(read_if<Index>(input, hash, result) || ...))
            throw wire_error("Unknown LuminPack JSON Union case hash.");
        return result;
    }

    template<class Item, class Output>
    static void write_head(Output& output)
    {
        if constexpr ((std::same_as<Output, basic_json_writer<json_encoding::utf8>> ||
            std::same_as<Output, basic_json_writer<json_encoding::utf16>>) &&
            requires { requires std::same_as<Item, union_case<Item::hash, typename Item::codec>>; })
        {
            using unit = typename Output::unit;
            constexpr auto encoding = std::same_as<unit, char> ? json_encoding::utf8 : json_encoding::utf16;
            constexpr auto& head = detail::json_union_head<encoding, Item::hash>;
            constexpr auto bytes = head.size() * sizeof(unit);
            if (bytes <= output.output_.remaining())
            {
                std::memcpy(output.output_.reserve(bytes).data(), head.data(), bytes);
                return;
            }
        }

        // Custom sinks keep the token calls. A short destination also needs
        // their original partial bytes and failure position.
        output.token('{');
        output.template write_property<detail::json_union_type_name>();
        output.write_number(Item::hash);
        output.token(',');
        output.template write_property<detail::json_union_value_name>();
    }

    template<std::size_t Index>
    static bool write_if(auto& output, const variant_type& value)
    {
        using item = std::tuple_element_t<Index, cases>;
        if (value.index() != Index)
            return false;
        write_head<item>(output);
        item::codec::write(output, std::get<Index>(value));
        output.token('}');
        return true;
    }

    template<std::size_t... Index>
    static bool write_case(auto& output, const variant_type& value, std::index_sequence<Index...>)
    {
        return (write_if<Index>(output, value) || ...);
    }
};

/// Reads one complete JSON document without allocating a generic syntax tree.
template<class Codec, json_encoding Encoding = json_encoding::utf16>
[[nodiscard]] typename Codec::value_type read_json_document(std::span<const std::byte> input, json_read_options options = {})
{
    detail::check_document_size(input.size(), options.max_input_bytes);
    basic_json_reader<Encoding> cursor(input, options);
    auto result = Codec::read(cursor);
    cursor.require_end();
    return result;
}

/// Writes a compact JSON document into caller-supplied storage.
template<class Codec, json_encoding Encoding = json_encoding::utf16>
[[nodiscard]] std::span<const std::byte> write_json_document(
    std::span<std::byte> output, const typename Codec::value_type& value)
{
    basic_json_writer<Encoding> cursor(output);
    Codec::write(cursor, value);
    return cursor.written();
}
}
