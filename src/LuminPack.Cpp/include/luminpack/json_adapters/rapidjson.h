#pragma once

#include <functional>
#include <stdexcept>
#include <string>
#include <string_view>
#include <utility>
#include <rapidjson/document.h>
#include <rapidjson/error/en.h>
#include <rapidjson/stringbuffer.h>
#include <rapidjson/writer.h>

namespace luminpack::json_adapters::rapidjson
{
/// Maps the model to a public JSON value using the document's allocator and writes UTF-8.
template<class Model, class ToContract>
[[nodiscard]] std::string serialize(const Model& model, ToContract&& to_contract)
{
    ::rapidjson::Document document;
    const auto contract = std::invoke(std::forward<ToContract>(to_contract), model, document.GetAllocator());
    ::rapidjson::StringBuffer output;
    ::rapidjson::Writer<::rapidjson::StringBuffer, ::rapidjson::UTF8<>, ::rapidjson::UTF8<>,
        ::rapidjson::CrtAllocator, ::rapidjson::kWriteValidateEncodingFlag> writer(output);
    if (!contract.Accept(writer))
        throw std::invalid_argument("The mapping produced a value that RapidJSON could not write as UTF-8 JSON.");

    return std::string(output.GetString(), output.GetSize());
}

/// Reads one UTF-8 document and maps its JSON value to an owned model.
template<class FromContract>
[[nodiscard]] auto deserialize(std::string_view text, FromContract&& from_contract)
{
    if (text.empty() || text.find('\0') != std::string_view::npos)
        throw std::invalid_argument("Expected a UTF-8 JSON document without raw zero bytes.");

    ::rapidjson::Document document;
    document.Parse<::rapidjson::kParseValidateEncodingFlag | ::rapidjson::kParseIterativeFlag>(text.data(), text.size());
    if (document.HasParseError())
        throw std::invalid_argument(std::string(::rapidjson::GetParseError_En(document.GetParseError())) +
            " At byte " + std::to_string(document.GetErrorOffset()) + ".");

    const ::rapidjson::Value& contract = document;
    return std::invoke(std::forward<FromContract>(from_contract), contract);
}
}
