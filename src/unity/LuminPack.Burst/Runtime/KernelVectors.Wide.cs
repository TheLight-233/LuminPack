#if LUMINPACK_BURST
namespace LuminPack.Burst
{
    /// <summary>Represents a full Core vector as two halves on Burst versions without a native v512.</summary>
    /// <typeparam name="T">An integer lane type.</typeparam>
    internal unsafe partial struct Vector512<T> where T : unmanaged
    {
        internal Vector256<T> Low, High;
        internal static int Count => 64 / sizeof(T);
        internal static Vector512<T> Zero => default;

        /// <summary>Reads one lane.</summary><param name="index">Lane index.</param><returns>The lane value.</returns>
        internal T GetElement(int index) => index < Vector256<T>.Count
            ? Low.GetElement(index) : High.GetElement(index - Vector256<T>.Count);

        /// <summary>Returns the lower half.</summary><returns>First 32 bytes.</returns>
        internal Vector256<T> GetLower() => Low;

        /// <summary>Returns the upper half.</summary><returns>Last 32 bytes.</returns>
        internal Vector256<T> GetUpper() => High;

        /// <summary>Reinterprets all lanes as bytes.</summary><returns>Unchanged bits.</returns>
        internal Vector512<byte> AsByte() => Vector512.Create(Low.AsByte(), High.AsByte());

        /// <summary>Reinterprets all lanes as signed words.</summary><returns>Unchanged bits.</returns>
        internal Vector512<short> AsInt16() => Vector512.Create(Low.AsInt16(), High.AsInt16());

        /// <summary>Reinterprets all lanes as unsigned words.</summary><returns>Unchanged bits.</returns>
        internal Vector512<uint> AsUInt32() => Vector512.Create(Low.AsUInt32(), High.AsUInt32());

        /// <summary>Reinterprets all lanes as unsigned 64-bit integers.</summary><returns>Unchanged bits.</returns>
        internal Vector512<ulong> AsUInt64() => Vector512.Create(Low.AsUInt64(), High.AsUInt64());

        /// <summary>Stores a complete vector.</summary><param name="destination">First byte.</param>
        internal void StoreUnsafe(ref byte destination) => StoreUnsafe(ref destination, 0);

        /// <summary>Stores a complete vector.</summary><param name="destination">First byte.</param><param name="offset">Byte offset.</param>
        internal void StoreUnsafe(ref byte destination, nuint offset) => Vector512.StoreUnsafe(AsByte(), ref destination, offset);

        /// <summary>Collects the high bit of each lane.</summary><returns>Packed lane mask.</returns>
        internal ulong ExtractMostSignificantBits() => Vector512.ExtractMostSignificantBits(this);

        /// <summary>Computes bitwise XOR.</summary><param name="a">First vector.</param><param name="b">Second vector.</param><returns>XOR.</returns>
        public static Vector512<T> operator ^(Vector512<T> a, Vector512<T> b) => Vector512.Create(a.Low ^ b.Low, a.High ^ b.High);

        /// <summary>Computes bitwise OR.</summary><param name="a">First vector.</param><param name="b">Second vector.</param><returns>Union.</returns>
        public static Vector512<T> operator |(Vector512<T> a, Vector512<T> b) => Vector512.Create(a.Low | b.Low, a.High | b.High);

        /// <summary>Computes bitwise AND.</summary><param name="a">First vector.</param><param name="b">Second vector.</param><returns>Intersection.</returns>
        public static Vector512<T> operator &(Vector512<T> a, Vector512<T> b) => Vector512.Create(a.Low & b.Low, a.High & b.High);

        /// <summary>Shifts lanes left.</summary><param name="a">Input.</param><param name="bits">Shift count.</param><returns>Shifted lanes.</returns>
        public static Vector512<T> operator <<(Vector512<T> a, int bits) => Vector512.Create(a.Low << bits, a.High << bits);

        /// <summary>Shifts unsigned lanes right.</summary><param name="a">Input.</param><param name="bits">Shift count.</param><returns>Shifted lanes.</returns>
        public static Vector512<T> operator >>(Vector512<T> a, int bits) => Vector512.Create(a.Low >> bits, a.High >> bits);
    }

    /// <summary>Maps vector primitives without reporting a pair of registers as native 512-bit acceleration.</summary>
    internal static partial class Vector512
    {
        internal static bool IsHardwareAccelerated => Avx512F.IsSupported;

        /// <summary>Joins two halves.</summary><typeparam name="T">Lane type.</typeparam>
        /// <param name="low">Lower half.</param><param name="high">Upper half.</param><returns>Combined lanes.</returns>
        internal static Vector512<T> Create<T>(Vector256<T> low, Vector256<T> high) where T : unmanaged =>
            new Vector512<T> { Low = low, High = high };

        /// <summary>Broadcasts a lane.</summary><typeparam name="T">Lane type.</typeparam><param name="value">Value.</param><returns>All lanes.</returns>
        internal static Vector512<T> Create<T>(T value) where T : unmanaged => Create(Vector256.Create(value), Vector256.Create(value));

        /// <summary>Loads one vector.</summary><typeparam name="T">Lane type.</typeparam><param name="source">Start.</param><returns>Loaded lanes.</returns>
        internal static Vector512<T> LoadUnsafe<T>(ref T source) where T : unmanaged => LoadUnsafe(ref source, 0);

        /// <summary>Loads one complete vector.</summary><typeparam name="T">Lane type.</typeparam>
        /// <param name="source">Start.</param><param name="offset">Lane offset.</param><returns>Loaded lanes.</returns>
        internal static Vector512<T> LoadUnsafe<T>(ref T source, nuint offset) where T : unmanaged =>
            Create(Vector256.LoadUnsafe(ref source, offset), Vector256.LoadUnsafe(ref source, offset + (nuint)Vector256<T>.Count));

        /// <summary>Stores a vector.</summary><param name="value">Input.</param><param name="destination">Start.</param>
        internal static void StoreUnsafe(Vector512<byte> value, ref byte destination) => StoreUnsafe(value, ref destination, 0);

        /// <summary>Stores a complete vector.</summary><param name="value">Input.</param>
        /// <param name="destination">Start.</param><param name="offset">Byte offset.</param>
        internal static void StoreUnsafe(Vector512<byte> value, ref byte destination, nuint offset)
        {
            value.Low.StoreUnsafe(ref destination, offset);
            value.High.StoreUnsafe(ref destination, offset + 32);
        }

        /// <summary>Collects high bits.</summary><typeparam name="T">Lane type.</typeparam><param name="value">Input.</param><returns>Lane mask.</returns>
        internal static ulong ExtractMostSignificantBits<T>(Vector512<T> value) where T : unmanaged =>
            Vector256.ExtractMostSignificantBits(value.Low) | ((ulong)Vector256.ExtractMostSignificantBits(value.High) << Vector256<T>.Count);

        /// <summary>Compares all lanes.</summary><typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First input.</param><param name="b">Second input.</param><returns>Whether all lanes match.</returns>
        internal static bool EqualsAll<T>(Vector512<T> a, Vector512<T> b) where T : unmanaged =>
            Vector256.EqualsAll(a.Low, b.Low) && Vector256.EqualsAll(a.High, b.High);

        /// <summary>Compares lanes for equality.</summary><typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First input.</param><param name="b">Second input.</param><returns>Matching lanes.</returns>
        internal static Vector512<T> Equals<T>(Vector512<T> a, Vector512<T> b) where T : unmanaged =>
            Create(Vector256.Equals(a.Low, b.Low), Vector256.Equals(a.High, b.High));

        /// <summary>Compares unsigned lanes.</summary><typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First input.</param><param name="b">Second input.</param><returns>Less-than mask.</returns>
        internal static Vector512<T> LessThan<T>(Vector512<T> a, Vector512<T> b) where T : unmanaged =>
            Create(Vector256.LessThan(a.Low, b.Low), Vector256.LessThan(a.High, b.High));

        /// <summary>Compares unsigned lanes.</summary><typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First input.</param><param name="b">Second input.</param><returns>Greater-than mask.</returns>
        internal static Vector512<T> GreaterThan<T>(Vector512<T> a, Vector512<T> b) where T : unmanaged => LessThan(b, a);

        /// <summary>Blends corresponding bits.</summary><typeparam name="T">Lane type.</typeparam>
        /// <param name="mask">Selector.</param><param name="a">Set bits.</param><param name="b">Clear bits.</param><returns>Selected bits.</returns>
        internal static Vector512<T> ConditionalSelect<T>(Vector512<T> mask, Vector512<T> a, Vector512<T> b) where T : unmanaged =>
            b ^ (mask & (a ^ b));
    }

    /// <summary>AVX-512BW mappings. Burst 1.8 exposes no AVX-512BW feature query or register type.</summary>
    internal static class Avx512BW
    {
        internal static bool IsSupported => false;

        /// <summary>Shuffles within each 16-byte quarter.</summary><param name="a">Source.</param><param name="mask">Indices.</param><returns>Shuffled bytes.</returns>
        internal static Vector512<byte> Shuffle(Vector512<byte> a, Vector512<byte> mask) =>
            Vector512.Create(Avx2.Shuffle(a.Low, mask.Low), Avx2.Shuffle(a.High, mask.High));

        /// <summary>Packs signed words with unsigned saturation per quarter.</summary>
        /// <param name="a">First input.</param><param name="b">Second input.</param><returns>Packed bytes.</returns>
        internal static Vector512<byte> PackUnsignedSaturate(Vector512<short> a, Vector512<short> b) =>
            Vector512.Create(Avx2.PackUnsignedSaturate(a.Low, b.Low), Avx2.PackUnsignedSaturate(a.High, b.High));
    }

    /// <summary>AVX-512F mappings. Burst 1.8 exposes no AVX-512F feature query or register type.</summary>
    internal static partial class Avx512F
    {
        internal static bool IsSupported => false;

        /// <summary>Adds corresponding lanes.</summary><param name="a">First input.</param><param name="b">Second input.</param><returns>Lane sums.</returns>
        internal static Vector512<uint> Add(Vector512<uint> a, Vector512<uint> b) =>
            Vector512.Create(Avx2.Add(a.Low, b.Low), Avx2.Add(a.High, b.High));

        /// <summary>Computes bitwise XOR.</summary><param name="a">First input.</param><param name="b">Second input.</param><returns>XOR.</returns>
        internal static Vector512<uint> Xor(Vector512<uint> a, Vector512<uint> b) => a ^ b;

        /// <summary>Rotates each lane.</summary><param name="a">Input.</param><param name="bits">Rotation count.</param><returns>Rotated lanes.</returns>
        internal static Vector512<uint> RotateLeft(Vector512<uint> a, byte bits) => (a << bits) | (a >> (32 - bits));

        /// <summary>Permutes lanes within each quarter.</summary><param name="a">Input.</param><param name="control">Indices.</param><returns>Shuffled lanes.</returns>
        internal static Vector512<uint> Shuffle(Vector512<uint> a, byte control) =>
            Vector512.Create(Avx2.Shuffle(a.Low, control), Avx2.Shuffle(a.High, control));
    }
}
#endif
