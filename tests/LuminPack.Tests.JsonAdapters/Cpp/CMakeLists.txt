cmake_minimum_required(VERSION 3.21)
project(LuminPackCppJsonAdapters LANGUAGES CXX)

option(LUMINPACK_TEST_BOOST_AND_JSONCONS "Verify the optional Boost.JSON and jsoncons adapters" OFF)

find_path(LUMINPACK_TEST_NLOHMANN_HEADERS nlohmann/json.hpp REQUIRED)
find_path(LUMINPACK_TEST_RAPIDJSON_HEADERS rapidjson/document.h REQUIRED)

add_executable(luminpack_cpp_json_adapters json_contract.cpp)
target_compile_features(luminpack_cpp_json_adapters PRIVATE cxx_std_20)
target_include_directories(luminpack_cpp_json_adapters PRIVATE "../../../src/ports/cpp/LuminPack.Cpp/include")
target_include_directories(luminpack_cpp_json_adapters SYSTEM PRIVATE
    "${LUMINPACK_TEST_NLOHMANN_HEADERS}" "${LUMINPACK_TEST_RAPIDJSON_HEADERS}")

enable_testing()
add_test(NAME luminpack_cpp_json_adapters COMMAND luminpack_cpp_json_adapters
    "${CMAKE_CURRENT_SOURCE_DIR}/../Fixtures/public-envelope.json")

if(LUMINPACK_TEST_BOOST_AND_JSONCONS)
    find_path(LUMINPACK_TEST_BOOST_HEADERS boost/json/src.hpp REQUIRED)
    find_path(LUMINPACK_TEST_JSONCONS_HEADERS jsoncons/json.hpp REQUIRED)

    add_executable(luminpack_cpp_boost_and_jsoncons boost_and_jsoncons.cpp boost_json_source.cpp)
    target_compile_features(luminpack_cpp_boost_and_jsoncons PRIVATE cxx_std_20)
    target_compile_definitions(luminpack_cpp_boost_and_jsoncons PRIVATE BOOST_JSON_NO_LIB BOOST_CONTAINER_NO_LIB)
    target_include_directories(luminpack_cpp_boost_and_jsoncons PRIVATE "../../../src/ports/cpp/LuminPack.Cpp/include")
    target_include_directories(luminpack_cpp_boost_and_jsoncons SYSTEM PRIVATE
        "${LUMINPACK_TEST_BOOST_HEADERS}" "${LUMINPACK_TEST_JSONCONS_HEADERS}")
    add_test(NAME luminpack_cpp_boost_and_jsoncons COMMAND luminpack_cpp_boost_and_jsoncons
        "${CMAKE_CURRENT_SOURCE_DIR}/../Fixtures/public-envelope.json")
endif()
