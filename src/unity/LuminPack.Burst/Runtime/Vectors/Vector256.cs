#if LUMINPACK_BURST
using System.Runtime.CompilerServices;
using Unity.Burst.Intrinsics;

namespace LuminPack.Burst
{
    /// <summary>Stores a 256-bit vector with typed lanes.</summary>
    /// <typeparam name="T">Lane type.</typeparam>
    internal unsafe struct Vector256<T> where T : unmanaged
    {
        /// <summary>Reinterprets packed word lanes for the x86 shuffle operation.</summary>
        /// <returns>The same register.</returns>
        internal Vector256<float> AsSingle() => new Vector256<float> { Value = Value };

        /// <summary>Views the register as signed bytes.</summary>
        /// <returns>Unchanged bits.</returns>
        internal Vector256<sbyte> AsSByte() => new Vector256<sbyte> { Value = Value };

        /// <summary>Inverts all bits.</summary>
        /// <param name="a">Input.</param><returns>Inverted register.</returns>
        public static Vector256<T> operator ~(Vector256<T> a) => Vector256.Create(~a.GetLower(), ~a.GetUpper());

        /// <summary>Subtracts integer lanes modulo their width.</summary>
        /// <param name="a">Minuend.</param><param name="b">Subtrahend.</param><returns>Differences.</returns>
        public static Vector256<T> operator -(Vector256<T> a, Vector256<T> b)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (sizeof(T) == 2)
                    return new Vector256<T> { Value = X86.Avx2.mm256_sub_epi16(a.Value, b.Value) };
            }
            return Vector256.Create(a.GetLower() - b.GetLower(), a.GetUpper() - b.GetUpper());
        }

        internal v256 Value;

        internal static int Count => 32 / sizeof(T);

        internal static Vector256<T> Zero => default;

        /// <summary>Maps one vector XOR instruction.</summary>
        /// <param name="left">First vector.</param>
        /// <param name="right">Second vector.</param>
        /// <returns>The XOR result.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector256<T> operator ^(Vector256<T> left, Vector256<T> right)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<T>
                {
                    Value = X86.Avx2.mm256_xor_si256(left.Value, right.Value)
                };
            v256 result = default;
            result.ULong0 = left.Value.ULong0 ^ right.Value.ULong0;
            result.ULong1 = left.Value.ULong1 ^ right.Value.ULong1;
            result.ULong2 = left.Value.ULong2 ^ right.Value.ULong2;
            result.ULong3 = left.Value.ULong3 ^ right.Value.ULong3;
            return new Vector256<T>
            {
                Value = result
            };
        }

        /// <summary>Tests complete vector bits for equality.</summary>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>Whether every lane matches.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator ==(Vector256<T> left, Vector256<T> right) => Vector256.EqualsAll(left, right);

        /// <summary>Tests complete vector bits for inequality.</summary>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>Whether a lane differs.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator !=(Vector256<T> left, Vector256<T> right) => !Vector256.EqualsAll(left, right);

        /// <summary>Combines vector bits.</summary>
        /// <param name="left">First vector.</param>
        /// <param name="right">Second vector.</param>
        /// <returns>The combined bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector256<T> operator &(Vector256<T> left, Vector256<T> right)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<T>
                {
                    Value = X86.Avx2.mm256_and_si256(left.Value, right.Value)
                };
            var result = new v256(
                left.Value.ULong0 & right.Value.ULong0,
                left.Value.ULong1 & right.Value.ULong1,
                left.Value.ULong2 & right.Value.ULong2,
                left.Value.ULong3 & right.Value.ULong3);
            return new Vector256<T>
            {
                Value = result
            };
        }

        /// <summary>Combines vector bits.</summary>
        /// <param name="left">First vector.</param>
        /// <param name="right">Second vector.</param>
        /// <returns>The combined bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector256<T> operator |(Vector256<T> left, Vector256<T> right)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<T>
                {
                    Value = X86.Avx2.mm256_or_si256(left.Value, right.Value)
                };
            var result = new v256(
                left.Value.ULong0 | right.Value.ULong0,
                left.Value.ULong1 | right.Value.ULong1,
                left.Value.ULong2 | right.Value.ULong2,
                left.Value.ULong3 | right.Value.ULong3);
            return new Vector256<T>
            {
                Value = result
            };
        }

        /// <summary>Shifts unsigned integer lanes.</summary>
        /// <param name="value">Input.</param>
        /// <param name="count">Shift count.</param>
        /// <returns>The shifted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector256<T> operator <<(Vector256<T> value, int count)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (sizeof(T) == 2)
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_sll_epi16(value.Value, new v128((ulong)(count & 15), 0UL))
                    };
                if (sizeof(T) == 4)
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_sll_epi32(value.Value, new v128((ulong)(count & 31), 0UL))
                    };
            }

            v256 result = default;
            for (int i = 0; i < 32; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), LaneBits.Read((byte*)&value.Value + i, sizeof(T)) << count);
            return new Vector256<T>
            {
                Value = result
            };
        }

        /// <summary>Shifts unsigned integer lanes.</summary>
        /// <param name="value">Input.</param>
        /// <param name="count">Shift count.</param>
        /// <returns>The shifted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector256<T> operator >>(Vector256<T> value, int count)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (sizeof(T) == 2)
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_srl_epi16(value.Value, new v128((ulong)(count & 15), 0UL))
                    };
                if (sizeof(T) == 4)
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_srl_epi32(value.Value, new v128((ulong)(count & 31), 0UL))
                    };
                if (sizeof(T) == 8)
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_srl_epi64(value.Value, new v128((ulong)(count & 63), 0UL))
                    };
            }

            v256 result = default;
            for (int i = 0; i < 32; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), LaneBits.Read((byte*)&value.Value + i, sizeof(T)) >> count);
            return new Vector256<T>
            {
                Value = result
            };
        }

        /// <summary>Adds integer lanes modulo the lane width.</summary>
        /// <param name="a">First addends.</param>
        /// <param name="b">Second addends.</param>
        /// <returns>The lane sums.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector256<T> operator +(Vector256<T> a, Vector256<T> b)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (sizeof(T) == 8)
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_add_epi64(a.Value, b.Value)
                    };
            }
            return Vector256.Create(a.GetLower() + b.GetLower(), a.GetUpper() + b.GetUpper());
        }

        /// <summary>Multiplies integer lanes modulo the lane width.</summary>
        /// <param name="a">First factors.</param>
        /// <param name="b">Second factors.</param>
        /// <returns>Low product bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector256<T> operator *(Vector256<T> a, Vector256<T> b)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (sizeof(T) == 8)
                {
                    var low = X86.Avx2.mm256_mul_epu32(a.Value, b.Value);
                    var ab = X86.Avx2.mm256_mul_epu32(X86.Avx2.mm256_srli_epi64(a.Value, 32), b.Value);
                    var ba = X86.Avx2.mm256_mul_epu32(X86.Avx2.mm256_srli_epi64(b.Value, 32), a.Value);
                    var high = X86.Avx2.mm256_slli_epi64(X86.Avx2.mm256_add_epi64(ab, ba), 32);
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_add_epi64(low, high)
                    };
                }
            }

            return Vector256.Create(a.GetLower() * b.GetLower(), a.GetUpper() * b.GetUpper());
        }

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector256<byte> AsByte() => new Vector256<byte>
        {
            Value = Value
        };

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector256<short> AsInt16() => new Vector256<short>
        {
            Value = Value
        };

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector256<int> AsInt32() => new Vector256<int>
        {
            Value = Value
        };

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector256<ushort> AsUInt16() => new Vector256<ushort>
        {
            Value = Value
        };

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector256<uint> AsUInt32() => new Vector256<uint>
        {
            Value = Value
        };

        /// <summary>Reinterprets the same lane bits.</summary>
        /// <returns>The reinterpreted vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector256<ulong> AsUInt64() => new Vector256<ulong>
        {
            Value = Value
        };

        /// <summary>Reads a lane from an already loaded complete vector.</summary>
        /// <param name="index">Lane index.</param>
        /// <returns>The lane.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal T GetElement(int index)
        {
            v256 copy = Value;
            return KernelMemory.ReadUnaligned<T>((byte*)&copy + index * sizeof(T));
        }

        /// <summary>Gets a managed diagnostic hash.</summary>
        /// <returns>The first word's hash.</returns>
        public override int GetHashCode() => (int)Value.UInt0;

        /// <summary>Extracts the low half.</summary>
        /// <returns>The low half.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<T> GetLower()
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector128<T>
                {
                    Value = X86.Avx.mm256_castsi256_si128(Value)
                };
            return new Vector128<T>
            {
                Value = Value.Lo128
            };
        }

        /// <summary>Extracts the high half.</summary>
        /// <returns>The high half.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<T> GetUpper()
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector128<T>
                {
                    Value = X86.Avx2.mm256_extracti128_si256(Value, 1)
                };
            return new Vector128<T>
            {
                Value = Value.Hi128
            };
        }

        /// <summary>Stores a complete vector at a native address.</summary>
        /// <param name="destination">Output.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Store(T* destination)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                X86.Avx.mm256_storeu_si256(destination, Value);
                return;
            }

            KernelMemory.WriteUnaligned(destination, Value);
        }

        /// <summary>Stores one complete lane at the first output byte.</summary>
        /// <param name="destination">Output.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref byte destination) => StoreUnsafe(ref destination, 0);

        /// <summary>Stores one complete lane at an explicit byte offset without native-sized optional metadata.</summary>
        /// <param name="destination">Output.</param>
        /// <param name="offset">Byte offset.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref byte destination, nuint offset) =>
            Vector256.StoreUnsafe(new Vector256<byte> { Value = Value }, ref destination, offset);

        /// <summary>Stores a complete vector at a typed reference.</summary>
        /// <param name="destination">Output.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref T destination) => StoreUnsafe(ref destination, 0);

        /// <summary>Stores a complete vector at an element offset.</summary>
        /// <param name="destination">Output.</param>
        /// <param name="offset">Element offset.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StoreUnsafe(ref T destination, nuint offset)
        {
            fixed (T* p = &destination)
                Store(p + offset);
        }

        /// <summary>Compares boxed values in managed diagnostic execution.</summary>
        /// <param name="other">Candidate.</param>
        /// <returns>Whether equal.</returns>
        public override bool Equals(object other) => other is Vector256<T> vector && this == vector;

        /// <summary>Extracts sign bits for the Core comparison-mask operation.</summary>
        /// <returns>The low lane sign bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal uint ExtractMostSignificantBits() => Vector256.ExtractMostSignificantBits(this);

        /// <summary>Extracts the first lane.</summary>
        /// <returns>The first lane.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal T ToScalar() => GetElement(0);
    }

    /// <summary>Maps 256-bit Core operations to the available Burst primitives.</summary>
    internal static unsafe class Vector256
    {
        /// <summary>Compares signed bytes, including bytes with the high bit set.</summary>
        /// <param name="a">Left.</param><param name="b">Right.</param><returns>All bits set in matching lanes.</returns>
        internal static Vector256<sbyte> LessThan(Vector256<sbyte> a, Vector256<sbyte> b)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<sbyte> { Value = X86.Avx2.mm256_cmpgt_epi8(b.Value, a.Value) };
            return Vector256.Create(Vector128.LessThan(a.GetLower(), b.GetLower()), Vector128.LessThan(a.GetUpper(), b.GetUpper()));
        }

        /// <summary>Compares signed words.</summary>
        /// <param name="a">Left.</param><param name="b">Right.</param><returns>Comparison mask.</returns>
        internal static Vector256<short> GreaterThan(Vector256<short> a, Vector256<short> b)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<short> { Value = X86.Avx2.mm256_cmpgt_epi16(a.Value, b.Value) };
            var sign = Create((ushort)0x8000);
            return LessThan(b.AsUInt16() ^ sign, a.AsUInt16() ^ sign).AsInt16();
        }

        /// <summary>Compares unsigned words.</summary>
        /// <param name="a">Left.</param><param name="b">Right.</param><returns>Comparison mask.</returns>
        internal static Vector256<ushort> GreaterThan(Vector256<ushort> a, Vector256<ushort> b) => LessThan(b, a);

        #region Construction

        internal static bool IsHardwareAccelerated => X86.Avx2.IsAvx2Supported;

        /// <summary>Broadcasts a lane.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="value">Lane.</param>
        /// <returns>The broadcast vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> Create<T>(T value)
            where T : unmanaged
        {
            if (X86.Avx.IsAvxSupported)
            {
                if (sizeof(T) == 1)
                    return new Vector256<T> { Value = X86.Avx.mm256_set1_epi8(*(byte*)&value) };
                if (sizeof(T) == 2)
                    return new Vector256<T> { Value = X86.Avx.mm256_set1_epi16(*(short*)&value) };
                if (sizeof(T) == 4)
                    return new Vector256<T> { Value = X86.Avx.mm256_set1_epi32(*(int*)&value) };
                if (sizeof(T) == 8)
                    return new Vector256<T> { Value = X86.Avx.mm256_set1_epi64x(KernelMemory.ReadUnaligned<long>(&value)) };
            }
            v256 result = default;
            for (int i = 0; i < 32 / sizeof(T); i++)
                KernelMemory.WriteUnaligned((byte*)&result + i * sizeof(T), value);
            return new Vector256<T>
            {
                Value = result
            };
        }

        /// <summary>Constructs a vector in lane order.</summary>
        /// <param name="a0">Lane 0.</param>
        /// <param name="a1">Lane 1.</param>
        /// <param name="a2">Lane 2.</param>
        /// <param name="a3">Lane 3.</param>
        /// <param name="a4">Lane 4.</param>
        /// <param name="a5">Lane 5.</param>
        /// <param name="a6">Lane 6.</param>
        /// <param name="a7">Lane 7.</param>
        /// <param name="a8">Lane 8.</param>
        /// <param name="a9">Lane 9.</param>
        /// <param name="a10">Lane 10.</param>
        /// <param name="a11">Lane 11.</param>
        /// <param name="a12">Lane 12.</param>
        /// <param name="a13">Lane 13.</param>
        /// <param name="a14">Lane 14.</param>
        /// <param name="a15">Lane 15.</param>
        /// <param name="a16">Lane 16.</param>
        /// <param name="a17">Lane 17.</param>
        /// <param name="a18">Lane 18.</param>
        /// <param name="a19">Lane 19.</param>
        /// <param name="a20">Lane 20.</param>
        /// <param name="a21">Lane 21.</param>
        /// <param name="a22">Lane 22.</param>
        /// <param name="a23">Lane 23.</param>
        /// <param name="a24">Lane 24.</param>
        /// <param name="a25">Lane 25.</param>
        /// <param name="a26">Lane 26.</param>
        /// <param name="a27">Lane 27.</param>
        /// <param name="a28">Lane 28.</param>
        /// <param name="a29">Lane 29.</param>
        /// <param name="a30">Lane 30.</param>
        /// <param name="a31">Lane 31.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<byte> Create(
            byte a0, byte a1, byte a2, byte a3, byte a4, byte a5, byte a6, byte a7,
            byte a8, byte a9, byte a10, byte a11, byte a12, byte a13, byte a14, byte a15,
            byte a16, byte a17, byte a18, byte a19, byte a20, byte a21, byte a22, byte a23,
            byte a24, byte a25, byte a26, byte a27, byte a28, byte a29, byte a30, byte a31)
        {
            v256 result = default;
            ((byte*)&result)[0] = a0;
            ((byte*)&result)[1] = a1;
            ((byte*)&result)[2] = a2;
            ((byte*)&result)[3] = a3;
            ((byte*)&result)[4] = a4;
            ((byte*)&result)[5] = a5;
            ((byte*)&result)[6] = a6;
            ((byte*)&result)[7] = a7;
            ((byte*)&result)[8] = a8;
            ((byte*)&result)[9] = a9;
            ((byte*)&result)[10] = a10;
            ((byte*)&result)[11] = a11;
            ((byte*)&result)[12] = a12;
            ((byte*)&result)[13] = a13;
            ((byte*)&result)[14] = a14;
            ((byte*)&result)[15] = a15;
            ((byte*)&result)[16] = a16;
            ((byte*)&result)[17] = a17;
            ((byte*)&result)[18] = a18;
            ((byte*)&result)[19] = a19;
            ((byte*)&result)[20] = a20;
            ((byte*)&result)[21] = a21;
            ((byte*)&result)[22] = a22;
            ((byte*)&result)[23] = a23;
            ((byte*)&result)[24] = a24;
            ((byte*)&result)[25] = a25;
            ((byte*)&result)[26] = a26;
            ((byte*)&result)[27] = a27;
            ((byte*)&result)[28] = a28;
            ((byte*)&result)[29] = a29;
            ((byte*)&result)[30] = a30;
            ((byte*)&result)[31] = a31;
            return new Vector256<byte>
            {
                Value = result
            };
        }

        /// <summary>Constructs a vector in lane order.</summary>
        /// <param name="a0">Lane 0.</param>
        /// <param name="a1">Lane 1.</param>
        /// <param name="a2">Lane 2.</param>
        /// <param name="a3">Lane 3.</param>
        /// <param name="a4">Lane 4.</param>
        /// <param name="a5">Lane 5.</param>
        /// <param name="a6">Lane 6.</param>
        /// <param name="a7">Lane 7.</param>
        /// <param name="a8">Lane 8.</param>
        /// <param name="a9">Lane 9.</param>
        /// <param name="a10">Lane 10.</param>
        /// <param name="a11">Lane 11.</param>
        /// <param name="a12">Lane 12.</param>
        /// <param name="a13">Lane 13.</param>
        /// <param name="a14">Lane 14.</param>
        /// <param name="a15">Lane 15.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<ushort> Create(
            ushort a0, ushort a1, ushort a2, ushort a3, ushort a4, ushort a5, ushort a6, ushort a7,
            ushort a8, ushort a9, ushort a10, ushort a11, ushort a12, ushort a13, ushort a14, ushort a15)
        {
            v256 result = default;
            ((ushort*)&result)[0] = a0;
            ((ushort*)&result)[1] = a1;
            ((ushort*)&result)[2] = a2;
            ((ushort*)&result)[3] = a3;
            ((ushort*)&result)[4] = a4;
            ((ushort*)&result)[5] = a5;
            ((ushort*)&result)[6] = a6;
            ((ushort*)&result)[7] = a7;
            ((ushort*)&result)[8] = a8;
            ((ushort*)&result)[9] = a9;
            ((ushort*)&result)[10] = a10;
            ((ushort*)&result)[11] = a11;
            ((ushort*)&result)[12] = a12;
            ((ushort*)&result)[13] = a13;
            ((ushort*)&result)[14] = a14;
            ((ushort*)&result)[15] = a15;
            return new Vector256<ushort>
            {
                Value = result
            };
        }

        /// <summary>Constructs a vector in lane order.</summary>
        /// <param name="a0">Lane 0.</param>
        /// <param name="a1">Lane 1.</param>
        /// <param name="a2">Lane 2.</param>
        /// <param name="a3">Lane 3.</param>
        /// <param name="a4">Lane 4.</param>
        /// <param name="a5">Lane 5.</param>
        /// <param name="a6">Lane 6.</param>
        /// <param name="a7">Lane 7.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<uint> Create(uint a0, uint a1, uint a2, uint a3, uint a4, uint a5, uint a6, uint a7)
        {
            v256 result = default;
            ((uint*)&result)[0] = a0;
            ((uint*)&result)[1] = a1;
            ((uint*)&result)[2] = a2;
            ((uint*)&result)[3] = a3;
            ((uint*)&result)[4] = a4;
            ((uint*)&result)[5] = a5;
            ((uint*)&result)[6] = a6;
            ((uint*)&result)[7] = a7;
            return new Vector256<uint>
            {
                Value = result
            };
        }

        /// <summary>Constructs a vector in lane order.</summary>
        /// <param name="a0">Lane 0.</param>
        /// <param name="a1">Lane 1.</param>
        /// <param name="a2">Lane 2.</param>
        /// <param name="a3">Lane 3.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<ulong> Create(ulong a0, ulong a1, ulong a2, ulong a3)
        {
            var result = new v256(a0, a1, a2, a3);
            return new Vector256<ulong>
            {
                Value = result
            };
        }

        /// <summary>Joins two complete halves.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="low">Low half.</param>
        /// <param name="high">High half.</param>
        /// <returns>The joined vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> Create<T>(Vector128<T> low, Vector128<T> high)
            where T : unmanaged
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<T>
                {
                    Value = X86.Avx2.mm256_inserti128_si256(X86.Avx.mm256_castsi128_si256(low.Value), high.Value, 1)
                };
            return new Vector256<T>
            {
                Value = new v256(low.Value, high.Value)
            };
        }

        #endregion

        #region Loads and stores

        /// <summary>Stores a complete vector at an offset measured in elements.</summary>
        /// <typeparam name="T">Lane type.</typeparam><param name="value">Input register.</param>
        /// <param name="destination">Output base.</param><param name="offset">Element offset.</param>
        internal static void StoreUnsafe<T>(Vector256<T> value, ref T destination, nuint offset)
            where T : unmanaged => value.StoreUnsafe(ref destination, offset);

        /// <summary>Loads a complete unaligned 256-bit vector.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> ReadUnaligned<T>(void* source)
            where T : unmanaged => Vector256.Load((T*)source);

        /// <summary>Loads a complete unaligned 256-bit vector.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <returns>The vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> ReadUnaligned<T>(ref byte source)
            where T : unmanaged
        {
            fixed (byte* p = &source)
                return ReadUnaligned<T>(p);
        }

        /// <summary>Loads a complete typed lane.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <returns>The loaded vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> Load<T>(T* source)
            where T : unmanaged
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<T>
                {
                    Value = X86.Avx.mm256_loadu_si256(source)
                };
            return new Vector256<T>
            {
                Value = KernelMemory.ReadUnaligned<v256>(source)
            };
        }

        /// <summary>Loads a complete unaligned lane from the first input byte.</summary>
        /// <param name="source">Input.</param>
        /// <returns>The loaded vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<byte> LoadUnsafe(ref byte source) => LoadUnsafe(ref source, 0);

        /// <summary>Loads one complete unaligned lane.</summary>
        /// <param name="source">Input.</param>
        /// <param name="offset">Byte offset.</param>
        /// <returns>The loaded vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<byte> LoadUnsafe(ref byte source, nuint offset)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                fixed (byte* p = &source)
                    return new Vector256<byte>
                    {
                        Value = X86.Avx.mm256_loadu_si256(p + offset)
                    };
            }

            return new Vector256<byte>
            {
                Value = KernelMemory.ReadUnaligned<v256>(ref KernelMemory.Add(ref source, offset))
            };
        }

        /// <summary>Loads a complete typed lane.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <returns>The loaded vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> LoadUnsafe<T>(ref T source)
            where T : unmanaged => LoadUnsafe(ref source, 0);

        /// <summary>Loads a complete typed lane at an element offset.</summary>
        /// <typeparam name="T">Integer lane type.</typeparam>
        /// <param name="source">Input.</param>
        /// <param name="offset">Element offset.</param>
        /// <returns>The loaded vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> LoadUnsafe<T>(ref T source, nuint offset)
            where T : unmanaged
        {
            fixed (T* p = &source)
                return Load(p + offset);
        }

        /// <summary>Stores a complete unaligned lane at the first output byte.</summary>
        /// <param name="value">Vector.</param>
        /// <param name="destination">Output.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void StoreUnsafe(Vector256<byte> value, ref byte destination) => StoreUnsafe(value, ref destination, 0);

        /// <summary>Stores one complete unaligned lane.</summary>
        /// <param name="value">Vector.</param>
        /// <param name="destination">Output.</param>
        /// <param name="offset">Byte offset.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void StoreUnsafe(Vector256<byte> value, ref byte destination, nuint offset)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                fixed (byte* p = &destination)
                    X86.Avx.mm256_storeu_si256(p + offset, value.Value);
                return;
            }

            KernelMemory.WriteUnaligned(ref KernelMemory.Add(ref destination, offset), value.Value);
        }

        /// <summary>Stores four complete words.</summary>
        /// <param name="value">Input.</param>
        /// <param name="destination">Output base.</param>
        internal static void StoreUnsafe(Vector256<ulong> value, ref ulong destination) => StoreUnsafe(value, ref destination, 0);

        /// <summary>Stores four complete words.</summary>
        /// <param name="value">Input.</param>
        /// <param name="destination">Output base.</param>
        /// <param name="offset">Word offset.</param>
        internal static void StoreUnsafe(Vector256<ulong> value, ref ulong destination, nuint offset) =>
            value.StoreUnsafe(ref destination, offset);

        /// <summary>Stores all packed 32-bit lanes.</summary>
        /// <param name="value">Input.</param>
        /// <param name="destination">First writable lane.</param>
        internal static void StoreUnsafe(Vector256<uint> value, ref uint destination) => value.StoreUnsafe(ref destination);

        #endregion

        #region Selection and comparisons

        /// <summary>Selects bits using a lane mask.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="mask">Mask.</param>
        /// <param name="left">Set bits.</param>
        /// <param name="right">Clear bits.</param>
        /// <returns>The selected vector.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> ConditionalSelect<T>(Vector256<T> mask, Vector256<T> left, Vector256<T> right)
            where T : unmanaged => right ^ (mask & (left ^ right));

        /// <summary>Maps one lane byte comparison.</summary>
        /// <param name="left">First vector.</param>
        /// <param name="right">Second vector.</param>
        /// <returns>The byte equality mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<byte> Equals(Vector256<byte> left, Vector256<byte> right)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<byte>
                {
                    Value = X86.Avx2.mm256_cmpeq_epi8(left.Value, right.Value)
                };
            v256 a = left.Value, b = right.Value, result = default;
            for (int index = 0; index < 32; index++)
                ((byte*)&result)[index] = ((byte*)&a)[index] == ((byte*)&b)[index] ? (byte)255 : (byte)0;
            return new Vector256<byte>
            {
                Value = result
            };
        }

        /// <summary>Compares integer lanes for equality.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>The lane mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> Equals<T>(Vector256<T> left, Vector256<T> right)
            where T : unmanaged
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (sizeof(T) == 1)
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_cmpeq_epi8(left.Value, right.Value)
                    };
                if (sizeof(T) == 2)
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_cmpeq_epi16(left.Value, right.Value)
                    };
                if (sizeof(T) == 4)
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_cmpeq_epi32(left.Value, right.Value)
                    };
            }

            v256 result = default;
            for (int i = 0; i < 32; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), LaneBits.Read((byte*)&left.Value + i, sizeof(T)) == LaneBits.Read((byte*)&right.Value + i, sizeof(T))
                        ? ulong.MaxValue
                        : 0);
            return new Vector256<T>
            {
                Value = result
            };
        }

        /// <summary>Tests every lane for equality.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>Whether all lanes match.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool EqualsAll<T>(Vector256<T> left, Vector256<T> right)
            where T : unmanaged
        {
            if (X86.Avx2.IsAvx2Supported)
                return X86.Avx2.mm256_movemask_epi8(X86.Avx2.mm256_cmpeq_epi8(left.Value, right.Value)) == -1;
            v256 a = left.Value, b = right.Value;
            return a.ULong0 == b.ULong0 &&
                a.ULong1 == b.ULong1 &&
                a.ULong2 == b.ULong2 &&
                a.ULong3 == b.ULong3;
        }

        /// <summary>Extracts integer lane sign bits.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="value">Input.</param>
        /// <returns>The sign bit mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint ExtractMostSignificantBits<T>(Vector256<T> value)
            where T : unmanaged
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (sizeof(T) == 1)
                    return (uint)X86.Avx2.mm256_movemask_epi8(value.Value);
                if (sizeof(T) == 2)
                {
                    uint bits = (uint)X86.Avx2.mm256_movemask_epi8(X86.Avx2.mm256_packs_epi16(value.Value, value.Value));
                    return (bits & 255u) | ((bits >> 8) & 0xFF00u);
                }
            }

            v256 copy = value.Value;
            uint mask = 0;
            for (int i = 0; i < 32 / sizeof(T); i++)
                mask |= (uint)(((byte*)&copy)[(i + 1) * sizeof(T) - 1] >> 7) << i;
            return mask;
        }

        /// <summary>Tests whether any unsigned lane is greater.</summary>
        /// <typeparam name="T">Unsigned lane type.</typeparam>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>Whether a lane is greater.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool GreaterThanAny<T>(Vector256<T> left, Vector256<T> right)
            where T : unmanaged
        {
            var mask = LessThan(right, left);
            if (X86.Avx2.IsAvx2Supported)
                return X86.Avx2.mm256_movemask_epi8(mask.Value) != 0;
            return !EqualsAll(mask, Vector256<T>.Zero);
        }

        /// <summary>Compares unsigned integer lanes.</summary>
        /// <typeparam name="T">Unsigned lane type.</typeparam>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>The lane mask.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> LessThan<T>(Vector256<T> left, Vector256<T> right)
            where T : unmanaged
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (sizeof(T) == 1)
                {
                    var sign = Create((byte)128);
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_cmpgt_epi8(X86.Avx2.mm256_xor_si256(right.Value,
                            sign.Value), X86.Avx2.mm256_xor_si256(left.Value, sign.Value))
                    };
                }

                if (sizeof(T) == 2)
                {
                    var sign = Create((ushort)0x8000);
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_cmpgt_epi16(X86.Avx2.mm256_xor_si256(right.Value,
                            sign.Value), X86.Avx2.mm256_xor_si256(left.Value, sign.Value))
                    };
                }

                if (sizeof(T) == 4)
                {
                    var sign = Create(0x80000000u);
                    return new Vector256<T>
                    {
                        Value = X86.Avx2.mm256_cmpgt_epi32(X86.Avx2.mm256_xor_si256(right.Value,
                            sign.Value), X86.Avx2.mm256_xor_si256(left.Value, sign.Value))
                    };
                }
            }

            v256 result = default;
            for (int i = 0; i < 32; i += sizeof(T))
                LaneBits.Write((byte*)&result + i, sizeof(T), LaneBits.Read((byte*)&left.Value + i, sizeof(T)) < LaneBits.Read((byte*)&right.Value + i, sizeof(T))
                        ? ulong.MaxValue
                        : 0);
            return new Vector256<T>
            {
                Value = result
            };
        }

        #endregion

        #region Conversion and shuffling

        /// <summary>Reinterprets a complete register without accessing caller storage.</summary>
        /// <typeparam name="TFrom">Input lane type.</typeparam><typeparam name="TTo">Result lane type.</typeparam>
        /// <param name="value">Input register.</param><returns>The same bits with new lane boundaries.</returns>
        internal static Vector256<TTo> As<TFrom, TTo>(this Vector256<TFrom> value)
            where TFrom : unmanaged where TTo : unmanaged =>
            new Vector256<TTo> { Value = value.Value };

        /// <summary>Narrows unsigned words with the Core primitive's truncating semantics.</summary>
        /// <param name="low">Low words.</param>
        /// <param name="high">High words.</param>
        /// <returns>The bytes in logical lane order.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<byte> Narrow(Vector256<ushort> low, Vector256<ushort> high)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                var mask = Create((ushort)255);
                var packed = Avx2.PackUnsignedSaturate((low & mask).AsInt16(), (high & mask).AsInt16());
                return Avx2.Permute4x64(packed.AsUInt64(), 0xD8).AsByte();
            }

            v256 result = default;
            for (int i = 0; i < 16; i++)
            {
                ((byte*)&result)[i] = (byte)low.GetElement(i);
                ((byte*)&result)[i + 16] = (byte)high.GetElement(i);
            }

            return new Vector256<byte>
            {
                Value = result
            };
        }

        /// <summary>Shifts integer lanes logically.</summary>
        /// <typeparam name="T">Lane type.</typeparam>
        /// <param name="a">Input.</param>
        /// <param name="count">Bit count.</param>
        /// <returns>The shifted lanes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<T> ShiftRightLogical<T>(Vector256<T> a, byte count)
            where T : unmanaged => a >> count;

        /// <summary>Permutes words with zero for out-of-bounds selectors.</summary>
        /// <param name="source">Input.</param>
        /// <param name="indices">Word selectors.</param>
        /// <returns>The selected words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<uint> Shuffle(Vector256<uint> source, Vector256<uint> indices)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                var selected = X86.Avx2.mm256_permutevar8x32_epi32(source.Value, indices.Value);
                return new Vector256<uint>
                {
                    Value = selected
                }

                & LessThan(indices, Create(8u));
            }

            v256 result = default;
            for (int i = 0; i < 8; i++)
            {
                uint index = indices.GetElement(i);
                if (index < 8)
                    ((uint*)&result)[i] = source.GetElement((int)index);
            }

            return new Vector256<uint>
            {
                Value = result
            };
        }

        /// <summary>Permutes pairs of adjacent 32-bit lanes as one 64-bit lane.</summary>
        /// <param name="value">Input.</param>
        /// <param name="indices">Selectors.</param>
        /// <returns>Selected lanes.</returns>
        internal static Vector256<ulong> Shuffle(Vector256<ulong> value, Vector256<ulong> indices)
        {
            if (X86.Avx2.IsAvx2Supported)
            {
                if (indices.GetElement(0) == 3 &&
                    indices.GetElement(1) == 2 &&
                    indices.GetElement(2) == 1 &&
                    indices.GetElement(3) == 0)
                    return new Vector256<ulong>
                    {
                        Value = X86.Avx2.mm256_permute4x64_epi64(value.Value, 0x1B)
                    };
            }
            v256 result = default;
            for (int i = 0; i < 4; i++)
            {
                ulong index = indices.GetElement(i);
                if (index < 4)
                    KernelMemory.WriteUnaligned((byte*)&result + i * sizeof(ulong), value.GetElement((int)index));
            }

            return new Vector256<ulong>
            {
                Value = result
            };
        }

        /// <summary>Widens each logical half in order.</summary>
        /// <param name="source">Bytes.</param>
        /// <returns>The low and high word vectors.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static (Vector256<ushort>, Vector256<ushort>) Widen(Vector256<byte> source) => (WidenLower(source), WidenUpper(source));

        /// <summary>Widens one half of a byte vector.</summary>
        /// <param name="value">Input.</param>
        /// <returns>The widened words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<ushort> WidenLower(Vector256<byte> value)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<ushort>
                {
                    Value = X86.Avx2.mm256_cvtepu8_epi16(value.GetLower().Value)
                };
            v256 result = default;
            for (int i = 0; i < 16; i++)
                ((ushort*)&result)[i] = value.GetElement(i + 0);
            return new Vector256<ushort>
            {
                Value = result
            };
        }

        /// <summary>Widens one half of a byte vector.</summary>
        /// <param name="value">Input.</param>
        /// <returns>The widened words.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector256<ushort> WidenUpper(Vector256<byte> value)
        {
            if (X86.Avx2.IsAvx2Supported)
                return new Vector256<ushort>
                {
                    Value = X86.Avx2.mm256_cvtepu8_epi16(value.GetUpper().Value)
                };
            v256 result = default;
            for (int i = 0; i < 16; i++)
                ((ushort*)&result)[i] = value.GetElement(i + 16);
            return new Vector256<ushort>
            {
                Value = result
            };
        }

        #endregion

        /// <summary>Loads the first complete register from bounded stack storage.</summary>
        /// <typeparam name="T">Element type.</typeparam><param name="values">At least one register of elements.</param>
        /// <returns>The first register.</returns>
        internal static Vector256<T> Create<T>(System.ReadOnlySpan<T> values) where T : unmanaged =>
            LoadUnsafe(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(values));
    }
}
#endif
