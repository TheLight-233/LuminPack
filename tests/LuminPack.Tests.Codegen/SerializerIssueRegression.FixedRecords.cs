using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static partial class SerializerIssueRegression
{
    /// <summary>Verifies fixed object reservations and width-preserving named record fields.</summary>
    /// <param name="references">Platform and runtime references.</param>
    internal static void RunFixedRecordReservations(MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Buffers;
            using System.Collections.Generic;
            using System.Numerics;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Core;
            using LuminPack.Option;
            using LuminPack.Utility;

            [LuminPackable] public sealed class FixedRecord
            {
                public int Number;
                public Vector3 Position;
                public long Ticks;
                public Guid Tag;
            }

            [LuminPackable, System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
            public sealed class TimedFlag
            {
                public int Id, Group;
                public DateTime Stamp;
                public int Score;
                public bool Active;
            }

            [LuminPackable, System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 1)]
            public sealed class SplitFlags
            {
                public int Id;
                public bool First;
                public Guid Token;
                public bool Last;
            }

            [LuminPackable] public sealed class ShortRecord { public int A, B, C, D, E, F; }
            [LuminPackable] public sealed class LongerRecord { public int A, B, C, D, E, F, G; }

            [LuminPackable] public sealed class ObservedRecord
            {
                public int Number { get; set; }
                [LuminPackOnSerializing] public void Before() => Number += 1;
                [LuminPackOnSerialized] public void After() => Number += 2;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed partial class VersionRecord
            {
                [LuminPackOrder(0)] public Guid Tag;
                [LuminPackOrder(1)] public DateTime Time;
                [LuminPackOrder(2)] public int[] Numbers;
                [LuminPackOrder(3)] public Dictionary<int, int> Pairs;
                [LuminPackOrder(4)] public Dictionary<int, string> Text;
            }

            public enum Flag : ushort { Ready = 65531 }
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed partial class VersionSample
            {
                [LuminPackOrder(0)] public byte Index;
                [LuminPackOrder(1)] public long Tick;
                [LuminPackOrder(2)] public Flag State;
                [LuminPackOrder(3)] public int Count;
                [LuminPackOrder(4)] public string Label;
                [LuminPackOrder(5)] public bool Valid;
                [LuminPackOrder(6)] public float Peak;
                [LuminPackOrder(7)] public short Low;
                [LuminPackOrder(8)] public double Average;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed partial class VersionLabel
            {
                [LuminPackOrder(0)] public short Row;
                [LuminPackOrder(1)] public byte Column;
                [LuminPackOrder(2)] public long Key;
                [LuminPackOrder(3)] public string Name;
                [LuminPackOrder(4)] public string Text;
            }
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed partial class OldLabel
            {
                [LuminPackOrder(0)] public long Key;
                [LuminPackOrder(1)] public string Name;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
            public sealed partial class TrackedLabel
            {
                [LuminPackOrder(0)] public string Name;
                [LuminPackOrder(1)] public Flag State;
                [LuminPackOrder(2)] public string Text;
                [LuminPackOrder(3)] public long Key;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
            public sealed partial class EarlierLabel
            {
                [LuminPackOrder(0)] public long Key;
                [LuminPackOrder(1)] public string Name;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
            public sealed class InitializedLabel
            {
                [LuminPackOrder(0)] public string Name = "initial";
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
            public sealed class TrackedProperty
            {
                [LuminPackOrder(0)] public int Number { get; set; }
            }

            [LuminPackable, LuminPackOption(TrackReferences = true)]
            public sealed class CompactPoint
            {
                public int Left;
                public long Right;
            }

            [LuminPackable, LuminPackOption(TrackReferences = true)]
            public sealed class InitializedPoint { public int Id = 3; }

            [LuminPackable, LuminPackOption(TrackReferences = true)]
            public sealed class FlaggedPoint { public int Id; public bool Enabled; }

            [LuminPackable, LuminPackOption(TrackReferences = true)]
            public sealed class ChainLink
            {
                public int Id;
                public ChainLink Next;
            }

            [LuminPackable, LuminPackOption(TrackReferences = true, MaxDepth = 2)]
            public sealed class LimitedLink
            {
                public int Id;
                public LimitedLink Next;
            }

            [LuminPackable] public sealed class PositionalRecord
            {
                public string Text { get; set; }
                public List<Vector3> Positions;
            }

            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed partial class VersionVectors
            {
                [LuminPackOrder(0)] public List<string> Names;
                [LuminPackOrder(1)] public string[] Notes;
                [LuminPackOrder(2)] public List<int> Codes;
                [LuminPackOrder(3)] public string Title;
                [LuminPackOrder(4)] public string Summary;
                [LuminPackOrder(5)] public string Label;
                [LuminPackOrder(6)] public string Source;
                [LuminPackOrder(7)] public string Group;
                [LuminPackOrder(8)] public string Footer;
                [LuminPackOrder(9)] public int[] Trailer;
            }

            public readonly struct ObservingProfile : ILuminPackOptions
            {
                /// <inheritdoc/>
                public TResult ReadJsonValue<TOperation, TResult>(scoped ref global::LuminPack.Core.LuminPackJsonReader reader)
                    where TOperation : struct, global::LuminPack.Option.ILuminPackJsonReadOperation<TResult> =>
                    ObservedCodec.ReadJsonValue<TOperation, TResult>(ref reader);

                /// <inheritdoc/>
                public void WriteJsonValue<TOperation, TValue>(scoped ref global::LuminPack.Core.LuminPackJsonWriter writer, TValue value)
                    where TOperation : struct, global::LuminPack.Option.ILuminPackJsonWriteOperation<TValue> =>
                    ObservedCodec.WriteJsonValue<TOperation, TValue>(ref writer, value);

                /// <inheritdoc/>
                public int JsonByteCount(int units) =>
                    ObservedCodec.JsonByteCount(units);

                /// <inheritdoc/>
                public bool TryReadJsonUnit(scoped ref global::LuminPack.Core.LuminPackJsonReader reader, out char value) =>
                    ObservedCodec.TryReadJsonUnit(ref reader, out value);

                /// <inheritdoc/>
                public void WriteJsonAscii(scoped ref global::LuminPack.Core.LuminPackJsonWriter writer, byte value) =>
                    ObservedCodec.WriteJsonAscii(ref writer, value);

                /// <inheritdoc/>
                public bool ReadJsonToken<TProfile>(scoped ref global::LuminPack.Core.LuminPackJsonReader reader) where TProfile : struct, global::LuminPack.Option.ILuminPackOptions =>
                    default(global::LuminPack.Option.LuminPackTrustedJson).ReadJsonToken<TProfile>(ref reader);

                /// <inheritdoc/>
                public bool TracksJsonGrammar() =>
                    default(global::LuminPack.Option.LuminPackTrustedJson).TracksJsonGrammar();

                /// <inheritdoc/>
                public void ValidateJsonUtf8(scoped global::System.ReadOnlySpan<byte> text) =>
                    default(global::LuminPack.Option.LuminPackTrustedJson).ValidateJsonUtf8(text);

                /// <inheritdoc/>
                public void CheckJsonDepth(int depth) =>
                    global::LuminPack.Option.LuminPackJsonPolicy.CheckDepth(depth, MaxJsonDepth);

                private global::LuminPack.Option.LuminPackUtf16LengthStrings ObservedCodec
                {
                    get
                    {
                        _ = StringEncoding;
                        return default;
                    }
                }

                public int RecordBound(string? value) =>
                    default(global::LuminPack.Option.LuminPackUtf16LengthStrings).RecordBound(value);

                public ref byte WriteRecord(scoped ref global::LuminPack.Core.LuminPackWriter writer, ref byte cursor, string? value) =>
                    ref ObservedCodec.WriteRecord(ref writer, ref cursor, value);

                public void Write(scoped ref global::LuminPack.Core.LuminPackWriter writer, string? value) =>
                    ObservedCodec.Write(ref writer, value);

                public string? Read(scoped ref global::LuminPack.Core.LuminPackReader reader, string? current) =>
                    ObservedCodec.Read(ref reader, current);

                public void ReadPair(scoped ref global::LuminPack.Core.LuminPackReader reader, scoped ref string? first, scoped ref string? second) =>
                    ObservedCodec.ReadPair(ref reader, ref first, ref second);

                public void Skip(scoped ref global::LuminPack.Core.LuminPackReader reader, int maxStringLength) =>
                    ObservedCodec.Skip(ref reader, maxStringLength);

                public void ReadSlots(scoped ref global::LuminPack.Core.LuminPackReader reader, scoped global::System.Span<string?> slots) =>
                    ObservedCodec.ReadSlots(ref reader, slots);

                public global::System.Buffers.OperationStatus Encode(global::System.ReadOnlySpan<char> source, global::System.Span<byte> destination, out int charsRead, out int bytesWritten, bool replaceInvalidSequences, bool isFinalBlock) =>
                    default(global::LuminPack.Option.LuminPackUtf16LengthStrings).Encode(source, destination, out charsRead, out bytesWritten, replaceInvalidSequences, isFinalBlock);

                public int Measure(string? value) =>
                    default(global::LuminPack.Option.LuminPackUtf16LengthStrings).Measure(value);

                public void WriteReserved(scoped ref global::LuminPack.Core.LuminPackWriter writer, string? value) =>
                    ObservedCodec.WriteReserved(ref writer, value);

                public void WriteText(scoped ref global::LuminPack.Core.LuminPackWriter writer, scoped global::System.ReadOnlySpan<char> text) =>
                    ObservedCodec.WriteText(ref writer, text);

                public global::System.Buffers.OperationStatus Decode(global::System.ReadOnlySpan<byte> source, global::System.Span<char> destination, out int bytesRead, out int charsWritten, bool replaceInvalidSequences, bool isFinalBlock) =>
                    default(global::LuminPack.Option.LuminPackUtf16LengthStrings).Decode(source, destination, out bytesRead, out charsWritten, replaceInvalidSequences, isFinalBlock);

                public bool SupportsUtf16Runs() =>
                    false;

                public static Action ObserveSlots;
                public void WriteSlots(scoped ref global::LuminPack.Core.LuminPackWriter writer, scoped global::System.ReadOnlySpan<string?> values)
                {
                    var observer = ObserveSlots;
                    ObserveSlots = null;
                    observer?.Invoke();
                    ObservedCodec.WriteSlots(ref writer, values);
                }

                public void WriteCheckedSlots(scoped ref global::LuminPack.Core.LuminPackWriter writer, scoped global::System.ReadOnlySpan<string?> values) =>
                    ObservedCodec.WriteCheckedSlots(ref writer, values);

                public void WritePairs(scoped ref global::LuminPack.Core.LuminPackWriter writer, scoped global::System.ReadOnlySpan<string?> keys, scoped global::System.ReadOnlySpan<string?> values) =>
                    ObservedCodec.WritePairs(ref writer, keys, values);

                public void WritePairRuns(scoped ref global::LuminPack.Core.LuminPackWriter writer, scoped global::System.ReadOnlySpan<string?> keys, scoped global::System.ReadOnlySpan<string?> values, bool allowRuns) =>
                    ObservedCodec.WritePairRuns(ref writer, keys, values, allowRuns);

                public ref byte WriteAtCursor(scoped ref global::LuminPack.Core.LuminPackWriter writer, ref byte cursor, string? value) =>
                    ref ObservedCodec.WriteAtCursor(ref writer, ref cursor, value);

                public int WriteSlotPrefix(scoped ref global::LuminPack.Core.LuminPackWriter writer, scoped global::System.ReadOnlySpan<string?> values) =>
                    default(global::LuminPack.Option.LuminPackUtf16LengthStrings).WriteSlotPrefix(ref writer, values);

                public int WritePairPrefix(scoped ref global::LuminPack.Core.LuminPackWriter writer, scoped global::System.ReadOnlySpan<global::System.Collections.Generic.KeyValuePair<string, string?>> pairs) =>
                    default(global::LuminPack.Option.LuminPackUtf16LengthStrings).WritePairPrefix(ref writer, pairs);

                public bool TryPeekCharacterCount(scoped ref global::LuminPack.Core.LuminPackReader reader, out int count) =>
                    default(global::LuminPack.Option.LuminPackUtf16LengthStrings).TryPeekCharacterCount(ref reader, out count);

                public bool TryPeekUtf16Payload(scoped ref global::LuminPack.Core.LuminPackReader reader, int length, out int bytes, out bool latin1) =>
                    default(global::LuminPack.Option.LuminPackUtf16LengthStrings).TryPeekUtf16Payload(ref reader, length, out bytes, out latin1);

                public global::LuminPack.Option.LuminPackStringEncoding Encoding => default(global::LuminPack.Option.LuminPackUtf16LengthStrings).Encoding;

                public global::LuminPack.Option.LuminPackStringRecording Recording => default(global::LuminPack.Option.LuminPackUtf16LengthStrings).Recording;

                public byte BinaryProfile => ObservedCodec.BinaryProfile;

                public static Action Observe;
                public LuminPackStringEncoding StringEncoding
                {
                    get
                    {
                        var observer = Observe;
                        Observe = null;
                        observer?.Invoke();
                        return LuminPackStringEncoding.UTF16;
                    }
                }
                public LuminPackStringRecording StringRecording => LuminPackStringRecording.Length;
                public StandardFormat StandardFormat => new('G');
                public int MaxJsonDepth => 1024;
                public bool ValidateJsonSyntax => false;
            }

            public static class Entry
            {
                public static void Check()
                {
                    CheckBooleanOffsets();
                    var shortBytes = LuminPackSerializer.Serialize(new ShortRecord { F = -13 });
                    var longerBytes = LuminPackSerializer.Serialize(new LongerRecord { G = 37 });
                    if (LuminPackSerializer.Deserialize<ShortRecord>(shortBytes).F != -13 ||
                        LuminPackSerializer.Deserialize<LongerRecord>(longerBytes).G != 37)
                        throw new InvalidOperationException("Fixed reader budget changed a field value.");
                    var tag = Guid.Parse("e186a0d6-8d67-4ddb-ab14-05f84307de98");
                    var record = new FixedRecord { Number = 17, Position = new Vector3(1, -2, 3), Ticks = -27, Tag = tag };
                    byte[] bytes = LuminPackSerializer.Serialize(record);
                    Span<byte> expected = stackalloc byte[41];
                    ReadOnlySpan<byte> prefix = stackalloc byte[]
                    {
                        4, 17, 0, 0, 0,
                        0, 0, 0x80, 0x3F, 0, 0, 0, 0xC0, 0, 0, 0x40, 0x40,
                        0xE5, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF
                    };
                    prefix.CopyTo(expected);
                    tag.TryWriteBytes(expected[25..]);
                    if (!bytes.AsSpan().SequenceEqual(expected) ||
                        LuminPackSerializer.Deserialize<FixedRecord>(bytes).Position != record.Position)
                        throw new Exception("Fixed record width or bytes changed.");
                    if (!LuminPackSerializer.Serialize<FixedRecord>(null).AsSpan().SequenceEqual(new byte[] { 255 }))
                        throw new Exception("The allocating fixed root changed the null marker.");

                    using var buffer = new LuminBufferWriter(true);
                    foreach (int length in new[] { 3, 4096 })
                    {
                        var items = new FixedRecord[length];
                        items[0] = record;
                        items[^1] = record;
                        buffer.Reset();
                        LuminPackSerializer.Serialize(items, buffer);
                        var encoded = buffer.GetSpan();
                        if (encoded.Length != length + 84 || encoded[45] != 255 || !encoded[4..45].SequenceEqual(expected) ||
                            !encoded[^41..].SequenceEqual(expected))
                            throw new Exception("Fixed array window or fallback changed the wire.");
                        if (!LuminPackSerializer.Serialize(items).AsSpan().SequenceEqual(encoded))
                            throw new Exception("The allocating array kept its excess null-element room or changed its bytes.");
                        FixedRecord[] copy = null;
                        LuminPackSerializer.Deserialize(encoded, ref copy);
                        if (copy[1] != null || copy[^1].Tag != tag)
                            throw new Exception("Fixed array null or non-null element changed.");
                    }
                    buffer.Reset();
                    var fixedItems = new[] { record, record, record };
                    LuminPackSerializer.Serialize(fixedItems, buffer);
                    if (buffer.CurrentIndex != 127 || !LuminPackSerializer.Serialize(fixedItems).AsSpan().SequenceEqual(buffer.GetSpan()))
                        throw new Exception("The exact allocating array changed the non-null element bytes.");

                    var observed = new ObservedRecord { Number = 31 };
                    var observedCopy = LuminPackSerializer.Deserialize<ObservedRecord>(LuminPackSerializer.Serialize(observed));
                    if (observedCopy.Number != 32 || observed.Number != 34)
                        throw new Exception("Fixed field optimization changed the auto-property callbacks.");

                    var version = new VersionRecord
                    {
                        Tag = tag,
                        Time = new DateTime(635821056000000000, DateTimeKind.Utc),
                        Numbers = [2, 3, 5],
                        Pairs = new() { [7] = 11, [13] = 17, [19] = 23 },
                        Text = new() { [29] = "Cat" },
                    };
                    version.Pairs.Remove(13);
                    bytes = LuminPackSerializer.Serialize(version);
                    const int descriptors = 11;
                    const int payload = descriptors + 5 * 8;
                    if (bytes[0] != 251 || bytes[1] != 0x42 || bytes[2] != 5 ||
                        bytes[descriptors + 7] != 16 || bytes[descriptors + 15] != 8 ||
                        bytes[descriptors + 23] != 255 || bytes[descriptors + 31] != 255 || bytes[descriptors + 39] != 255 ||
                        !bytes.AsSpan(payload, 16).SequenceEqual(tag.ToByteArray()) ||
                        LuminPackReader.Read<int>(ref bytes.AsSpan(payload + 24, sizeof(int))[0]) != 16 ||
                        LuminPackReader.Read<int>(ref bytes.AsSpan(payload + 44, sizeof(int))[0]) != 20)
                        throw new Exception("Versioned fixed or scoped member framing changed.");
                    var versionCopy = LuminPackSerializer.Deserialize<VersionRecord>(bytes);
                    if (versionCopy.Tag != tag || versionCopy.Time.ToBinary() != version.Time.ToBinary() ||
                        !versionCopy.Numbers.AsSpan().SequenceEqual(version.Numbers) || versionCopy.Pairs.Count != 2 ||
                        versionCopy.Pairs[19] != 23 || versionCopy.Text[29] != "Cat")
                        throw new Exception("Named raw or variable payload changed.");
                    LuminPackWriter.Write(ref bytes.AsSpan(payload + 24, sizeof(int))[0], 17);
                    try
                    {
                        _ = LuminPackSerializer.Deserialize<VersionRecord>(bytes);
                        throw new Exception("A mismatched scoped payload length was accepted.");
                    }
                    catch (FormatException) { }

                    var positional = new PositionalRecord { Text = "point", Positions = new() { Vector3.UnitX } };
                    ObservingProfile.Observe = () => positional.Positions.Add(Vector3.UnitY);
                    bytes = LuminPackSerializer.Serialize<PositionalRecord, ObservingProfile>(positional);
                    if (!bytes.AsSpan().SequenceEqual(LuminPackSerializer.Serialize(positional)))
                        throw new Exception("A positional span was captured before the custom string profile ran.");

                    ObservingProfile.Observe = () =>
                    {
                        version.Numbers = [7, 11];
                        version.Pairs.Add(31, 37);
                    };
                    bytes = LuminPackSerializer.Serialize<VersionRecord, ObservingProfile>(version);
                    if (!bytes.AsSpan().SequenceEqual(LuminPackSerializer.Serialize(version)))
                        throw new Exception("A versioned collection was captured before the custom schema profile ran.");

                    var vectors = new VersionVectors { Names = ["one", "", null], Notes = ["old"], Codes = [13] };
                    ObservingProfile.ObserveSlots = () =>
                    {
                        vectors.Notes = [null, "\u03BB", "two"];
                        vectors.Codes.Add(-17);
                        vectors.Trailer = [19, 23];
                    };
                    bytes = LuminPackSerializer.Serialize<VersionVectors, ObservingProfile>(vectors);
                    if (ObservingProfile.ObserveSlots != null || !bytes.AsSpan().SequenceEqual(LuminPackSerializer.Serialize(vectors)))
                        throw new Exception("A versioned text vector skipped the custom codec or captured a later field early.");
                    var vectorCopy = LuminPackSerializer.Deserialize<VersionVectors>(bytes);
                    if (vectorCopy.Names.Count != 3 || vectorCopy.Names[2] != null || !vectorCopy.Notes.AsSpan().SequenceEqual(vectors.Notes) ||
                        vectorCopy.Codes.Count != 2 || vectorCopy.Codes[1] != -17 || vectorCopy.Trailer is not [19, 23])
                        throw new Exception("A versioned vector lost its individual length or changed its payload.");
                    CheckVersionTextSequences();
                    CheckVersionScalarRuns();
                    CheckTrackedLabel();
                    CheckVersionPrefixReuse();
                }

                private static void CheckBooleanOffsets()
                {
                    // The byte a mask would inspect if it skipped the DateTime is deliberately noncanonical.
                    var timed = new TimedFlag { Id = 1, Group = 2, Stamp = new DateTime(0x42424242424242L), Score = 7, Active = true };
                    byte[] bytes = LuminPackSerializer.Serialize(timed);
                    var reused = new TimedFlag();
                    var original = reused;
                    LuminPackSerializer.Deserialize(bytes, ref reused);
                    if (!ReferenceEquals(original, reused) || !reused.Active || reused.Stamp != timed.Stamp ||
                        !LuminPackSerializer.Deserialize<TimedFlag>(bytes).Active)
                        throw new Exception("A Boolean mask included bytes from a preceding timestamp.");

                    // Zero bytes at the old offset must not hide an invalid Boolean at the real offset.
                    timed.Stamp = default;
                    bytes = LuminPackSerializer.Serialize(timed);
                    bytes[^1] = 2;
                    try
                    {
                        LuminPackSerializer.Deserialize(bytes, ref reused);
                        throw new Exception("An invalid Boolean after a timestamp was accepted.");
                    }
                    catch (System.IO.InvalidDataException) { }

                    var split = new SplitFlags { First = true, Token = Guid.Empty, Last = true };
                    bytes = LuminPackSerializer.Serialize(split);
                    var copy = LuminPackSerializer.Deserialize<SplitFlags>(bytes);
                    if (!copy.First || !copy.Last || copy.Token != split.Token)
                        throw new Exception("A raw field separated two incorrectly decoded Booleans.");
                    foreach (int offset in new[] { 1 + sizeof(int), bytes.Length - 1 })
                    {
                        bytes[offset] = 0xff;
                        try
                        {
                            _ = LuminPackSerializer.Deserialize<SplitFlags>(bytes);
                            throw new Exception("An invalid Boolean adjacent to raw storage was accepted.");
                        }
                        catch (System.IO.InvalidDataException) { }
                        bytes[offset] = 1;
                    }
                }

                private static void CheckVersionPrefixReuse()
                {
                    var item = new VersionLabel { Row = -2, Column = 251, Key = long.MaxValue, Name = "line", Text = "\u03bb" };
                    var original = new VersionLabel { Row = 7, Name = new string(item.Name.ToCharArray()), Text = "old" };
                    var target = original;
                    var name = original.Name;
                    byte[] bytes = LuminPackSerializer.Serialize(item);
                    for (int end = 11 + 5 * sizeof(long); end < bytes.Length; end++)
                    {
                        ReadOnlySpan<byte> input = bytes.AsSpan(0, end);
                        // A fresh receiver uses the original staged reader for the same truncated input.
                        VersionLabel fresh = null;
                        var baseline = new LuminPackReader(ref input);
                        var reader = new LuminPackReader(ref input);
                        Exception expected = null, actual = null;
                        try { LuminPackSerializer.Deserialize(ref baseline, ref fresh); }
                        catch (Exception error) { expected = error; }
                        try { LuminPackSerializer.Deserialize(ref reader, ref target); }
                        catch (Exception error) { actual = error; }
                        if (expected == null || expected.GetType() != actual?.GetType() || reader.Position != baseline.Position ||
                            fresh != null || !ReferenceEquals(original, target) || target.Row != 7 || target.Column != 0 ||
                            target.Key != 0 || !ReferenceEquals(name, target.Name) || target.Text != "old")
                            throw new Exception($"Truncated version prefix at {end} changed publication or cursor {baseline.Position} to {reader.Position}.");
                    }
                    LuminPackSerializer.Deserialize(bytes, ref target);
                    if (!ReferenceEquals(original, target) || target.Row != item.Row || target.Column != item.Column ||
                        target.Key != item.Key || !ReferenceEquals(name, target.Name) || target.Text != item.Text)
                        throw new Exception("A positional prefix changed its field values or string reuse.");
                    bytes = LuminPackSerializer.Serialize(new OldLabel { Key = 19, Name = "legacy" });
                    LuminPackSerializer.Deserialize(bytes, ref target);
                    if (!ReferenceEquals(original, target) || target.Row != 0 || target.Column != 0 || target.Key != 19 ||
                        target.Name != "legacy" || target.Text != null)
                        throw new Exception("A mapped label used positional field offsets.");
                }

                private static void CheckTrackedLabel()
                {
                    var item = new TrackedLabel { Name = "kept", State = Flag.Ready, Text = "\u03bb", Key = long.MaxValue };
                    byte[] bytes = LuminPackSerializer.Serialize(item);
                    string name = new string(item.Name.ToCharArray());
                    var original = new TrackedLabel { Name = name, Text = "old", Key = 7 };
                    var target = original;
                    for (int end = 0; end < bytes.Length; end++)
                    {
                        // The custom profile delegates to the same codec through the general staged reader.
                        ReadOnlySpan<byte> input = bytes.AsSpan(0, end);
                        var baseline = new LuminPackReader(ref input);
                        var reader = new LuminPackReader(ref input);
                        var other = new TrackedLabel { Name = name, Text = "old", Key = 7 };
                        Exception expected = null, actual = null;
                        try { LuminPackSerializer.Deserialize<TrackedLabel, ObservingProfile>(ref baseline, ref other); }
                        catch (Exception error) { expected = error; }
                        try { LuminPackSerializer.Deserialize(ref reader, ref target); }
                        catch (Exception error) { actual = error; }
                        if (expected == null || expected.GetType() != actual?.GetType() || reader.Position != baseline.Position ||
                            !ReferenceEquals(target, original) || !ReferenceEquals(target.Name, name) ||
                            target.State != 0 || target.Text != "old" || target.Key != 7)
                            throw new Exception($"Truncated tracked field at {end} changed the receiver or failure boundary.");
                    }
                    LuminPackSerializer.Deserialize(bytes, ref target);
                    if (!ReferenceEquals(original, target) || !ReferenceEquals(name, target.Name) ||
                        target.State != item.State || target.Text != item.Text || target.Key != item.Key)
                        throw new Exception("A tracked definition lost a staged field or an existing identity.");
                    var earlier = new EarlierLabel { Key = -5, Name = "mapped" };
                    bytes = LuminPackSerializer.Serialize(earlier);
                    LuminPackSerializer.Deserialize(bytes, ref target);
                    if (!ReferenceEquals(original, target) || target.Name != earlier.Name || target.Key != earlier.Key ||
                        target.State != 0 || target.Text != null)
                        throw new Exception("A tracked definition bypassed its descriptor map.");
                    var latest = new EarlierLabel { Key = 17, Name = "next" };
                    bytes = LuminPackSerializer.Serialize(new[] { earlier, latest, earlier });
                    if (!bytes.AsSpan().SequenceEqual(LuminPackSerializer.Serialize<EarlierLabel[], ObservingProfile>(new[] { earlier, latest, earlier })))
                        throw new Exception("Short tracked version bytes differ from the component writer.");
                    var rows = new TrackedLabel[135];
                    for (int i = 0; i < rows.Length; i++)
                        rows[i] = new TrackedLabel { Name = i % 2 == 0 ? null : "name", Key = 71L - i,
                            Text = i % 3 == 0 ? "" : "\u03bb", State = Flag.Ready };
                    rows[133] = rows[127];
                    rows[134] = rows[128];
                    byte[] actualRows = LuminPackSerializer.Serialize(rows);
                    byte[] expectedRows = LuminPackSerializer.Serialize<TrackedLabel[], ObservingProfile>(rows);
                    if (!actualRows.AsSpan().SequenceEqual(expectedRows))
                        throw new Exception("Short UTF-16 records changed a marker, id, ordinal or field.");
                    var mapped = LuminPackSerializer.Deserialize<TrackedLabel[]>(bytes);
                    if (mapped[1].Key != latest.Key || mapped[1].Name != latest.Name || mapped[1].Text != null ||
                        !ReferenceEquals(mapped[0], mapped[2]) || ReferenceEquals(mapped[0], mapped[1]))
                        throw new Exception("A short mapped record used the receiving layout or lost an alias.");
                }

                private static void CheckVersionScalarRuns()
                {
                    var sample = new VersionSample
                    {
                        Index = 251, Tick = long.MinValue, State = Flag.Ready, Count = -19, Label = "meter", Valid = true,
                        Peak = 17.75f, Low = -127, Average = 4.25
                    };
                    byte[] bytes = LuminPackSerializer.Serialize(sample);
                    const int start = 11 + 9 * sizeof(long);
                    const int flag = start + 15 + sizeof(int) + 5;
                    for (int end = start; end <= bytes.Length; end++)
                    {
                        var retained = new VersionSample { Count = 73, Label = new string("meter".ToCharArray()), Average = -1 };
                        var target = retained;
                        var label = retained.Label;
                        ReadOnlySpan<byte> input = bytes.AsSpan(0, end);
                        var reader = new LuminPackReader(ref input);
                        bool failed = false;
                        try { LuminPackSerializer.Deserialize(ref reader, ref target); }
                        catch (Exception error) when (error is System.IO.InvalidDataException || error.GetType().Name == "LuminPackException")
                        {
                            failed = true;
                        }
                        if (failed != (end < bytes.Length) || !ReferenceEquals(retained, target) || !ReferenceEquals(label, target.Label))
                            throw new Exception("A versioned scalar run changed completion or reuse.");
                        if (failed && (target.Index != 0 || target.Tick != 0 || target.Count != 73 || target.Average != -1))
                            throw new Exception("A truncated scalar run published its staging fields.");
                        if (!failed && (reader.Position != end || target.Index != sample.Index || target.Tick != sample.Tick ||
                            target.State != sample.State || target.Count != sample.Count || !target.Valid ||
                            target.Peak != sample.Peak || target.Low != sample.Low || target.Average != sample.Average))
                            throw new Exception("A versioned scalar run consumed the wrong width.");
                    }
                    bytes[flag] = 2;
                    try
                    {
                        _ = LuminPackSerializer.Deserialize<VersionSample>(bytes);
                        throw new Exception("A versioned scalar run skipped Boolean validation.");
                    }
                    catch (System.IO.InvalidDataException) { }
                }

                private static void CheckVersionTextSequences()
                {
                    using var output = new LuminBufferWriter(true);
                    int initial = output.TotalLength;
                    var value = new VersionVectors
                    {
                        Names = [null, "", "first", new string('\u03bb', initial + 33), "tail"],
                        Notes = ["next", new string('x', 2 * initial + 127), null, "\u4e16\u754c"],
                        Codes = [17, -11],
                        Title = "name", Summary = "", Label = null, Source = "\u4e2d\u6587", Group = "group", Footer = new string('z', 65),
                        Trailer = [int.MinValue, 0, int.MaxValue]
                    };
                    byte[] expected = LuminPackSerializer.Serialize<VersionVectors, ObservingProfile>(value);
                    LuminPackSerializer.Serialize(in value, output);
                    if (output.TotalLength <= initial || !output.GetSpan().SequenceEqual(expected))
                        throw new Exception("A growing versioned text sequence lost its completed prefix or its length.");
                    output.Reset();
                    _ = ((IBufferWriter<byte>)output).GetSpan(2 * expected.Length);
                    LuminPackSerializer.Serialize(in value, output);
                    if (!output.GetSpan().SequenceEqual(expected))
                        throw new Exception("A retained text window changed a versioned list or array record.");
                    value.Names = [];
                    value.Notes = null;
                    expected = LuminPackSerializer.Serialize<VersionVectors, ObservingProfile>(value);
                    if (!LuminPackSerializer.Serialize(value).AsSpan().SequenceEqual(expected))
                        throw new Exception("A versioned text sequence changed a null or empty header.");
                }
            }
            """;
        Execute(references, source, "FixedRecordReservations", result =>
        {
            string[] files = result.Results.SelectMany(item => item.GeneratedSources)
                .Select(item => item.SourceText.ToString()).ToArray();
            if (!files.Any(text => text.Contains("struct FixedRecordFormatter", StringComparison.Ordinal) &&
                    text.Contains("ReserveRecord(ref cursor", StringComparison.Ordinal)) ||
                !files.Any(text => text.Contains("struct FixedRecordArrayFormatter", StringComparison.Ordinal) &&
                    text.Contains("RecordRoom(ref cursor)", StringComparison.Ordinal)))
                throw new InvalidOperationException("The fixed object or array lost its shared capacity check.");
            MethodDeclarationSyntax Reader(string name) => result.GeneratedTrees.SelectMany(tree => tree.GetRoot().DescendantNodes())
                .OfType<StructDeclarationSyntax>().Where(type => type.Identifier.ValueText == name)
                .SelectMany(type => type.Members.OfType<MethodDeclarationSyntax>())
                .Single(method => method.Identifier.ValueText == "Read" && method.Body != null &&
                    method.ParameterList.Parameters[0].Type!.ToString().EndsWith("LuminPackReader", StringComparison.Ordinal));
            var read = Reader("ShortRecordFormatter");
            if (!read.AttributeLists.ToString().Contains("AggressiveInlining", StringComparison.Ordinal) ||
                !read.ToString().Contains("ReadNullMarker", StringComparison.Ordinal) ||
                !read.ToString().Contains("CanBatchFields", StringComparison.Ordinal) ||
                !read.ToString().Contains("EnsureReadable", StringComparison.Ordinal))
                throw new InvalidOperationException("The short fixed reader lost its inlining hint or checked field paths.");
            if (Reader("LongerRecordFormatter").AttributeLists.ToString().Contains("AggressiveInlining", StringComparison.Ordinal))
                throw new InvalidOperationException("The seven-field reader exceeded the inlining budget.");
            string versioned = files.Single(text => text.Contains("struct VersionRecordFormatter", StringComparison.Ordinal) &&
                text.Contains("WriteVersionRecord", StringComparison.Ordinal));
            if (!versioned.Contains("WriteVersionRecord", StringComparison.Ordinal) ||
                !versioned.Contains("WriteVersionPayload", StringComparison.Ordinal))
                throw new InvalidOperationException("The versioned formatter lost its outlined descriptor record write.");
            if (versioned.Split("scope = writer.EnterVersionScope();", StringSplitOptions.None).Length != 2)
                throw new InvalidOperationException("Only the profile-dependent string dictionary should open a writer schema scope.");
            string sample = files.Single(text => text.Contains("struct VersionSampleFormatter", StringComparison.Ordinal) &&
                text.Contains("ReadVersionRecord", StringComparison.Ordinal));
            if (!sample.Contains("reader.Advance(15);", StringComparison.Ordinal) ||
                !sample.Contains("reader.Advance(14);", StringComparison.Ordinal) ||
                !sample.Contains("ReadBoolean(ref reader)", StringComparison.Ordinal))
                throw new InvalidOperationException("Expected separate checked scalar runs around a validated Boolean.");
            string tracked = files.Single(text => text.Contains("struct TrackedLabelFormatter", StringComparison.Ordinal) &&
                text.Contains("ReadVersionRecord", StringComparison.Ordinal));
            if (!tracked.Contains("receiver.Name", StringComparison.Ordinal) ||
                !tracked.Contains("receiver.Key = staged3", StringComparison.Ordinal) ||
                !tracked.Contains("ClaimReference(id,", StringComparison.Ordinal) ||
                !tracked.Contains("ReadOther(ref reader, ref value, record)", StringComparison.Ordinal))
                throw new InvalidOperationException("Expected claimed receiver staging with a mapped and custom profile fallback.");
            if (!tracked.Contains("TryWriteTrackedUtf16Version(", StringComparison.Ordinal) ||
                !tracked.Contains("WriteVersionDefinition", StringComparison.Ordinal) ||
                !tracked.Contains("WriteVersionRecord<", StringComparison.Ordinal) ||
                files.Any(text => text.Contains("struct TrackedPropertyFormatter", StringComparison.Ordinal) &&
                    text.Contains("TryWriteTrackedUtf16Version(", StringComparison.Ordinal)))
                throw new InvalidOperationException("Expected direct tracked writes with an exact profile and a full descriptor fallback.");
            if (!tracked.Contains("TryReadTrackedVersion(", StringComparison.Ordinal) ||
                !tracked.Contains("ClaimReference(number, receiver)", StringComparison.Ordinal) ||
                !tracked.Contains("AddObjectReference(number, receiver)", StringComparison.Ordinal) ||
                !tracked.Contains("state.Cursor = ref reader.Cursor", StringComparison.Ordinal))
                throw new InvalidOperationException("A short tracked definition lost its checked and staged read.");
            string initialized = files.Single(text => text.Contains("struct InitializedLabelFormatter", StringComparison.Ordinal) &&
                text.Contains("ReadVersionRecord", StringComparison.Ordinal));
            if (!initialized.Contains("value is not { } receiver", StringComparison.Ordinal) ||
                initialized.Contains("AddObjectReference(number, receiver)", StringComparison.Ordinal) ||
                files.Any(text => text.Contains("struct TrackedPropertyFormatter", StringComparison.Ordinal) &&
                    text.Contains("TryReadTrackedVersion(", StringComparison.Ordinal)))
                throw new InvalidOperationException("The short definition path must not run constructors or property accessors.");
            var compact = result.GeneratedTrees.Single(tree => tree.ToString().Contains("struct CompactPointFormatter", StringComparison.Ordinal) &&
                tree.ToString().Contains("ReadReferenceRecord", StringComparison.Ordinal));
            var bodies = compact.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(method => method.Identifier.ValueText is "ReadReferenceRecord" or "ReadRecord" or "WriteReferenceRecord").ToArray();
            foreach (var method in bodies)
            {
                string hint = method.Identifier.ValueText == "WriteReferenceRecord" ? "NoInlining" : "AggressiveInlining";
                if (!method.AttributeLists.ToString().Contains(hint, StringComparison.Ordinal))
                    throw new InvalidOperationException("Unexpected positional reference inlining hint on " + method.Identifier.ValueText);
            }
            if (bodies.Length != 3)
                throw new InvalidOperationException("Expected complete positional reference operations.");
            string window = bodies.Single(method => method.Identifier.ValueText == "ReadReferenceRecord").Body!.ToString();
            int bounds = window.IndexOf("reader.EnsureReadable(", StringComparison.Ordinal);
            if (!window.Contains("PeekInput(checked(1 + 12)", StringComparison.Ordinal) ||
                !window.Contains("CanBatchFields(", StringComparison.Ordinal) ||
                !window.Contains("ReadRecord(ref reader, ref instance);", StringComparison.Ordinal) ||
                bounds < 0 ||
                window.IndexOf("ClaimReference(", StringComparison.Ordinal) <= bounds ||
                window.IndexOf("fits && reader.Cursor == 2", StringComparison.Ordinal) <= window.IndexOf("AddObjectReference(", StringComparison.Ordinal) ||
                window.IndexOf("reader.Cursor = ref", StringComparison.Ordinal) <= window.IndexOf("fits && reader.Cursor == 2", StringComparison.Ordinal) ||
                files.Any(text => (text.Contains("struct InitializedPointFormatter", StringComparison.Ordinal) ||
                    text.Contains("struct FlaggedPointFormatter", StringComparison.Ordinal)) &&
                    text.Contains("if (!fits) reader.EnsureReadable(1);", StringComparison.Ordinal)))
                throw new InvalidOperationException("Expected checked fixed definitions only for implicit construction without field validation.");
            var stores = bodies.Single(method => method.Identifier.ValueText == "WriteReferenceRecord").Body!.Statements;
            if (!stores[0].ToString().Contains("EnsureAdditionalCapacity", StringComparison.Ordinal) ||
                !stores.Any(statement => statement.ToString().Contains("StoreVarInt(", StringComparison.Ordinal)) ||
                !stores.Any(statement => statement.ToString().Contains("CanBatchFields(", StringComparison.Ordinal)) ||
                stores.Count(statement => statement.ToString().Contains("writer.Cursor =", StringComparison.Ordinal)) != 1 ||
                stores.Last().ToString() != "writer.Cursor = ref cursor;" ||
                stores.Any(statement => statement.ToString().Contains("writer.Advance(", StringComparison.Ordinal)))
                throw new InvalidOperationException("Fixed definitions must publish their reserved header and proven fields together.");
            foreach (string owner in new[] { "ChainLinkFormatter", "LimitedLinkFormatter" })
            {
                var methods = result.GeneratedTrees.SelectMany(tree => tree.GetRoot().DescendantNodes())
                    .OfType<StructDeclarationSyntax>().Where(type => type.Identifier.ValueText == owner)
                    .SelectMany(type => type.Members.OfType<MethodDeclarationSyntax>()).ToArray();
                var definition = methods.Single(m => m.Identifier.ValueText == "ReadReferenceRecord");
                var record = methods.Single(m => m.Identifier.ValueText == "ReadRecord");
                bool compactLink = owner == "ChainLinkFormatter";
                var link = methods.SingleOrDefault(m => m.Identifier.ValueText == "WriteLink");
                if ((link != null) != compactLink || link != null &&
                    (!link.Body!.Statements[0].ToString().Contains("EnsureSufficientStack", StringComparison.Ordinal) ||
                     !link.Body.Statements[1].ToString().Contains("CheckBuffer", StringComparison.Ordinal) ||
                     !link.Body.ToString().Contains("ReferenceEquals(value, owner)", StringComparison.Ordinal) ||
                     !methods.Single(m => m.Identifier.ValueText == "WriteReferenceRecord").Body!.ToString()
                         .Contains("WriteLink<", StringComparison.Ordinal)))
                    throw new InvalidOperationException("Incorrect recursive writer identity or guard on " + owner);
                if (!Reader(owner).Body!.Statements[0].ToString().Contains("EnsureSufficientStack", StringComparison.Ordinal) ||
                    !definition.AttributeLists.ToString().Contains("NoInlining", StringComparison.Ordinal) ||
                    definition.ParameterList.Parameters.Count != (compactLink ? 3 : 2) ||
                    !record.AttributeLists.ToString().Contains(compactLink ? "AggressiveInlining" : "NoInlining", StringComparison.Ordinal))
                    throw new InvalidOperationException("Incorrect recursive reference boundary or depth policy on " + owner);
            }
            string vectors = files.Single(text => text.Contains("struct VersionVectorsFormatter", StringComparison.Ordinal) &&
                text.Contains("WriteVersionRecord", StringComparison.Ordinal));
            if (!vectors.Contains("WriteFieldRun3(ref writer, value);", StringComparison.Ordinal) ||
                !vectors.Contains("WriteVersionFields3(ref writer, value);", StringComparison.Ordinal))
                throw new InvalidOperationException("A text run before a framed field lost its separate writer or short-window fallback.");
            if (!vectors.Contains("WriteScopedField0(ref writer, value.Names)", StringComparison.Ordinal) ||
                !vectors.Contains("WriteScopedField1(ref writer, value.Notes)", StringComparison.Ordinal) ||
                vectors.Split("WriteTextSequence(ref writer,", StringSplitOptions.None).Length != 3 ||
                vectors.Split("scope = writer.EnterVersionScope();", StringSplitOptions.None).Length != 3)
                throw new InvalidOperationException("Only the two custom text vector paths should open a writer schema scope.");
        });
        CheckObjectWindows(references);
        Console.WriteLine("Passed fixed class and array reservations, callbacks, profile observation order, and version descriptor widths and scoped lengths.");
    }

    /// <summary>Verifies bounded record loops and the scalar fallbacks on runtimes without cursor limits.</summary>
    /// <param name="references">The runtime references used by the consuming project.</param>
    private static void CheckObjectWindows(MetadataReference[] references)
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using LuminPack;
            using LuminPack.Attribute;
            using LuminPack.Core;
            using LuminPack.Option;
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version, TrackReferences = true)]
            public sealed class KeyedPoint { [LuminPackOrder(0)] public long Id; }
            [LuminPackable] public sealed class Coordinates { public int X; public int Y; }
            [LuminPackable] public sealed class OptionalPoint { public int X; public long? Y; }
            [LuminPackable] public sealed class Sample { public short A; public int B; public double C; public Guid? Key; }
            [LuminPackable] public sealed class Name { public byte Marker; public string Text; }
            [LuminPackable, LuminPackOption(GeneratorType = GeneratorType.Version)] public sealed partial class Labels
            {
                [LuminPackOrder(0)] public string[] Items;
            }
            [LuminPackable] public sealed class Reading
            {
                public long Timestamp;
                public string Device;
                public string Unit;
                public float Value;
                public int Flags;
                public double Offset;
                public bool Valid;
            }
            [LuminPackable, LuminPackOption(TrackReferences = true)]
            public sealed class GuardedBranch { public GuardedBranch Next; }
            [LuminPackable, LuminPackOption(TrackReferences = true)]
            public sealed class TrackedPoint { public int X; public long Y; }

            [LuminPackable, LuminPackOption(TrackReferences = true)]
            public sealed class TrackedHook
            {
                public int Count;
                [LuminPackOnSerializing] public void Visit() => Count++;
            }
            [LuminPackable] public sealed class ObservedPoint
            {
                public int Number;
                [LuminPackOnSerializing] public void Visit() => Number++;
            }
            public static class Entry
            {
                public static void Check()
                {
                    var shared = new TrackedPoint { X = 19, Y = -111 };
                    var points = Enumerable.Repeat(shared, 32).ToArray();
                    points[6] = null;
                    points[17] = new TrackedPoint { X = 19, Y = -111 };
                    var bytes = LuminPackSerializer.Serialize(points);
                    var copy = LuminPackSerializer.Deserialize<List<TrackedPoint>>(bytes);
                    if (!bytes.SequenceEqual(LuminPackSerializer.Serialize(points.ToList())) ||
                        copy.Count != 32 || copy[6] != null || copy[17].Y != -111 ||
                        !ReferenceEquals(copy[0], copy[31]) || ReferenceEquals(copy[0], copy[17]))
                        throw new Exception("A tracked sequence lost its reference headers.");
                    var hook = new TrackedHook();
                    var hooks = Enumerable.Repeat(hook, 32).ToList();
                    LuminPackSerializer.Serialize(hooks);
                    if (hook.Count != 1)
                        throw new Exception("A tracked collection bypassed the element callback.");

                    var branch = new GuardedBranch();
                    branch.Next = branch;
                    var branchBytes = LuminPackSerializer.Serialize(branch);
                    var restored = LuminPackSerializer.Deserialize<GuardedBranch>(branchBytes);
                    if (restored == null || !ReferenceEquals(restored, restored.Next))
                        throw new Exception("A guarded recursive reference failed to round trip.");

                    var point = new Coordinates { X = 71, Y = -9 };
                    var list = new List<Coordinates> { point, null, point };
                    IList<Coordinates> contract = list;
                    var expected = new byte[] { 3, 0, 0, 0, 2, 71, 0, 0, 0, 247, 255, 255, 255,
                        255, 2, 71, 0, 0, 0, 247, 255, 255, 255 };
                    if (!expected.SequenceEqual(LuminPackSerializer.Serialize(list)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize(contract)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize(new ReadOnlyMemory<Coordinates>(list.ToArray()))))
                        throw new Exception("Incorrect record bytes in a contiguous writer.");
                    var queue = new System.Collections.Concurrent.ConcurrentQueue<Coordinates>(list);
                    var tree = System.Collections.Immutable.ImmutableList.CreateRange(list);
                    if (!expected.SequenceEqual(LuminPackSerializer.Serialize(queue)) ||
                        !expected.SequenceEqual(LuminPackSerializer.Serialize(tree)))
                        throw new Exception("Incorrect record bytes in a streamed or staged writer.");
                    var nullable = new[] { new OptionalPoint { X = 1 }, null, new OptionalPoint { Y = -1 } };
                    if (!LuminPackSerializer.Serialize(nullable).SequenceEqual(LuminPackSerializer.Serialize(new Stack<OptionalPoint>(nullable))))
                        throw new Exception("Nullable stack record order changed.");
                    var samples = new Sample[] { new Sample { B = -3 }, null,
                        new Sample { A = 5, C = 2.25, Key = new Guid("12345678-9abc-def0-1234-56789abcdef0") }, new Sample() };
                    if (!LuminPackSerializer.Serialize(samples).SequenceEqual(BitConverter.GetBytes(samples.Length).Concat(
                        samples.SelectMany(sample => LuminPackSerializer.Serialize(sample)))))
                        throw new Exception("A nullable tail changed the position of a following record.");
                    var names = new Name[] { null, new Name { Marker = 5, Text = "text" }, new Name() };
                    if (!LuminPackSerializer.Serialize(names).SequenceEqual(BitConverter.GetBytes(names.Length).Concat(
                        names.SelectMany(name => LuminPackSerializer.Serialize(name)))))
                        throw new Exception("A text window changed the record when switching Core capabilities.");
                    var immutable = System.Collections.Immutable.ImmutableQueue.Create(1, 7, -11);
                    if (!LuminPackSerializer.Serialize(new[] { 1, 7, -11 }).SequenceEqual(LuminPackSerializer.Serialize(immutable)))
                        throw new Exception("Incorrect raw queue bytes without cursor helpers.");
                    var labels = new Labels { Items = ["alpha", "", null] };
                    if (!LuminPackSerializer.Deserialize<Labels>(LuminPackSerializer.Serialize(labels)).Items.SequenceEqual(labels.Items))
                        throw new Exception("A versioned sequence depended on an optional collection window.");
                    var readings = new List<Reading>
                    {
                        new Reading { Timestamp = 1, Device = "meter", Unit = "Hz", Value = 1.5f, Flags = -5, Offset = 3.25, Valid = true },
                        null, new Reading { Unit = "" }, new Reading { Device = new string('\u03bb', 32768), Unit = "Pa" },
                        new Reading { Timestamp = -1, Device = "tail", Offset = -2.25 }
                    };
                    var records = BitConverter.GetBytes(readings.Count).Concat(readings.SelectMany(r => LuminPackSerializer.Serialize(r))).ToArray();
                    if (!records.SequenceEqual(LuminPackSerializer.Serialize(readings)) ||
                        !records.SequenceEqual(LuminPackSerializer.Serialize(readings.ToArray())))
                        throw new Exception("A mixed text window changed a record or lost the prefix on growth.");
                    var set = readings.ToHashSet();
                    if (!records.SequenceEqual(LuminPackSerializer.Serialize(set)) ||
                        !records.SequenceEqual(LuminPackSerializer.Serialize((ISet<Reading>)set)) ||
                        !records.SequenceEqual(LuminPackSerializer.Serialize((IReadOnlySet<Reading>)set)))
                        throw new Exception("A set window lost the prefix or resumed at a wrong entry.");
                    var observed = new ObservedPoint();
                    LuminPackSerializer.Serialize(new List<ObservedPoint> { observed, null, observed });
                    if (observed.Number != 2)
                        throw new Exception("An observed point skipped its callback.");
                }
            }
            """;
        string path = typeof(LuminPack.Core.LuminPackWriter).Assembly.Location;
        var runtime = references.Single(reference => string.Equals(reference.Display, path, StringComparison.OrdinalIgnoreCase));
        var reduced = MetadataReference.CreateFromImage(FrameworkRuntimeMetadata.WithoutMethods(path,
            "LuminPackWriter.RecordRoom", "LuminPackReader.TryReadTrackedVersion",
            "LuminPackWriter.EnsureSufficientStack", "LuminPackReader.EnsureSufficientStack",
            "LuminPackReader.ReadReferenceHeader", "LuminPackWriter.TryWriteTrackedUtf16Version"));
        foreach (bool available in new[] { true, false })
        {
            var input = available ? references : references.Select(item => item == runtime ? reduced : item).ToArray();
            Execute(input, source, "ObjectWindows" + available, result =>
            {
                string generated = string.Join("\n", result.GeneratedTrees.Select(tree => tree.GetText().ToString()));
                int trackedLoops = generated.Split(").TrackReference(item);", StringSplitOptions.None).Length - 1;
                if (trackedLoops != (available ? 2 : 0))
                    throw new InvalidOperationException("Only the direct tracked array and list may use the bounded writer.");
                if (generated.Contains("writer.EnsureSufficientStack();", StringComparison.Ordinal) != available ||
                    generated.Contains("reader.EnsureSufficientStack();", StringComparison.Ordinal) != available ||
                    !available && !generated.Contains("LuminPackExceptionHelper.EnsureSufficientStack();", StringComparison.Ordinal))
                    throw new InvalidOperationException("Recursive binary entries must select an available stack guard.");
                if (generated.Contains("reader.ReadReferenceHeader(out uint id)", StringComparison.Ordinal) != available ||
                    !available && !generated.Contains("reader.ReadVarIntUInt32()", StringComparison.Ordinal))
                    throw new InvalidOperationException("Reference reads must use the available Core header contract.");
                if (generated.Contains(".TryWriteTrackedUtf16Version(", StringComparison.Ordinal) != available)
                    throw new InvalidOperationException("The short definition writer must follow the referenced Core API.");
                if (generated.Contains(".TryReadTrackedVersion(", StringComparison.Ordinal) != available)
                    throw new InvalidOperationException("The tracked definition reader must follow the referenced Core API.");
                if (generated.Contains(".RecordRoom(ref cursor)", StringComparison.Ordinal) != available ||
                    generated.Contains("int remainingRoom = operationState.RecordRoom(ref cursor);", StringComparison.Ordinal) != available ||
                    generated.Contains(".WriteBoundedNullableRoot(ref cursor, item)", StringComparison.Ordinal) != available ||
                    generated.Contains("string? DeviceSnapshot = value.Device;", StringComparison.Ordinal) != available ||
                    generated.Contains("TryWriteRecord(ref operationState, ref cursor, operationState.RecordRoom(ref cursor),", StringComparison.Ordinal) != available ||
                    generated.Contains("TryWriteRecord(ref writer, ref cursor, room,", StringComparison.Ordinal) != available)
                    throw new InvalidOperationException("Incorrect bounded writer availability with RecordRoom = " + available);
            });
        }
    }
}
