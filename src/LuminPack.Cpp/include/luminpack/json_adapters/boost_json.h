#pragma once

#include <functional>
#include <stdexcept>
#include <string>
#include <string_view>
#include <utility>
#include <boost/json.hpp>

namespace luminpack::json_adapters::boost_json
{
/// Maps the model to a public DTO or Boost.JSON value and writes a UTF-8 document.
template<class Model, class ToContract>
[[nodiscard]] std::string serialize(const Model& model, ToContract&& to_contract)
{
    return boost::json::serialize(boost::json::value_from(std::invoke(std::forward<ToContract>(to_contract), model)));
}

/// Reads one UTF-8 document and maps its Boost.JSON value to an owned model.
template<class FromContract>
[[nodiscard]] auto deserialize(std::string_view text, FromContract&& from_contract)
{
    if (text.empty() || text.find('\0') != std::string_view::npos)
        throw std::invalid_argument("Expected a UTF-8 JSON document without raw zero bytes.");

    const auto contract = boost::json::parse(boost::json::string_view(text.data(), text.size()));
    return std::invoke(std::forward<FromContract>(from_contract), contract);
}
}
