#if LUMINPACK_BURST
namespace LuminPack.Burst
{
    /// <summary>Stores a 512-bit value as two ordered 256-bit halves.</summary>
    /// <typeparam name="T">Lane type.</typeparam>
    internal unsafe struct Vector512<T> where T : unmanaged
    {
        internal Vector256<T> Low, High;

        internal static int Count => 64 / sizeof(T);

        internal static Vector512<T> Zero => default;

        /// <summary>Computes bitwise XOR.</summary>
        /// <param name="a">First vector.</param>
        /// <param name="b">Second vector.</param>
        /// <returns>XOR.</returns>
        public static Vector512<T> operator ^(Vector512<T> a, Vector512<T> b) => Vector512.Create(a.Low ^ b.Low, a.High ^ b.High);

        /// <summary>Adds lanes in each half.</summary>
        /// <param name="a">Left.</param><param name="b">Right.</param><returns>Lane sums.</returns>
        public static Vector512<T> operator +(Vector512<T> a, Vector512<T> b) =>
            Vector512.Create(a.Low + b.Low, a.High + b.High);

        /// <summary>Computes bitwise OR.</summary>
        /// <param name="a">First vector.</param>
        /// <param name="b">Second vector.</param>
        /// <returns>Union.</returns>
        public static Vector512<T> operator |(Vector512<T> a, Vector512<T> b) => Vector512.Create(a.Low | b.Low, a.High | b.High);

        /// <summary>Computes bitwise AND.</summary>
        /// <param name="a">First vector.</param>
        /// <param name="b">Second vector.</param>
        /// <returns>Intersection.</returns>
        public static Vector512<T> operator &(Vector512<T> a, Vector512<T> b) => Vector512.Create(a.Low & b.Low, a.High & b.High);

        /// <summary>Shifts lanes left.</summary>
        /// <param name="a">Input.</param>
        /// <param name="bits">Shift count.</param>
        /// <returns>Shifted lanes.</returns>
        public static Vector512<T> operator <<(Vector512<T> a, int bits) => Vector512.Create(a.Low << bits, a.High << bits);

        /// <summary>Shifts unsigned lanes right.</summary>
        /// <param name="a">Input.</param>
        /// <param name="bits">Shift count.</param>
        /// <returns>Shifted lanes.</returns>
        public static Vector512<T> operator >>(Vector512<T> a, int bits) => Vector512.Create(a.Low >> bits, a.High >> bits);

        /// <summary>Reinterprets all lanes as bytes.</summary>
        /// <returns>Unchanged bits.</returns>
        internal Vector512<byte> AsByte() => Vector512.Create(Low.AsByte(), High.AsByte());

        /// <summary>Reinterprets all lanes as signed words.</summary>
        /// <returns>Unchanged bits.</returns>
        internal Vector512<short> AsInt16() => Vector512.Create(Low.AsInt16(), High.AsInt16());

        /// <summary>Reinterprets all lanes as unsigned 16-bit values.</summary>
        /// <returns>Unchanged bits.</returns>
        internal Vector512<ushort> AsUInt16() => Vector512.Create(Low.AsUInt16(), High.AsUInt16());

        /// <summary>Reinterprets the lanes as signed words.</summary>
        /// <returns>Unchanged bits.</returns>
        internal Vector512<int> AsInt32() => Vector512.Create(Low.AsInt32(), High.AsInt32());

        /// <summary>Reinterprets all lanes as unsigned words.</summary>
        /// <returns>Unchanged bits.</returns>
        internal Vector512<uint> AsUInt32() => Vector512.Create(Low.AsUInt32(), High.AsUInt32());

        /// <summary>Reinterprets all lanes as unsigned 64-bit integers.</summary>
        /// <returns>Unchanged bits.</returns>
        internal Vector512<ulong> AsUInt64() => Vector512.Create(Low.AsUInt64(), High.AsUInt64());

        /// <summary>Reads one lane.</summary>
        /// <param name="index">Lane index.</param>
        /// <returns>The lane value.</returns>
        internal T GetElement(int index) =>
            index < Vector256<T>.Count ? Low.GetElement(index) : High.GetElement(index - Vector256<T>.Count);

        /// <summary>Returns the lower half.</summary>
        /// <returns>First 32 bytes.</returns>
        internal Vector256<T> GetLower() => Low;

        /// <summary>Returns the upper half.</summary>
        /// <returns>Last 32 bytes.</returns>
        internal Vector256<T> GetUpper() => High;

        /// <summary>Stores a complete vector.</summary>
        /// <param name="destination">First byte.</param>
        internal void StoreUnsafe(ref byte destination) => StoreUnsafe(ref destination, 0);

        /// <summary>Stores a complete vector.</summary>
        /// <param name="destination">First byte.</param>
        /// <param name="offset">Byte offset.</param>
        internal void StoreUnsafe(ref byte destination, nuint offset) => Vector512.StoreUnsafe(AsByte(), ref destination, offset);

        /// <summary>Stores both halves starting at the first lane.</summary>
        /// <param name="destination">Output.</param>
        internal void StoreUnsafe(ref T destination) => StoreUnsafe(ref destination, 0);

        /// <summary>Stores both halves at the specified lane offset.</summary>
        /// <param name="destination">Output.</param>
        /// <param name="offset">Lane offset.</param>
        internal void StoreUnsafe(ref T destination, nuint offset)
        {
            Low.StoreUnsafe(ref destination, offset);
            High.StoreUnsafe(ref destination, offset + (nuint)Vector256<T>.Count);
        }

        /// <summary>Collects the high bit of each lane.</summary>
        /// <returns>Packed lane mask.</returns>
        internal ulong ExtractMostSignificantBits() => Vector512.ExtractMostSignificantBits(this);
    }

    /// <summary>Maps 512-bit Core operations to the available Burst primitives.</summary>
    internal static class Vector512
    {
        #region Construction

        internal static bool IsHardwareAccelerated => Avx512F.IsSupported;

        /// <summary>Joins two halves.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="low">Lower half.</param>
        /// <param name="high">Upper half.</param>
        /// <returns>Combined lanes.</returns>
        internal static Vector512<T> Create<T>(Vector256<T> low, Vector256<T> high)
            where T : unmanaged => new Vector512<T>
        {
            Low = low,
            High = high
        };

        /// <summary>Broadcasts a lane.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="value">Value.</param>
        /// <returns>All lanes.</returns>
        internal static Vector512<T> Create<T>(T value)
            where T : unmanaged => Create(Vector256.Create(value), Vector256.Create(value));

        /// <summary>Joins 8 lanes in order.</summary>
        /// <returns>Combined vector.</returns>
        /// <param name="x0">Lane 0.</param>
        /// <param name="x1">Lane 1.</param>
        /// <param name="x2">Lane 2.</param>
        /// <param name="x3">Lane 3.</param>
        /// <param name="x4">Lane 4.</param>
        /// <param name="x5">Lane 5.</param>
        /// <param name="x6">Lane 6.</param>
        /// <param name="x7">Lane 7.</param>
        internal static Vector512<ulong> Create(ulong x0, ulong x1, ulong x2, ulong x3, ulong x4, ulong x5, ulong x6, ulong x7) =>
            Create(Vector256.Create(x0, x1, x2, x3), Vector256.Create(x4, x5, x6, x7));

        /// <summary>Joins 16 lanes in order.</summary>
        /// <returns>Combined vector.</returns>
        /// <param name="x0">Lane 0.</param>
        /// <param name="x1">Lane 1.</param>
        /// <param name="x2">Lane 2.</param>
        /// <param name="x3">Lane 3.</param>
        /// <param name="x4">Lane 4.</param>
        /// <param name="x5">Lane 5.</param>
        /// <param name="x6">Lane 6.</param>
        /// <param name="x7">Lane 7.</param>
        /// <param name="x8">Lane 8.</param>
        /// <param name="x9">Lane 9.</param>
        /// <param name="x10">Lane 10.</param>
        /// <param name="x11">Lane 11.</param>
        /// <param name="x12">Lane 12.</param>
        /// <param name="x13">Lane 13.</param>
        /// <param name="x14">Lane 14.</param>
        /// <param name="x15">Lane 15.</param>
        internal static Vector512<uint> Create(
            uint x0, uint x1, uint x2, uint x3, uint x4, uint x5, uint x6, uint x7,
            uint x8, uint x9, uint x10, uint x11, uint x12, uint x13, uint x14, uint x15) =>
            Create(Vector256.Create(x0, x1, x2, x3, x4, x5, x6, x7), Vector256.Create(x8, x9, x10, x11, x12, x13, x14, x15));

        #endregion

        #region Loads and stores

        /// <summary>Loads one vector.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="source">Start.</param>
        /// <returns>Loaded lanes.</returns>
        internal static Vector512<T> LoadUnsafe<T>(ref T source)
            where T : unmanaged => LoadUnsafe(ref source, 0);

        /// <summary>Loads one complete vector.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="source">Start.</param>
        /// <param name="offset">Lane offset.</param>
        /// <returns>Loaded lanes.</returns>
        internal static Vector512<T> LoadUnsafe<T>(ref T source, nuint offset)
            where T : unmanaged =>
                Create(Vector256.LoadUnsafe(ref source, offset), Vector256.LoadUnsafe(ref source, offset + (nuint)Vector256<T>.Count));

        /// <summary>Stores a vector.</summary>
        /// <param name="value">Input.</param>
        /// <param name="destination">Start.</param>
        internal static void StoreUnsafe(Vector512<byte> value, ref byte destination) => StoreUnsafe(value, ref destination, 0);

        /// <summary>Stores a complete vector.</summary>
        /// <param name="value">Input.</param>
        /// <param name="destination">Start.</param>
        /// <param name="offset">Byte offset.</param>
        internal static void StoreUnsafe(Vector512<byte> value, ref byte destination, nuint offset)
        {
            value.Low.StoreUnsafe(ref destination, offset);
            value.High.StoreUnsafe(ref destination, offset + 32);
        }

        /// <summary>Stores a full pair of vectors.</summary>
        /// <param name="value">Input.</param>
        /// <param name="destination">Output.</param>
        /// <param name="offset">Lane offset.</param>
        internal static void StoreUnsafe(Vector512<ulong> value, ref ulong destination, nuint offset) =>
            value.StoreUnsafe(ref destination, offset);

        #endregion

        #region Selection and comparisons

        /// <summary>Blends corresponding bits.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="mask">Selector.</param>
        /// <param name="a">Set bits.</param>
        /// <param name="b">Clear bits.</param>
        /// <returns>Selected bits.</returns>
        internal static Vector512<T> ConditionalSelect<T>(Vector512<T> mask, Vector512<T> a, Vector512<T> b)
            where T : unmanaged => b ^ (mask & (a ^ b));

        /// <summary>Compares lanes for equality.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First input.</param>
        /// <param name="b">Second input.</param>
        /// <returns>Matching lanes.</returns>
        internal static Vector512<T> Equals<T>(Vector512<T> a, Vector512<T> b)
            where T : unmanaged => Create(Vector256.Equals(a.Low, b.Low), Vector256.Equals(a.High, b.High));

        /// <summary>Compares all lanes.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First input.</param>
        /// <param name="b">Second input.</param>
        /// <returns>Whether all lanes match.</returns>
        internal static bool EqualsAll<T>(Vector512<T> a, Vector512<T> b)
            where T : unmanaged => Vector256.EqualsAll(a.Low, b.Low) && Vector256.EqualsAll(a.High, b.High);

        /// <summary>Collects high bits.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="value">Input.</param>
        /// <returns>Lane mask.</returns>
        internal static ulong ExtractMostSignificantBits<T>(Vector512<T> value)
            where T : unmanaged =>
                Vector256.ExtractMostSignificantBits(value.Low) | ((ulong)Vector256.ExtractMostSignificantBits(value.High) << Vector256<T>.Count);

        /// <summary>Compares unsigned lanes.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First input.</param>
        /// <param name="b">Second input.</param>
        /// <returns>Greater-than mask.</returns>
        internal static Vector512<T> GreaterThan<T>(Vector512<T> a, Vector512<T> b)
            where T : unmanaged => LessThan(b, a);

        /// <summary>Compares unsigned lanes.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">First input.</param>
        /// <param name="b">Second input.</param>
        /// <returns>Less-than mask.</returns>
        internal static Vector512<T> LessThan<T>(Vector512<T> a, Vector512<T> b)
            where T : unmanaged => Create(Vector256.LessThan(a.Low, b.Low), Vector256.LessThan(a.High, b.High));

        #endregion

        #region Conversion and shuffling

        /// <summary>Reinterprets a complete register without accessing caller storage.</summary>
        /// <typeparam name="TFrom">Input lane type.</typeparam><typeparam name="TTo">Result lane type.</typeparam>
        /// <param name="value">Input register.</param><returns>The same bits with new lane boundaries.</returns>
        internal static Vector512<TTo> As<TFrom, TTo>(this Vector512<TFrom> value)
            where TFrom : unmanaged where TTo : unmanaged =>
            Create(value.Low.As<TFrom, TTo>(), value.High.As<TFrom, TTo>());

        /// <summary>Permutes both halves using full-vector selectors.</summary>
        /// <typeparam name="T">Unsigned integer lane type.</typeparam>
        /// <param name="value">Input.</param>
        /// <param name="indices">Selectors.</param>
        /// <returns>Selected lanes.</returns>
        internal static unsafe Vector512<T> Shuffle<T>(Vector512<T> value, Vector512<T> indices)
            where T : unmanaged
        {
            Vector512<T> result = default;
            ref byte output = ref KernelMemory.As<Vector512<T>, byte>(ref result);
            for (int i = 0; i < Vector512<T>.Count; i++)
            {
                T lane = indices.GetElement(i);
                ulong index = sizeof(T) == 1
                        ? KernelMemory.As<T, byte>(ref lane)
                        : sizeof(T) == 2
                        ? KernelMemory.As<T, ushort>(ref lane)
                        : sizeof(T) == 4
                        ? KernelMemory.As<T, uint>(ref lane)
                        : KernelMemory.As<T, ulong>(ref lane);
                if (index < (ulong)Vector512<T>.Count)
                    KernelMemory.WriteUnaligned(ref KernelMemory.Add(ref output, i * sizeof(T)), value.GetElement((int)index));
            }

            return result;
        }

        #endregion

        /// <summary>Loads the first complete register from bounded stack storage.</summary>
        /// <typeparam name="T">Element type.</typeparam><param name="values">At least one register of elements.</param>
        /// <returns>The first register.</returns>
        internal static Vector512<T> Create<T>(System.ReadOnlySpan<T> values) where T : unmanaged =>
            LoadUnsafe(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(values));
    }
}
#endif
