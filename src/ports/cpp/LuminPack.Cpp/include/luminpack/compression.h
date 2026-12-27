#pragma once

#include <cstddef>
#include <span>

namespace luminpack::compression
{
/// Returns the full destination capacity required to compress a source of this length.
[[nodiscard]] std::size_t max_compressed_size(std::size_t source_length);

/// Returns the full destination capacity required by the explicit LUM2 writer.
[[nodiscard]] std::size_t max_compressed_size_lum2(std::size_t source_length);

/// Writes LUM2 into non-overlapping storage of at least max_compressed_size_lum2 bytes.
[[nodiscard]] std::size_t compress_lum2(std::span<const std::byte> source, std::span<std::byte> destination);

/// Reads a LUM2 or LUM3 header and validates the complete expansion of a high-ratio frame.
[[nodiscard]] std::size_t decompressed_size(std::span<const std::byte> source);

/// Writes a LUM3 Turbo frame into non-overlapping storage of at least max_compressed_size bytes.
/// Returns the actual frame length.
[[nodiscard]] std::size_t compress(std::span<const std::byte> source, std::span<std::byte> destination);

/// Validates and expands a LUM2 or LUM3 frame into non-overlapping storage.
/// Returns the declared output length. A malformed frame can leave a decoded prefix.
[[nodiscard]] std::size_t decompress(std::span<const std::byte> source, std::span<std::byte> destination);
}

namespace luminpack::detail
{
/// Validates the frame and bounds high-ratio expansion before library-owned allocation.
[[nodiscard]] std::size_t compressed_allocation_size(std::span<const std::byte> source);
}
