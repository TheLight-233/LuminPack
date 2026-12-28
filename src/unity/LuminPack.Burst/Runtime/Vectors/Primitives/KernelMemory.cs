#if LUMINPACK_BURST
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;

namespace LuminPack.Burst
{
    /// <summary>Maps Core's primitive memory operations to Burst-supported operations without owning traversal policy.</summary>
    internal static unsafe class KernelMemory
    {
        /// <summary>Pointer width of the compiled target, shared by the ISA and storage adapters.</summary>
        internal static readonly bool Is64Bit = sizeof(void*) == 8;

        /// <summary>Reinterprets a tracked or native storage reference.</summary>
        /// <typeparam name="TFrom">Input storage.</typeparam>
        /// <typeparam name="TTo">Output storage.</typeparam>
        /// <param name="value">The reference.</param>
        /// <returns>The same storage reference.</returns>
        internal static ref TTo As<TFrom, TTo>(ref TFrom value)
            where TFrom : unmanaged where TTo : unmanaged => ref UnsafeUtility.As<TFrom, TTo>(ref value);

        /// <summary>Checks that the byte output does not overlap the UTF-16 input.</summary>
        /// <param name="value">UTF-16 units.</param><param name="destination">Byte window.</param>
        /// <returns>Whether the two complete windows are separate.</returns>
        internal static bool Disjoint(ReadOnlySpan<char> value, Span<byte> destination)
        {
            fixed (char* input = value)
            fixed (byte* output = destination)
                return Disjoint((ushort*)input, value.Length, output, destination.Length);
        }

        /// <summary>Checks character and byte ranges without computing a wrapping one-past-end pointer.</summary>
        /// <param name="wide">UTF-16 window.</param><param name="units">Character count.</param>
        /// <param name="narrow">Byte window.</param><param name="bytes">Byte count.</param>
        /// <returns>Whether both ranges fit the address space and share no bytes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool Disjoint(ushort* wide, int units, byte* narrow, int bytes)
        {
            if (units == 0 || bytes == 0)
                return true;
            return units > 0 && bytes > 0 && Separate((byte*)wide, (nuint)(uint)units * 2, narrow, (nuint)(uint)bytes);
        }

        /// <summary>Validates both complete element extents before converting them to native offsets.</summary>
        /// <param name="input">First source byte.</param><param name="sourceStride">Source element size.</param>
        /// <param name="output">First target byte.</param><param name="targetStride">Target element size.</param>
        /// <param name="count">Element count.</param><returns>Whether the transfer is bounded and disjoint.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool CanTransfer(byte* input, int sourceStride, byte* output, int targetStride, int count)
        {
            if (count <= 0 || sourceStride <= 0 || targetStride <= 0)
                return false;
            long source = (long)count * sourceStride, target = (long)count * targetStride;
            return source <= int.MaxValue && target <= int.MaxValue &&
                Separate(input, (nuint)source, output, (nuint)target);
        }

        /// <summary>Tests nonempty windows by their last byte and the unsigned distance between starts.</summary>
        /// <param name="left">First address.</param><param name="leftBytes">First extent.</param>
        /// <param name="right">Second address.</param><param name="rightBytes">Second extent.</param>
        /// <returns>Whether the addresses are non-null, non-wrapping and disjoint.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Separate(byte* left, nuint leftBytes, byte* right, nuint rightBytes) =>
            left != null && right != null && leftBytes - 1 <= ~(nuint)left && rightBytes - 1 <= ~(nuint)right &&
            (left <= right ? (nuint)right - (nuint)left >= leftBytes : (nuint)left - (nuint)right >= rightBytes);

        /// <summary>Supplies the origin for computing a byte address with ByteOffset. Never dereference it.</summary>
        /// <typeparam name="T">The unmanaged element type.</typeparam>
        /// <returns>A reference at address zero.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref T NullRef<T>() where T : unmanaged => ref UnsafeUtility.AsRef<T>(null);

        /// <summary>Obtains a reference to a native or already pinned address.</summary>
        /// <typeparam name="T">Storage type.</typeparam>
        /// <param name="value">Address.</param>
        /// <returns>The storage reference.</returns>
        internal static ref T AsRef<T>(void* value)
            where T : unmanaged => ref UnsafeUtility.AsRef<T>(value);

        /// <summary>Adds an element offset to complete caller-owned storage.</summary>
        /// <typeparam name="T">Storage type.</typeparam>
        /// <param name="value">First element.</param>
        /// <param name="offset">Element offset.</param>
        /// <returns>The selected reference.</returns>
        internal static ref T Add<T>(ref T value, nint offset)
            where T : unmanaged
        {
            fixed (T* p = &value)
                return ref p[offset];
        }

        /// <summary>Adds an unsigned offset.</summary>
        /// <typeparam name="T">Storage type.</typeparam>
        /// <param name="value">First element.</param>
        /// <param name="offset">Element offset.</param>
        /// <returns>The selected reference.</returns>
        internal static ref T Add<T>(ref T value, nuint offset)
            where T : unmanaged => ref Add(ref value, (nint)offset);

        /// <summary>Adds an ordinary offset.</summary>
        /// <typeparam name="T">Storage type.</typeparam>
        /// <param name="value">First element.</param>
        /// <param name="offset">Element offset.</param>
        /// <returns>The selected reference.</returns>
        internal static ref T Add<T>(ref T value, int offset)
            where T : unmanaged => ref Add(ref value, (nint)offset);

        /// <summary>Checks byte reference identity within pinned inputs.</summary>
        /// <param name="left">First address.</param>
        /// <param name="right">Second address.</param>
        /// <returns>Whether both references name the same byte.</returns>
        internal static bool AreSame(ref byte left, ref byte right) => ByteOffset(ref left, ref right) == 0;

        /// <summary>Returns a byte distance within the same complete allocation.</summary>
        /// <param name="start">Start.</param>
        /// <param name="end">End.</param>
        /// <returns>The signed byte distance.</returns>
        internal static nint ByteOffset(ref byte start, ref byte end)
        {
            fixed (byte* a = &start)
            fixed (byte* b = &end)
                return (nint)(b - a);
        }

        /// <summary>Samples alignment without retaining a native address across operations.</summary>
        /// <typeparam name="T">The element type.</typeparam>
        /// <param name="reference">The first element in the validated window.</param>
        /// <returns>The current byte address.</returns>
        internal static nint AddressOf<T>(ref T reference) where T : unmanaged =>
            ByteOffset(ref NullRef<byte>(), ref As<T, byte>(ref reference));

        /// <summary>Rejects overlapping or invalid nonempty ranges without forming either end address.</summary>
        /// <param name="left">First range.</param><param name="leftBytes">First range size.</param>
        /// <param name="right">Second range.</param><param name="rightBytes">Second range size.</param>
        /// <returns>Whether either range is invalid or any byte is shared.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool Overlaps(byte* left, int leftBytes, byte* right, int rightBytes) =>
            !Separate(left, (nuint)(uint)leftBytes, right, (nuint)(uint)rightBytes);

        /// <summary>Maps the raw-copy leaf to native memcpy in Burst, or Core's sole cpblk owner in managed validation.</summary>
        /// <param name="destination">Output.</param>
        /// <param name="source">Input.</param>
        /// <param name="count">Bytes.</param>
        internal static void CopyBlockUnaligned(ref byte destination, ref byte source, uint count)
        {
            if (count == 0)
                return;
            bool handled = false;
            ManagedCopy(ref handled, ref destination, ref source, count);
            if (handled)
                return;
            fixed (byte* output = &destination)
            fixed (byte* input = &source)
                UnsafeUtility.MemCpy(output, input, count);
        }

        /// <summary>Maps Core's fill leaf to the platform memset operation.</summary>
        /// <param name="destination">Output.</param>
        /// <param name="value">Fill byte.</param>
        /// <param name="count">Bytes.</param>
        internal static void InitBlockUnaligned(ref byte destination, byte value, uint count)
        {
            bool handled = false;
            ManagedFill(ref handled, ref destination, value, count);
            if (handled)
                return;
            fixed (byte* output = &destination)
                UnsafeUtility.MemSet(output, value, count);
        }

        /// <summary>Compares two addresses.</summary>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>Whether left is after right.</returns>
        internal static bool IsAddressGreaterThan(ref byte left, ref byte right) => IsAddressLessThan(ref right, ref left);

        /// <summary>Compares two addresses.</summary>
        /// <param name="left">First.</param>
        /// <param name="right">Second.</param>
        /// <returns>Whether left is before right.</returns>
        internal static bool IsAddressLessThan(ref byte left, ref byte right)
        {
            // A signed byte distance can wrap for addresses in separate allocations on 32-bit.
            fixed (byte* a = &left)
            fixed (byte* b = &right)
                return a < b;
        }

        /// <summary>Keeps ordinary managed validation on Core's native-copy implementation.</summary>
        /// <param name="handled">Receives true.</param>
        /// <param name="destination">Output.</param>
        /// <param name="source">Input.</param>
        /// <param name="count">Bytes.</param>
        [BurstDiscard]
        private static void ManagedCopy(ref bool handled, ref byte destination, ref byte source, uint count)
        {
            handled = true;
            LuminPackMarshal.CopyBlockUnaligned(ref destination, ref source, count);
        }

        /// <summary>Keeps portable validation on the platform byte comparison outside Unity's native engine.</summary>
        /// <typeparam name="T">Storage type.</typeparam>
        /// <param name="handled">Receives true.</param>
        /// <param name="equal">Comparison result.</param>
        /// <param name="left">First range.</param>
        /// <param name="right">Second range.</param>
        [BurstDiscard]
        private static void ManagedEqual<T>(ref bool handled, ref bool equal, ReadOnlySpan<T> left, ReadOnlySpan<T> right)
            where T : unmanaged
        {
            handled = true;
            equal = System.Runtime.InteropServices.MemoryMarshal.AsBytes(left).SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(right));
        }

        /// <summary>Provides the managed platform fill for the portable contract host.</summary>
        /// <param name="handled">Receives true.</param>
        /// <param name="destination">Output.</param>
        /// <param name="value">Fill byte.</param>
        /// <param name="count">Bytes.</param>
        [BurstDiscard]
        private static void ManagedFill(ref bool handled, ref byte destination, byte value, uint count)
        {
            handled = true;
            fixed (byte* output = &destination)
                new Span<byte>(output, checked((int)count)).Fill(value);
        }

        /// <summary>Loads an unaligned primitive via a complete native copy.</summary>
        /// <typeparam name="T">Primitive.</typeparam>
        /// <param name="source">Input.</param>
        /// <returns>The loaded value.</returns>
        // Keep all widths on the copy leaf. In particular an IL2CPP 32-bit target must never
        // dereference a wide T at the caller's byte address, even in a managed fallback.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static T ReadUnaligned<T>(ref byte source)
            where T : unmanaged
        {
            T value = default;
            CopyBlockUnaligned(ref As<T, byte>(ref value), ref source, (uint)sizeof(T));
            return value;
        }

        /// <summary>Loads complete unaligned native storage.</summary>
        /// <typeparam name="T">Storage type.</typeparam>
        /// <param name="source">Input.</param>
        /// <returns>The loaded value.</returns>
        internal static T ReadUnaligned<T>(void* source)
            where T : unmanaged => ReadUnaligned<T>(ref *(byte*)source);

        /// <summary>Loads a complete unaligned word for a byte-order-independent mask.</summary>
        /// <typeparam name="T">The word type.</typeparam>
        /// <param name="source">At least one complete word.</param>
        /// <returns>The native word bits.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static T ReadWord<T>(ReadOnlySpan<byte> source)
            where T : unmanaged => ReadUnaligned<T>(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(source));

        /// <summary>Maps a complete platform span comparison to the platform memory primitive.</summary>
        /// <typeparam name="T">Storage type.</typeparam>
        /// <param name="left">First range.</param>
        /// <param name="right">Second range.</param>
        /// <returns>Whether the ranges match.</returns>
        internal static bool SequenceEqual<T>(ReadOnlySpan<T> left, ReadOnlySpan<T> right)
            where T : unmanaged
        {
            if (left.Length != right.Length)
                return false;
            if (left.IsEmpty)
                return true;
            bool handled = false, equal = false;
            ManagedEqual(ref handled, ref equal, left, right);
            if (handled)
                return equal;
            fixed (T* a = left)
            fixed (T* b = right)
                return UnsafeUtility.MemCmp(a, b, (long)left.Length * sizeof(T)) == 0;
        }

        /// <summary>Gets a primitive unmanaged storage width.</summary>
        /// <typeparam name="T">The storage type.</typeparam>
        /// <returns>Its native byte width.</returns>
        internal static int SizeOf<T>()
            where T : unmanaged => sizeof(T);

        /// <summary>Stores complete unaligned native storage.</summary>
        /// <typeparam name="T">Storage type.</typeparam>
        /// <param name="destination">Output.</param>
        /// <param name="value">Value.</param>
        internal static void WriteUnaligned<T>(void* destination, T value)
            where T : unmanaged => WriteUnaligned(ref *(byte*)destination, value);

        /// <summary>Stores an unaligned primitive via a complete native copy.</summary>
        /// <typeparam name="T">Primitive.</typeparam>
        /// <param name="destination">Output.</param>
        /// <param name="value">Value.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void WriteUnaligned<T>(ref byte destination, T value)
            where T : unmanaged => CopyBlockUnaligned(ref destination, ref As<T, byte>(ref value), (uint)sizeof(T));

        /// <summary>Moves backwards within a proven input range.</summary>
        /// <param name="value">Current byte.</param><param name="offset">Byte distance.</param>
        /// <returns>Previous byte reference.</returns>
        internal static ref byte Subtract(ref byte value, int offset) => ref Add(ref value, -offset);
    }
}
#endif
