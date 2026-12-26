#pragma once

#include <luminpack/luminpack.h>
#include <algorithm>
#include <new>

namespace luminpack::detail
{
// Only the native model library uses these windows. Keep public document readers
// and writers in charge of cursor bounds, quotas, framing and fallback parsing.
struct native_transcode_access
{
    using json_input = basic_json_reader<json_encoding::utf8>;
    using json_output = basic_json_writer<json_encoding::utf8>;

    template<class Record>
    static bool read_marker(reader& input)
    {
        return Record::read_marker(input);
    }

    template<class T, class... Members>
    static consteval bool ordered_names()
    {
        return json_record_body<T, Members...>::template can_read_ordered_names<json_input>();
    }

    template<auto Name, bool First, std::integral T>
    static bool write_short_integer(json_output& output, T value)
    {
        using number = std::conditional_t<sizeof(T) <= 4, std::uint32_t, std::uint64_t>;
        const auto n = static_cast<number>(value);
        if (n >= 10000)
            return false;

        constexpr auto& head = json_property_head<json_encoding::utf8, Name, First ? '{' : ','>;
        static_assert(head.size() >= 4);
        const auto digits = short_width(n);
        const auto field = output.output_.reserve(head.size() + digits);
        // The property head covers any padding before the first digit.
        store_json_digit_quad<false>(field.data() + field.size() - 4, static_cast<unsigned>(n));
        std::memcpy(field.data(), head.data(), head.size());
        return true;
    }

    template<auto Name, bool First>
    static bool write_single(json_output& output, float value)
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
        const auto digits = short_width(whole);
        const auto fraction = tail == 0 ? 0u : 2u + (tail % 10 != 0);
        constexpr auto& head = json_property_head<json_encoding::utf8, Name, First ? '{' : ','>;
        const auto field = output.output_.reserve(head.size() + digits + fraction);
        auto* point = field.data() + head.size() + digits;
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

    template<auto Name, bool First>
    static void write_boolean(json_output& output, bool value)
    {
        constexpr auto& head = json_property_head<json_encoding::utf8, Name, First ? '{' : ','>;
        const auto field = output.output_.reserve(head.size() + (value ? 4 : 5));
        std::memcpy(field.data(), head.data(), head.size());
        if (value)
            std::memcpy(field.data() + head.size(), "true", 4);
        else
            std::memcpy(field.data() + head.size(), "false", 5);
    }

    template<std::uint32_t Hash>
    static void write_case(json_output& output)
    {
        static constexpr auto header = [] {
            constexpr auto& type = json_property_head<json_encoding::utf8, json_union_type_name, '{'>;
            constexpr auto& value = json_property_head<json_encoding::utf8, json_union_value_name>;
            constexpr auto width = [] {
                unsigned size = 1;
                for (auto number = Hash; number >= 10; number /= 10)
                    ++size;
                return size;
            }();
            std::array<char, type.size() + width + value.size()> result;
            std::copy(type.begin(), type.end(), result.begin());
            auto number = Hash;
            for (unsigned i = 0; i < width; ++i)
            {
                result[type.size() + width - i - 1] = static_cast<char>('0' + number % 10);
                number /= 10;
            }
            std::copy(value.begin(), value.end(), result.begin() + type.size() + width);
            return result;
        }();
        std::memcpy(output.output_.reserve(header.size()).data(), header.data(), header.size());
    }

    static bool read_boolean(json_input& input)
    {
        const auto tail = input.input_.subspan(input.position_);
        if (tail.size() >= 4 && std::memcmp(tail.data(), "true", 4) == 0)
        {
            input.position_ += 4;
            return true;
        }
        if (tail.size() >= 5 && std::memcmp(tail.data(), "false", 5) == 0)
        {
            input.position_ += 5;
            return false;
        }
        return input.read_bool();
    }

    template<std::integral T>
    static T read_integer(json_input& input)
    {
        if constexpr (sizeof(T) >= 4)
        {
            const auto tail = input.input_.subspan(input.position_);
            if (tail.size() >= 5)
            {
                const auto* start = reinterpret_cast<const unsigned char*>(tail.data());
                auto* cursor = start;
                const auto value = input.short_integer(cursor);
                if (value < 10000 && (*cursor == ',' || *cursor == '}'))
                {
                    input.position_ += static_cast<std::size_t>(cursor - start);
                    return static_cast<T>(value);
                }
            }
        }
        return input.read_number<T>();
    }

    // The binary collection count is already checked. Reserve the worst-case
    // UTF-8 window on a copy of the cursor, then commit the actual array length.
    static bool write_int32_array(reader& input, json_output& output, std::size_t count)
    {
        if (output.output_.remaining() < 2 || count > (output.output_.remaining() - 2) / 12)
            return false;
        const auto values = input.take(count * sizeof(std::int32_t));
        auto window = output.output_;
        auto* first = window.reserve(2 + count * 12).data();
        auto* next = first;
        *next++ = std::byte{'['};
        for (std::size_t i = 0; i < count; ++i)
        {
            if (i != 0)
                *next++ = std::byte{','};
            std::int32_t number;
            std::memcpy(&number, values.data() + i * sizeof(number), sizeof(number));
            if (number < 100000000)
            {
                next += format_json_integer<false>(next, number);
                continue;
            }

            const auto n = static_cast<std::uint32_t>(number);
            const auto high = n / 100000000u;
            const auto groups = n / 10000u;
            const auto digits = 9 + (high >= 10);
            const auto prefix = static_cast<std::uint16_t>(json_digit_pairs[high] >> (8 * (high < 10)));
            std::memcpy(next, &prefix, sizeof(prefix));
            store_json_digit_quad<false>(next + digits - 8, groups - high * 10000u);
            store_json_digit_quad<false>(next + digits - 4, n - groups * 10000u);
            next += digits;
        }
        *next++ = std::byte{']'};
        (void)output.output_.reserve(static_cast<std::size_t>(next - first));
        return true;
    }

    // Consume only a complete non-final element. The general reader checks
    // the final number, closing bracket and any shorter or signed tokens.
    static bool read_int32_prefix(json_input& input, writer& output)
    {
        const auto tail = input.input_.subspan(input.position_);
        if (tail.size() < 11 || tail.front() == std::byte{'0'})
            return false;
        std::uint64_t value;
        if (!json_input::eight_digits(tail.data(), value))
            return false;

        std::size_t width = 8;
        while (width < 10)
        {
            const auto digit = std::to_integer<unsigned>(tail[width]) - '0';
            if (digit > 9)
                break;
            value = value * 10 + digit;
            ++width;
        }
        if (tail[width] != std::byte{','} || value > std::numeric_limits<std::int32_t>::max())
            return false;
        output.write(static_cast<std::int32_t>(value));
        input.position_ += width + 1;
        return true;
    }

    static bool write_text(reader& input, json_output& output)
    {
        auto next = input;
        const auto header = next.read<std::int32_t>();
        if (header < 0 || (header & 1) == 0)
            return false;
        const auto length = static_cast<std::size_t>(header >> 1);
        const auto text = next.take(length);
        next.check_string_length(length);
        if (ascii_prefix(text) != length)
            return false;
        const auto field = output.output_.reserve(length + 2);
        field.front() = field.back() = std::byte{'"'};
        copy_ascii(field.data() + 1, text.data(), length);
        (void)input.take(sizeof(header) + length);
        return true;
    }

    static bool read_text(json_input& input, writer& output)
    {
        if (input.at(input.position_) != '"')
            return false;
        const auto tail = input.input_.subspan(input.position_ + 1);
        const auto length = ascii_prefix(tail);
        if (length == tail.size() || tail[length] != std::byte{'"'} ||
            length > static_cast<std::size_t>(std::numeric_limits<std::int32_t>::max()) / 2)
            return false;

        const auto field = output.reserve(length + sizeof(std::int32_t));
        const auto header = static_cast<std::int32_t>(2 * length + (length != 0));
        std::memcpy(field.data(), &header, sizeof(header));
        copy_ascii(field.data() + sizeof(header), tail.data(), length);
        input.position_ += length + 2;
        return true;
    }

    // Buckets and nodes share one bounded allocation. Map destruction
    // still runs every key and value destructor before releasing storage.
    struct dictionary_storage
    {
        alignas(64) std::array<std::byte, 8 * 1024> buffer;
        std::size_t used = 0;
    };

    template<class T>
    struct local_allocator
    {
        using value_type = T;
        dictionary_storage* storage = nullptr;

        local_allocator() noexcept = default;
        explicit local_allocator(dictionary_storage& source) noexcept : storage(&source) {}
        template<class U>
        local_allocator(const local_allocator<U>& other) noexcept : storage(other.storage) {}

        [[nodiscard]] T* allocate(std::size_t n) const
        {
            if (!storage || alignof(T) > alignof(dictionary_storage))
                throw std::bad_alloc();

            auto& [buffer, used] = *storage;
            // The base is 64-byte aligned. Round only the bounded offset
            // and check the count before multiplying by the node size.
            constexpr auto mask = alignof(T) - 1;
            const auto start = (used + mask) & ~mask;
            if (start > buffer.size() || n > (buffer.size() - start) / sizeof(T))
                throw std::bad_alloc();
            used = start + n * sizeof(T);
            return reinterpret_cast<T*>(buffer.data() + start);
        }

        void deallocate(T*, std::size_t) const noexcept {}

        template<class U>
        bool operator==(const local_allocator<U>& other) const noexcept { return storage == other.storage; }
    };

    // Only commit the cursor for a full object. A wide or signed token
    // restarts the normal writer in the same private window.
    template<class Map>
    static bool write_small_entries(json_output& output, const Map& entries)
    {
        if (entries.empty())
            return false;
        auto window = output.output_;
        char prefix = '{';
        for (const auto& [key, value] : entries)
        {
            const auto k = static_cast<std::uint64_t>(key);
            const auto v = static_cast<std::uint64_t>(value);
            if (k >= 10000 || v >= 10000)
                return false;
            const auto a = short_width(k);
            const auto b = short_width(v);
            auto* field = window.reserve(4 + a + b).data();
            // Write the digits from the end. Each following store covers
            // the leading zeroes of the previous pair or quad.
            store_json_digit_quad<false>(field + a + b, static_cast<unsigned>(v));
            field[3 + a] = std::byte{':'};
            field[2 + a] = std::byte{'"'};
            if (a <= 2)
                store_json_digit_pair<false>(field + a, static_cast<unsigned>(k));
            else
                store_json_digit_quad<false>(field + a - 2, static_cast<unsigned>(k));
            field[1] = std::byte{'"'};
            field[0] = static_cast<std::byte>(prefix);
            prefix = ',';
        }
        window.reserve(1).front() = std::byte{'}'};
        output.output_ = window;
        return true;
    }

    // Rebind only the allocator. Preserve the STL's insertion, reservation,
    // duplicate and traversal rules. Exhaustion retries the owning document.
    template<class Binary, class Json, class Input, class Output>
    static void dictionary(Input& input, Output& output)
    {
#if defined(_LIBCPP_VERSION) || defined(__GLIBCXX__)
        using original = typename Binary::dictionary_type;
        using allocator = local_allocator<typename original::value_type>;
        using map = std::unordered_map<typename original::key_type, typename original::mapped_type,
            typename original::hasher, typename original::key_equal, allocator>;
        dictionary_storage resource;
        std::optional<map> values(std::in_place, allocator(resource));
        if constexpr (std::same_as<Input, reader>)
        {
            Binary::read_map(input, values);
            if (values)
            {
                using item = typename original::mapped_type;
                if constexpr (Json::integer_keys && std::integral<item> && !std::same_as<item, bool>)
                {
                    if (write_small_entries(output, *values))
                        return;
                }
                Json::write_entries(output, *values);
            }
            else
                output.write_null();
        }
        else
        {
            Json::read_map(input, values);
            if (values)
                Binary::write_entries(output, *values);
            else
                output.template write<std::int32_t>(-1);
        }
#else
        // Keep the original map wherever allocator rebinding has not been
        // checked against the standard library's iteration order.
        if constexpr (std::same_as<Input, reader>)
            Json::write(output, Binary::read(input));
        else
            Binary::write(output, Json::read(input));
#endif
    }

private:
    static unsigned short_width(std::uint64_t value) noexcept
    {
        return 1u + (value >= 10) + (value >= 100) + (value >= 1000);
    }

    // Both windows are checked and the staging buffer cannot alias the source.
    static void copy_ascii(std::byte* destination, const std::byte* source, std::size_t size)
    {
        if constexpr (sizeof(void*) == 8)
        {
            if (size >= 8 && size <= 16)
            {
                std::memcpy(destination, source, 8);
                std::memcpy(destination + size - 8, source + size - 8, 8);
                return;
            }
        }
        std::memcpy(destination, source, size);
    }

    // Plain ASCII is identical in the compact Latin-1 payload and quoted
    // UTF-8. Stop at the first control byte, high bit, quote or backslash.
    static std::size_t ascii_prefix(std::span<const std::byte> bytes) noexcept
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
};
}
