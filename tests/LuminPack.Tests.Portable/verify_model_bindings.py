"""Exercise Rust and Python bindings against both managed benchmark models."""
import argparse
from pathlib import Path
import subprocess

from luminpack import Codec, Format


def check_conversion(codec, data, source_format, target_format, expected):
    """Check the native one-call route against the owning document API."""
    exact = bytearray(len(expected))
    size = codec._transcode(data, source_format, exact, target_format)
    if size != len(expected) or exact != expected:
        raise AssertionError("Native conversion changed the document bytes")
    for source, capacity in ((b"", len(expected)), (data[:-1], len(expected)), (data, len(expected) - 1), (data, 0)):
        target = bytearray(b"\xA5" * capacity)
        reference = target.copy()
        try:
            codec.decode(source, source_format).encode_into(reference, target_format)
        except ValueError as error:
            expected_error = str(error)
        else:
            raise AssertionError("Expected an invalid document or short output")
        try:
            codec._transcode(source, source_format, target, target_format)
        except ValueError as error:
            if str(error) == expected_error and target == reference:
                continue
            raise AssertionError("Native conversion changed the error or partial output") from error
        raise AssertionError("Native conversion accepted invalid input or insufficient space")


def check_json_fallback(codec, data):
    """Exercise ordinary lookup and documents larger than the private output window."""
    for source in (b'{"extra":[{},null],' + data[1:], b" " * 49153 + data):
        expected = bytearray(262144)
        length = codec.decode(source, Format.UTF8).encode_into(expected)
        check_conversion(codec, source, Format.UTF8, Format.BINARY, memoryview(expected)[:length])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fixtures", type=Path)
    parser.add_argument("simple_library", type=Path)
    parser.add_argument("serialize_library", type=Path)
    parser.add_argument("rust_transcode", type=Path)
    parser.add_argument("managed_dll", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    formats = [(Format.BINARY, "binary", ".bin"), (Format.UTF8, "utf8", ".utf8.json"),
               (Format.UTF16, "utf16", ".utf16.json")]
    for language in ("python", "rust"):
        output = args.output / language
        output.mkdir(parents=True, exist_ok=True)
        for model, library in (("simple", args.simple_library), ("serialize", args.serialize_library)):
            codec = Codec(library) if language == "python" else None
            for index, (fmt, name, suffix) in enumerate(formats):
                source = args.fixtures / (model + suffix)
                data = source.read_bytes() if codec else None
                document = codec.decode(data, fmt) if codec else None
                if codec and fmt == Format.UTF8:
                    check_json_fallback(codec, data)
                for target in range(len(formats)):
                    target_format, target_name, target_suffix = formats[target]
                    route = "" if index == target else f".from-{index}"
                    destination = output / (model + route + target_suffix)
                    if document is not None:
                        scratch = bytearray(262144)
                        size = document.encode_into(scratch, target_format)
                        expected = memoryview(scratch)[:size]
                        check_conversion(codec, data, fmt, target_format, expected)
                        destination.write_bytes(expected)
                    else:
                        subprocess.run([args.rust_transcode.resolve(), library.resolve(), name, source,
                                        target_name, destination, "262144"], check=True)
                        if destination.read_bytes() != (args.output / "python" / destination.name).read_bytes():
                            raise AssertionError("Rust conversion changed the document bytes")
        subprocess.run(["dotnet", args.managed_dll, "read", output], check=True)


if __name__ == "__main__":
    main()
