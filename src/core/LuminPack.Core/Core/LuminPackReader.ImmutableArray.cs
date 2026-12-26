#if NET8_0_OR_GREATER
using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using LuminPack.Code;

namespace LuminPack.Core;

public ref partial struct LuminPackReader
{
    /// <summary>Reads one checked binary record into a new immutable array of raw elements.</summary>
    /// <typeparam name="T">The element's reference-free binary storage type.</typeparam>
    /// <returns>The complete array, with the default value for a null collection marker.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ImmutableArray<T> ReadRawImmutableArray<T>() where T : unmanaged => ReadRawImmutableArray(default(ImmutableArray<T>));

    /// <summary>Reads one checked binary record, retaining an existing immutable array with identical storage.</summary>
    /// <typeparam name="T">The element's reference-free binary storage type.</typeparam>
    /// <param name="current">The existing immutable array, or the default value.</param>
    /// <returns>The complete array, with the default value for a null collection marker.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ImmutableArray<T> ReadRawImmutableArray<T>(ImmutableArray<T> current) where T : unmanaged
    {
        ref byte input = ref Current;
        int available = ValidateCurrentCollectionPayload(ref input, sizeof(int));
        int count = Read<int>(ref input);
        if (count <= 0)
        {
            if (count < -1)
                LuminPackExceptionHelper.ThrowInvalidCollectionLength(count);
            AdvanceValidated(sizeof(int));
            return count == 0 ? ImmutableArray<T>.Empty : default;
        }

        // A successful width fits the remaining span, which already excludes the header.
        // Keep the checked diagnostic for widths that cannot be represented as an int.
        ulong size = (ulong)(uint)count * (uint)Unsafe.SizeOf<T>();
        if (size > (uint)available)
            LuminPackExceptionHelper.ThrowSpanOutOfRange(checked(sizeof(int) + (int)size));
        int bytes = (int)size;
        int recordBytes = sizeof(int) + bytes;

        ref byte payload = ref Unsafe.Add(ref input, sizeof(int));
        var existing = ImmutableCollectionsMarshal.AsArray(current);
        if (existing is not null && existing.Length == count)
        {
            ref byte previous = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(existing));
            if (MatchesImmutableStorage<T>(ref payload, ref previous, bytes))
            {
                AdvanceValidated(recordBytes);
                return current;
            }
        }

        var array = LuminPackMarshal.AllocateUninitializedArray<T>(count);
        ref byte destination = ref Unsafe.As<T, byte>(ref LuminPackMarshal.GetNotNullArrayReference(array));
        LuminPackMarshal.CopyBlockUnaligned(ref destination, MemoryMarshal.CreateReadOnlySpan(ref payload, bytes), destinationIsNew: true);
        AdvanceValidated(recordBytes);
        return ImmutableCollectionsMarshal.AsImmutableArray(array);
    }

    /// <summary>Rejects changed words before comparing equally long immutable payloads.</summary>
    /// <param name="payload">The validated input.</param>
    /// <param name="previous">The existing immutable storage.</param>
    /// <param name="bytes">The proven byte width of both ranges.</param>
    /// <typeparam name="T">The raw element type of both nonempty arrays.</typeparam>
    /// <returns>Whether the two ranges have identical bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool MatchesImmutableStorage<T>(ref byte payload, ref byte previous, int bytes) where T : unmanaged
    {
        if (bytes <= 32)
        {
            if ((Unsafe.SizeOf<T>() >= sizeof(uint) || bytes >= sizeof(uint)) && bytes <= 2 * sizeof(uint))
            {
                // Cover both ends without an unpredictable branch on the changed word.
                int last = bytes - sizeof(uint);
                uint first = Unsafe.ReadUnaligned<uint>(ref payload) ^ Unsafe.ReadUnaligned<uint>(ref previous);
                uint end = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref payload, last)) ^
                    Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref previous, last));
                return (first | end) == 0;
            }

            if (Unsafe.SizeOf<IntPtr>() == 8 && bytes >= sizeof(ulong))
            {
                // At most four bounded word loads per range, including unaligned tails.
                int last = bytes - sizeof(ulong);
                ulong head = Unsafe.ReadUnaligned<ulong>(ref payload) ^ Unsafe.ReadUnaligned<ulong>(ref previous);
                ulong tail = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref payload, last)) ^
                    Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref previous, last));
                if (bytes > 2 * sizeof(ulong))
                {
                    head |= Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref payload, sizeof(ulong))) ^
                        Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref previous, sizeof(ulong)));
                    tail |= Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref payload, last - sizeof(ulong))) ^
                        Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref previous, last - sizeof(ulong)));
                }
                return (head | tail) == 0;
            }
        }
        else
        {
            if (Unsafe.ReadUnaligned<uint>(ref payload) != Unsafe.ReadUnaligned<uint>(ref previous))
                return false;
            int last = bytes - sizeof(uint);
            if (Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref payload, last)) !=
                Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref previous, last)))
                return false;
            // A long shared prefix and suffix can hide a changed interior.
            int middle = (int)((uint)bytes >> 1);
            if (Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref payload, middle)) !=
                Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref previous, middle)))
                return false;
            // Exclude only the proven end words. Every interior byte must still match.
            payload = ref Unsafe.Add(ref payload, sizeof(uint));
            previous = ref Unsafe.Add(ref previous, sizeof(uint));
            bytes -= 2 * sizeof(uint);
        }
        return LuminPackMarshal.MemoryCompare(MemoryMarshal.CreateReadOnlySpan(ref payload, bytes),
            MemoryMarshal.CreateReadOnlySpan(ref previous, bytes));
    }
}
#endif
