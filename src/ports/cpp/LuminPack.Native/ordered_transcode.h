#pragma once

#include "transcode_tokens.h"

namespace luminpack::detail::ordered_transcode
{
using access = native_transcode_access;
using json_input = access::json_input;
using json_output = access::json_output;

struct miss {};

// This private plan exists only for a statically paired binary and JSON graph.
// Unknown codecs must never execute speculatively, including inside a collection.
struct unsupported
{
    static constexpr bool supported = false;
};

template<class Binary, class Json>
struct plan : unsupported {};

template<class Binary, class Json>
struct leaf
{
    static constexpr bool supported = std::same_as<typename Binary::value_type, typename Json::value_type>;

    static void to_json(reader& input, json_output& output)
    {
        Json::write(output, Binary::read(input));
    }

    static void to_binary(json_input& input, writer& output)
    {
        Binary::write(output, Json::read(input));
    }
};

template<scalar T>
requires (!std::same_as<T, char16_t>)
struct plan<scalar_codec<T>, json_codec<scalar_codec<T>>> : leaf<scalar_codec<T>, json_codec<scalar_codec<T>>> {};

template<class T>
requires std::is_enum_v<T> && (!std::same_as<std::underlying_type_t<T>, char16_t>)
struct plan<enum_codec<T>, json_codec<enum_codec<T>>> : leaf<enum_codec<T>, json_codec<enum_codec<T>>> {};

template<>
struct plan<boolean_codec, json_codec<boolean_codec>> : leaf<boolean_codec, json_codec<boolean_codec>> {};

using text = string_codec<string_profile::utf16_length>;

template<>
struct plan<text, json_codec<text>> : leaf<text, json_codec<text>>
{
    static void to_json(reader& input, json_output& output)
    {
        if (!access::write_text(input, output))
            leaf::to_json(input, output);
    }

    static void to_binary(json_input& input, writer& output)
    {
        if (!access::read_text(input, output))
            leaf::to_binary(input, output);
    }
};

// Keep the generated layout proof and the complete raw storage transfer.
// A missing or reordered field needs the owning JSON reader's name lookup.
template<class T, class Lookup, class... Members>
struct plan<raw_struct_codec<T>, json_lookup_record_body<T, Lookup, Members...>>
    : leaf<raw_struct_codec<T>, json_lookup_record_body<T, Lookup, Members...>>
{
    static constexpr bool supported = std::is_aggregate_v<T> && !std::is_union_v<T> &&
        sizeof(T) == sizeof...(Members) * sizeof(float) &&
        (single_field<Members>::supported && ...) && access::ordered_names<T, Members...>();

    static void to_binary(json_input& input, writer& output)
    {
        const auto scope = input.begin('{');
        T value{};
        if constexpr (integral_single_record::supported<T, Members...>)
        {
            if (integral_single_record::read<Members...>(input, value, std::index_sequence_for<Members...>{}))
            {
                raw_struct_codec<T>::write(output, value);
                return;
            }
        }
        const auto matched = [&]<std::size_t... I>(std::index_sequence<I...>) {
            return (Members::try_read_ordered(input, value, I == 0) && ...);
        }(std::index_sequence_for<Members...>{});
        if (!matched || !input.consume('}'))
            throw miss{};
        raw_struct_codec<T>::write(output, value);
    }
};

// A field may have more than one wire name. Two positional writes to
// the same storage would both observe the last value in an owning record.
template<auto Field>
inline constexpr char field_token{};

template<class T, class BinaryMember, class JsonMember>
struct member : unsupported {};

template<class T, auto Field, class Binary, bool Batch, json_name Name, class Json, json_name... Former>
struct member<T, record_member<Field, Binary, Batch>, json_record_member<Name, Field, Json, Former...>>
{
    using value = typename Binary::value_type;
    using binding = plan<Binary, Json>;
    static constexpr auto slot = &field_token<Field>;
    static constexpr bool supported = std::same_as<decltype(Field), value T::*> &&
        plain_json_property_name<Name> && binding::supported;

    template<bool First>
    static void to_json(reader& input, json_output& output)
    {
        if constexpr (std::same_as<Binary, boolean_codec>)
            access::write_boolean<Name, First>(output, Binary::read(input));
        else if constexpr (std::same_as<value, float>)
        {
            const auto number = Binary::read(input);
            if (short_single_field::write<Name, First>(output, number))
                return;
            write_head<First>(output);
            Json::write(output, number);
        }
        else if constexpr (std::integral<value> || std::is_enum_v<value>)
        {
            const auto number = Binary::read(input);
            if constexpr (std::is_enum_v<value>)
            {
                using numeric = std::underlying_type_t<value>;
                if (access::write_short_integer<Name, First>(output, static_cast<numeric>(number)))
                    return;
            }
            else if (access::write_short_integer<Name, First>(output, number))
                return;
            write_head<First>(output);
            Json::write(output, number);
        }
        else
        {
            write_head<First>(output);
            binding::to_json(input, output);
        }
    }

    template<bool First>
    static void to_binary(json_input& input, writer& output)
    {
        if (!input.try_read_ordered_property<Name>(First))
            throw miss{};
        if constexpr (std::same_as<Binary, boolean_codec>)
            Binary::write(output, access::read_boolean(input));
        else if constexpr (std::integral<value>)
            Binary::write(output, access::read_integer<value>(input));
        else if constexpr (std::is_enum_v<value>)
            Binary::write(output, static_cast<value>(access::read_integer<std::underlying_type_t<value>>(input)));
        else
            binding::to_binary(input, output);
    }

private:
    template<bool First>
    static void write_head(json_output& output)
    {
        if constexpr (First)
            output.write_opening_property<Name>();
        else
            output.write_ordered_property<Name>(false);
    }
};

template<class T, class BinaryMember, json_name Name, auto Field, class Json, json_name... Former>
struct member<T, BinaryMember, generated_json_integer_member<Name, Field, Json, Former...>>
    : member<T, BinaryMember, json_record_member<Name, Field, Json, Former...>> {};

template<class T, class... Binary, class Lookup, class... Json>
struct plan<record_payload_codec<T, Binary...>, json_lookup_record_body<T, Lookup, Json...>>
{
    static constexpr bool supported = [] {
        if constexpr (sizeof...(Binary) != sizeof...(Json) || std::same_as<Lookup, void> ||
            !std::is_aggregate_v<T> || std::is_union_v<T>)
            return false;
        else if constexpr (!(member<T, Binary, Json>::supported && ...))
            return false;
        else
        {
            constexpr std::array<const char*, sizeof...(Binary)> slots{member<T, Binary, Json>::slot...};
            for (std::size_t i = 1; i < slots.size(); ++i)
                for (std::size_t j = 0; j < i; ++j)
                    if (slots[i] == slots[j])
                        return false;
            return access::ordered_names<T, Json...>();
        }
    }();

    static void to_json(reader& input, json_output& output)
    {
        if (record_payload_codec<T, Binary...>::minimum_size > input.remaining())
            truncated_input();
        [&]<std::size_t... I>(std::index_sequence<I...>) {
            (member<T, Binary, Json>::template to_json<I == 0>(input, output), ...);
        }(std::index_sequence_for<Binary...>{});
        output.token('}');
    }

    static void to_binary(json_input& input, writer& output)
    {
        const auto scope = input.begin('{');
        [&]<std::size_t... I>(std::index_sequence<I...>) {
            (member<T, Binary, Json>::template to_binary<I == 0>(input, output), ...);
        }(std::index_sequence_for<Binary...>{});
        if (!input.consume('}'))
            throw miss{};
    }
};

template<class T, class... Fields, class Body>
struct plan<record_codec<T, Fields...>, json_optional_codec<Body>>
{
    using record = record_codec<T, Fields...>;
    using payload = plan<typename record::payload, Body>;
    static constexpr bool supported = payload::supported;

    static void to_json(reader& input, json_output& output)
    {
        if (access::read_marker<record>(input))
            payload::to_json(input, output);
        else
            output.write_null();
    }

    static void to_binary(json_input& input, writer& output)
    {
        if (input.consume_null())
        {
            output.write<std::uint8_t>(255);
            return;
        }
        static_assert(sizeof...(Fields) <= 249);
        output.write<std::uint8_t>(static_cast<std::uint8_t>(sizeof...(Fields)));
        payload::to_binary(input, output);
    }
};

template<class Binary, class Json>
struct plan<list_codec<Binary>, json_list_codec<Json>>
{
    using item = plan<Binary, Json>;
    static constexpr bool supported = item::supported;

    static void to_json(reader& input, json_output& output)
    {
        const auto count = input.read_collection_count(Binary::minimum_size);
        if (!count)
        {
            output.write_null();
            return;
        }

        if constexpr (std::same_as<Binary, scalar_codec<std::int32_t>>)
            if (access::write_int32_array(input, output, *count))
                return;
        output.token('[');
        for (std::size_t i = 0; i < *count; ++i)
        {
            if (i != 0)
                output.token(',');
            item::to_json(input, output);
        }
        output.token(']');
    }

    static void to_binary(json_input& input, writer& output)
    {
        if (input.consume_null())
        {
            output.write<std::int32_t>(-1);
            return;
        }
        const auto scope = input.begin('[');
        const auto header = output.reserve(sizeof(std::int32_t));
        std::size_t count = 0;
        if (!input.consume(']'))
        {
            if constexpr (std::same_as<Binary, scalar_codec<std::int32_t>> && sizeof(void*) == 8)
                while (access::read_int32_prefix(input, output))
                    ++count;
            do
            {
                item::to_binary(input, output);
                ++count;
            }
            while (input.consume(','));
            input.expect(']');
        }
        store_count(header, collection_count(count));
    }
};

template<class... Binary, class... Json>
struct plan<union_codec<Binary...>, json_union_codec<Json...>>
{
    template<class B, class J>
    using payload = plan<typename B::codec, typename J::codec>;

    static constexpr bool supported = [] {
        if constexpr (sizeof...(Binary) != sizeof...(Json))
            return false;
        else
            return ((std::same_as<Binary, union_case<Binary::hash, typename Binary::codec>> &&
                std::same_as<Json, union_case<Json::hash, typename Json::codec>> &&
                Binary::hash == Json::hash && !nullable_union_case<typename Binary::codec> &&
                !nullable_union_case<typename Json::codec> && payload<Binary, Json>::supported) && ...);
    }();

    static void to_json(reader& input, json_output& output)
    {
        const auto hash = input.read<std::uint32_t>();
        if (hash == 0)
        {
            output.write_null();
            return;
        }
        if (!(write_case<Binary, Json>(hash, input, output) || ...))
            throw miss{};
    }

    static void to_binary(json_input& input, writer& output)
    {
        if (input.consume_null())
        {
            output.write<std::uint32_t>(0);
            return;
        }
        const auto scope = input.begin('{');
        if (!input.try_read_ordered_property<json_union_type_name>(true))
            throw miss{};
        const auto hash = input.read_number<std::uint32_t>();
        if (!input.try_read_ordered_property<json_union_value_name>(false) ||
            !(read_case<Binary, Json>(hash, input, output) || ...))
            throw miss{};
        input.expect('}');
    }

private:
    template<class B, class J>
    static bool write_case(std::uint32_t hash, reader& input, json_output& output)
    {
        if (hash != B::hash)
            return false;
        access::write_case<B::hash>(output);
        payload<B, J>::to_json(input, output);
        output.token('}');
        return true;
    }

    template<class B, class J>
    static bool read_case(std::uint32_t hash, json_input& input, writer& output)
    {
        if (hash != B::hash)
            return false;
        output.write<std::uint32_t>(hash);
        payload<B, J>::to_binary(input, output);
        return true;
    }
};

// Restrict the temporary map to the built-in hash and equality policies.
// Nested values use the ordinary codecs, including closed Union dispatch.
template<class BK, class BV, class JK, class JV>
struct plan<dictionary_codec<BK, BV>, json_dictionary_codec<JK, JV>>
{
    using binary = dictionary_codec<BK, BV>;
    using json = json_dictionary_codec<JK, JV>;
    static constexpr bool supported = std::same_as<typename binary::value_type, typename json::value_type> &&
        ((json::integer_keys && plan<BK, JK>::supported) ||
            (std::same_as<BK, required_codec<text>> && std::same_as<JK, json_string_codec>)) &&
        plan<BV, JV>::supported;

    static void to_json(reader& input, json_output& output)
    {
        access::dictionary<binary, json>(input, output);
    }

    static void to_binary(json_input& input, writer& output)
    {
        if (input.peek() == '[')
            throw miss{};
        access::dictionary<binary, json>(input, output);
    }
};

inline constexpr std::size_t capacity = 48 * 1024;

// Stage the entire result before touching the destination, even when the input
// aliases it. Any miss retries the owning path with its original error behavior.
template<class Binary, class Json, bool RequireComplete>
bool try_convert(std::span<const std::byte> input, std::span<std::byte> output, bool from_json,
    reader_limits limits, json_read_options options, std::size_t& written)
{
    using root = plan<Binary, Json>;
    if constexpr (!root::supported || !requires { typename root::record; })
        return false;
    else
    {
        if (input.empty() || input.size() > capacity || output.empty())
            return false;

        // Keep each cursor's length and position together. A split paired
        // load across a page boundary is costly on some ARM64 cores.
        alignas(64) std::array<std::byte, capacity> buffer;
        const auto target = std::span(buffer).first(std::min(capacity, output.size()));
        std::span<const std::byte> result;
        try
        {
            if (from_json)
            {
                check_document_size(input.size(), options.max_input_bytes);
                if (!((input.front() == std::byte{'{'} && input.back() == std::byte{'}'}) ||
                    (input.size() == 4 && std::memcmp(input.data(), "null", 4) == 0)))
                    return false;
                alignas(64) json_input source(input, options);
                alignas(64) writer destination(target);
                root::to_binary(source, destination);
                source.require_end();
                result = destination.written();
            }
            else
            {
                check_document_size(input.size(), limits.max_input_bytes);
                alignas(64) reader source(input, limits);
                alignas(64) json_output destination(target);
                root::to_json(source, destination);
                if constexpr (RequireComplete)
                    source.require_end();
                result = destination.written();
            }
        }
        catch (const miss&) { return false; }
        catch (const wire_error&) { return false; }
        catch (const std::length_error&) { return false; }
        catch (const std::invalid_argument&) { return false; }
        catch (const std::bad_alloc&) { return false; }

        std::memcpy(output.data(), result.data(), result.size());
        written = result.size();
        return true;
    }
}
}
