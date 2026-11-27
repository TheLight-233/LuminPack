#include <fstream>
#include <iterator>
#include <optional>
#include <stdexcept>
#include <string>
#include <vector>
#include <luminpack/json_adapters/boost_json.h>
#include <luminpack/json_adapters/jsoncons.h>

namespace
{
namespace boost_adapter = luminpack::json_adapters::boost_json;
namespace jsoncons_adapter = luminpack::json_adapters::jsoncons;

struct envelope
{
    std::vector<std::optional<int>> scores;
    int tail;

    bool operator==(const envelope&) const = default;
};

/// Writes the public DTO with Boost.JSON.
boost::json::object write_boost(const envelope& model)
{
    boost::json::array items;
    for (const auto& score : model.scores)
    {
        if (score)
            items.emplace_back(boost::json::object{{"kind", "score"}, {"scores", boost::json::object{{"42", *score}}}});
        else
            items.emplace_back(nullptr);
    }
    return {{"items", std::move(items)}, {"tail", model.tail}};
}

/// Reads the public DTO with Boost.JSON.
envelope read_boost(const boost::json::value& contract)
{
    const auto& object = contract.as_object();
    envelope model{{}, boost::json::value_to<int>(object.at("tail"))};
    for (const auto& item : object.at("items").as_array())
    {
        if (item.is_null())
            model.scores.push_back(std::nullopt);
        else if (item.as_object().at("kind").as_string() == "score")
            model.scores.push_back(boost::json::value_to<int>(item.as_object().at("scores").as_object().at("42")));
        else
            throw std::invalid_argument("Unknown public case.");
    }
    return model;
}

/// Writes the public DTO with jsoncons.
jsoncons::json write_jsoncons(const envelope& model)
{
    auto items = jsoncons::json::make_array();
    for (const auto& score : model.scores)
    {
        if (score)
            items.push_back(jsoncons::json(jsoncons::json_object_arg, {
                {"kind", "score"}, {"scores", jsoncons::json(jsoncons::json_object_arg, {{"42", *score}})}}));
        else
            items.push_back(jsoncons::json::null());
    }
    return jsoncons::json(jsoncons::json_object_arg, {{"items", std::move(items)}, {"tail", model.tail}});
}

/// Reads the public DTO with jsoncons.
envelope read_jsoncons(const jsoncons::json& contract)
{
    envelope model{{}, contract.at("tail").as<int>()};
    for (const auto& item : contract.at("items").array_range())
    {
        if (item.is_null())
            model.scores.push_back(std::nullopt);
        else if (item.at("kind").as<std::string>() == "score")
            model.scores.push_back(item.at("scores").at("42").as<int>());
        else
            throw std::invalid_argument("Unknown public case.");
    }
    return model;
}

/// Fails when a contract assertion is false.
void check(bool condition, const char* message)
{
    if (!condition)
        throw std::runtime_error(message);
}

/// Fails when the action does not throw an expected exception.
template<class Exception, class Action>
void expect(Action&& action)
{
    try { action(); }
    catch (const Exception&) { return; }
    throw std::runtime_error("Expected the operation to fail.");
}
}

/// Verifies both backends against the shared public envelope.
int main(int argc, char** argv)
{
    check(argc == 2, "Expected the public fixture path.");
    std::ifstream input(argv[1], std::ios::binary);
    check(input.is_open(), "Could not open the public fixture.");
    const std::string fixture{std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>()};

    const envelope expected{{7, std::nullopt}, 9};
    check(boost_adapter::deserialize(fixture, read_boost) == expected, "Boost.JSON reads the public DTO.");
    check(jsoncons_adapter::deserialize(fixture, read_jsoncons) == expected, "jsoncons reads the public DTO.");

    const auto boost_text = boost_adapter::serialize(expected, write_boost);
    const auto jsoncons_text = jsoncons_adapter::serialize(expected, write_jsoncons);
    const auto fixture_value = boost::json::parse(fixture);
    check(boost::json::parse(boost_text) == fixture_value, "Boost.JSON writes the public DTO.");
    check(boost::json::parse(jsoncons_text) == fixture_value, "jsoncons writes the public DTO.");
    check(jsoncons_adapter::deserialize(boost_text, read_jsoncons) == expected, "jsoncons reads Boost.JSON output.");
    check(boost_adapter::deserialize(jsoncons_text, read_boost) == expected, "Boost.JSON reads jsoncons output.");

    auto unknown = fixture;
    unknown.replace(unknown.find("\"score\""), 7, "\"unknown\"");
    expect<std::invalid_argument>([&] { (void)boost_adapter::deserialize(unknown, read_boost); });
    expect<std::invalid_argument>([&] { (void)jsoncons_adapter::deserialize(unknown, read_jsoncons); });
    const auto bad_tail = fixture + "{}";
    expect<boost::system::system_error>([&] { (void)boost_adapter::deserialize(bad_tail, read_boost); });
    expect<jsoncons::ser_error>([&] { (void)jsoncons_adapter::deserialize(bad_tail, read_jsoncons); });
    const auto raw_zero = fixture + '\0' + "{}";
    expect<std::invalid_argument>([&] { (void)boost_adapter::deserialize(raw_zero, read_boost); });
    expect<std::invalid_argument>([&] { (void)jsoncons_adapter::deserialize(raw_zero, read_jsoncons); });

    const auto numbers = std::vector<int>{2, 7};
    const auto project = [](const std::vector<int>& model) { return model; };
    const auto boost_array = boost_adapter::serialize(numbers, project);
    const auto jsoncons_array = jsoncons_adapter::serialize(numbers, project);
    check(boost_array == "[2,7]" && jsoncons_array == boost_array, "Both libraries write typed collection DTOs.");
    check(boost_adapter::deserialize("null", [](const auto& dto) { return dto.is_null(); }), "Boost.JSON reads root null.");
    check(jsoncons_adapter::deserialize("null", [](const auto& dto) { return dto.is_null(); }), "jsoncons reads root null.");
}
