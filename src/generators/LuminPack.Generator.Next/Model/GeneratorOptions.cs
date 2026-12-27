using System;

namespace LuminPack.SourceGenerator.Next.Model;

/// <summary>How case types register with a Union root.</summary>
internal enum RegisterMode
{
    /// <summary>The generated registry accepts runtime registrations.</summary>
    Enabled,

    /// <summary>Registration slots throw instead of accepting a case.</summary>
    Disabled,
}

/// <summary>The framework scalars the runtime can parse through a shared quoted reader.</summary>
internal enum QuotedScalarSupport
{
    /// <summary>The runtime uses the original string parsers.</summary>
    None,

    /// <summary>The runtime shares the Guid, DateTime, DateTimeOffset, and TimeSpan parsers.</summary>
    Common,

    /// <summary>The runtime also shares the modern quoted scalar parsers.</summary>
    All,
}

/// <summary>The checked positional string window supported by the referenced reader.</summary>
internal enum StringWindowSupport : byte
{
    /// <summary>Read the fields separately.</summary>
    None,
    /// <summary>Consume a compact record only when the retained text matches.</summary>
    Match,
    /// <summary>Consume a complete short record and replace changed text.</summary>
    Read,
    /// <summary>Also read two short fields with their intervening fixed values.</summary>
    Pair,
}

/// <summary>The project-level facts a payload model and its renderer depend on.</summary>
internal sealed class GeneratorOptions : IEquatable<GeneratorOptions>
{
    /// <summary>Whether the target framework is .NET 8 or later.</summary>
    internal readonly bool Net8;

    /// <summary>The C# language version number, such as 1200 for C# 12.</summary>
    internal readonly int CSharpVersion;

    /// <summary>The target's conditional symbols when generated read-only reference calls need Core's C# bridge.</summary>
    internal readonly string[]? ReadOnlyReferenceBridgeSymbols;

    /// <summary>Whether unsafe code is allowed.</summary>
    internal readonly bool Unsafe;

    /// <summary>Whether the consuming project is a Unity project.</summary>
    internal readonly bool Unity;

    /// <summary>The Union registration mode.</summary>
    internal readonly RegisterMode RegisterMode;

    /// <summary>The alias mask the consumer leaves available.</summary>
    internal readonly int AvailableAliases;

    /// <summary>The consuming assembly name, used by generated container and formatter names.</summary>
    internal readonly string AssemblyName;

    /// <summary>Whether the consumer binds closed calls statically, which gives entries payload-specific names.</summary>
    internal readonly bool Interceptors;

    /// <summary>Whether static binding uses the installed IL rewriter instead of compiler interception.</summary>
    internal readonly bool IlRewrite;

    /// <summary>Whether the referenced runtime's advancing states expose a <c>byte*</c> cursor (netstandard2.1).</summary>
    internal readonly bool PointerCursor;

    /// <summary>Whether the referenced runtime uses a one-element span cursor.</summary>
    internal readonly bool SpanCursor;

    /// <summary>The simple names and flattened qualifications that need disambiguation in generated owner names.</summary>
    internal readonly TypeNameAmbiguities AmbiguousNames;

    /// <summary>Whether the referenced runtime declares the formatter interfaces: 1 when shared generic formatters can call
    /// owners through <c>default(T)</c>, 2 when laid-out elements can transfer contiguous blocks through them too, 0 when closed
    /// owners are kept.</summary>
    internal readonly int FormatterInterfaces;

    /// <summary>Whether the referenced Core supplies the built-in formatter table.</summary>
    internal readonly bool KnownFormatters;

    /// <summary>Whether framework timestamps retain the consuming assembly's native representation.</summary>
    internal readonly bool NativeTimestamp;

    /// <summary>The quoted framework scalars the referenced Core can read through a shared operation.</summary>
    internal readonly QuotedScalarSupport QuotedScalarReader;

    /// <summary>Whether the referenced Core supplies the generated JSON property-head writer.</summary>
    internal readonly bool GeneratedJsonPropertyWriter;

    /// <summary>Whether the referenced Core matches a comma and the next generated JSON property head.</summary>
    internal readonly bool FollowingJsonProperty;

    /// <summary>Whether the final generated field can consume a checked closing brace.</summary>
    internal readonly bool JsonObjectEnd;

    /// <summary>Whether the referenced Core can select fixed framework field heads in declaration order.</summary>
    internal readonly bool NamedJsonFields;

    /// <summary>Whether the referenced Core exposes the generated integer-run reader.</summary>
    internal readonly bool GeneratedJsonInt32Reader;

    /// <summary>Whether Core exposes checked windows for generated UTF-8 Int32 writes.</summary>
    internal readonly bool GeneratedJsonInt32Writer;

    /// <summary>Whether the referenced Core exposes the two-field binary string reader.</summary>
    internal readonly bool BinaryStringPairReader;

    /// <summary>Whether both binary states expose a stack-local recursion guard.</summary>
    internal readonly bool BinaryStackGuard;

    /// <summary>Whether the binary reader can consume a tracked marker and id together.</summary>
    internal readonly bool ReferenceHeader;

    /// <summary>The checked positional string window supported by the reader.</summary>
    internal readonly StringWindowSupport StringWindow;

    /// <summary>Whether the referenced Core validates compressed List storage before allocating it.</summary>
    internal readonly bool CompressedListReader;

    /// <summary>Whether the referenced Core reads a checked raw list in one operation.</summary>
    internal readonly bool RawListReader;

    /// <summary>Whether the referenced Core reads a checked raw array in one operation.</summary>
    internal readonly bool RawArrayReader;

    /// <summary>Whether the referenced Core can restrict culture names before resolving them.</summary>
    internal readonly bool CheckCultureInfo;

    /// <summary>Whether Next writes an explicit presence marker before every binary grouping key.</summary>
    internal readonly bool FramedGroupings;

    /// <summary>Whether binary document reads returning a value require complete input consumption.</summary>
    internal readonly bool RequireCompleteBinaryInput;

    /// <summary>Whether the referenced Core can size the first lease for binary sequence input.</summary>
    internal readonly bool SequenceStagingCapacity;

    /// <summary>Whether the referenced Core can prepare a reused hash set for a direct refill.</summary>
    internal readonly bool HashSetRefill;

    /// <summary>Whether a dense dictionary traversal can probe the referenced Core's entry layout.</summary>
    internal readonly bool DenseDictionaryView;

    /// <summary>Whether the referenced Core can link linked-list nodes while elements are decoded.</summary>
    internal readonly bool LinkedListAppender;

    /// <summary>Whether the referenced Core can fill a fresh concurrent dictionary while pairs are decoded.</summary>
    internal readonly bool ConcurrentDictionaryBuilder;

    /// <summary>Whether the referenced Core can refill a queue's backing array in place.</summary>
    internal readonly bool QueueRefill;

    /// <summary>Whether the referenced Core can refill a stack's backing array in place.</summary>
    internal readonly bool StackRefill;

    /// <summary>Whether the referenced Core exposes the array behind an existing read-only collection.</summary>
    internal readonly bool ReadOnlyCollectionRefill;

    /// <summary>Whether the referenced Core exposes the dictionary behind an existing read-only dictionary.</summary>
    internal readonly bool ReadOnlyDictionaryRefill;

    /// <summary>Whether the referenced Core can refill an existing concurrent dictionary in place.</summary>
    internal readonly bool ConcurrentDictionaryRefill;

    /// <summary>Whether the referenced Core can return unpublished concurrent dictionary refill staging.</summary>
    internal readonly bool ConcurrentDictionaryRefillCleanup;

    /// <summary>Whether the referenced Core can seed a concurrent stack read buffer with the existing items.</summary>
    internal readonly bool ConcurrentStackSeed;

    /// <summary>Captures the project facts.</summary>
    /// <param name="net8">Whether to enable net8 for this operation.</param>
    /// <param name="csharpVersion">The csharp version supplied to <c>GeneratorOptions</c>.</param>
    /// <param name="unsafe">Whether to enable unsafe for this operation.</param>
    /// <param name="unity">Whether to enable unity for this operation.</param>
    /// <param name="registerMode">The register mode supplied to <c>GeneratorOptions</c>.</param>
    /// <param name="availableAliases">The available aliases supplied to <c>GeneratorOptions</c>.</param>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <param name="interceptors">Whether to enable interceptors for this operation.</param>
    /// <param name="ilRewrite">Whether to enable IL rewrite for this operation.</param>
    /// <param name="pointerCursor">Whether to enable pointer cursor for this operation.</param>
    /// <param name="ambiguousNames">The ambiguous names supplied to <c>GeneratorOptions</c>.</param>
    /// <param name="formatterInterfaces">The formatter interfaces supplied to <c>GeneratorOptions</c>.</param>
    /// <param name="nativeTimestamp">Whether framework timestamps use native storage.</param>
    /// <param name="knownFormatters">Whether to enable known formatters for this operation.</param>
    /// <param name="quotedScalarReader">The quoted framework scalars the referenced Core can read through a shared operation.</param>
    /// <param name="spanCursor">Whether to enable span cursor for this operation.</param>
    /// <param name="generatedJsonPropertyWriter">Whether the referenced Core exposes the generated property-head writer.</param>
    /// <param name="namedJsonFields">Whether the reader supports generated fixed framework field heads.</param>
    /// <param name="jsonObjectEnd">Whether the runtime can consume the end of an ordered JSON object.</param>
    /// <param name="followingJsonProperty">Whether the referenced Core reads adjacent generated properties.</param>
    /// <param name="generatedJsonInt32Reader">Whether the referenced Core exposes the generated integer-run reader.</param>
    /// <param name="hashSetRefill">Whether the referenced Core exposes the reused hash-set refill preparation.</param>
    /// <param name="linkedListAppender">Whether the referenced Core exposes the direct linked-list appender.</param>
    /// <param name="concurrentDictionaryBuilder">Whether the referenced Core exposes the concurrent dictionary builder.</param>
    /// <param name="queueRefill">Whether the referenced Core exposes the in-place queue refill.</param>
    /// <param name="stackRefill">Whether the referenced Core exposes the in-place stack refill.</param>
    /// <param name="readOnlyCollectionRefill">Whether the referenced Core exposes a read-only collection's backing array.</param>
    /// <param name="readOnlyDictionaryRefill">Whether the referenced Core exposes a read-only dictionary's backing dictionary.</param>
    /// <param name="concurrentDictionaryRefill">Whether the referenced Core exposes the in-place concurrent dictionary refill.</param>
    /// <param name="concurrentDictionaryRefillCleanup">Whether the referenced Core can return unpublished concurrent dictionary refill staging.</param>
    /// <param name="concurrentStackSeed">Whether the referenced Core exposes the concurrent stack read seeding.</param>
    /// <param name="binaryStringPairReader">Whether the referenced Core exposes the two-field binary string reader.</param>
    /// <param name="framedGroupings">Whether the assembly opts in to explicit grouping presence markers.</param>
    /// <param name="checkCultureInfo">Whether the referenced Core can restrict culture names before resolving them.</param>
    /// <param name="requireCompleteBinaryInput">Whether the assembly requires complete binary document input.</param>
    /// <param name="compressedListReader">Whether the referenced Core exposes the compressed List reader.</param>
    /// <param name="readOnlyReferenceBridgeSymbols">The conditional symbols if the current references support the C# bridge.</param>
    /// <param name="sequenceStagingCapacity">Whether Core can rent a sized sequence staging lease.</param>
    /// <param name="denseDictionaryView">Whether Core exposes its 64-bit dense dictionary probe.</param>
    /// <param name="generatedJsonInt32Writer">Whether Core exposes checked windows for Int32 property groups.</param>
    /// <param name="stringWindow">The checked positional string window supported by the reader.</param>
    /// <param name="rawArrayReader">Whether Core exposes the checked raw array reader with a length limit.</param>
    /// <param name="rawListReader">Whether Core exposes the checked raw list reader.</param>
    /// <param name="binaryStackGuard">Whether recursive roots can check their stack through the binary state.</param>
    /// <param name="referenceHeader">Whether the reader provides the checked tracked header.</param>
    internal GeneratorOptions(bool net8, int csharpVersion, bool @unsafe, bool unity, RegisterMode registerMode, int availableAliases,
        string assemblyName, bool interceptors, bool ilRewrite = false, bool pointerCursor = false, TypeNameAmbiguities? ambiguousNames = null,
        int formatterInterfaces = 0, bool knownFormatters = false, QuotedScalarSupport quotedScalarReader = QuotedScalarSupport.None, bool spanCursor = false,
        bool generatedJsonPropertyWriter = false, bool generatedJsonInt32Reader = false, bool hashSetRefill = false,
        bool linkedListAppender = false, bool concurrentDictionaryBuilder = false,
        bool queueRefill = false, bool stackRefill = false, bool readOnlyCollectionRefill = false,
        bool readOnlyDictionaryRefill = false, bool concurrentDictionaryRefill = false, bool concurrentDictionaryRefillCleanup = false,
        bool concurrentStackSeed = false, bool binaryStringPairReader = false, bool framedGroupings = false, bool checkCultureInfo = false,
        bool requireCompleteBinaryInput = false, bool compressedListReader = false, string[]? readOnlyReferenceBridgeSymbols = null,
        bool sequenceStagingCapacity = false, bool denseDictionaryView = false, bool followingJsonProperty = false,
        bool generatedJsonInt32Writer = false, bool nativeTimestamp = false, StringWindowSupport stringWindow = StringWindowSupport.None,
        bool rawListReader = false, bool binaryStackGuard = false, bool referenceHeader = false, bool rawArrayReader = false,
        bool namedJsonFields = false, bool jsonObjectEnd = false)
    {
        DenseDictionaryView = denseDictionaryView;
        ReadOnlyReferenceBridgeSymbols = readOnlyReferenceBridgeSymbols;
        CompressedListReader = compressedListReader;
        RawListReader = rawListReader;
        RawArrayReader = rawArrayReader;
        RequireCompleteBinaryInput = requireCompleteBinaryInput;
        SequenceStagingCapacity = sequenceStagingCapacity;
        CheckCultureInfo = checkCultureInfo;
        FramedGroupings = framedGroupings;
        BinaryStringPairReader = binaryStringPairReader;
        BinaryStackGuard = binaryStackGuard;
        ReferenceHeader = referenceHeader;
        StringWindow = stringWindow;
        ConcurrentStackSeed = concurrentStackSeed;
        ConcurrentDictionaryRefill = concurrentDictionaryRefill;
        ConcurrentDictionaryRefillCleanup = concurrentDictionaryRefillCleanup;
        ReadOnlyDictionaryRefill = readOnlyDictionaryRefill;
        ReadOnlyCollectionRefill = readOnlyCollectionRefill;
        StackRefill = stackRefill;
        QueueRefill = queueRefill;
        ConcurrentDictionaryBuilder = concurrentDictionaryBuilder;
        LinkedListAppender = linkedListAppender;
        HashSetRefill = hashSetRefill;
        GeneratedJsonPropertyWriter = generatedJsonPropertyWriter;
        FollowingJsonProperty = followingJsonProperty;
        JsonObjectEnd = jsonObjectEnd;
        NamedJsonFields = namedJsonFields;
        GeneratedJsonInt32Reader = generatedJsonInt32Reader;
        GeneratedJsonInt32Writer = generatedJsonInt32Writer;
        QuotedScalarReader = quotedScalarReader;
        KnownFormatters = knownFormatters;
        NativeTimestamp = nativeTimestamp;
        FormatterInterfaces = formatterInterfaces;
        AmbiguousNames = ambiguousNames ?? TypeNameAmbiguities.Empty;
        PointerCursor = pointerCursor;
        SpanCursor = spanCursor;
        IlRewrite = ilRewrite;
        Interceptors = interceptors;
        AssemblyName = assemblyName;
        AvailableAliases = availableAliases;
        RegisterMode = registerMode;
        Unity = unity;
        Unsafe = @unsafe;
        CSharpVersion = csharpVersion;
        Net8 = net8;
    }

    /// <inheritdoc/>
    public bool Equals(GeneratorOptions? other) => ReferenceEquals(this, other) || other != null && Net8 == other.Net8 &&
        CSharpVersion == other.CSharpVersion && Unsafe == other.Unsafe && Unity == other.Unity &&
        RegisterMode == other.RegisterMode && AvailableAliases == other.AvailableAliases && AssemblyName == other.AssemblyName &&
        Interceptors == other.Interceptors && IlRewrite == other.IlRewrite && PointerCursor == other.PointerCursor && SpanCursor == other.SpanCursor && FormatterInterfaces == other.FormatterInterfaces &&
        NativeTimestamp == other.NativeTimestamp && KnownFormatters == other.KnownFormatters && QuotedScalarReader == other.QuotedScalarReader &&
        GeneratedJsonPropertyWriter == other.GeneratedJsonPropertyWriter && GeneratedJsonInt32Reader == other.GeneratedJsonInt32Reader &&
        GeneratedJsonInt32Writer == other.GeneratedJsonInt32Writer && FollowingJsonProperty == other.FollowingJsonProperty && JsonObjectEnd == other.JsonObjectEnd &&
        NamedJsonFields == other.NamedJsonFields && StringWindow == other.StringWindow &&
        BinaryStackGuard == other.BinaryStackGuard &&
        ReferenceHeader == other.ReferenceHeader &&
        FramedGroupings == other.FramedGroupings && BinaryStringPairReader == other.BinaryStringPairReader && CheckCultureInfo == other.CheckCultureInfo &&
        RequireCompleteBinaryInput == other.RequireCompleteBinaryInput && CompressedListReader == other.CompressedListReader &&
        RawArrayReader == other.RawArrayReader &&
        RawListReader == other.RawListReader && SequenceStagingCapacity == other.SequenceStagingCapacity &&
        DenseDictionaryView == other.DenseDictionaryView &&
        HashSetRefill == other.HashSetRefill && LinkedListAppender == other.LinkedListAppender &&
        ConcurrentDictionaryBuilder == other.ConcurrentDictionaryBuilder && QueueRefill == other.QueueRefill &&
        StackRefill == other.StackRefill && ReadOnlyCollectionRefill == other.ReadOnlyCollectionRefill &&
        ReadOnlyDictionaryRefill == other.ReadOnlyDictionaryRefill &&
        ConcurrentDictionaryRefill == other.ConcurrentDictionaryRefill && ConcurrentDictionaryRefillCleanup == other.ConcurrentDictionaryRefillCleanup &&
        ConcurrentStackSeed == other.ConcurrentStackSeed &&
        (ReferenceEquals(ReadOnlyReferenceBridgeSymbols, other.ReadOnlyReferenceBridgeSymbols) ||
            ReadOnlyReferenceBridgeSymbols != null && other.ReadOnlyReferenceBridgeSymbols != null &&
            System.Linq.Enumerable.SequenceEqual(ReadOnlyReferenceBridgeSymbols, other.ReadOnlyReferenceBridgeSymbols)) &&
        AmbiguousNames.Equals(other.AmbiguousNames);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as GeneratorOptions);

    /// <inheritdoc/>
    public override int GetHashCode() => (Net8 ? 1 : 0) | (CSharpVersion << 1);
}
