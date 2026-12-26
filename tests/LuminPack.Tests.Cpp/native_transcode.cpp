#include "ordered_transcode.h"

#include <algorithm>
#include <limits>
#include <stdexcept>
#include <string>
#include <vector>

namespace
{
using namespace luminpack;
namespace ordered = detail::ordered_transcode;
using integer = scalar_codec<std::int32_t>;
using text = string_codec<>;
using numbers = list_codec<integer>;
using scores = dictionary_codec<required_codec<text>, integer>;
using json_scores = json_dictionary_codec<json_string_codec, json_codec<integer>>;
using levels = dictionary_codec<integer, scalar_codec<std::int64_t>>;
using json_levels = json_dictionary_codec<json_codec<integer>, json_codec<scalar_codec<std::int64_t>>>;
struct lookup {};

struct point
{
    float x{};
    float y{};
};
using json_point = json_lookup_record_body<point, lookup,
    json_record_member<u"x", &point::x, json_codec<scalar_codec<float>>>,
    json_record_member<u"y", &point::y, json_codec<scalar_codec<float>>>>;

struct item
{
    std::int32_t id{};
    bool active{};
};
using body = record_payload_codec<item,
    record_member<&item::id, integer, true>, record_member<&item::active, boolean_codec, true>>;
using id = detail::generated_json_integer_member<u"itemId", &item::id, json_codec<integer>, u"oldId">;
using flag = json_record_member<u"active", &item::active, json_codec<boolean_codec>>;
using json_body = json_lookup_record_body<item, lookup, id, flag>;
using choice = union_codec<union_case<123, body>>;
using json_choice = json_union_codec<union_case<123, json_body>>;

struct model
{
    std::int8_t code{};
    std::uint64_t total{};
    float rate{};
    text::value_type label;
    numbers::value_type values;
    scores::value_type data;
    levels::value_type ranks;
    point position;
    choice::value_type entry;
};

using binary = record_codec<model,
    record_member<&model::code, scalar_codec<std::int8_t>>,
    record_member<&model::total, scalar_codec<std::uint64_t>>,
    record_member<&model::rate, scalar_codec<float>>,
    record_member<&model::label, text>,
    record_member<&model::values, numbers>,
    record_member<&model::data, scores>,
    record_member<&model::ranks, levels>,
    record_member<&model::position, raw_struct_codec<point>>,
    record_member<&model::entry, choice>>;
using json = json_optional_codec<json_lookup_record_body<model, lookup,
    json_record_member<u"code", &model::code, json_codec<scalar_codec<std::int8_t>>>,
    json_record_member<u"total", &model::total, json_codec<scalar_codec<std::uint64_t>>>,
    json_record_member<u"rate", &model::rate, json_codec<scalar_codec<float>>>,
    json_record_member<u"label", &model::label, json_codec<text>>,
    json_record_member<u"values", &model::values, json_list_codec<json_codec<integer>>>,
    json_record_member<u"data", &model::data, json_scores>,
    json_record_member<u"ranks", &model::ranks, json_levels>,
    json_record_member<u"position", &model::position, json_point>,
    json_record_member<u"entry", &model::entry, json_choice>>>;

struct custom : integer {};
using conflicting = json_record_member<u"itemId", &item::id, json_codec<integer>, u"active">;
// Distinct names and batching policies still refer to the same destination.
using repeated = record_codec<item, record_member<&item::id, integer, false>, record_member<&item::id, integer, true>>;
using second_id = json_record_member<u"secondId", &item::id, json_codec<integer>>;
using repeated_json = json_optional_codec<json_lookup_record_body<item, lookup, id, second_id>>;
static_assert(!ordered::plan<repeated, repeated_json>::supported);
static_assert(ordered::plan<binary, json>::supported);
static_assert(!ordered::plan<custom, json_codec<integer>>::supported);
static_assert(!ordered::plan<list_codec<custom>, json_list_codec<json_codec<integer>>>::supported);
static_assert(!ordered::plan<body, json_lookup_record_body<item, lookup, id>>::supported);
static_assert(!ordered::plan<body, json_lookup_record_body<item, lookup, flag, id>>::supported);
static_assert(!ordered::plan<body, json_lookup_record_body<item, lookup, conflicting, flag>>::supported);
static_assert(!ordered::plan<choice, json_union_codec<union_case<321, json_body>>>::supported);
static_assert(!ordered::plan<choice, json_union_codec<union_case<123, json_version_union_payload<json_body>>>>::supported);
static_assert(!ordered::plan<counted_record_codec<item, 3, record_member<&item::id, integer>>,
    json_optional_codec<json_lookup_record_body<item, lookup, id>>>::supported);

using view = std::span<const std::byte>;
using bytes = std::vector<std::byte>;
constexpr auto guard = std::byte{0x5a};

void require(bool ok)
{
    if (!ok)
        throw std::runtime_error("Native conversion disagrees with the owning document codec.");
}

bytes encode(const binary::value_type& value, bool as_json)
{
    bytes result(ordered::capacity * 3);
    const auto written = as_json ? write_json_document<json, json_encoding::utf8>(result, value)
                                 : write_binary_document<binary>(result, value);
    result.resize(written.size());
    return result;
}

view as_bytes(std::string_view source)
{
    return std::as_bytes(std::span(source));
}

// A failed attempt must leave both the caller's buffer and its original length untouched.
void retry(view input, bool from_json, reader_limits limits = {}, json_read_options options = {},
    std::size_t available = ordered::capacity + 1)
{
    bytes output(available + 2, guard);
    std::size_t written = 42;
    require(!ordered::try_convert<binary, json, true>(
        input, std::span(output).subspan(1, available), from_json, limits, options, written));
    require(written == 42 && std::ranges::all_of(output, [](auto b) { return b == guard; }));
}

template<bool Complete = true>
void compare(view input, bool from_json)
{
    const auto expected = from_json ?
        encode(read_json_document<json, json_encoding::utf8>(input), false) :
        encode(read_binary_document<binary, Complete>(input), true);
    for (auto available : {expected.size(), ordered::capacity})
    {
        bytes output(available + 2, guard);
        std::size_t written = 0;
        require(ordered::try_convert<binary, json, Complete>(
            input, std::span(output).subspan(1, available), from_json, {}, {}, written));
        require(written == expected.size() && std::ranges::equal(expected, view(output).subspan(1, written)));
        require(output.front() == guard && output.back() == guard);
    }
    bytes overlap(std::max(input.size(), expected.size()) + 2);
    std::ranges::copy(input, overlap.begin());
    std::size_t written = 0;
    require(ordered::try_convert<binary, json, Complete>(
        view(overlap).first(input.size()), std::span(overlap).subspan(1), from_json, {}, {}, written));
    require(written == expected.size() && std::ranges::equal(view(overlap).subspan(1, written), expected));
    retry(input, from_json, {}, {}, expected.size() - 1);
}

void check_values()
{
    for (bool from_json : {false, true})
    {
        compare(encode(std::nullopt, from_json), from_json);
        compare(encode(model{}, from_json), from_json);
    }

    model value{-128, std::numeric_limits<std::uint64_t>::max(), -0.0f, u"abcdefghij",
        std::vector<std::int32_t>{12345678, 900000000, 2147483647, -2147483647 - 1, 9},
        scores::dictionary_type{{u"A", 0}, {u"\u00e9", -2}, {u"X", 5}},
        levels::dictionary_type{{0, 123}, {9, 8}, {42, 0}, {123, 99}, {9999, 9999}},
        {12, -0.25f}, item{9999, false}};
    for (bool from_json : {false, true})
    {
        const auto input = encode(value, from_json);
        compare(input, from_json);
        for (std::size_t i = 0; i < input.size(); ++i)
            retry(view(input).first(i), from_json);
        if (from_json)
        {
            retry(input, true, {}, {1024, input.size() - 1});
            retry(input, true, {}, {2});
        }
        else
        {
            retry(input, false, {4, 10});
            retry(input, false, {5, 9});
            retry(input, false, {5, 10, input.size() - 1});
        }
        auto trailing = input;
        trailing.push_back(guard);
        retry(trailing, from_json);
        if (!from_json)
            compare<false>(trailing, false);
    }

    value.values.emplace();
    value.data.emplace();
    value.ranks->emplace(-1, std::numeric_limits<std::int64_t>::min());
    value.ranks->emplace(31, 10000);
    value.ranks->emplace(100000, 7);
    value.entry = item{-10000, true};
    for (const auto label : {u"", u"a", u"abcdefg", u"longer than eight", u"1234567\"8",
        u"01234567\\", u"\n\t", u"\u00e9", u"\u6f22\u5b57", u"\U0001f30d"})
    {
        value.label = label;
        compare(encode(value, true), true);
        compare(encode(value, false), false);
    }

    for (float rate : {0.0f, 0.01f, 0.1f, 1.09f, 10.01f, 99.9f, 100.09f, 999.99f,
        9999.99f, 10000.0f, -0.02f, 0.125f, std::numeric_limits<float>::denorm_min()})
    {
        value.rate = rate;
        compare(encode(value, false), false);
        compare(encode(value, true), true);
    }
    value.rate = std::numeric_limits<float>::infinity();
    retry(encode(value, false), false);
    value.rate = std::numeric_limits<float>::quiet_NaN();
    retry(encode(value, false), false);
}

void check_misses()
{
    model value{};
    value.values = std::vector<std::int32_t>{12345678, 9};
    value.entry = item{12, true};
    const auto encoded = encode(value, true);
    const std::string canonical(reinterpret_cast<const char*>(encoded.data()), encoded.size());
    auto replace = [&](std::string_view before, std::string_view after) {
        auto changed = canonical;
        changed.replace(changed.find(before), before.size(), after);
        retry(as_bytes(changed), true);
    };
    replace("\"code\":0,", "");
    replace("\"code\":0,", "\"total\":0,\"code\":0,");
    replace("\"x\":0,\"y\":0", "\"y\":0,\"x\":0");
    replace("\"data\":null", "\"data\":[]");
    replace("\"itemId\"", "\"oldId\"");
    replace("\"itemId\":12", "\"x\":5,\"itemId\":12");
    replace("\"active\":true", "\"active\":true,\"active\":false");
    replace("\"$type\":123", "\"$type\":124");
    replace("12345678", "012345678");
    replace("12345678", "2147483648");
    replace("12345678", "12345678.");
    replace("true", "true0");
    replace("null", "\"\\u123x\"");
    retry(as_bytes(" null"), true);
    retry(as_bytes(canonical + " "), true);

    auto wire = encode(value, false);
    wire.front() = std::byte{250};
    retry(wire, false);
    wire = encode(value, false);
    wire.back() = std::byte{2};
    retry(wire, false);

    value.values.emplace(5000, std::numeric_limits<std::int32_t>::max());
    const auto large = encode(value, true);
    require(large.size() > ordered::capacity);
    retry(large, true);
    retry(encode(value, false), false);

    value.values.emplace(13000, 0);
    require(encode(value, false).size() > ordered::capacity);
    retry(encode(value, true), true);
    retry(encode(value, false), false);

#if defined(_LIBCPP_VERSION) || defined(__GLIBCXX__)
    value.values.reset();
    value.data.emplace();
    for (char16_t c = 256; c < 768; ++c)
        value.data->emplace(std::u16string(1, c), c);
    retry(encode(value, true), true);
    retry(encode(value, false), false);
#endif
}
}

int main()
{
    check_values();
    check_misses();
}
