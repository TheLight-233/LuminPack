using System;
using System.Linq;

namespace LuminPack.SourceGenerator.Next.Model;

/// <summary>A public <c>LuminPackSerializer</c> overload that a closed call can bind to a concrete root.</summary>
internal enum SerializerApi
{
    /// <summary><c>ValueTask SerializeAsync&lt;T&gt;(Stream, T, CancellationToken)</c>.</summary>
    SerializeStream,

    /// <summary><c>ValueTask&lt;T&gt; DeserializeAsync&lt;T&gt;(Stream, CancellationToken)</c>.</summary>
    DeserializeStream,

    /// <summary><c>ValueTask&lt;T&gt; DeserializeAsync&lt;T&gt;(Stream, T, CancellationToken)</c>.</summary>
    DeserializeStreamValue,

    /// <summary><c>byte[] Serialize&lt;T&gt;(in T)</c>.</summary>
    SerializeArray,

    /// <summary><c>void Serialize&lt;T&gt;(in T, IBufferWriter&lt;byte&gt;)</c>.</summary>
    SerializeBufferWriter,

    /// <summary><c>void Serialize&lt;T&gt;(in T, LuminBufferWriter)</c>.</summary>
    SerializeBuffer,

    /// <summary><c>T Deserialize&lt;T&gt;(ReadOnlySpan&lt;byte&gt;)</c>.</summary>
    DeserializeSpan,

    /// <summary><c>int Deserialize&lt;T&gt;(ReadOnlySpan&lt;byte&gt;, ref T)</c>.</summary>
    DeserializeSpanRef,

    /// <summary><c>T Deserialize&lt;T&gt;(LuminBufferWriter)</c>.</summary>
    DeserializeBuffer,

    /// <summary><c>int Deserialize&lt;T&gt;(LuminBufferWriter, ref T)</c>.</summary>
    DeserializeBufferRef,

    /// <summary><c>int Deserialize&lt;T&gt;(ReadOnlySequence&lt;byte&gt;, ref T)</c>.</summary>
    DeserializeSequenceRef,

    /// <summary><c>T Deserialize&lt;T&gt;(in ReadOnlySequence&lt;byte&gt;)</c>.</summary>
    DeserializeSequence,

    /// <summary><c>void Serialize&lt;T&gt;(ref LuminPackWriter, scoped in T)</c>.</summary>
    SerializeWriter,

    /// <summary><c>void Deserialize&lt;T&gt;(ref LuminPackReader, scoped ref T)</c>.</summary>
    DeserializeReader,

    /// <summary><c>string SerializeJson&lt;T&gt;(T)</c>.</summary>
    SerializeJsonString,

    /// <summary><c>void SerializeJson&lt;T&gt;(T, IBufferWriter&lt;byte&gt;)</c>.</summary>
    SerializeJsonBufferWriter,

    /// <summary><c>void SerializeJson&lt;T&gt;(T, LuminBufferWriter)</c>.</summary>
    SerializeJsonBuffer,

    /// <summary><c>T DeserializeJson&lt;T&gt;(string)</c>.</summary>
    DeserializeJsonString,

    /// <summary><c>T DeserializeJson&lt;T&gt;(ReadOnlySpan&lt;byte&gt;)</c>.</summary>
    DeserializeJsonBytes,

    /// <summary><c>T DeserializeJson&lt;T&gt;(ReadOnlySpan&lt;char&gt;)</c>.</summary>
    DeserializeJsonChars,

    /// <summary><c>T DeserializeJson&lt;T&gt;(LuminBufferWriter)</c>.</summary>
    DeserializeJsonBuffer,

    /// <summary><c>int DeserializeJson&lt;T&gt;(string, ref T)</c>.</summary>
    DeserializeJsonStringRef,

    /// <summary><c>int DeserializeJson&lt;T&gt;(ReadOnlySpan&lt;byte&gt;, ref T)</c>.</summary>
    DeserializeJsonBytesRef,

    /// <summary><c>int DeserializeJson&lt;T&gt;(ReadOnlySpan&lt;char&gt;, ref T)</c>.</summary>
    DeserializeJsonCharsRef,

    /// <summary><c>int DeserializeJson&lt;T&gt;(LuminBufferWriter, ref T)</c>.</summary>
    DeserializeJsonBufferRef,

    /// <summary><c>void SerializeJson&lt;T&gt;(ref LuminPackJsonWriter, scoped in T)</c>.</summary>
    SerializeJsonWriter,

    /// <summary><c>void DeserializeJson&lt;T&gt;(ref LuminPackJsonReader, scoped ref T)</c>.</summary>
    DeserializeJsonReader,

    /// <summary><c>T Deserialize&lt;T&gt;(this LuminJsonElement)</c>.</summary>
    DeserializeJsonElement,
}

/// <summary>The allocating write selected for a closed payload.</summary>
internal enum EntryKind
{
    /// <summary>Pooled output and thread-static reader state.</summary>
    Pooled,

    /// <summary>A reference-free value copied as its complete storage.</summary>
    RawScalar,

    /// <summary>A record of fixed-width primitive members, measured and written into an exact array.</summary>
    FixedRecord,

    /// <summary>A descriptor record of fixed-width primitive members using an isolated writer state lease.</summary>
    FixedVersionedRecord,

    /// <summary>An ordinary positional class with one marker and fixed-width fields.</summary>
    FixedObject,

    /// <summary>An ordinary positional class with a fixed bound and at least one nullable field.</summary>
    BoundedNullableObject,

    /// <summary>A contiguous array of fixed-width positional classes.</summary>
    FixedObjectArray,

    /// <summary>A count followed by a native contiguous payload.</summary>
    RawArray,

    /// <summary>A rectangular array with dimensions, count and a contiguous native payload.</summary>
    RawRectangle,

    /// <summary>A framework list with a count followed by a native contiguous payload.</summary>
    RawList,

    /// <summary>A framework wrapper over a proven contiguous list or array of raw scalars.</summary>
    RawWrapper,

    /// <summary>A memory slice of raw scalars whose default value is empty.</summary>
    RawMemory,

    /// <summary>An array segment of raw scalars whose default value has the null header.</summary>
    RawSegment,

    /// <summary>An immutable scalar array with distinct default and empty records.</summary>
    RawImmutableArray,

    /// <summary>The fixed UTC ticks and offset minutes of a portable DateTimeOffset.</summary>
    FixedTimestamp,

    /// <summary>A four-component framework version behind its object marker.</summary>
    FixedVersion,

    /// <summary>A UTF-16 length root that can use the bounded short-string writer.</summary>
    RootString,

    /// <summary>A UTF-16 length string behind the URI object marker.</summary>
    RootUri,

    /// <summary>A UTF-16 length string behind the culture object marker.</summary>
    RootCulture,

    /// <summary>A lazy string whose value is stable after its factory has completed.</summary>
    LazyString,

    /// <summary>A portable record with a constant wire width independent of its native layout.</summary>
    FixedWidthRecord,

    /// <summary>A record measured into an exact array, with pooled output when the measure was not exact.</summary>
    DirectRecord,

    /// <summary>A measured framework compound with an exact UTF-16 length writer.</summary>
    CompoundDirect,

    /// <summary>An enum written at its native width.</summary>
    FixedEnum,

    /// <summary>A nullable fixed-width value: a marker byte and the value.</summary>
    NullableDirect,

    /// <summary>A sequence of known scalars, sized by its length.</summary>
    RawSequence,

    /// <summary>A bit count and its word-rounded raw backing storage.</summary>
    BitArray,

    /// <summary>A count-prefixed two's-complement big integer.</summary>
    BigInteger,

    /// <summary>A UTF-16 length-prefixed time zone snapshot sized from its cached text.</summary>
    TimeZoneSnapshot,

    /// <summary>A UTF-16 length-prefixed time zone catalog identifier or snapshot.</summary>
    TimeZoneCatalog,

    /// <summary>An exact built-in list implementation of a scalar interface.</summary>
    ExactList,

    /// <summary>An exact interface list write that captures the span before allocating the output.</summary>
    ExactCapturedList,

    /// <summary>An exact built-in hash set implementation of a scalar interface.</summary>
    ExactHashSet,

    /// <summary>An exact hash set using the small-element grouped writer.</summary>
    ExactSmallHashSet,

    /// <summary>An exact integer priority queue with an optional packed allocating writer.</summary>
    PackedPriorityQueue,

    /// <summary>A callback-free raw bag eligible for a retained binary destination.</summary>
    RawBag,

    /// <summary>A raw bag with both retained and allocating snapshot writers.</summary>
    RawBagRecord,

    /// <summary>A raw concurrent queue with an exact allocating snapshot writer.</summary>
    RawQueueRecord,

    /// <summary>A raw blocking collection whose producer can be observed as a queue.</summary>
    RawBlockingRecord,

    /// <summary>A built-in string sequence with a bounded UTF-16 length writer.</summary>
    StringSequenceRecord,

    /// <summary>A framework immutable array of strings with accessible array storage.</summary>
    ImmutableStringArrayRecord,

    /// <summary>A dictionary of strings to strings or native scalars with a bounded default-profile writer.</summary>
    StringMapRecord,

    /// <summary>A raw concurrent stack with an allocating chain writer.</summary>
    RawStackRecord,

    /// <summary>A counted native immutable queue or stack of raw scalars.</summary>
    RawImmutableRecord,

    /// <summary>A signed integer with fixed-width conversion for payloads up to sixteen bytes.</summary>
    BigIntegerWithInt128,

    /// <summary>A concurrent string bag captured in sequential add order.</summary>
    StringBagRecord,

    /// <summary>A string queue captured before encoding its contents.</summary>
    StringQueueRecord,

    /// <summary>A blocking collection backed by a queue of strings.</summary>
    StringBlockingRecord,
}

/// <summary>The write and read forms of a closed binary entry.</summary>
internal readonly struct EntryShape : IEquatable<EntryShape>
{
    internal static readonly EntryShape Pooled = new(EntryKind.Pooled);

    internal readonly EntryKind Kind;

    internal readonly string? Element;

    /// <summary>The known wire width, or the header width for a raw rectangular array.</summary>
    internal readonly int? Width;

    /// <summary>Whether binary span reads can omit the operation-state lease.</summary>
    internal readonly bool StatelessRead;

    /// <summary>Whether the ordinary null marker can be written or consumed directly.</summary>
    internal readonly bool NullObject;

    /// <summary>Whether the ordinary object span entry outlines its nonnull reader.</summary>
    internal readonly bool OutlineNonNullRead;

    /// <summary>Whether the runtime exposes direct storage access for an empty retained writer.</summary>
    internal readonly bool RetainedDirect;

    /// <summary>Whether a single text record can use the runtime's exact allocation helper.</summary>
    internal readonly bool AllocatesText;

    /// <summary>Whether a nullable span root has an unchecked native primitive domain and no reader state.</summary>
    internal bool NativeNullableRead => StatelessRead && Kind == EntryKind.NullableDirect && Width == null &&
        Element is "sbyte" or "byte" or "short" or "ushort" or "int" or "uint" or "long" or "ulong" or
            "nint" or "nuint" or "char" or "float" or "double";

    /// <summary>Whether the closed span reader owns its document body.</summary>
    internal bool DirectSpanRead => Kind == EntryKind.RawScalar || NativeNullableRead ||
        Kind == EntryKind.FixedTimestamp && StatelessRead;

    /// <summary>Initializes a <c>EntryShape</c> from the supplied data.</summary>
    /// <param name="kind">The kind supplied to <c>EntryShape</c>.</param>
    /// <param name="element">The collection element or its formatter contract.</param>
    /// <param name="width">The exact portable width, if one is available.</param>
    /// <param name="statelessRead">Whether a binary span read needs no operation state.</param>
    /// <param name="nullObject">Whether the entry can handle an ordinary null marker directly.</param>
    /// <param name="retainedDirect">Whether the runtime exports the retained root destination check.</param>
    /// <param name="outlineNonNullRead">Whether the ordinary object span entry outlines its nonnull reader.</param>
    /// <param name="allocatesText">Whether the runtime can allocate the complete text record.</param>
    internal EntryShape(EntryKind kind, string? element = null, int? width = null, bool statelessRead = false,
        bool nullObject = false, bool retainedDirect = false, bool outlineNonNullRead = false, bool allocatesText = false)
    {
        Kind = kind;
        Element = element;
        Width = width;
        StatelessRead = statelessRead;
        NullObject = nullObject;
        RetainedDirect = retainedDirect;
        OutlineNonNullRead = outlineNonNullRead;
        AllocatesText = allocatesText;
    }

    /// <summary>Compares this value with the supplied value.</summary>
    /// <param name="other">The value to compare with this instance.</param>
    /// <returns>Whether the values compare equal.</returns>
    public bool Equals(EntryShape other) => Kind == other.Kind && Element == other.Element && Width == other.Width &&
        StatelessRead == other.StatelessRead && NullObject == other.NullObject && RetainedDirect == other.RetainedDirect &&
        OutlineNonNullRead == other.OutlineNonNullRead && AllocatesText == other.AllocatesText;

    /// <summary>Compares this value with the supplied value.</summary>
    /// <param name="obj">The obj supplied to <c>Equals</c>.</param>
    /// <returns>Whether the values compare equal.</returns>
    public override bool Equals(object? obj) => obj is EntryShape other && Equals(other);

    /// <summary>Computes a hash code from this value's comparison fields.</summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => unchecked((int)Kind * 397 ^ (Element?.GetHashCode() ?? Width.GetValueOrDefault()) ^
        StatelessRead.GetHashCode() ^ (NullObject ? 2 : 0) ^ (RetainedDirect ? 4 : 0) ^ (OutlineNonNullRead ? 8 : 0) ^ (AllocatesText ? 16 : 0));
}

/// <summary>Normalized root facts shared by all facade calls of one payload.</summary>
internal sealed class PayloadBinding : IEquatable<PayloadBinding>
{
    internal readonly string Type;
    internal readonly MemberModel? Root;
    internal readonly string? Definition;
    internal readonly string? TypeArguments;
    internal readonly EntryShape Shape;
    internal readonly OperationReach Reach;
    internal readonly Diagnostics.DiagnosticInfo[] Diagnostics;

    /// <summary>The framework slice whose binary root writes a contiguous count-prefixed payload.</summary>
    internal FormatterModel? RawSlice => Shape.Kind is EntryKind.DirectRecord or EntryKind.RawMemory or EntryKind.RawSegment &&
        Root is SpecialMember { Formatter: { Arguments.Length: 1 } formatter } &&
        formatter.Definition is Rendering.Formatters.GenericIdentity.Memory or Rendering.Formatters.GenericIdentity.ReadOnlyMemory or
            Rendering.Formatters.GenericIdentity.ArraySegment &&
        formatter.Arguments[0] is { RawCollection: true, Layout: null } ? formatter : null;

    /// <summary>Captures the closed payload and the root declarations it needs.</summary>
    /// <param name="type">The closed payload spelling.</param>
    /// <param name="root">The shared formatter requirement, if any.</param>
    /// <param name="definition">The generic payload definition.</param>
    /// <param name="typeArguments">The closed arguments of the payload definition.</param>
    /// <param name="shape">The allocating binary entry form.</param>
    /// <param name="reach">The declarations that keep the bound operation.</param>
    /// <param name="diagnostics">Missing storage in imported generic payloads reached by this call.</param>
    internal PayloadBinding(string type, MemberModel? root, string? definition, string? typeArguments, EntryShape shape, OperationReach reach,
        Diagnostics.DiagnosticInfo[] diagnostics)
    {
        Type = type;
        Root = root;
        Definition = definition;
        TypeArguments = typeArguments;
        Shape = shape;
        Reach = reach;
        Diagnostics = diagnostics;
    }

    /// <inheritdoc/>
    public bool Equals(PayloadBinding? other) => ReferenceEquals(this, other) || other != null && Type == other.Type &&
        Definition == other.Definition && TypeArguments == other.TypeArguments && Shape.Equals(other.Shape) &&
        Equals(Root, other.Root) && Reach.Equals(other.Reach) && SameDiagnostics(Diagnostics, other.Diagnostics);

    /// <summary>Compares diagnostic snapshots for the same closed payload.</summary>
    /// <param name="left">The preceding diagnostic facts.</param>
    /// <param name="right">The current diagnostic facts.</param>
    /// <returns>Whether both snapshots describe the same diagnostics.</returns>
    private static bool SameDiagnostics(Diagnostics.DiagnosticInfo[] left, Diagnostics.DiagnosticInfo[] right)
    {
        if (left.Length != right.Length)
            return false;
        for (int index = 0; index < left.Length; index++)
            if (!left[index].Equals(right[index]))
                return false;
        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as PayloadBinding);

    /// <inheritdoc/>
    public override int GetHashCode() => Type.GetHashCode();
}

/// <summary>A facade overload, its payload binding and the location or IL signature it replaces.</summary>
internal sealed class SerializerCallModel : IEquatable<SerializerCallModel>
{
    internal readonly SerializerApi Api;
    internal readonly PayloadBinding Binding;
    internal readonly string Location;
    internal readonly bool OpenProfile;
    internal readonly bool ExactArrayBufferWriter;

    /// <summary>Captures one intercepted call.</summary>
    /// <param name="api">The facade overload.</param>
    /// <param name="binding">The shared payload facts.</param>
    /// <param name="location">The interception attribute, if the backend can bind this call.</param>
    /// <param name="openProfile">Whether the interceptor forwards the original profile type argument.</param>
    /// <param name="exactArrayBufferWriter">Whether the source argument has the exact sealed framework writer type.</param>
    internal SerializerCallModel(SerializerApi api, PayloadBinding binding, string location, bool openProfile, bool exactArrayBufferWriter = false)
    {
        Api = api;
        Binding = binding;
        Location = location;
        OpenProfile = openProfile;
        ExactArrayBufferWriter = exactArrayBufferWriter;
    }

    internal string Payload => Binding.Type;
    internal MemberModel? Root => Binding.Root;
    internal string? Definition => Binding.Definition;
    internal string? TypeArguments => Binding.TypeArguments;
    internal EntryShape Shape => Binding.Shape;

    /// <summary>Whether the call uses a JSON root.</summary>
    internal bool Json => Api >= SerializerApi.SerializeJsonString;

    /// <summary>Whether the call serializes.</summary>
    internal bool Writes => Api is SerializerApi.SerializeStream or SerializerApi.SerializeArray or SerializerApi.SerializeBufferWriter or
        SerializerApi.SerializeBuffer or SerializerApi.SerializeWriter or SerializerApi.SerializeJsonString or
        SerializerApi.SerializeJsonBufferWriter or SerializerApi.SerializeJsonBuffer or SerializerApi.SerializeJsonWriter;

    /// <inheritdoc/>
    public bool Equals(SerializerCallModel? other) => ReferenceEquals(this, other) || other != null && Api == other.Api &&
        OpenProfile == other.OpenProfile && ExactArrayBufferWriter == other.ExactArrayBufferWriter &&
        Location == other.Location && Binding.Equals(other.Binding);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as SerializerCallModel);

    /// <inheritdoc/>
    public override int GetHashCode() => ((int)Api * 397) ^ Binding.GetHashCode() ^ Location.GetHashCode() ^ ExactArrayBufferWriter.GetHashCode();
}

/// <summary>The bytes used by an individual value or a contiguous collection block.</summary>
internal enum SnapshotStorage
{
    Packed,
    Native,
    Tagged,
    Text,
    Sequence,
    Queue,
    Record,
    ValueRecord,
    Union,
    Recursive,
    SizedField,
    FixedNullable,
    Compressed,
    Compound
}

/// <summary>Snapshot-only wire facts, shared by equal subtrees regardless of their declaring member.</summary>
internal sealed class SnapshotShape : IEquatable<SnapshotShape>
{
    internal readonly SnapshotStorage Storage;
    internal readonly FormatterStorageModel? Layout;
    internal readonly SnapshotShape[] Children;
    internal readonly StringProfile? Strings;
    internal readonly int Header;
    internal readonly string? Target;
    internal readonly string? TrackedType;
    internal readonly uint[] Tags;
    internal readonly ulong[] Descriptors;
    internal readonly uint[] Aliases;
    internal readonly int VersionProfile;

    /// <summary>Captures a block, a string or an ordered group of child records.</summary>
    /// <param name="storage">Wire operation.</param>
    /// <param name="layout">Only present for fixed-width storage.</param>
    /// <param name="header">The array rank or expected non-null object marker.</param>
    /// <param name="children">Child operations in wire order.</param>
    /// <param name="strings">The encoding and framing for a string.</param>
    /// <param name="target">Stable identity of a recursive body or a call back to it.</param>
    /// <param name="trackedType">The tracked declaration, independent of the caller's profile.</param>
    /// <param name="tags">Next Union name hashes in child order.</param>
    /// <param name="descriptors">Closed version descriptors in member order.</param>
    /// <param name="aliases">Additional version slot and name-key pairs.</param>
    /// <param name="versionProfile">The expected version header profile, or minus one for positional data.</param>
    internal SnapshotShape(SnapshotStorage storage, FormatterStorageModel? layout = null, int header = 0,
        SnapshotShape[]? children = null, StringProfile? strings = null, string? target = null, string? trackedType = null,
        uint[]? tags = null, ulong[]? descriptors = null, uint[]? aliases = null, int versionProfile = -1)
    {
        Storage = storage;
        Layout = layout;
        Header = header;
        Children = children ?? Array.Empty<SnapshotShape>();
        Strings = strings;
        Target = target;
        TrackedType = trackedType;
        Tags = tags ?? Array.Empty<uint>();
        Descriptors = descriptors ?? Array.Empty<ulong>();
        Aliases = aliases ?? Array.Empty<uint>();
        VersionProfile = versionProfile;
    }

    /// <inheritdoc/>
    public bool Equals(SnapshotShape? other) => ReferenceEquals(this, other) || other != null &&
        Storage == other.Storage && Header == other.Header && Equals(Layout, other.Layout) &&
        Equals(Strings, other.Strings) && Target == other.Target && TrackedType == other.TrackedType &&
        VersionProfile == other.VersionProfile && Tags.SequenceEqual(other.Tags) &&
        Descriptors.SequenceEqual(other.Descriptors) && Aliases.SequenceEqual(other.Aliases) && Children.SequenceEqual(other.Children);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as SnapshotShape);

    /// <inheritdoc/>
    public override int GetHashCode() => (int)Storage ^ Header ^ (Layout?.GetHashCode() ?? 0) ^ (Strings?.GetHashCode() ?? 0);
}

/// <summary>A closed snapshot that does not retain either serialization operation.</summary>
internal sealed class BinarySnapshot : IEquatable<BinarySnapshot>
{
    internal readonly string Payload;
    internal readonly SnapshotShape Shape;
    internal readonly string Location;

    /// <summary>Captures a snapshot and its static call site.</summary>
    /// <param name="payload">The complete serialized type.</param>
    /// <param name="shape">The proven wire operation tree.</param>
    /// <param name="location">The compiler or IL attribute, empty for fallback.</param>
    internal BinarySnapshot(string payload, SnapshotShape shape, string location)
    {
        Payload = payload;
        Shape = shape;
        Location = location;
    }

    /// <inheritdoc/>
    public bool Equals(BinarySnapshot? other) => other != null && Payload == other.Payload &&
        Shape.Equals(other.Shape) && Location == other.Location;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as BinarySnapshot);

    /// <inheritdoc/>
    public override int GetHashCode() => Payload.GetHashCode() ^ Location.GetHashCode();
}

/// <summary>One facade invocation: a closed root, a layout snapshot, or operations retained for fallback.</summary>
internal readonly struct CallFact : IEquatable<CallFact>
{
    internal readonly BinarySnapshot? Snapshot;

    /// <summary>Whether this call needs the optional JSON element extensions, even for an open payload.</summary>
    internal readonly bool Element;

    /// <summary>The closed call, or null when the invocation stays on the generic facade or is not a facade call.</summary>
    internal readonly SerializerCallModel? Call;

    /// <summary>The operations an unbound facade invocation keeps for every payload.</summary>
    internal readonly Rendering.Emitters.GeneratedOperations Whole;

    /// <summary>Captures the precise call or the conservative operation selection.</summary>
    /// <param name="call">The bound call, if available.</param>
    /// <param name="whole">The operations every payload retains.</param>
    /// <param name="snapshot">A closed snapshot that needs no serialization operations.</param>
    /// <param name="element">Whether an open call uses the JSON element extension.</param>
    internal CallFact(SerializerCallModel? call, Rendering.Emitters.GeneratedOperations whole, BinarySnapshot? snapshot = null,
        bool element = false)
    {
        Call = call;
        Whole = whole;
        Snapshot = snapshot;
        Element = element || call?.Api == SerializerApi.DeserializeJsonElement;
    }

    /// <inheritdoc/>
    public bool Equals(CallFact other) => Element == other.Element && Whole == other.Whole && Equals(Call, other.Call) && Equals(Snapshot, other.Snapshot);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is CallFact other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => (Call?.GetHashCode() ?? 0) ^ (Snapshot?.GetHashCode() ?? 0) ^ (int)Whole ^ Element.GetHashCode();
}
