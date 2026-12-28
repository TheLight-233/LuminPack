using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>Checks active Core SIMD methods that are outside the generated overload list.</summary>
internal static class SimdInventory
{
    private static readonly Regex Intrinsic = new(
        @"\b(Vector(?:64|128|256|512)?|PackedSimd|AdvSimd|Sse\w*|Ssse\w*|Avx\w*|Pclmulqdq|Bmi[12]|Popcnt|Crc32|Aes|ArmBase|Sha[12]|X86Base|Fma|Dp)\b\s*[<.]",
        RegexOptions.CultureInvariant);

    /// <summary>Lists each non-projected occurrence once. An extra overload requires a separate review.</summary>
    /// <returns>Core owners, ISA adapters and precomputed tables.</returns>
    private static Dictionary<string, string> Owners() => new(StringComparer.Ordinal)
    {
        ["Core/Json/LuminPackJsonReader.Capacity.cs::EstimateRecordCount"] = "Managed JSON array sizing and record count estimation before allocation.",
        ["Core/Json/LuminPackJsonReader.Capacity.cs::GetArrayLengthHintCore"] = "Managed JSON array sizing and record count estimation before allocation.",
        ["Core/Json/LuminPackJsonReader.FloatingRun.cs::TryReadCompactDecimal"] = "Profile dispatch. ARM decimal point search and digit reduction are projected.",
        ["Core/Json/LuminPackJsonReader.IntegerRun.cs::StageDigitPairs"] = "Managed JSON integer staging into rented arrays with bounded digit validation.",
        ["Core/Json/LuminPackJsonReader.IntegerRun.cs::TryRentIntegerArrayCore"] = "Managed JSON integer staging into rented arrays with bounded digit validation.",
        ["Core/Json/LuminPackJsonReader.Properties.cs::TryGetAsciiPair"] = "Managed JSON property framing, lookup and cursor ownership.",
        ["Core/Json/LuminPackJsonReader.Properties.cs::TryReadLookupProperty"] = "Managed JSON property framing, lookup and cursor ownership.",
        ["Core/Json/LuminPackJsonReader.Properties.cs::TryReadSeededProperty"] = "Managed JSON property framing, lookup and cursor ownership.",
        ["Core/Json/LuminPackJsonReader.StringRun.cs::ReadFreshStringRunCore"] = "Managed string array ownership, cursor and candidate reuse. Uses ASCII scanning and literal operations.",
        ["Core/Json/LuminPackJsonReader.StringRun.cs::ReadShortAsciiRun"] = "Managed string array ownership, cursor and candidate reuse. Uses ASCII scanning and literal operations.",
        ["Core/Json/LuminPackJsonReader.StringRun.cs::CanUseUtf16Runs"] = "Managed JSON string run selection and contiguous buffer ownership.",
        ["Core/Json/LuminPackJsonReader.Utf8.cs::WidenAscii"] = "Managed strings, property names and error handling. The literal, widening and codec kernels are projected.",
        ["Core/Json/LuminPackJsonReader.Utf8.cs::ReadFreshUtf8"] = "Managed strings, property names and error handling. The literal, widening and codec kernels are projected.",
        ["Core/Json/LuminPackJsonReader.Utf8.cs::DecodeStrictUtf8"] = "Managed strings, property names and error handling. The literal, widening and codec kernels are projected.",
        ["Core/Json/LuminPackJsonWriter.IntegerProperties.cs::TryWriteIntegerKeyProperty"] = "Managed integer property formatting and output reservation.",
        ["Core/Json/LuminPackJsonWriter.Properties.cs::TryWritePropertyHead"] = "Managed JSON property framing, lookup and cursor ownership.",
        ["Core/Json/LuminPackJsonWriter.StringRun.cs::WriteStringRun"] = "Managed string array ownership, cursor and candidate reuse. Uses ASCII scanning and literal operations.",
        ["Core/Json/LuminPackJsonWriter.StringRun.cs::TryCopyLongJsonAscii"] = "Managed JSON string run selection and contiguous buffer ownership.",
        ["Core/Json/LuminPackJsonWriter.StringRun.cs::WriteEnumerationString"] = "Managed JSON string run selection and contiguous buffer ownership.",
        ["Core/Json/LuminPackJsonWriter.Utf16.cs::CopyLiteralOrFindEscapes"] = "Managed UTF-16 JSON reservation, literal copying and escape detection.",
        ["Core/Json/LuminPackJsonWriter.Utf16.cs::TryWriteUtf16Window"] = "Managed UTF-16 JSON reservation, literal copying and escape detection.",
        ["Core/LuminPackProtobuf.Packed.cs::WriteProtobufShortRun"] = "Writer reservation and interleaving of Protobuf tags with fixed-width values.",
        ["Core/LuminPackProtobuf.Packed.cs::TryWriteProtobufIntegers"] = "Packed length, overlap checks and selection of the Protobuf varint width.",
        ["Core/LuminPackProtobuf.Packed.cs::TryWriteProtobufPairs"] = "Protobuf range checks and two-byte varint encoding into the reserved writer buffer.",
        ["Core/LuminPackProtobuf.Packed.cs::TryReadPacked32"] = "Packed segment validation, list or array ownership and reader advancement.",
        ["Core/LuminPackProtobuf.Packed.cs::TryExpandProtobufPairs"] = "Modern .NET two-byte varint validation, decoding and comparison with reusable storage.",
        ["Core/LuminPackProtobuf.Packed.cs::ExpandPacked32"] = "Modern .NET one-byte varint widening and comparison with reusable storage.",
        ["Core/LuminPackProtobuf.Packed.cs::CountPackedIntegers"] = "Protobuf truncation checks and element counting before allocation.",
        ["Core/LuminPackProtobufReader.cs::ReadString"] = "Protobuf length and character limits, string reuse and validated ASCII dispatch.",
        ["Core/LuminPackReader.ImmutableArray.cs::ReadChangedUtf16LengthStrings"] = "Immutable array storage reuse and checked reader advancement.",
        ["Core/LuminPackReader.ImmutableArray.cs::ReadRawImmutableArray"] = "Immutable array storage reuse and checked reader advancement.",
        ["Core/LuminPackReader.Strings.cs::MatchesUtf16Token"] = "Reader framing, token validation and reusable string candidates.",
        ["Core/LuminPackReader.Strings.cs::ReadUtf16LengthPair"] = "Reader framing, token validation and reusable string candidates.",
        ["Core/LuminPackReader.Strings.cs::ReadUtf16LengthSlots"] = "Reader framing, token validation and reusable string candidates.",
        ["Core/LuminPackReader.Strings.cs::ReadUtf8Payload"] = "Reader framing, token validation and reusable string candidates.",
        ["Core/LuminPackReader.Strings.cs::MatchSmallLatin1Pair"] = "Reader framing, token validation and reusable string candidates.",
        ["Core/LuminPackReader.Strings.cs::ReadBlockSlots"] = "Managed string framing, compact record dispatch and buffer ownership.",
        ["Core/LuminPackReader.Strings.cs::ReadMediumSlots"] = "Managed string framing, compact record dispatch and buffer ownership.",
        ["Core/LuminPackReader.Strings.cs::ReadUtf16LengthString"] = "Managed string framing, compact record dispatch and buffer ownership.",
        ["Core/LuminPackReader.Strings.cs::TryReadShortStringPair"] = "Managed string framing, compact record dispatch and buffer ownership.",
        ["Core/LuminPackReader.Strings.cs::TryReadStringWindow"] = "Managed string framing, compact record dispatch and buffer ownership.",
        ["Core/LuminPackReader.Values.cs::ReadNativeNullablePayload"] = "Typed storage, field layout and checked cursor movement.",
        ["Core/LuminPackReader.Values.cs::ReadComplete"] = "Typed storage, field layout and checked cursor movement.",
        ["Core/LuminPackWriter.Strings.cs::WriteUtf16WithToken"] = "Managed ARM64 copy selection after validating and reserving a UTF-16 token.",
        ["Core/LuminPackWriter.Strings.cs::WriteReservedUtf16TokenString"] = "Managed ARM64 copy selection for a pre-reserved UTF-16 token.",
        ["Core/LuminPackWriter.Strings.cs::WriteUtf16LengthString"] = "Writer ownership, reservation and string framing. The record and run kernels are projected.",
        ["Core/LuminPackWriter.Strings.cs::WriteSlots"] = "Writer ownership, reservation and string framing. The record and run kernels are projected.",
        ["Core/LuminPackWriter.Strings.cs::WriteReservedUtf16Record"] = "Writer ownership, reservation and string framing. The record and run kernels are projected.",
        ["Core/LuminPackWriter.Strings.cs::WriteOtherUtf16Record"] = "Writer ownership, reservation and string framing. The record and run kernels are projected.",
        ["Core/LuminPackWriter.Strings.cs::WriteUtf16Run"] = "Writer ownership, reservation and string framing. The record and run kernels are projected.",
        ["Core/LuminPackWriter.Strings.cs::WriteUtf16SpanRecord"] = "Writer ownership, reservation and string framing. The record and run kernels are projected.",
        ["Core/LuminPackWriter.Strings.cs::WriteUtf16Record"] = "Writer ownership, reservation and string framing. The record and run kernels are projected.",
        ["Core/LuminPackWriter.Strings.cs::WriteSmallUtf16Record"] = "Writer ownership, reservation and string framing. The record and run kernels are projected.",
        ["Core/LuminPackWriter.Strings.cs::WriteShortUtf16Run"] = "Writer ownership, reservation and string framing. The record and run kernels are projected.",
        ["Core/LuminPackWriter.Strings.cs::TryWriteSmallLatin1Pair"] = "Writer ownership, reservation and string framing. The record and run kernels are projected.",
        ["Core/LuminPackWriter.Strings.cs::TryWriteStringKeyRuns"] = "Managed string framing, compact record dispatch and buffer ownership.",
        ["Core/LuminPackWriter.Strings.cs::WriteTinyUtf16Run"] = "Managed string framing, compact record dispatch and buffer ownership.",
        ["Cryptography/LuminChaCha20Poly1305.cs::Encrypt"] = "Cipher orchestration and authentication state. Only the existing raw kernels are projected.",
        ["Cryptography/LuminChaCha20Poly1305.cs::Decrypt"] = "Cipher orchestration and authentication state. Only the existing raw kernels are projected.",
        ["Internal/ShortAsciiTranscoder.cs::TryDecodeMedium"] = "Managed strings, property names and error handling. The literal, widening and codec kernels are projected.",
        ["Internal/Simd128.cs::Shuffle"] = "Primitive mapped in Runtime/Vectors/Simd128.cs.",
        ["Internal/Simd128.cs::NarrowUnsigned"] = "Primitive mapped in Runtime/Vectors/Simd128.cs.",
        ["Internal/Simd128.cs::FoldContinuations"] = "Primitive mapped in Runtime/Vectors/Simd128.cs.",
        ["Internal/Utf8Latin1Transcoder.cs::CreateShuffleMasks"] = "Table factory evaluated by CodeGen and emitted as primitive constants.",
        ["Internal/Utf8Runs.Mixed.cs::Create"] = "Table factory evaluated by CodeGen and emitted as primitive constants.",
        ["Internal/Utf8Runs.Pairs.cs::Create"] = "Table factory evaluated by CodeGen and emitted as primitive constants.",
        ["Utility/Buffers/LuminBufferWriter.cs::ToArrayAndReset"] = "Array allocation and buffer reset.",
        ["Utility/Collections/LuminPackCollectionAccess.BinaryRuns.cs::WriteImmutableStringStack"] = "Managed immutable stack traversal, reservation and record framing. Compact pair records use the projected Latin-1 pair writers.",
        ["Utility/Collections/LuminPackCollectionAccess.PriorityQueue.cs::TryReadPriorityQueueStorage"] = "Runtime-owned PriorityQueue layout proof and comparer. Child acceptance is projected.",
        ["Utility/Collections/LuminPackCollectionAccess.PriorityQueue.cs::TryWritePriorityStrings"] = "Runtime-owned PriorityQueue layout proof, reservation and priority stores. Child acceptance is projected.",
        ["Utility/Collections/LuminPackMarshal.HashSetStrings.cs::TryWriteDenseStringSet"] = "Dense string HashSet layout proof, reservation and entry traversal. Compact pair records use the projected Latin-1 pair writers.",
        ["Utility/Collections/Trees/LuminTreeStorage.PairKernels.cs::CanTransfer"] = "Generic field offset proof and eligibility. The padded pair transfer is projected.",
        ["Utility/Collections/Trees/LuminTreeStorage.cs::IsStrictlyAscending"] = "Sorted tree construction ordering check over managed collections.",
        ["Utility/Compression/LuminCompressor.Lum3.Decode.cs::Decode"] = "Modern .NET LUM3 match expansion and validated command decoding.",
        ["Utility/Compression/LuminCompressor.Lum3.Decode.cs::Expand"] = "Modern .NET LUM3 match expansion and validated command decoding.",
        ["Utility/Compression/LuminCompressor.Lum3.Decode.cs::ShufflePeriod"] = "Modern .NET LUM3 match expansion and validated command decoding.",
        ["Utility/Compression/LuminCompressor.Lum3.Delta.cs::Filter"] = "Modern .NET LUM3 delta plane filtering and prefix reconstruction.",
        ["Utility/Compression/LuminCompressor.Lum3.Delta.cs::Invert"] = "Modern .NET LUM3 delta plane filtering and prefix reconstruction.",
        ["Utility/Compression/LuminCompressor.Lum3.Delta.cs::Prefix"] = "Modern .NET LUM3 delta plane filtering and prefix reconstruction.",
        ["Utility/Compression/LuminCompressor.Lum3.Lengths.cs::EscapeMask"] = "Modern .NET LUM3 length packing, escape masks and byte permutations.",
        ["Utility/Compression/LuminCompressor.Lum3.Lengths.cs::Pack"] = "Modern .NET LUM3 length packing, escape masks and byte permutations.",
        ["Utility/Compression/LuminCompressor.Lum3.Lengths.cs::Permute"] = "Modern .NET LUM3 length packing, escape masks and byte permutations.",
        ["Utility/Compression/LuminCompressor.Lum3.Lengths.cs::Unpack"] = "Modern .NET LUM3 length packing, escape masks and byte permutations.",
        ["Utility/Compression/LuminCompressor.Lum3.Planes.cs::Join"] = "Modern .NET LUM3 byte plane interleaving and separation.",
        ["Utility/Compression/LuminCompressor.Lum3.Planes.cs::Join128"] = "Modern .NET LUM3 byte plane interleaving and separation.",
        ["Utility/Compression/LuminCompressor.Lum3.Planes.cs::Join256"] = "Modern .NET LUM3 byte plane interleaving and separation.",
        ["Utility/Compression/LuminCompressor.Lum3.Planes.cs::Join512"] = "Modern .NET LUM3 byte plane interleaving and separation.",
        ["Utility/Compression/LuminCompressor.Lum3.Planes.cs::Split"] = "Modern .NET LUM3 byte plane interleaving and separation.",
        ["Utility/Compression/LuminCompressor.Lum3.Planes.cs::Split128"] = "Modern .NET LUM3 byte plane interleaving and separation.",
        ["Utility/Compression/LuminCompressor.Lum3.Planes.cs::Split256"] = "Modern .NET LUM3 byte plane interleaving and separation.",
        ["Utility/Compression/LuminCompressor.Lum3.Planes.cs::Split512"] = "Modern .NET LUM3 byte plane interleaving and separation.",
        ["Utility/Compression/LuminCompressor.Lum3.Structured.cs::BitStream"] = "Modern .NET LUM3 progression and fixed-width column encoding.",
        ["Utility/Compression/LuminCompressor.Lum3.Structured.cs::Pack"] = "Modern .NET LUM3 progression and fixed-width column encoding.",
        ["Utility/Compression/LuminCompressor.Lum3.Structured.cs::Pack512"] = "Modern .NET LUM3 progression and fixed-width column encoding.",
        ["Utility/Compression/LuminCompressor.Lum3.Structured.cs::Progression"] = "Modern .NET LUM3 progression and fixed-width column encoding.",
        ["Utility/Compression/LuminCompressor.Lum3.Structured.cs::Unpack512"] = "Modern .NET LUM3 progression and fixed-width column encoding.",
        ["Utility/Compression/LuminCompressor.Lum3.Structured.cs::VectorColumns"] = "Modern .NET LUM3 progression and fixed-width column encoding.",
        ["Utility/Compression/LuminCompressor.Lum3.Template.cs::TryTemplate"] = "Modern .NET LUM3 template detection over bounded record samples.",
        ["Utility/Compression/LuminCompressor.Lum3.cs::Literal32"] = "Modern .NET LUM3 fixed-width literal copies with portable block fallback.",
        ["Utility/Compression/LuminCompressor.Lum3.cs::Move16"] = "Modern .NET LUM3 fixed-width literal copies with portable block fallback.",
        ["Utility/Memory/LuminPackMarshal.BigInteger.cs::ReadNegativeBigInteger"] = "BigInteger construction and scratch lifetime. Magnitude operations are projected.",
        ["Utility/Memory/LuminPackMarshal.HashSet.cs::TryRetainIntegerSet"] = "Retained HashSet bucket validation and version update. Dense bucket reads and writes are projected.",
        ["Utility/Memory/LuminPackMarshal.StableStringKeys.cs::MatchOrderedKey"] = "Ordered key length dispatch and comparison. Short Latin-1 matching is shared with the projected Latin-1 helpers.",
        ["Utility/Memory/LuminPackMarshal.cs::FastMod"] = "Hash bucket remainder selection for dictionary and set construction.",
        ["Utility/Memory/Simd/LuminPackMarshal.Copy.cs::CopyCollectionPayload"] = "Managed copy policy, destination ownership and final cpblk fallback.",
        ["Utility/Memory/Simd/LuminPackMarshal.Copy.cs::Detect"] = "Managed processor classification. Native code queries the Burst ISA directly.",
        ["Utility/Memory/Simd/LuminPackMarshal.Copy.cs::CopyBlockUnaligned(T[] current, scoped ReadOnlySpan<byte> payload)"] = "Managed destination reuse, alias checks and copy selection.",
        ["Utility/Memory/Simd/LuminPackMarshal.Copy.cs::CopyBlockUnaligned(int count, scoped ReadOnlySpan<byte> payload)"] = "Managed array allocation and payload copy selection.",
        ["Utility/Memory/Simd/LuminPackMarshal.Copy.cs::CopyBlockUnaligned(ref byte destination, ref byte src, uint byteCount, bool destinationIsNew, bool collection)"] = "Managed copy policy, destination ownership and final cpblk fallback.",
        ["Utility/Memory/Simd/LuminPackMarshal.Copy.cs::CopyBlockUnaligned(ref byte destination, scoped ReadOnlySpan<byte> payload, bool destinationIsNew = false)"] = "Managed overlap checks and ARM64 load-before-store copy selection.",
        ["Utility/Memory/Simd/LuminPackMarshal.Copy.cs::CopyDisjointSlice"] = "Managed copy policy and dispatch for validated disjoint slices.",
        ["Utility/Memory/Simd/LuminPackMarshal.Copy.cs::CopySliceGroup"] = "Managed copy policy and dispatch for validated disjoint slices.",
        ["Utility/Text/StringSerializer.BinaryUtf8.cs::EncodeReplacingUtf8Record"] = "ARM64 codec selection and replacement fallback for malformed UTF-16 records.",
        ["Utility/Text/StringSerializer.Latin1Record.cs::ReadLatin1Payload"] = "String allocation, caching and reuse. The Latin-1 comparison and widening operations are projected.",
        ["Utility/Text/StringSerializer.Latin1Record.cs::ReadLatin1PayloadSlow"] = "String allocation, caching and reuse. The Latin-1 comparison and widening operations are projected.",
        ["Utility/Text/StringSerializer.Latin1Record.cs::MatchesLongRunPayload"] = "Modern .NET compact Latin-1 record narrowing, expansion and comparison.",
        ["Utility/Text/StringSerializer.Latin1Record.cs::RunBlockDifference"] = "Modern .NET compact Latin-1 record narrowing, expansion and comparison.",
        ["Utility/Text/StringSerializer.Latin1Record.cs::StoreRunBlock"] = "Modern .NET compact Latin-1 record narrowing, expansion and comparison.",
        ["Utility/Text/StringSerializer.cs::DecodeAsciiString"] = "Managed strings, property names and error handling. The literal, widening and codec kernels are projected.",
        ["Utility/Text/StringSerializer.cs::TryReadShortAsciiString"] = "Length and hardware dispatch for short managed strings shared by native and Protobuf readers.",
        ["Utility/Text/StringSerializer.cs::ReadShortAsciiString"] = "Managed strings, property names and error handling. The literal, widening and codec kernels are projected.",
        ["Utility/Text/StringSerializer.cs::ReadUtf16Payload"] = "Managed strings, property names and error handling. The literal, widening and codec kernels are projected.",
        ["Utility/Text/StringSerializer.cs::DeserializeUtf8"] = "Managed strings, property names and error handling. The literal, widening and codec kernels are projected.",
        ["Utility/Text/StringSerializer.cs::ReadUtf16PayloadSlow"] = "Managed string allocation and UTF-16 decoding fallback.",
    };

    /// <summary>Checks the entire Core tree, including files not yet listed by any projection.</summary>
    /// <param name="root">Core source directory.</param><param name="framework">Active Core symbols.</param>
    /// <param name="projected">Exact source locations already verified by the independent token audit.</param>
    /// <param name="report">Optional method inventory.</param><returns>Whether every method has a known owner.</returns>
    internal static bool Check(string root, CSharpParseOptions framework, HashSet<(string, int)> projected, string? report)
    {
        var owners = Owners();
        var rows = new List<string> { "Core source\tMethod\tDisposition" };
        int direct = 0;
        bool valid = true;
        foreach (string path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string file = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (file.Split('/').Any(part => part is "bin" or "obj"))
                continue;
            string source = File.ReadAllText(path);
            if (!Intrinsic.IsMatch(source))
                continue;
            var syntax = CSharpSyntaxTree.ParseText(source, framework).GetRoot();
            foreach (var method in syntax.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                if (!Intrinsic.IsMatch(string.Join(" ", method.DescendantTokens().Select(token => token.Text))))
                    continue;
                string name = method.Identifier.ValueText;
                int line = method.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                string? reason;
                if (projected.Contains((file, method.SpanStart)))
                {
                    reason = "Projected";
                    direct++;
                }
                else if (!owners.Remove(file + "::" + name, out reason) &&
                         !owners.Remove(file + "::" + name + method.ParameterList.NormalizeWhitespace().ToFullString(), out reason))
                {
                    Console.Error.WriteLine($"Unclassified SIMD method {file}:{line} {name}{method.ParameterList}.");
                    valid = false;
                }
                rows.Add($"{file}:{line}\t{name}\t{reason}");
            }
        }
        foreach (string owner in owners.Keys)
        {
            Console.Error.WriteLine($"Stale SIMD owner {owner}.");
            valid = false;
        }
        if (report != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report))!);
            File.WriteAllLines(report, rows);
        }
        Console.WriteLine($"SIMD inventory: {direct} projected, {rows.Count - 1 - direct} other methods.");
        return valid;
    }
}
