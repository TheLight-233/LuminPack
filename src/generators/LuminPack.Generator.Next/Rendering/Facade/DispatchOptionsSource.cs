using System;
using System.Globalization;

namespace LuminPack.SourceGenerator.Next.Rendering.Facade;

/// <summary>Renders the members of the registered dispatch that depend on the consuming assembly's declared options.</summary>
/// <remarks>The option-independent dispatch is post-initialization source, so ordinary calls bind while the generator runs.
/// The registered fallback profile, the default JSON encoding and the input cap follow the assembly declaration, as the
/// original dispatch compiled them.</remarks>
internal static partial class DispatchOptionsSource
{
    /// <summary>Renders the option-dependent dispatch members.</summary>
    /// <param name="profile">The assembly's complete profile type, which also keys the registered fallback.</param>
    /// <param name="encoding">The assembly's JSON encoding: zero for UTF-8, one for UTF-16.</param>
    /// <param name="untrusted">Whether assembly reads are untrusted, which checks the JSON input boundary.</param>
    /// <param name="limit">The assembly's encoded input cap.</param>
    /// <param name="registration">Whether this assembly permits registered fallback operations.</param>
    /// <param name="jsonProfile">The assembly's JSON input policy, including explicit hostile-input grammar and depth.</param>
    /// <param name="requireCompleteBinaryInput">Whether binary document reads returning a value must consume all input.</param>
    /// <param name="sequenceStagingCapacity">Whether the referenced runtime can size a new binary staging lease.</param>
    /// <returns>The complete source file.</returns>
    internal static string Render(string profile, int encoding, bool untrusted, int limit, bool registration = true, string? jsonProfile = null,
        bool requireCompleteBinaryInput = false, bool sequenceStagingCapacity = false)
    {
        string cap = (untrusted ? limit : int.MaxValue).ToString(CultureInfo.InvariantCulture);
        string template = registration ? Template : DisabledRegistration.Source;
        string encodingLiteral = encoding.ToString(CultureInfo.InvariantCulture);
        using var source = new PooledTextBuffer(template.Length);
        int start = 0;
        for (int marker = template.IndexOf('%'); marker >= 0; marker = template.IndexOf('%', start))
        {
            int end = template.IndexOf('%', marker + 1);
            if (end < 0)
                break;
            source.Append(template, start, marker - start);
            switch (template.AsSpan(marker + 1, end - marker - 1))
            {
                case "PROFILE":
                    source.Append(profile);
                    break;
                case "JSON_PROFILE":
                    source.Append(jsonProfile ?? profile);
                    break;
                case "ENCODING":
                    source.Append(encodingLiteral);
                    break;
                case "CHECK":
                    if (untrusted)
                        source.Append("                LuminPackInputPolicy.CheckInput(reader.Buffer.Length, ").Append(cap).Append(");\n");
                    break;
                case "LIMIT":
                    source.Append(cap);
                    break;
                case "COMPLETE_BINARY_INPUT":
                    source.Append(requireCompleteBinaryInput ? "true" : "false");
                    break;
                default:
                    source.Append(template, marker, end - marker + 1);
                    break;
            }
            start = end + 1;
        }
        source.Append(template, start, template.Length - start);
        if (requireCompleteBinaryInput)
            source.Append('\n').Append(CompleteBinaryInput);
        source.Append('\n').Append(SequenceStaging).Append(sequenceStagingCapacity ? "RentSequenceStaging(in buffer);" : "Rent();")
            .Append("\n    }\n}\n");
        return source.ToString();
    }

    private const string SequenceStaging = """
        namespace LuminPack
        {
            public static partial class LuminPackSerializer
            {
                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                private static global::LuminPack.Utility.LuminBufferWriter RentSequenceStaging(in global::System.Buffers.ReadOnlySequence<byte> buffer) =>
                    global::LuminPack.Utility.LuminBufferWriterPool.
        """;

    private const string CompleteBinaryInput = """
        namespace LuminPack
        {
            public static partial class LuminPackSerializer
            {
                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                static partial void CheckCompleteBinaryInput(int consumed, long length)
                {
                    if (consumed != length)
                        global::LuminPack.Code.LuminPackExceptionHelper.ThrowInvalidDataException("The binary input contains trailing bytes.");
                }
            }
        }
        """;

    private const string Template = @"#pragma warning disable CS1591
// <auto-generated/>
#nullable enable annotations
#pragma warning disable CS0162, CS0168, CS0219, CS0436, CS0649
using global::System;
using global::System.Runtime.CompilerServices;
using global::LuminPack.Code;
using global::LuminPack.Core;
using LuminPackReader = global::LuminPack.Core.LuminPackReader;
using LuminPackWriter = global::LuminPack.Core.LuminPackWriter;
using LuminPackJsonReader = global::LuminPack.Core.LuminPackJsonReader;
using LuminPackJsonWriter = global::LuminPack.Core.LuminPackJsonWriter;
using LuminPackInputPolicy = global::LuminPack.Security.LuminPackInputPolicy;
using LuminPackExceptionHelper = global::LuminPack.Code.LuminPackExceptionHelper;
using ILuminPackOptions = global::LuminPack.Option.ILuminPackOptions;
using LuminPackStringEncoding = global::LuminPack.Option.LuminPackStringEncoding;

namespace LuminPack
{
    public static partial class LuminPackSerializer
    {
        internal static partial class FormatterDispatch
        {
            internal const bool RequireCompleteBinaryInput = %COMPLETE_BINARY_INPUT%;

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static void SerializeRegistered<T, TLuminProfile>(scoped ref LuminPackWriter writer, scoped in T value)
                where TLuminProfile : struct, ILuminPackOptions
            {
                global::LuminPack.Code.LuminPackFormatterRegistry<global::LuminPack.Option.LuminPackFallbackOptions<TLuminProfile, %PROFILE%>>.TryGetCachedValue<T>(out var registration);
                if (registration.WriteValue == null)
                    registration = FindGeneratedFormatter<T, TLuminProfile>();
                if (registration.WriteValue == null)
                {
                    LuminPackExceptionHelper.ThrowMessage(MissingFormatterMessage(typeof(T)));
                    return;
                }

                ((global::LuminPack.Code.LuminPackWriteDelegate<T>)registration.WriteValue)(ref writer, in value);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static void DeserializeRegistered<T, TLuminProfile>(scoped ref LuminPackReader reader, scoped ref T value)
                where TLuminProfile : struct, ILuminPackOptions
            {
                global::LuminPack.Code.LuminPackFormatterRegistry<global::LuminPack.Option.LuminPackFallbackOptions<TLuminProfile, %PROFILE%>>.TryGetCachedValue<T>(out var registration);
                if (registration.ReadValue == null)
                    registration = FindGeneratedFormatter<T, TLuminProfile>();
                if (registration.ReadValue == null)
                {
                    LuminPackExceptionHelper.ThrowMessage(MissingFormatterMessage(typeof(T)));
                    return;
                }

                ((global::LuminPack.Code.LuminPackReadDelegate<T>)registration.ReadValue)(ref reader, ref value);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static void SerializeJsonRegistered<T, TLuminProfile>(scoped ref LuminPackJsonWriter writer, scoped in T value)
                where TLuminProfile : struct, ILuminPackOptions
            {
                global::LuminPack.Code.LuminPackFormatterRegistry<global::LuminPack.Option.LuminPackFallbackOptions<TLuminProfile, %PROFILE%>>.TryGetCachedJsonValue<T>(out var registration);
                if (registration.WriteValueJson == null)
                    registration = FindGeneratedFormatter<T, TLuminProfile>();
                if (registration.WriteValueJson == null)
                {
                    LuminPackExceptionHelper.ThrowMessage(MissingFormatterMessage(typeof(T)));
                    return;
                }

                ((global::LuminPack.Code.LuminPackJsonWriteDelegate<T>)registration.WriteValueJson)(ref writer, in value);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static void DeserializeJsonRegistered<T, TLuminProfile>(scoped ref LuminPackJsonReader reader, scoped ref T value)
                where TLuminProfile : struct, ILuminPackOptions
            {
                global::LuminPack.Code.LuminPackFormatterRegistry<global::LuminPack.Option.LuminPackFallbackOptions<TLuminProfile, %PROFILE%>>.TryGetCachedJsonValue<T>(out var registration);
                if (registration.ReadValueJson == null)
                    registration = FindGeneratedFormatter<T, TLuminProfile>();
                if (registration.ReadValueJson == null)
                {
                    LuminPackExceptionHelper.ThrowMessage(MissingFormatterMessage(typeof(T)));
                    return;
                }

                ((global::LuminPack.Code.LuminPackJsonReadDelegate<T>)registration.ReadValueJson)(ref reader, ref value);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static string MissingFormatterMessage(Type type)
                => ""No formatter is registered for type '"" + type + ""' and the requested operation. Call LuminPackSerializer.Register before using generic entry points."";

            internal static LuminPackStringEncoding LuminPackJsonEncoding<T>()
                => (LuminPackStringEncoding)%ENCODING%;

            internal static bool LuminPackJsonReadBoundary<T>(ref LuminPackJsonReader reader, bool complete)
            {
%CHECK%                if (complete) { reader.EnsureEndOfDocument<%JSON_PROFILE%>(); return true; }
                return reader.Read<%JSON_PROFILE%>();
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal static int LuminPackInputLimit<T>() => %LIMIT%;
        }
    }
}";
}
