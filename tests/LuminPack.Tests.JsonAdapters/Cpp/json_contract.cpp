#include <fstream>
#include <iterator>
#include <optional>
#include <vector>
#include <luminpack/json_adapters/nlohmann_json.h>
#include <luminpack/json_adapters/rapidjson.h>

namespace
{
namespace nlohmann_adapter = luminpack::json_adapters::nlohmann_json;
namespace rapidjson_adapter = luminpack::json_adapters::rapidjson;

struct envelope
{
    std::vector<std::optional<int>> scores;
    int tail;

    bool operator==(const envelope&) const = default;
};

/// Writes the public DTO with nlohmann/json.
nlohmann::json write_nlohmann(const envelope& model)
{
    auto items = nlohmann::json::array();
    for (const auto& score : model.scores)
        items.push_back(score ? nlohmann::json{{"kind", "score"}, {"scores", {{"42", *score}}}} : nullptr);
    return {{"items", std::move(items)}, {"tail", model.tail}};
}

/// Reads the public DTO with nlohmann/json.
envelope read_nlohmann(const nlohmann::json& contract)
{
    envelope model{{}, contract.at("tail").get<int>()};
    for (const auto& item : contract.at("items"))
    {
        if (item.is_null())
            model.scores.push_back(std::nullopt);
        else if (item.at("kind") == "score")
            model.scores.push_back(item.at("scores").at("42").get<int>());
        else
            throw std::invalid_argument("Unknown public case.");
    }
    return model;
}

/// Writes the public DTO with RapidJSON.
rapidjson::Value write_rapidjson(const envelope& model, rapidjson::Document::AllocatorType& allocator)
{
    rapidjson::Value items(rapidjson::kArrayType);
    for (const auto& score : model.scores)
    {
        rapidjson::Value item;
        if (score)
        {
            rapidjson::Value scores(rapidjson::kObjectType);
            scores.AddMember("42", *score, allocator);
            item.SetObject().AddMember("kind", "score", allocator).AddMember("scores", scores, allocator);
        }
        items.PushBack(item, allocator);
    }
    rapidjson::Value contract(rapidjson::kObjectType);
    contract.AddMember("items", items, allocator).AddMember("tail", model.tail, allocator);
    return contract;
}

/// Reads the public DTO with RapidJSON.
envelope read_rapidjson(const rapidjson::Value& contract)
{
    envelope model{{}, contract["tail"].GetInt()};
    for (const auto& item : contract["items"].GetArray())
    {
        if (item.IsNull())
            model.scores.push_back(std::nullopt);
        else if (std::string_view(item["kind"].GetString(), item["kind"].GetStringLength()) == "score")
            model.scores.push_back(item["scores"]["42"].GetInt());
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

/// Verifies both C++ backends against the shared public DTO fixture.
int main(int argc, char** argv)
{
    check(argc == 2, "Expected the public fixture path.");
    std::ifstream input(argv[1], std::ios::binary);
    check(input.is_open(), "Could not open the public fixture.");
    const std::string fixture{std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>()};

    const envelope expected{{7, std::nullopt}, 9};
    check(nlohmann_adapter::deserialize(fixture, read_nlohmann) == expected, "nlohmann/json reads the public DTO.");
    check(rapidjson_adapter::deserialize(fixture, read_rapidjson) == expected, "RapidJSON reads the public DTO.");
    const auto nlohmann_text = nlohmann_adapter::serialize(expected, write_nlohmann);
    const auto rapidjson_text = rapidjson_adapter::serialize(expected, write_rapidjson);
    const auto fixture_value = nlohmann::json::parse(fixture);
    check(nlohmann::json::parse(nlohmann_text) == fixture_value, "nlohmann/json writes the public DTO.");
    check(nlohmann::json::parse(rapidjson_text) == fixture_value, "RapidJSON writes the public DTO.");
    check(rapidjson_adapter::deserialize(nlohmann_text, read_rapidjson) == expected, "RapidJSON reads nlohmann/json output.");
    check(nlohmann_adapter::deserialize(rapidjson_text, read_nlohmann) == expected, "nlohmann/json reads RapidJSON output.");

    auto unknown = fixture;
    unknown.replace(unknown.find("\"score\""), 7, "\"unknown\"");
    expect<std::invalid_argument>([&] { (void)nlohmann_adapter::deserialize(unknown, read_nlohmann); });
    expect<std::invalid_argument>([&] { (void)rapidjson_adapter::deserialize(unknown, read_rapidjson); });
    const auto bad_tail = fixture + "{}";
    expect<nlohmann::json::parse_error>([&] { (void)nlohmann_adapter::deserialize(bad_tail, read_nlohmann); });
    expect<std::invalid_argument>([&] { (void)rapidjson_adapter::deserialize(bad_tail, read_rapidjson); });
    const auto raw_zero = fixture + '\0' + "{}";
    expect<std::invalid_argument>([&] { (void)nlohmann_adapter::deserialize(raw_zero, read_nlohmann); });
    expect<std::invalid_argument>([&] { (void)rapidjson_adapter::deserialize(raw_zero, read_rapidjson); });

    constexpr std::string_view escaped_zero = R"("a\u0000b")";
    const auto read_string = [](const rapidjson::Value& value) { return std::string(value.GetString(), value.GetStringLength()); };
    check(rapidjson_adapter::deserialize(escaped_zero, read_string) == std::string("a\0b", 3),
        "RapidJSON keeps an escaped zero in the model.");
    const std::string invalid_utf8{'"', static_cast<char>(0xff), '"'};
    expect<std::invalid_argument>([&] { (void)rapidjson_adapter::deserialize(invalid_utf8, read_string); });
    expect<std::invalid_argument>([] {
        (void)rapidjson_adapter::serialize(static_cast<char>(0xff), [](char byte, auto& allocator) {
            return rapidjson::Value(&byte, 1, allocator);
        });
    });
}
