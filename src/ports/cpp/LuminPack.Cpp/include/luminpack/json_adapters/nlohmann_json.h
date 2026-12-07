#pragma once

#include <functional>
#include <stdexcept>
#include <string>
#include <string_view>
#include <utility>
#include <nlohmann/json.hpp>

namespace luminpack::json_adapters::nlohmann_json
{
/// Maps the model to a public DTO or JSON value and returns its UTF-8 document.
template<class Model, class ToContract>
[[nodiscard]] std::string serialize(const Model& model, ToContract&& to_contract)
{
    const nlohmann::json contract = std::invoke(std::forward<ToContract>(to_contract), model);
    return contract.dump();
}

/// Reads one UTF-8 document and maps its JSON value to an owned model.
template<class FromContract>
[[nodiscard]] auto deserialize(std::string_view text, FromContract&& from_contract)
{
    if (text.empty() || text.find('\0') != std::string_view::npos)
        throw std::invalid_argument("Expected a UTF-8 JSON document without raw zero bytes.");

    const auto contract = nlohmann::json::parse(text.begin(), text.end());
    return std::invoke(std::forward<FromContract>(from_contract), contract);
}
}
