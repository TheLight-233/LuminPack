using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Core;
using LuminPack.Option;

namespace LuminPack.Code;

/// <summary>Owns the built-in scalar and string formatter registrations shared by consuming assemblies.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class LuminPackKnownFormatters
{
    /// <summary>Initializes and returns the built-in formatter table for a closed profile.</summary>
    /// <typeparam name="TOptions">The profile used by the built-in operations.</typeparam>
    /// <returns>The table containing the built-in delegates.</returns>
    public static LuminPackFormatterTable Register<TOptions>() where TOptions : struct, ILuminPackOptions
        => Cache<TOptions>.Table;

    /// <summary>Supplies native binary delegates to assemblies that explicitly opt into native timestamp storage.</summary>
    /// <typeparam name="TOptions">The JSON profile retained by the native entry.</typeparam>
    /// <returns>A local override that leaves the shared table unchanged.</returns>
    public static LuminPackFormatter NativeTimestamp<TOptions>() where TOptions : struct, ILuminPackOptions
    {
        Register<TOptions>().TryGetValue(LuminPackMarshal.GetMethodTable(typeof(DateTimeOffset)), out var formatter);
        formatter.WriteValue = BinaryValue<DateTimeOffset>.Write;
        formatter.ReadValue = BinaryValue<DateTimeOffset>.Read;
        return formatter;
    }

    /// <summary>Publishes the complete built-in table once per profile.</summary>
    /// <typeparam name="TOptions">The profile used by the built-in operations.</typeparam>
    private static class Cache<TOptions> where TOptions : struct, ILuminPackOptions
    {
        internal static readonly LuminPackFormatterTable Table = Create();

        /// <summary>Registers the built-in operations using their existing wire representations.</summary>
        /// <returns>The populated formatter table.</returns>
        private static LuminPackFormatterTable Create()
        {
#if NET8_0_OR_GREATER
            const int knownCount = 35;
#else
            const int knownCount = 29;
#endif
            var table = new LuminPackFormatterTable(knownCount);
            RegisterValue<sbyte>(table,
                static (ref LuminPackJsonWriter writer, in sbyte value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref sbyte value) => value = reader.Read<sbyte, TOptions>());
            RegisterValue<byte>(table,
                static (ref LuminPackJsonWriter writer, in byte value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref byte value) => value = reader.Read<byte, TOptions>());
            RegisterValue<short>(table,
                static (ref LuminPackJsonWriter writer, in short value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref short value) => value = reader.Read<short, TOptions>());
            RegisterValue<ushort>(table,
                static (ref LuminPackJsonWriter writer, in ushort value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref ushort value) => value = reader.Read<ushort, TOptions>());
            RegisterValue<int>(table,
                static (ref LuminPackJsonWriter writer, in int value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref int value) => value = reader.Read<int, TOptions>());
            RegisterValue<uint>(table,
                static (ref LuminPackJsonWriter writer, in uint value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref uint value) => value = reader.Read<uint, TOptions>());
            RegisterValue<long>(table,
                static (ref LuminPackJsonWriter writer, in long value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref long value) => value = reader.Read<long, TOptions>());
            RegisterValue<ulong>(table,
                static (ref LuminPackJsonWriter writer, in ulong value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref ulong value) => value = reader.Read<ulong, TOptions>());
            RegisterValue<float>(table,
                static (ref LuminPackJsonWriter writer, in float value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref float value) => value = reader.Read<float, TOptions>());
            RegisterValue<double>(table,
                static (ref LuminPackJsonWriter writer, in double value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref double value) => value = reader.Read<double, TOptions>());
            RegisterValue<decimal>(table,
                static (ref LuminPackJsonWriter writer, in decimal value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref decimal value) => value = reader.Read<decimal, TOptions>());
            RegisterValue<char>(table,
                static (ref LuminPackJsonWriter writer, in char value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref char value) => value = reader.Read<char, TOptions>());
            RegisterValue<bool>(table,
                static (ref LuminPackJsonWriter writer, in bool value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref bool value) => value = reader.Read<bool, TOptions>());
            RegisterValue<nint>(table,
                static (ref LuminPackJsonWriter writer, in nint value) => writer.Write<TOptions>((long)value),
                static (ref LuminPackJsonReader reader, ref nint value) => value = (nint)reader.Read<long, TOptions>());
            RegisterValue<nuint>(table,
                static (ref LuminPackJsonWriter writer, in nuint value) => writer.Write<TOptions>((ulong)value),
                static (ref LuminPackJsonReader reader, ref nuint value) => value = (nuint)reader.Read<ulong, TOptions>());
#if NET8_0_OR_GREATER
            RegisterValue<Guid>(table,
                static (ref LuminPackJsonWriter writer, in Guid value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref Guid value) => value = reader.ReadQuotedScalar<Guid, TOptions>());
            RegisterValue<DateTime>(table,
                static (ref LuminPackJsonWriter writer, in DateTime value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref DateTime value) => value = reader.ReadQuotedScalar<DateTime, TOptions>());
            table.RegisterGenerated<DateTimeOffset>(LuminPackDateTimeOffset.Write, LuminPackDateTimeOffset.Read,
                static (ref LuminPackJsonWriter writer, in DateTimeOffset value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref DateTimeOffset value) => value = reader.ReadQuotedScalar<DateTimeOffset, TOptions>());
            RegisterValue<TimeSpan>(table,
                static (ref LuminPackJsonWriter writer, in TimeSpan value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref TimeSpan value) => value = reader.ReadQuotedScalar<TimeSpan, TOptions>());
            RegisterValue<Half>(table,
                static (ref LuminPackJsonWriter writer, in Half value) => writer.Write<TOptions>((float)value),
                static (ref LuminPackJsonReader reader, ref Half value) => value = reader.ReadHalf<TOptions>());
            RegisterValue<Int128>(table,
                static (ref LuminPackJsonWriter writer, in Int128 value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref Int128 value) => value = reader.ReadQuotedScalar<Int128, TOptions>());
            RegisterValue<UInt128>(table,
                static (ref LuminPackJsonWriter writer, in UInt128 value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref UInt128 value) => value = reader.ReadQuotedScalar<UInt128, TOptions>());
            RegisterValue<DateOnly>(table,
                static (ref LuminPackJsonWriter writer, in DateOnly value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref DateOnly value) => value = ReadDateOnly<TOptions>(ref reader));
            RegisterValue<TimeOnly>(table,
                static (ref LuminPackJsonWriter writer, in TimeOnly value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref TimeOnly value) => value = reader.ReadQuotedScalar<TimeOnly, TOptions>());
            RegisterValue<Rune>(table,
                static (ref LuminPackJsonWriter writer, in Rune value) => writer.Write<TOptions>(value.Value),
                static (ref LuminPackJsonReader reader, ref Rune value) => value = new Rune(reader.Read<int, TOptions>()));
#else
            RegisterValue<Guid>(table,
                static (ref LuminPackJsonWriter writer, in Guid value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref Guid value) => value = reader.ReadCommonQuotedScalar<Guid, TOptions>());
            RegisterValue<DateTime>(table,
                static (ref LuminPackJsonWriter writer, in DateTime value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref DateTime value) => value = reader.ReadCommonQuotedScalar<DateTime, TOptions>());
            table.RegisterGenerated<DateTimeOffset>(LuminPackDateTimeOffset.Write, LuminPackDateTimeOffset.Read,
                static (ref LuminPackJsonWriter writer, in DateTimeOffset value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref DateTimeOffset value) => value = reader.ReadCommonQuotedScalar<DateTimeOffset, TOptions>());
            RegisterValue<TimeSpan>(table,
                static (ref LuminPackJsonWriter writer, in TimeSpan value) => writer.Write<TOptions>(value),
                static (ref LuminPackJsonReader reader, ref TimeSpan value) => value = reader.ReadCommonQuotedScalar<TimeSpan, TOptions>());
#endif
            // The table owns these profile-specific delegates after construction.
            RegisterValue<Complex>(table, new(WriteComplex<TOptions>), new(ReadComplex<TOptions>));
            RegisterValue<Plane>(table, new(WritePlane<TOptions>), new(ReadPlane<TOptions>));
            RegisterValue<Quaternion>(table, new(WriteQuaternion<TOptions>), new(ReadQuaternion<TOptions>));
            RegisterValue<Matrix3x2>(table, new(WriteMatrix3x2<TOptions>), new(ReadMatrix3x2<TOptions>));
            RegisterValue<Matrix4x4>(table, new(WriteMatrix4x4<TOptions>), new(ReadMatrix4x4<TOptions>));
            RegisterValue<Vector2>(table, new(WriteVector2<TOptions>), new(ReadVector2<TOptions>));
            RegisterValue<Vector3>(table, new(WriteVector3<TOptions>), new(ReadVector3<TOptions>));
            RegisterValue<Vector4>(table, new(WriteVector4<TOptions>), new(ReadVector4<TOptions>));
            RegisterValue<GCHandle>(table, null, null);
            table.RegisterGenerated<string?>(
                static (ref LuminPackWriter writer, in string? value) => writer.Write<TOptions>(value),
                static (ref LuminPackReader reader, ref string? value) => reader.Read<TOptions>(ref value),
                static (ref LuminPackJsonWriter writer, in string? value) => writer.Write<TOptions>(value),
                new(ReadString<TOptions>));
            return table;
        }
    }

    /// <summary>Registers the raw binary and typed JSON operations of one built-in value.</summary>
    /// <typeparam name="T">The exact unmanaged value type.</typeparam>
    /// <param name="table">The built-in formatter table.</param>
    /// <param name="writeJson">The established JSON writer.</param>
    /// <param name="readJson">The established JSON reader.</param>
    private static void RegisterValue<T>(LuminPackFormatterTable table, LuminPackJsonWriteDelegate<T>? writeJson, LuminPackJsonReadDelegate<T>? readJson)
        where T : unmanaged => table.RegisterGenerated(BinaryValue<T>.Write, BinaryValue<T>.Read, writeJson, readJson);

    /// <summary>Owns the binary delegates shared by every document profile.</summary>
    /// <typeparam name="T">The exact unmanaged value type.</typeparam>
    private static class BinaryValue<T> where T : unmanaged
    {
        internal static readonly LuminPackWriteDelegate<T> Write = new(WriteValue<T>);
        internal static readonly LuminPackReadDelegate<T> Read = new(ReadValue<T>);
    }

    /// <summary>Reserves and writes one built-in unmanaged value.</summary>
    /// <typeparam name="T">The exact unmanaged value type.</typeparam>
    /// <param name="writer">The advancing binary writer.</param>
    /// <param name="value">The value to write.</param>
    private static void WriteValue<T>(ref LuminPackWriter writer, in T value) where T : unmanaged
    {
        writer.EnsureAdditionalCapacity(Unsafe.SizeOf<T>());
        writer.Write(in value);
    }

    /// <summary>Reads a built-in unmanaged value through the checked scalar reader.</summary>
    /// <typeparam name="T">The exact unmanaged value type.</typeparam>
    /// <param name="reader">The advancing binary reader.</param>
    /// <param name="value">The destination value.</param>
    private static void ReadValue<T>(ref LuminPackReader reader, ref T value) where T : unmanaged => reader.Read(ref value);

    /// <summary>Reads a JSON string or null using the registered document profile.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader.</param>
    /// <param name="value">The destination string, which may be reused.</param>
    private static void ReadString<TOptions>(ref LuminPackJsonReader reader, ref string? value)
        where TOptions : struct, ILuminPackOptions
    {
        if (reader.CurrentTokenType == LuminPackJsonReader.JsonTokenType.None && !reader.Read<TOptions>())
            LuminPackExceptionHelper.ThrowFormatException("JSON input does not contain a value.");

        if (reader.CurrentTokenType == LuminPackJsonReader.JsonTokenType.Null)
        {
            value = null;
            reader.CompleteValue();
            return;
        }

        if (reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.String)
            LuminPackExceptionHelper.ThrowInvalidOperationException("Expected string token");
        reader.Read<TOptions>(ref value!);
    }

#if NET8_0_OR_GREATER
    /// <summary>Parses the canonical date text from the selected JSON token.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader.</param>
    /// <returns>The parsed date.</returns>
    private static DateOnly ReadDateOnly<TOptions>(ref LuminPackJsonReader reader)
        where TOptions : struct, ILuminPackOptions
    {
        if (reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.String)
            return DateOnly.ParseExact(reader.Read<string, TOptions>(), "O", CultureInfo.InvariantCulture);
        return default(TOptions).ReadJsonValue<ReadDateOnlyOperation<TOptions>, DateOnly>(ref reader);
    }

    /// <summary>Parses the selected date through the document codec's scalar operation.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    private readonly struct ReadDateOnlyOperation<TOptions> : ILuminPackJsonReadOperation<DateOnly>
        where TOptions : struct, ILuminPackOptions
    {
        /// <inheritdoc/>
        public DateOnly Read<TCodeUnit>(scoped ref LuminPackJsonReader reader) where TCodeUnit : unmanaged
        {
            if (default(TOptions).JsonByteCount(1) == sizeof(char))
            {
                var text = reader.ReadStringUtf16<TOptions>();
                reader.CompleteValue();
                return LuminPackJsonReader.ParseRoundTripDate(text);
            }

            var utf8 = reader.ReadStringUtf8<TOptions>();
            reader.CompleteValue();
            if (utf8.Length == 10 && (utf8[0] | utf8[1] | utf8[2] | utf8[3] | utf8[4] | utf8[5] | utf8[6] | utf8[7] | utf8[8] | utf8[9]) <= 127)
            {
                Span<char> text = stackalloc char[10];
                for (int index = 0; index < text.Length; index++)
                    text[index] = (char)utf8[index];
                return LuminPackJsonReader.ParseRoundTripDate(text);
            }
            return DateOnly.ParseExact(Encoding.UTF8.GetString(utf8), "O", CultureInfo.InvariantCulture);
        }
    }
#endif

    /// <summary>Writes the fixed JSON component array of a Matrix3x2.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="writer">The advancing JSON writer.</param>
    /// <param name="value">The input value.</param>
    private static void WriteMatrix3x2<TOptions>(ref LuminPackJsonWriter writer, in Matrix3x2 value)
        where TOptions : struct, ILuminPackOptions
    {
        writer.WriteArrayStart<TOptions>();
        writer.Write<TOptions>(value.M11);
        writer.Write<TOptions>(value.M12);
        writer.Write<TOptions>(value.M21);
        writer.Write<TOptions>(value.M22);
        writer.Write<TOptions>(value.M31);
        writer.Write<TOptions>(value.M32);
        writer.WriteArrayEnd<TOptions>();
    }

    /// <summary>Reads the fixed JSON component array of a Matrix3x2.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader.</param>
    /// <param name="value">The destination value.</param>
    private static void ReadMatrix3x2<TOptions>(ref LuminPackJsonReader reader, ref Matrix3x2 value)
        where TOptions : struct, ILuminPackOptions
    {
        reader.TryConsumeArrayStart<TOptions>();
        var component0 = reader.ReadNextFloatValue<TOptions>();
        var component1 = reader.ReadNextFloatValue<TOptions>();
        var component2 = reader.ReadNextFloatValue<TOptions>();
        var component3 = reader.ReadNextFloatValue<TOptions>();
        var component4 = reader.ReadNextFloatValue<TOptions>();
        var component5 = reader.ReadNextFloatValue<TOptions>();
        reader.ConsumeArrayEnd<TOptions>();
        value = new Matrix3x2(
            component0, component1, component2, component3,
            component4, component5);
    }

    /// <summary>Writes the fixed JSON component array of a Matrix4x4.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="writer">The advancing JSON writer.</param>
    /// <param name="value">The input value.</param>
    private static void WriteMatrix4x4<TOptions>(ref LuminPackJsonWriter writer, in Matrix4x4 value)
        where TOptions : struct, ILuminPackOptions
    {
        writer.WriteArrayStart<TOptions>();
        writer.Write<TOptions>(value.M11);
        writer.Write<TOptions>(value.M12);
        writer.Write<TOptions>(value.M13);
        writer.Write<TOptions>(value.M14);
        writer.Write<TOptions>(value.M21);
        writer.Write<TOptions>(value.M22);
        writer.Write<TOptions>(value.M23);
        writer.Write<TOptions>(value.M24);
        writer.Write<TOptions>(value.M31);
        writer.Write<TOptions>(value.M32);
        writer.Write<TOptions>(value.M33);
        writer.Write<TOptions>(value.M34);
        writer.Write<TOptions>(value.M41);
        writer.Write<TOptions>(value.M42);
        writer.Write<TOptions>(value.M43);
        writer.Write<TOptions>(value.M44);
        writer.WriteArrayEnd<TOptions>();
    }

    /// <summary>Reads the fixed JSON component array of a Matrix4x4.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader.</param>
    /// <param name="value">The destination value.</param>
    private static void ReadMatrix4x4<TOptions>(ref LuminPackJsonReader reader, ref Matrix4x4 value)
        where TOptions : struct, ILuminPackOptions
    {
        reader.TryConsumeArrayStart<TOptions>();
        var component0 = ReadArrayComponent<TOptions>(ref reader);
        var component1 = ReadArrayComponent<TOptions>(ref reader);
        var component2 = ReadArrayComponent<TOptions>(ref reader);
        var component3 = ReadArrayComponent<TOptions>(ref reader);
        var component4 = ReadArrayComponent<TOptions>(ref reader);
        var component5 = ReadArrayComponent<TOptions>(ref reader);
        var component6 = ReadArrayComponent<TOptions>(ref reader);
        var component7 = ReadArrayComponent<TOptions>(ref reader);
        var component8 = ReadArrayComponent<TOptions>(ref reader);
        var component9 = ReadArrayComponent<TOptions>(ref reader);
        var component10 = ReadArrayComponent<TOptions>(ref reader);
        var component11 = ReadArrayComponent<TOptions>(ref reader);
        var component12 = ReadArrayComponent<TOptions>(ref reader);
        var component13 = ReadArrayComponent<TOptions>(ref reader);
        var component14 = ReadArrayComponent<TOptions>(ref reader);
        var component15 = ReadArrayComponent<TOptions>(ref reader);
        reader.ConsumeArrayEnd<TOptions>();
        value = new Matrix4x4(
            component0, component1, component2, component3,
            component4, component5, component6, component7,
            component8, component9, component10, component11,
            component12, component13, component14, component15);
    }

    /// <summary>Reads one required floating-point component without duplicating the JSON scanner.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader.</param>
    /// <returns>The parsed component value.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float ReadArrayComponent<TOptions>(ref LuminPackJsonReader reader)
        where TOptions : struct, ILuminPackOptions => reader.ReadNextFloatValue<TOptions>();

    /// <summary>Writes the fixed JSON component array of a Vector2.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="writer">The advancing JSON writer.</param>
    /// <param name="value">The input value.</param>
    private static void WriteVector2<TOptions>(ref LuminPackJsonWriter writer, in Vector2 value)
        where TOptions : struct, ILuminPackOptions
    {
        writer.WriteArrayStart<TOptions>();
        writer.Write<TOptions>(value.X);
        writer.Write<TOptions>(value.Y);
        writer.WriteArrayEnd<TOptions>();
    }

    /// <summary>Reads the fixed JSON component array of a Vector2.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader.</param>
    /// <param name="value">The destination value.</param>
    private static void ReadVector2<TOptions>(ref LuminPackJsonReader reader, ref Vector2 value)
        where TOptions : struct, ILuminPackOptions
    {
        reader.TryConsumeArrayStart<TOptions>();
        var component0 = reader.ReadNextFloatValue<TOptions>();
        var component1 = reader.ReadNextFloatValue<TOptions>();
        reader.ConsumeArrayEnd<TOptions>();
        value = new Vector2(component0, component1);
    }

    /// <summary>Writes the fixed JSON component array of a Vector3.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="writer">The advancing JSON writer.</param>
    /// <param name="value">The input value.</param>
    private static void WriteVector3<TOptions>(ref LuminPackJsonWriter writer, in Vector3 value)
        where TOptions : struct, ILuminPackOptions
    {
        writer.WriteArrayStart<TOptions>();
        writer.Write<TOptions>(value.X);
        writer.Write<TOptions>(value.Y);
        writer.Write<TOptions>(value.Z);
        writer.WriteArrayEnd<TOptions>();
    }

    /// <summary>Reads the fixed JSON component array of a Vector3.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader.</param>
    /// <param name="value">The destination value.</param>
    private static void ReadVector3<TOptions>(ref LuminPackJsonReader reader, ref Vector3 value)
        where TOptions : struct, ILuminPackOptions
    {
        reader.TryConsumeArrayStart<TOptions>();
        var component0 = ReadArrayComponent<TOptions>(ref reader);
        var component1 = ReadArrayComponent<TOptions>(ref reader);
        var component2 = ReadArrayComponent<TOptions>(ref reader);
        reader.ConsumeArrayEnd<TOptions>();
        value = new Vector3(component0, component1, component2);
    }

    /// <summary>Writes the fixed JSON component array of a Vector4.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="writer">The advancing JSON writer.</param>
    /// <param name="value">The input value.</param>
    private static void WriteVector4<TOptions>(ref LuminPackJsonWriter writer, in Vector4 value)
        where TOptions : struct, ILuminPackOptions
    {
        writer.WriteArrayStart<TOptions>();
        writer.Write<TOptions>(value.X);
        writer.Write<TOptions>(value.Y);
        writer.Write<TOptions>(value.Z);
        writer.Write<TOptions>(value.W);
        writer.WriteArrayEnd<TOptions>();
    }

    /// <summary>Reads the fixed JSON component array of a Vector4.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader.</param>
    /// <param name="value">The destination value.</param>
    private static void ReadVector4<TOptions>(ref LuminPackJsonReader reader, ref Vector4 value)
        where TOptions : struct, ILuminPackOptions
    {
        reader.TryConsumeArrayStart<TOptions>();
        var component0 = reader.ReadNextFloatValue<TOptions>();
        var component1 = reader.ReadNextFloatValue<TOptions>();
        var component2 = reader.ReadNextFloatValue<TOptions>();
        var component3 = reader.ReadNextFloatValue<TOptions>();
        reader.ConsumeArrayEnd<TOptions>();
        value = new Vector4(component0, component1, component2, component3);
    }

    /// <summary>Writes the named JSON components of a Complex.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="writer">The advancing JSON writer.</param>
    /// <param name="value">The input value.</param>
    private static void WriteComplex<TOptions>(ref LuminPackJsonWriter writer, in Complex value)
        where TOptions : struct, ILuminPackOptions
    {
        writer.WriteObjectStart<TOptions>();
        writer.WritePropertyName<TOptions>("Real");
        writer.Write<TOptions>(value.Real);
        writer.WritePropertyName<TOptions>("Imaginary");
        writer.Write<TOptions>(value.Imaginary);
        writer.WriteObjectEnd<TOptions>();
    }

    /// <summary>Reads the named JSON components of a Complex.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader.</param>
    /// <param name="value">The destination value.</param>
    private static void ReadComplex<TOptions>(ref LuminPackJsonReader reader, ref Complex value)
        where TOptions : struct, ILuminPackOptions
    {
        reader.TryConsumeObjectStart<TOptions>();
        double real = default;
        double imaginary = default;
        while (reader.Read<TOptions>() && reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.ObjectEnd)
        {
            if (reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.String)
                continue;
            int property = reader.ReadStringChoice<TOptions>("Real"u8, "Real".AsSpan(), "Imaginary"u8, "Imaginary".AsSpan());
            reader.CompleteValue();
            reader.Read<TOptions>();
            switch (property)
            {
                case 1:
                    real = reader.Read<double, TOptions>();
                    break;
                case 2:
                    imaginary = reader.Read<double, TOptions>();
                    break;
                default:
                    reader.Skip<TOptions>();
                    break;
            }
        }
        value = new Complex(real, imaginary);
    }

    /// <summary>Writes the named JSON components of a Plane.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="writer">The advancing JSON writer.</param>
    /// <param name="value">The input value.</param>
    private static void WritePlane<TOptions>(ref LuminPackJsonWriter writer, in Plane value)
        where TOptions : struct, ILuminPackOptions
    {
        writer.WriteObjectStart<TOptions>();
        writer.WritePropertyName<TOptions>("Normal");
        writer.WriteArrayStart<TOptions>();
        writer.Write<TOptions>(value.Normal.X);
        writer.Write<TOptions>(value.Normal.Y);
        writer.Write<TOptions>(value.Normal.Z);
        writer.WriteArrayEnd<TOptions>();
        writer.WritePropertyName<TOptions>("D");
        writer.Write<TOptions>(value.D);
        writer.WriteObjectEnd<TOptions>();
    }

    /// <summary>Reads the named JSON components of a Plane.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader.</param>
    /// <param name="value">The destination value.</param>
    private static void ReadPlane<TOptions>(ref LuminPackJsonReader reader, ref Plane value)
        where TOptions : struct, ILuminPackOptions
    {
        reader.TryConsumeObjectStart<TOptions>();
        Vector3 normal = default;
        float d = default;
        while (reader.Read<TOptions>() && reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.ObjectEnd)
        {
            if (reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.String)
                continue;
            int property = reader.ReadStringChoice<TOptions>("Normal"u8, "Normal".AsSpan(), "D"u8, "D".AsSpan());
            reader.CompleteValue();
            reader.Read<TOptions>();
            switch (property)
            {
                case 1:
                    ReadVector3<TOptions>(ref reader, ref normal);
                    break;
                case 2:
                    d = reader.Read<float, TOptions>();
                    break;
                default:
                    reader.Skip<TOptions>();
                    break;
            }
        }
        value = new Plane(normal, d);
    }

    /// <summary>Writes the named JSON components of a Quaternion.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="writer">The advancing JSON writer.</param>
    /// <param name="value">The input value.</param>
    private static void WriteQuaternion<TOptions>(ref LuminPackJsonWriter writer, in Quaternion value)
        where TOptions : struct, ILuminPackOptions
    {
        writer.WriteObjectStart<TOptions>();
        writer.WritePropertyName<TOptions>("X");
        writer.Write<TOptions>(value.X);
        writer.WritePropertyName<TOptions>("Y");
        writer.Write<TOptions>(value.Y);
        writer.WritePropertyName<TOptions>("Z");
        writer.Write<TOptions>(value.Z);
        writer.WritePropertyName<TOptions>("W");
        writer.Write<TOptions>(value.W);
        writer.WriteObjectEnd<TOptions>();
    }

    /// <summary>Reads the named JSON components of a Quaternion.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader.</param>
    /// <param name="value">The destination value.</param>
    private static void ReadQuaternion<TOptions>(ref LuminPackJsonReader reader, ref Quaternion value)
        where TOptions : struct, ILuminPackOptions
    {
        reader.TryConsumeObjectStart<TOptions>();
        float x = default;
        float y = default;
        float z = default;
        float w = default;
        while (reader.Read<TOptions>() && reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.ObjectEnd)
        {
            if (reader.CurrentTokenType != LuminPackJsonReader.JsonTokenType.String)
                continue;
            char name = ReadQuaternionName<TOptions>(ref reader);
            reader.Read<TOptions>();
            ref float component = ref x;
            switch (name)
            {
                case 'X':
                    break;
                case 'Y':
                    component = ref y;
                    break;
                case 'Z':
                    component = ref z;
                    break;
                case 'W':
                    component = ref w;
                    break;
                default:
                    reader.Skip<TOptions>();
                    continue;
            }
            component = reader.Read<float, TOptions>();
        }
        value = new Quaternion(x, y, z, w);
    }

    /// <summary>Decodes a Quaternion property name and completes its token.</summary>
    /// <typeparam name="TOptions">The compiled JSON profile.</typeparam>
    /// <param name="reader">The advancing JSON reader positioned at the name.</param>
    /// <returns>The single code unit or zero for a name of any other length.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static char ReadQuaternionName<TOptions>(ref LuminPackJsonReader reader)
        where TOptions : struct, ILuminPackOptions
    {
        if (!LuminPackMarshal.ConstantStringProfile<TOptions>())
        {
            string? name = reader.Read<string, TOptions>();
            return name is { Length: 1 } ? name[0] : default;
        }

        char property;
        if (default(TOptions).JsonByteCount(1) == 1)
        {
            var name = reader.ReadStringUtf8<TOptions>();
            property = name.Length == 1 ? (char)name[0] : default;
        }
        else
        {
            var name = reader.ReadStringUtf16<TOptions>();
            property = name.Length == 1 ? name[0] : default;
        }
        reader.CompleteValue();
        return property;
    }
}
