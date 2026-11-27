cmake_minimum_required(VERSION 3.21)
project(LuminPackCppJsonAdapters LANGUAGES CXX)

find_path(LUMINPACK_TEST_NLOHMANN_HEADERS nlohmann/json.hpp REQUIRED)
find_path(LUMINPACK_TEST_RAPIDJSON_HEADERS rapidjson/document.h REQUIRED)

add_executable(luminpack_cpp_json_adapters json_contract.cpp)
target_compile_features(luminpack_cpp_json_adapters PRIVATE cxx_std_20)
target_include_directories(luminpack_cpp_json_adapters PRIVATE "../../../src/LuminPack.Cpp/include")
target_include_directories(luminpack_cpp_json_adapters SYSTEM PRIVATE
    "${LUMINPACK_TEST_NLOHMANN_HEADERS}" "${LUMINPACK_TEST_RAPIDJSON_HEADERS}")

enable_testing()
add_test(NAME luminpack_cpp_json_adapters COMMAND luminpack_cpp_json_adapters
    "${CMAKE_CURRENT_SOURCE_DIR}/../Fixtures/public-envelope.json")
