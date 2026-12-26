#pragma once

#include <memory>
#include <tuple>
#include <variant>

// Included by luminpack.h after the cursor and closed codec declarations.
namespace luminpack
{
/// Binds a DTO field to the codec selected by its .NET wire contract.
/// The generator enables batching for eligible fields in its own DTO layouts.
template<auto Field, class Codec, bool AllowBatch = false>
struct record_member
{
    static constexpr auto minimum_size = Codec::minimum_size;

    template<class... Context>
    static void read(reader& input, auto& object, Context&... context)
    {
        object.*Field = detail::read_codec<Codec>(input, context...);
    }

    template<class... Context>
    static void write(writer& output, const auto& object, Context&... context)
    {
        detail::write_codec<Codec>(output, object.*Field, context...);
    }
};

namespace detail
{
template<class T, class Member>
struct record_read_field
{
    static constexpr std::size_t width = 0;
    static constexpr bool has_dictionary = false;

    static void read_member(reader& input, T& value, auto&... context) { Member::read(input, value, context...); }
};

template<class T, auto Field, class Codec, bool AllowBatch>
struct record_read_field<T, record_member<Field, Codec, AllowBatch>>
{
    using field_type = std::remove_reference_t<decltype(std::declval<T&>().*Field)>;
    static constexpr bool boolean = std::same_as<Codec, boolean_codec>;
    static constexpr bool has_dictionary = dictionary_member_codec<Codec>;
    static constexpr std::size_t width = []
    {
        if constexpr (AllowBatch && (contiguous_codec<Codec> || boolean))
        {
            if constexpr (std::same_as<field_type, typename Codec::value_type> &&
                (boolean || Codec::minimum_size == sizeof(field_type)))
                return Codec::minimum_size;
        }
        return std::size_t{0};
    }();
    static constexpr bool copy_representation = []
    {
        if constexpr (!boolean)
            return width == sizeof(field_type);
        else if constexpr (sizeof(field_type) == 1)
            return std::bit_cast<std::byte>(field_type{false}) == std::byte{0} &&
                std::bit_cast<std::byte>(field_type{true}) == std::byte{1};
        else
            return false;
    }();

    static void read_member(reader& input, T& value, auto&... context)
    {
        auto& destination = value.*Field;
        if constexpr (has_dictionary)
        {
            if constexpr (std::same_as<decltype(destination), typename Codec::value_type&>)
            {
                // Fill a fresh slot directly. An initialized dictionary keeps replacement semantics.
                if (!destination)
                {
                    Codec::read_into(input, destination, context...);
                    return;
                }
            }
        }
        record_member<Field, Codec, AllowBatch>::read(input, value, context...);
    }

    static const std::byte* address(const T& value) noexcept
    {
        return reinterpret_cast<const std::byte*>(std::addressof(value.*Field));
    }

    static void validate(const std::byte* source)
    {
        if constexpr (boolean)
            if (std::to_integer<unsigned>(*source) > 1)
                throw wire_error("Invalid LuminPack Boolean.");
    }

    static void read(const std::byte* source, T& value)
    {
        if constexpr (boolean)
        {
            validate(source);
            value.*Field = *source != std::byte{0};
        }
        else
            std::memcpy(std::addressof(value.*Field), source, width);
    }

    static void write(std::byte* destination, const T& value) noexcept
    {
        if constexpr (boolean)
            *destination = static_cast<std::byte>(value.*Field ? 1 : 0);
        else if constexpr (scalar<field_type> || std::is_enum_v<field_type>)
        {
            const auto stored = value.*Field;
            std::memcpy(destination, &stored, width);
        }
        else
            std::memmove(destination, address(value), width);
    }
};
}

/// The ordered fields following an existing framing boundary, such as a generated Union tag.
template<class T, class... Members>
struct record_payload_codec
{
    using value_type = T;
    static constexpr auto minimum_size = (std::size_t{0} + ... + Members::minimum_size);

    template<class... Context>
    static T read(reader& input, Context&... context)
    {
        return read_value<T>(input, context...);
    }

    template<class... Context>
    static void write(writer& output, const T& value, Context&... context)
    {
        writer next = output;
        auto transaction = detail::version_transaction(context...);
        if constexpr (has_batch)
            transfer_fields(next, value, std::index_sequence_for<Members...>{}, context...);
        else
            (Members::write(next, value, context...), ...);
        output = next;
        transaction.commit();
    }

private:
    template<class, std::size_t, class...>
    friend struct counted_record_codec;
    template<class...>
    friend struct union_codec;

    using members = std::tuple<Members...>;
    template<std::size_t Index>
    using field = detail::record_read_field<T, std::tuple_element_t<Index, members>>;

    // Construct an ordinary aggregate in its optional to avoid moving its dictionaries into the result.
    static constexpr bool read_owned = std::is_aggregate_v<T> && !std::is_union_v<T> &&
        std::is_default_constructible_v<T> && (detail::record_read_field<T, Members>::has_dictionary || ...);

public:
    /// Decodes a newly constructed field or Union case in its final storage.
    template<class... Context>
    static void read_fresh_payload(reader& input, T& value, Context&... context)
    {
        reader next = input;
        auto transaction = detail::version_transaction(context...);
        if (minimum_size > next.remaining())
            detail::truncated_input();
        if constexpr (has_batch)
            transfer_fields(next, value, std::index_sequence_for<Members...>{}, context...);
        else
            (detail::record_read_field<T, Members>::read_member(next, value, context...), ...);
        input = next;
        transaction.commit();
    }

private:
    template<class Result, class... Context>
    static Result read_value(reader& input, Context&... context)
    {
        auto result = []
        {
            if constexpr (std::same_as<Result, T>)
                return T{};
            else
                return Result(std::in_place);
        }();
        T& value = [&]() -> T&
        {
            if constexpr (std::same_as<Result, T>)
                return result;
            else
                return *result;
        }();
        read_fresh_payload(input, value, context...);
        return result;
    }

    static constexpr std::array widths{detail::record_read_field<T, Members>::width..., std::size_t{0}};
    static constexpr bool has_batch = []
    {
        for (std::size_t index = 1; index < sizeof...(Members); ++index)
            if (widths[index - 1] != 0 && widths[index] != 0)
                return true;
        return false;
    }();
    static constexpr auto offsets = []
    {
        std::array<std::size_t, widths.size()> result{};
        for (std::size_t index = 1; index < result.size(); ++index)
            result[index] = result[index - 1] + widths[index - 1];
        return result;
    }();

    static constexpr std::size_t fixed_width = has_batch && ((detail::record_read_field<T, Members>::width != 0) && ...)
        ? offsets.back() : 0;

    template<std::size_t First, std::size_t Width, class Value, std::size_t... Indices>
    static auto contiguous_fields(Value& value, std::index_sequence<Indices...>) noexcept
    {
        using pointer = std::conditional_t<std::is_const_v<Value>, const std::byte*, std::byte*>;
        // Copy only when the actual member addresses match the serialized offsets and widths.
        if constexpr (sizeof(void*) == 8 && Width <= sizeof(T) &&
            (field<First + Indices>::copy_representation && ...))
        {
            auto bytes = [&]
            {
                if constexpr (std::is_const_v<Value>)
                    return std::as_bytes(std::span(&value, 1));
                else
                    return std::as_writable_bytes(std::span(&value, 1));
            }();
            const auto offset = reinterpret_cast<std::uintptr_t>(field<First>::address(value)) -
                reinterpret_cast<std::uintptr_t>(bytes.data());
            if (offset <= bytes.size() - Width &&
                ((field<First + Indices>::address(value) ==
                    bytes.data() + offset + (offsets[First + Indices] - offsets[First])) && ...))
                return bytes.data() + offset;
        }
        return pointer{};
    }

    template<std::size_t First, std::size_t Width, std::size_t... Indices>
    static void transfer_batch(reader& input, T& value, std::index_sequence<Indices...> indices)
    {
        const auto* source = input.take(Width).data();
        if (auto* destination = contiguous_fields<First, Width>(value, indices))
        {
            (field<First + Indices>::validate(source + (offsets[First + Indices] - offsets[First])), ...);
            std::memcpy(destination, source, Width);
            return;
        }
        (field<First + Indices>::read(source + (offsets[First + Indices] - offsets[First]), value), ...);
    }

    template<std::size_t First, std::size_t Width, std::size_t... Indices>
    static void write_reserved(std::byte* destination, const T& value, std::index_sequence<Indices...> indices) noexcept
    {
        if (const auto* source = contiguous_fields<First, Width>(value, indices))
        {
            std::memmove(destination, source, Width);
            return;
        }
        (field<First + Indices>::write(destination + (offsets[First + Indices] - offsets[First]), value), ...);
    }

    template<std::size_t First, std::size_t Width, std::size_t... Indices>
    static void transfer_batch(writer& output, const T& value, std::index_sequence<Indices...> indices)
    {
        write_reserved<First, Width>(output.reserve(Width).data(), value, indices);
    }

    template<std::size_t First, class Cursor, class Value, class... Context>
    static void transfer_field_or_batch(Cursor& cursor, Value& value, Context&... context)
    {
        if constexpr (First == 0 || widths[First] == 0 || widths[First - 1] == 0)
        {
            constexpr auto end = []
            {
                auto last = First;
                while (widths[last] != 0)
                    ++last;
                return last;
            }();
            if constexpr (end > First + 1)
            {
                constexpr auto width = offsets[end] - offsets[First];
                transfer_batch<First, width>(cursor, value, std::make_index_sequence<end - First>{});
            }
            else if constexpr (std::same_as<Cursor, reader>)
                field<First>::read_member(cursor, value, context...);
            else
                std::tuple_element_t<First, members>::write(cursor, value, context...);
        }
    }

    template<std::size_t... Indices, class Cursor, class Value, class... Context>
    static void transfer_fields(Cursor& cursor, Value& value, std::index_sequence<Indices...>, Context&... context)
    {
        (transfer_field_or_batch<Indices>(cursor, value, context...), ...);
    }
};

/// Validates the non-null List<T> body appended after ordinary positional members.
template<class Codec>
struct collection_base_binary
{
    using value_type = typename Codec::value_type;
    static constexpr auto minimum_size = Codec::minimum_size;

    static value_type read(reader& input, auto&... context)
    {
        auto value = detail::read_codec<Codec>(input, context...);
        if (!value) throw wire_error("Null LuminPack collection base.");
        return value;
    }

    static void write(writer& output, const value_type& value, auto&... context)
    {
        if (!value) throw wire_error("Null LuminPack collection base.");
        detail::write_codec<Codec>(output, value, context...);
    }
};

/// An ordinary positional DTO. Field codecs are supplied in .NET member order.
template<class T, std::size_t Count, class... Members>
struct counted_record_codec
{
    using value_type = std::optional<T>;
    using payload = record_payload_codec<T, Members...>;
    static constexpr std::size_t minimum_size = 1;
    static_assert(Count <= 249);

    template<class... Context>
    static value_type read(reader& input, Context&... context)
    {
        reader next = input;
        if (!read_marker(next))
        {
            input = next;
            return std::nullopt;
        }
        if constexpr (payload::read_owned)
        {
            auto result = payload::template read_value<value_type>(next, context...);
            input = next;
            return result;
        }
        else
        {
            auto result = payload::read(next, context...);
            input = next;
            return result;
        }
    }

    template<class... Context>
    static void write(writer& output, const value_type& value, Context&... context)
    {
        if (value)
            write_body(output, *value, context...);
        else
            write_object_header(output, std::nullopt);
    }

private:
    friend struct detail::native_transcode_access;

    static bool read_marker(reader& input)
    {
        const auto count = input.read<std::uint8_t>();
        if (count == Count)
            return true;
        if (count == 255)
            return false;
        if (count >= 250)
            throw wire_error("Invalid LuminPack positional object marker.");
        throw wire_error("LuminPack positional member count does not match the codec.");
    }

public:
    /// Populates an already registered shell after reading its complete positional body.
    template<class... Context>
    static void read_into(reader& input, T& destination, Context&... context)
    {
        reader next = input;
        auto transaction = detail::version_transaction(context...);
        auto value = read(next, context...);
        if (!value)
            throw wire_error("A LuminPack reference definition must contain a non-null record.");
        destination = std::move(*value);
        input = next;
        transaction.commit();
    }

    /// Writes the complete positional record body, including its ordinary member-count marker.
    template<class... Context>
    static void write_body(writer& output, const T& value, Context&... context)
    {
        if constexpr (payload::fixed_width != 0)
        {
            auto bytes = output.reserve(1 + payload::fixed_width);
            bytes.front() = static_cast<std::byte>(Count);
            payload::template write_reserved<0, payload::fixed_width>(bytes.data() + 1, value,
                std::index_sequence_for<Members...>{});
        }
        else
        {
            writer next = output;
            next.write<std::uint8_t>(Count);
            payload::write(next, value, context...);
            output = next;
        }
    }
};

template<class T, class... Members>
struct record_codec : counted_record_codec<T, sizeof...(Members), Members...> {};

/// Adapts app-owned methods that implement both sides of a GeneratorType.Custom contract.
template<class T, auto Read, auto Write, std::size_t MinimumSize = 0>
struct custom_codec
{
    using value_type = T;
    static constexpr auto minimum_size = MinimumSize;

    static T read(reader& input) { return Read(input); }
    static void write(writer& output, const T& value) { Write(output, value); }
};

/// Hashes the UTF-8 canonical case name emitted by the .NET generator.
[[nodiscard]] constexpr std::uint32_t union_name_hash(std::string_view name) noexcept
{
    auto hash = std::uint32_t{2166136261u};
    for (const auto character : name)
        hash = (hash ^ static_cast<unsigned char>(character)) * 16777619u;
    return hash;
}

/// A known Next-generated Union case. Payload supplies the case's own body framing.
template<std::uint32_t Hash, class Payload>
struct union_case
{
    static constexpr auto hash = Hash;
    using codec = Payload;
    using value_type = typename codec::value_type;
};

namespace detail
{
template<class Codec>
inline constexpr bool nullable_union_case = [] {
    if constexpr (requires { Codec::nullable_union_case; })
        return Codec::nullable_union_case;
    else
        return false;
}();

template<class T>
inline constexpr bool record_payload = false;

template<class T, class... Members>
inline constexpr bool record_payload<record_payload_codec<T, Members...>> = true;
}

/// Static binary dispatch for a closed Next class or interface Union.
template<class... Cases>
struct union_codec
{
    using variant_type = std::variant<typename Cases::value_type...>;
    using value_type = std::optional<variant_type>;
    static constexpr auto minimum_size = sizeof(std::uint32_t);

    template<class... Context>
    static value_type read(reader& input, Context&... context)
    {
        value_type result;
        read_fresh_union(input, result, context...);
        return result;
    }

    /// Constructs the selected case directly in an empty destination slot.
    template<class... Context>
    static void read_fresh_union(reader& input, value_type& result, Context&... context)
    {
        reader next = input;
        const auto hash = next.read<std::uint32_t>();
        if (hash != 0)
        {
            auto transaction = detail::version_transaction(context...);
            read_case(result, hash, next, indices{}, context...);
            transaction.commit();
        }
        else result.reset();
        input = next;
    }

    template<class... Context>
    static void write(writer& output, const value_type& value, Context&... context)
    {
        if (!value)
        {
            output.write<std::uint32_t>(0);
            return;
        }

        auto transaction = detail::version_transaction(context...);
        if constexpr ((fixed_case<typename Cases::codec>() && ...))
        {
            if (try_write_fixed(output, *value, indices{}))
            {
                transaction.commit();
                return;
            }
        }
        writer next = output;
        if (!write_case(next, *value, indices{}, context...))
            throw std::invalid_argument("LuminPack Union does not have an active case.");
        output = next;
        transaction.commit();
    }

private:
    using cases = std::tuple<Cases...>;
    using indices = std::index_sequence_for<Cases...>;

    template<class Codec>
    static consteval bool fixed_case()
    {
        if constexpr (detail::record_payload<Codec>)
            return Codec::fixed_width != 0;
        return false;
    }

    template<std::size_t Index>
    static void store_case(std::byte* destination, const variant_type& value) noexcept
    {
        using item = std::tuple_element_t<Index, cases>;
        using codec = typename item::codec;
        const auto& payload = std::get<Index>(value);
        std::memcpy(destination, &item::hash, sizeof(item::hash));
        codec::template write_reserved<0, codec::fixed_width>(destination + sizeof(item::hash), payload,
            std::make_index_sequence<std::tuple_size_v<typename codec::members>>{});
    }

    // Only raw field batches qualify. A short window keeps the original prefix and exception behavior.
    template<std::size_t... Index>
    static bool try_write_fixed(writer& output, const variant_type& value, std::index_sequence<Index...>)
    {
        const auto selected = value.index();
        constexpr auto maximum = std::max({(sizeof(Cases::hash) + Cases::codec::fixed_width)...});
        if (selected >= sizeof...(Cases) || maximum > output.remaining())
            return false;
        return ((selected == Index && (store_case<Index>(
            output.reserve(sizeof(Cases::hash) + Cases::codec::fixed_width).data(), value), true)) || ...);
    }

    static consteval bool valid_tags()
    {
        constexpr std::array tags{Cases::hash...};
        for (std::size_t index = 0; index < tags.size(); ++index)
        {
            if (tags[index] == 0 || tags[index] == 0xffffffffu)
                return false;
            for (std::size_t previous = 0; previous < index; ++previous)
            {
                if (tags[index] == tags[previous])
                    return false;
            }
        }
        return true;
    }

    static_assert(valid_tags(), "LuminPack Union hashes must be unique and outside the reserved markers.");

    template<std::size_t Index, class... Context>
    static bool read_if(value_type& result, std::uint32_t hash, reader& input, Context&... context)
    {
        using item = std::tuple_element_t<Index, cases>;
        if (hash != item::hash)
            return false;
        using codec = typename item::codec;
        if constexpr (detail::nullable_union_case<codec>)
        {
            if (auto value = codec::read_union_case(input, context...))
                result.emplace(std::in_place_index<Index>, std::move(*value));
        }
        else if constexpr (std::is_aggregate_v<typename codec::value_type> &&
            std::is_nothrow_default_constructible_v<typename codec::value_type> &&
            requires(typename codec::value_type& value) { codec::read_fresh_payload(input, value, context...); })
        {
            auto& selected = result.emplace(std::in_place_index<Index>);
            codec::read_fresh_payload(input, std::get<Index>(selected), context...);
        }
        else
            result.emplace(std::in_place_index<Index>, detail::read_codec<codec>(input, context...));
        return true;
    }

    template<std::size_t... Index, class... Context>
    static void read_case(value_type& result, std::uint32_t hash, reader& input, std::index_sequence<Index...>, Context&... context)
    {
        if (!(read_if<Index>(result, hash, input, context...) || ...))
            throw wire_error("Unknown LuminPack Union case hash.");
    }

    template<std::size_t Index, class... Context>
    static bool write_if(writer& output, const variant_type& value, Context&... context)
    {
        using item = std::tuple_element_t<Index, cases>;
        if (value.index() != Index)
            return false;
        output.write(item::hash);
        detail::write_codec<typename item::codec>(output, std::get<Index>(value), context...);
        return true;
    }

    template<std::size_t... Index, class... Context>
    static bool write_case(writer& output, const variant_type& value, std::index_sequence<Index...>, Context&... context)
    {
        return (write_if<Index>(output, value, context...) || ...);
    }
};
}
