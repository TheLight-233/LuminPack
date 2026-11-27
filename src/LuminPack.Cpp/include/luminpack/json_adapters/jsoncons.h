#pragma once

#include <functional>
#include <stdexcept>
#include <string>
#include <string_view>
#include <utility>
#include <jsoncons/json.hpp>

namespace luminpack::json_adapters::jsoncons
{
/// Maps the model to a public DTO or jsoncons value and writes a UTF-8 document.
template<class Model, class ToContract>
[[nodiscard]] std::string serialize(const Model& model, ToContract&& to_contract)
{
    std::string text;
    ::jsoncons::encode_json(std::invoke(std::forward<ToContract>(to_contract), model), text);
    return text;
}

/// Reads one UTF-8 document and maps its jsoncons value to an owned model.
template<class FromContract>
[[nodiscard]] auto deserialize(std::string_view text, FromContract&& from_contract)
{
    if (text.empty() || text.find('\0') != std::string_view::npos)
        throw std::invalid_argument("Expected a UTF-8 JSON document without raw zero bytes.");

    const auto contract = ::jsoncons::json::parse(text);
    return std::invoke(std::forward<FromContract>(from_contract), contract);
}
}
