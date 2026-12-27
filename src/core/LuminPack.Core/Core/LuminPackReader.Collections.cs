using System.Buffers;
using LuminPack.Core;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LuminPack.Code;
using LuminPack.Internal;
using LuminPack.Option;
using LuminPack.Utility;
using LuminPack.Utility.ViewModel;
using static LuminPack.Code.LuminPackMarshal;

#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Numerics;
using System.Text.Unicode;

#endif
namespace LuminPack.Core
{
    public ref partial struct LuminPackReader
    {
        /// <summary>Validates a generated fixed-width collection's complete dynamic payload in every build.</summary>
        /// <param name = "index">The absolute beginning of the collection header or payload.</param>
        /// <param name = "byteLength">The checked number of bytes required by the collection boundary.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void EnsureCollectionPayload(int index, int byteLength) => ValidateCollectionPayload(index, byteLength);

        /// <summary>Validates a raw collection copy before accessing its complete payload in every build.</summary>
        /// <param name = "index">The first payload byte after the collection header.</param>
        /// <param name = "byteLength">The checked number of payload bytes to copy.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ValidateCollectionPayload(int index, int byteLength)
        {
            if (IsOutOfRange(index, byteLength, _buffer.Length))
                ThrowPayloadOutOfRange(index, byteLength);
        }

        /// <summary>Reports a payload that does not fit the input, without overflowing for a forged length.</summary>
        /// <param name = "index">The first payload byte.</param>
        /// <param name = "byteLength">The requested payload length.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ThrowPayloadOutOfRange(int index, int byteLength)
            => LuminPackExceptionHelper.ThrowPayloadOutOfRange(index, byteLength);

        /// <summary>Examines the current collection marker without advancing.</summary>
        /// <returns>Whether the header represents a nonnull value.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool PeekIsNullCollection()
        {
            EnsureReadable(Position, sizeof(int));
            return LuminPackReader.Read<int>(ref Current) == LuminPackCode.NullCollection;
        }

        /// <summary>
        /// Array-returning variant for generated reference-element loops. Keeping the backing
        /// array as one managed reference shortens the live range compared with Span&lt;T&gt;.
        /// </summary>
        /// <param name = "count">The number of entries involved in the operation.</param>
        /// <param name = "value">Receives the value produced by the operation.</param>
        /// <typeparam name = "T">The type represented by <c>T</c>.</typeparam>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T? [] CreateFreshListArray<T>(int count, out List<T?> value)
        {
#if NET8_0_OR_GREATER
            if (count > 0 && LuminPackMarshal.TryCreateFreshList(count, out value, out var items))
                return items;
#endif
            value = new List<T?>(count);
            return LuminPackMarshal.DangerousGetFreshListArray(value, count);
        }

#if NET8_0_OR_GREATER
        /// <summary>Reads one checked native record into a new or reusable array.</summary>
        /// <typeparam name="T">An unmanaged element with the native wire layout.</typeparam>
        /// <param name="value">The reusable array, a new array of the exact length or null for the null marker.</param>
        /// <param name="maximum">The compiled collection limit, checked before selecting storage.</param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ReadRawArray<T>(scoped ref T[]? value, int maximum = int.MaxValue) where T : unmanaged
        {
            int count = global::LuminPack.Security.LuminPackInputPolicy.ReadLength(ref this, Unsafe.SizeOf<T>(), maximum);
            if (count <= 0)
            {
                value = count < 0 ? null : Array.Empty<T>();
                return;
            }

            // ReadLength checked the whole payload before allocation. Reused storage can overlap it.
            int bytes = unchecked(count * Unsafe.SizeOf<T>());
            var target = value;
            if (target is null || target.Length != count)
                value = target = AllocateUninitializedArray<T>(count);
            ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(target));
            CopyValidatedPayload(ref destination, ref Current, bytes, destinationIsNew: false);
            AdvanceValidated(bytes);
        }

        /// <summary>Reads one checked native record into a new or reusable list.</summary>
        /// <typeparam name="T">An unmanaged element with the native wire layout.</typeparam>
        /// <param name="value">The reusable list, a new exact-capacity list or null for the null marker.</param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ReadRawList<T>(scoped ref List<T>? value) where T : unmanaged
        {
            int count = ReadLength(Unsafe.SizeOf<T>());
            if (count < 0)
            {
                value = null;
                return;
            }

            // ReadLength proved that every element fits before resizing or allocating.
            int bytes = unchecked(count * Unsafe.SizeOf<T>());
            if (value is { } current && LuminCollectionLayouts.ListLayout.ConsecutiveFields &&
                LuminFieldLayout.Field<T[]>(current, 0) is { } storage)
            {
                if (storage.Length < count)
                {
                    if (current.GetType() == typeof(List<T>))
                        GrowRawList(current, count, ref Current, bytes);
                    else
                        StoreResizedList(ref value, count, ref Current, bytes);
                    AdvanceValidated(bytes);
                    return;
                }

                // Unmanaged elements need no clearing on shrink. Match SetCount's
                // version increment even at equal length and preserve overlapping input.
                LuminFieldLayout.Field<int>(current, Unsafe.SizeOf<IntPtr>()) = count;
                LuminFieldLayout.Field<int>(current, Unsafe.SizeOf<IntPtr>() + sizeof(int))++;
                if (count != 0)
                {
                    ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(storage));
                    CopyValidatedPayload(ref destination, ref Current, bytes, destinationIsNew: false);
                    AdvanceValidated(bytes);
                }
                return;
            }

            if (value is not null || count == 0 || !LuminCollectionLayouts.ListLayout.ConsecutiveFields)
            {
                StoreResizedList(ref value, count, ref Current, bytes);
                AdvanceValidated(bytes);
                return;
            }

            // Fill the private array before publishing the list and its initial version.
            var items = CopyBlockUnaligned<T>(count, CreateReadOnlySpan(ref Current, bytes));
            AdvanceValidated(bytes);
            value = WrapDirectList(items, count);
        }

        /// <summary>Fills exact replacement storage for a verified list whose capacity is insufficient.</summary>
        /// <typeparam name="T">The native element type.</typeparam>
        /// <param name="list">The retained list.</param>
        /// <param name="count">The checked positive count.</param>
        /// <param name="input">The first byte of the checked payload.</param>
        /// <param name="bytes">The validated payload width.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void GrowRawList<T>(List<T> list, int count, ref byte input, int bytes) where T : unmanaged
        {
            // No old element survives this read. Fill the entire array before publishing it.
            var items = new T[count];
            ref byte first = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetArrayDataReference(items));
            CopyValidatedPayload(ref first, ref input, bytes, destinationIsNew: true);
            LuminFieldLayout.Field<T[]>(list, 0) = items;
            LuminFieldLayout.Field<int>(list, Unsafe.SizeOf<IntPtr>()) = count;
            LuminFieldLayout.Field<int>(list, Unsafe.SizeOf<IntPtr>() + sizeof(int))++;
        }

        /// <summary>Handles derived list growth, new empty lists and layouts without direct access.</summary>
        /// <typeparam name="T">An unmanaged element with the native wire layout.</typeparam>
        /// <param name="value">The list to resize or initialize.</param>
        /// <param name="count">The validated number of elements.</param>
        /// <param name="input">The start of their complete payload.</param>
        /// <param name="bytes">The validated payload width.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void StoreResizedList<T>(scoped ref List<T>? value, int count, ref byte input, int bytes) where T : unmanaged
        {
            value ??= new List<T>(count);
            var payload = GetListSpan(value, count);
            if (count != 0)
            {
                ref byte destination = ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(payload));
                CopyValidatedPayload(ref destination, ref input, bytes, destinationIsNew: false);
            }
        }
#endif

        /// <summary>Bounds a presizing hint for a collection whose elements occupy at least one input byte each.</summary>
        /// <param name = "count">The nonnegative count read from the collection header.</param>
        /// <returns>The count, limited by the remaining input so a forged header cannot force a large allocation.</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int GetCapacityHint(int count)
        {
            return Math.Min(count, RemainingWindowBytes);
        }
    }
}
