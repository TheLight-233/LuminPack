using System.Runtime.CompilerServices;
using LuminPack.Code;
using LuminPack.Core;
using LuminPack.Option;

namespace LuminPack;

/// <summary>An immutable scalar in a mutable JSON tree. Replace its parent slot to change it.</summary>
public sealed class LuminJsonValue : LuminJsonNode
{
    internal enum Representation : byte
    {
        Original,
        String,
        Signed,
        Unsigned,
        Single,
        Double,
        Decimal,
        Boolean,
        Null
    }

    private readonly Representation _format;
    private readonly string? _text;
    private readonly long _bits;
    private readonly decimal _decimal;

    /// <summary>Retains a validated scalar for lazy decoding.</summary>
    /// <param name="source">An independently owned token.</param>
    internal LuminJsonValue(LuminJsonElement source) : base(source) { }

    /// <summary>Creates a scalar without boxing numeric values.</summary>
    /// <param name="format">Selects the active field.</param>
    /// <param name="bits">An integer, Boolean, or floating-point bit pattern.</param>
    /// <param name="text">An unescaped string.</param>
    /// <param name="number">An exact decimal value.</param>
    private LuminJsonValue(Representation format, long bits = 0, string? text = null, decimal number = 0) : base(default)
    {
        _format = format;
        _bits = bits;
        _text = text;
        _decimal = number;
    }

    /// <inheritdoc/>
    public override LuminJsonValueKind ValueKind => _format switch
    {
        Representation.Original => Source.ValueKind,
        Representation.Null => LuminJsonValueKind.Null,
        Representation.Boolean => _bits == 0 ? LuminJsonValueKind.False : LuminJsonValueKind.True,
        Representation.String => LuminJsonValueKind.String,
        _ => LuminJsonValueKind.Number
    };

    /// <summary>Creates a JSON null node.</summary>
    /// <returns>An unparented null.</returns>
    public static LuminJsonValue CreateNull() => new(Representation.Null);

    /// <summary>Creates a string or null.</summary>
    /// <param name="value">The unescaped text.</param>
    /// <returns>A JSON scalar.</returns>
    public static LuminJsonValue Create(string? value)
    {
        if (value is null)
            return CreateNull();
        LuminPackJsonReader.ValidateDocumentText(value.AsSpan());
        return new LuminJsonValue(Representation.String, text: value);
    }

    /// <summary>Creates a Boolean.</summary>
    /// <param name="value">The Boolean value.</param>
    /// <returns>A JSON scalar.</returns>
    public static LuminJsonValue Create(bool value) => new(Representation.Boolean, value ? 1 : 0);

    /// <summary>Creates a signed integer.</summary>
    /// <param name="value">The exact integer.</param>
    /// <returns>A JSON scalar.</returns>
    public static LuminJsonValue Create(long value) => new(Representation.Signed, value);

    /// <summary>Creates an unsigned integer.</summary>
    /// <param name="value">The exact integer.</param>
    /// <returns>A JSON scalar.</returns>
    public static LuminJsonValue Create(ulong value) => new(Representation.Unsigned, unchecked((long)value));

    /// <summary>Creates an unsigned integer.</summary>
    /// <param name="value">The exact integer.</param>
    /// <returns>A JSON scalar.</returns>
    public static LuminJsonValue Create(uint value) => Create((ulong)value);

    /// <summary>Creates an exact decimal.</summary>
    /// <param name="value">The decimal value.</param>
    /// <returns>A JSON scalar.</returns>
    public static LuminJsonValue Create(decimal value) => new(Representation.Decimal, number: value);

    /// <summary>Creates a finite single-precision number.</summary>
    /// <param name="value">The number.</param>
    /// <returns>A JSON scalar.</returns>
    public static LuminJsonValue Create(float value)
    {
        if (!float.IsFinite(value))
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(value), "JSON numbers must be finite.");
        return new LuminJsonValue(Representation.Single, BitConverter.SingleToInt32Bits(value));
    }

    /// <summary>Creates a finite double-precision number.</summary>
    /// <param name="value">The number.</param>
    /// <returns>A JSON scalar.</returns>
    public static LuminJsonValue Create(double value)
    {
        if (!double.IsFinite(value))
            LuminPackExceptionHelper.ThrowArgumentOutOfRangeException(nameof(value), "JSON numbers must be finite.");
        return new LuminJsonValue(Representation.Double, BitConverter.DoubleToInt64Bits(value));
    }

    /// <summary>Reads a decoded string or JSON null.</summary>
    /// <returns>The decoded value.</returns>
    internal string? ReadString() => _format switch
    {
        Representation.Original => Source.GetString(),
        Representation.Null or Representation.String => _text,
        _ => LuminPackExceptionHelper.ThrowInvalidOperationException<string?>("Expected a JSON string or null.")
    };

    /// <summary>Reads a Boolean literal.</summary>
    /// <returns>The decoded value.</returns>
    internal bool ReadBoolean() => _format == Representation.Original ? Source.GetBoolean() :
        _format == Representation.Boolean ? _bits != 0 :
        LuminPackExceptionHelper.ThrowInvalidOperationException<bool>("Expected a JSON Boolean.");

    /// <summary>Reads a signed 32-bit integer.</summary>
    /// <returns>The decoded integer.</returns>
    internal int ReadInt32() => _format == Representation.Original ? Source.GetInt32() : checked((int)ReadInt64());

    /// <summary>Reads an unsigned 32-bit integer.</summary>
    /// <returns>The decoded integer.</returns>
    internal uint ReadUInt32() => _format == Representation.Original ? Source.GetUInt32() : checked((uint)ReadUInt64());

    /// <summary>Reads an exact signed integer.</summary>
    /// <returns>The decoded integer.</returns>
    internal long ReadInt64() => _format switch
    {
        Representation.Signed => _bits,
        Representation.Unsigned => checked((long)unchecked((ulong)_bits)),
        Representation.Original => Source.GetInt64(),
        _ => ReadCanonical<long>()
    };

    /// <summary>Reads an exact unsigned integer.</summary>
    /// <returns>The decoded integer.</returns>
    internal ulong ReadUInt64() => _format switch
    {
        Representation.Signed => checked((ulong)_bits),
        Representation.Unsigned => unchecked((ulong)_bits),
        Representation.Original => Source.GetUInt64(),
        _ => ReadCanonical<ulong>()
    };

    /// <summary>Reads a single-precision number.</summary>
    /// <returns>The decoded number.</returns>
    internal float ReadSingle() => _format switch
    {
        Representation.Original => Source.GetSingle(),
        Representation.Signed => _bits,
        Representation.Unsigned => unchecked((ulong)_bits),
        Representation.Single => BitConverter.Int32BitsToSingle((int)_bits),
        _ => ReadCanonical<float>()
    };

    /// <summary>Reads a double-precision number.</summary>
    /// <returns>The decoded number.</returns>
    internal double ReadDouble() => _format switch
    {
        Representation.Signed => _bits,
        Representation.Unsigned => unchecked((ulong)_bits),
        Representation.Double => BitConverter.Int64BitsToDouble(_bits),
        Representation.Original => Source.GetDouble(),
        _ => ReadCanonical<double>()
    };

    /// <summary>Reads an exact decimal.</summary>
    /// <returns>The decoded number.</returns>
    internal decimal ReadDecimal() => _format switch
    {
        Representation.Signed => _bits,
        Representation.Unsigned => unchecked((ulong)_bits),
        Representation.Decimal => _decimal,
        Representation.Original => Source.GetDecimal(),
        _ => ReadCanonical<decimal>()
    };

    /// <summary>Preserves a constructed binary floating-point type and the exact spelling of original values.</summary>
    internal LuminJsonNumberKind NumericKind => _format switch
    {
        Representation.Original => Source.NumberKind,
        Representation.Signed or Representation.Unsigned => LuminJsonNumberKind.Integer,
        Representation.Single or Representation.Double => LuminJsonNumberKind.Floating,
        Representation.Decimal => DecimalKind(),
        _ => LuminJsonNumberKind.Undefined
    };

    /// <summary>Classifies a decimal with the same scale and sign as the JSON writer.</summary>
    /// <returns>The numeric category of its canonical spelling.</returns>
    private LuminJsonNumberKind DecimalKind()
    {
        Span<byte> buffer = stackalloc byte[128];
        var writer = new LuminPackJsonWriter(ref buffer, null!);
        writer.Write<LuminPackUtf8LengthOptions>(_decimal);
        return LuminJsonElement.Classify<byte>(writer.GetSpan());
    }

    /// <summary>Reads the current scalar without boxing, including the original source of a lazy node.</summary>
    /// <typeparam name="T">The requested numeric type.</typeparam>
    /// <param name="value">The converted result, or zero on failure.</param>
    /// <returns>Whether the corresponding numeric getter accepts this scalar.</returns>
    internal bool TryReadNumber<T>(out T value) where T : struct
    {
        if (_format == Representation.Original)
            return Source.TryGetNumber(out value);
        value = default;
        if (_format is Representation.Signed or Representation.Unsigned)
        {
            if (typeof(T) == typeof(double))
                Unsafe.As<T, double>(ref value) = ReadDouble();
            else if (typeof(T) == typeof(float))
                Unsafe.As<T, float>(ref value) = ReadSingle();
            else if (typeof(T) == typeof(decimal))
                Unsafe.As<T, decimal>(ref value) = ReadDecimal();
            else
            {
                bool negative = _format == Representation.Signed && _bits < 0;
                ulong magnitude = unchecked((ulong)(negative ? -_bits : _bits));
                return LuminPackJsonReader.TryDocumentInteger(negative, magnitude, out value);
            }
        }
        else if (_format == Representation.Single && typeof(T) == typeof(float))
            Unsafe.As<T, float>(ref value) = BitConverter.Int32BitsToSingle((int)_bits);
        else if (_format == Representation.Double && typeof(T) == typeof(double))
            Unsafe.As<T, double>(ref value) = BitConverter.Int64BitsToDouble(_bits);
        else if (_format == Representation.Decimal && typeof(T) == typeof(decimal))
            Unsafe.As<T, decimal>(ref value) = _decimal;
        else if (ValueKind == LuminJsonValueKind.Number)
            return TryReadCanonical(out value);
        else
            return false;
        return true;
    }

    /// <summary>Projects another numeric representation through the writer's canonical token.</summary>
    /// <typeparam name="T">The target numeric type.</typeparam>
    /// <param name="value">The result, or zero on failure.</param>
    /// <returns>Whether the canonical token is accepted.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryReadCanonical<T>(out T value) where T : struct
    {
        Span<byte> buffer = stackalloc byte[128];
        var writer = new LuminPackJsonWriter(ref buffer, null!);
        WriteScalar<LuminPackUtf8LengthOptions>(ref writer);
        ReadOnlySpan<byte> token = writer.GetSpan();
        return LuminPackJsonReader.TryDocumentNumber(token, out value);
    }

    /// <summary>Converts an edited number through its exact JSON spelling without allocating a snapshot.</summary>
    /// <typeparam name="T">The requested scalar type.</typeparam>
    /// <returns>The value produced by the regular typed reader.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private T ReadCanonical<T>() where T : struct
    {
        if (ValueKind != LuminJsonValueKind.Number)
            LuminPackExceptionHelper.ThrowInvalidOperationException("Expected a JSON number.");
        // All built-in finite numeric spellings and their writer reservations fit in this window.
        Span<byte> buffer = stackalloc byte[128];
        var writer = new LuminPackJsonWriter(ref buffer, null!);
        WriteScalar<LuminPackUtf8LengthOptions>(ref writer);
        ReadOnlySpan<byte> token = writer.GetSpan();
        var reader = new LuminPackJsonReader(ref token, null!) { CurrentTokenType = LuminPackJsonReader.JsonTokenType.Number };
        return reader.Read<T, LuminPackUtf8LengthOptions>();
    }

    /// <summary>Writes a newly created scalar using the existing typed writer kernels.</summary>
    /// <typeparam name="TOptions">The active document profile.</typeparam>
    /// <param name="writer">The destination writer.</param>
    internal void WriteScalar<TOptions>(ref LuminPackJsonWriter writer) where TOptions : struct, ILuminPackOptions =>
        WriteScalar<TOptions>(ref writer, _format, _text, _bits, _decimal, Source);

    /// <summary>Writes a replacement shared by tree nodes and indexed edits.</summary>
    /// <typeparam name="TOptions">The active document profile.</typeparam>
    /// <param name="writer">The destination writer.</param>
    /// <param name="format">The active representation.</param>
    /// <param name="text">The unescaped string, if any.</param>
    /// <param name="bits">The numeric or Boolean payload.</param>
    /// <param name="number">The exact decimal, if any.</param>
    /// <param name="source">An existing subtree for original values.</param>
    internal static void WriteScalar<TOptions>(ref LuminPackJsonWriter writer, Representation format,
        string? text, long bits, decimal number, LuminJsonElement source) where TOptions : struct, ILuminPackOptions
    {
        switch (format)
        {
            case Representation.String:
                writer.Write<TOptions>(text);
                break;
            case Representation.Signed:
                writer.Write<TOptions>(bits);
                break;
            case Representation.Unsigned:
                writer.Write<TOptions>(unchecked((ulong)bits));
                break;
            case Representation.Single:
                writer.Write<TOptions>(BitConverter.Int32BitsToSingle((int)bits));
                break;
            case Representation.Double:
                writer.Write<TOptions>(BitConverter.Int64BitsToDouble(bits));
                break;
            case Representation.Decimal:
                writer.Write<TOptions>(number);
                break;
            case Representation.Boolean:
                writer.Write<TOptions>(bits != 0);
                break;
            case Representation.Null:
                writer.WriteNull<TOptions>();
                break;
            default:
                source.WriteTo<TOptions>(ref writer);
                break;
        }
    }
}
