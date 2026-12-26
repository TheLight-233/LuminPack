using System.ComponentModel;
using System.Runtime.CompilerServices;
using LuminPack.Code;
using LuminPack.Utility;

namespace LuminPack.Option
{
    /// <summary>Provides lumin pack reader optional state functionality.</summary>
    public sealed class LuminPackReaderOptionalState : IDisposable
    {
        private const int SequentialScanLimit = 8;
        private LuminCircleReferenceMap<uint, object>? refToObject;
        [Flags]
        private enum PopulatedTable : byte
        {
            Overflow = 1,
        }

        private PopulatedTable _populatedTables;

        /// <summary>Gets whether the current operation holds out-of-sequence identifiers.</summary>
        private bool HasOverflow
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (_populatedTables & PopulatedTable.Overflow) != 0;
        }
        // The identity probe can refer back to a sequential slot instead of retaining its object twice.
        // Once ids arrive out of order, the identity map holds keys from both tables.
        private int[]? _reuseSlots;
        private LuminIdentityMap? reusedObjectToRef;
        private bool reuseIndexInitialized;
        // Writers assign identifiers 0, 1, 2, ... in record order, so a read stores them in an array. The map holds only
        // identifiers that arrive out of that order.
        private ReferenceSlot[] _sequential = Array.Empty<ReferenceSlot>();
        private int _sequentialCount;
        internal LuminPackVersionRegistry VersionRegistry;

        /// <summary>Gets whether this operation holds tracked objects or version tables.</summary>
        internal bool HasOperationState
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (_sequentialCount | (int)_populatedTables | VersionRegistry.Count) != 0;
        }

        /// <summary>Retains UTF-8 JSON escape decoding storage in the exclusively owned reader context.</summary>
        internal byte[]? JsonUtf8StringScratch;
        /// <summary>Retains UTF-16 JSON escape decoding storage in the exclusively owned reader context.</summary>
        internal char[]? JsonUtf16StringScratch;

        /// <summary>Initializes a new instance of <c>LuminPackReaderOptionalState</c>.</summary>
        public LuminPackReaderOptionalState()
        {
        }

        /// <summary>Whether a generated convenience operation currently leases this state from its thread's cache.</summary>
        private bool _leased;

        /// <summary>Leases the calling thread's cached state, or installs a new cached state when it is absent or active.</summary>
        /// <param name="cache">The calling thread's idle-state slot owned by the generated serializer.</param>
        /// <returns>A reset state owned by the caller until <see cref="Release"/>.</returns>
        /// <remarks>The cached instance stays in its slot while leased, so leasing and releasing store no reference. A nested
        /// or concurrent operation that finds the lease receives an independent state, which then becomes the cached one.</remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static LuminPackReaderOptionalState Lease(ref LuminPackReaderOptionalState? cache)
        {
            var state = cache;
            // Acquire: a release on another thread published its reset before clearing the flag.
            if (state is not null && !Volatile.Read(ref state._leased))
            {
                state._leased = true;
                return state;
            }

            return LeaseSlow(ref cache);
        }

        /// <summary>Creates a leased state and makes it the calling thread's cached state.</summary>
        /// <param name="cache">The calling thread's idle-state slot.</param>
        /// <returns>The new leased state.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static LuminPackReaderOptionalState LeaseSlow(ref LuminPackReaderOptionalState? cache)
        {
            var state = new LuminPackReaderOptionalState();
            state._leased = true;
            cache = state;
            return state;
        }

        /// <summary>Clears the operation's references and ends the lease obtained from <see cref="Lease"/>.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Release()
        {
            ResetOperationState();
            Volatile.Write(ref _leased, false);
        }

        /// <summary>Clears state retained by the previous operation so it can be reused.</summary>
        public void Reset()
        {
            ResetOperationState();

        }

        /// <summary>Clears transient reader reference tracking for reuse by the next operation.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ResetOperationState()
        {
            if (VersionRegistry.Count != 0)
                VersionRegistry.Truncate(0);
            if (_sequentialCount == 0 && !HasOverflow)
                return;
            ResetReferences();
        }

        /// <summary>Clears a nonempty reference table without expanding its cleanup into each entry point.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ResetReferences()
        {
            // Small graphs clear their few slots without a bulk-clear call.
            var sequential = _sequential;
            int count = _sequentialCount;
            if (count <= 16)
                for (int i = 0; i < sequential.Length && i < count; i++)
                    sequential[i].Value = null;
            else
                Array.Clear(sequential, 0, count);
            _sequentialCount = 0;
            if (HasOverflow)
            {
                refToObject!.Clear();
                _populatedTables &= ~PopulatedTable.Overflow;
            }
            if (_reuseSlots is { Length: > 4096 } slots && count <= slots.Length >> 4)
                _reuseSlots = null;
            reusedObjectToRef?.Clear();
            reuseIndexInitialized = false;
        }

        /// <summary>Obtains the object reference for the supplied input.</summary>
        /// <param name="id">The id used by this operation.</param>
        /// <returns>The result of the operation.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public object GetObjectReference(uint id)
        {
            if (id < (uint)_sequentialCount)
                return _sequential[id].Value!;
            return GetMappedReference(id);
        }

        /// <summary>Finds an identifier registered out of sequence.</summary>
        /// <param name="id">The id used by this operation.</param>
        /// <returns>The registered object.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private object GetMappedReference(uint id)
        {
            if (HasOverflow && refToObject!.TryGetValue(id, out var value))
            {
                return value;
            }
            LuminPackExceptionHelper.ThrowMessage("Object is not found in this reference id:" + id);
            return null!;
        }

        /// <summary>Performs the add object reference step for the current operation.</summary>
        /// <param name="id">The id used by this operation.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void AddObjectReference(uint id, object value)
        {
            if (!reuseIndexInitialized)
            {
                Store(id, value);
                return;
            }
            AddIndexed(id, value);
        }

        /// <summary>Keeps index maintenance off the allocation path until an operation actually reuses storage.</summary>
        /// <param name="id">The new identifier.</param>
        /// <param name="value">The instance being registered.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void AddIndexed(uint id, object value) => RegisterIndexed(id, value, claim: false);

        /// <summary>Registers an existing instance as the object of a new record unless another record of this read holds it.</summary>
        /// <param name="id">The new record's identifier.</param>
        /// <param name="candidate">The instance the receiving storage already holds.</param>
        /// <returns>Whether the candidate was registered and may be reused; otherwise nothing was registered.</returns>
        /// <remarks>One identity probe both tests and registers the candidate. A few sequential references are scanned
        /// without building the identity index.</remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ClaimReference(uint id, object candidate)
        {
            // The dense case already has both arrays. Probe once and publish only the next unused id.
            var slots = _reuseSlots;
            var entries = _sequential;
            int count = _sequentialCount;
            if (reuseIndexInitialized && !HasOverflow && id == (uint)count &&
                id < (uint)entries.Length && count < slots!.Length >> 1)
            {
                int slot = FindIdentity(slots, entries, candidate);
                if (slot < 0)
                    return false;
                entries[id].Value = candidate;
                _sequentialCount = count + 1;
                slots[slot] = count + 1;
                return true;
            }
            return ClaimSlow(id, candidate);
        }

        /// <summary>Handles the initial scan, growth, sparse ids and duplicate identifier checks.</summary>
        /// <param name="id">The identifier from the definition.</param>
        /// <param name="candidate">The existing instance to test and register.</param>
        /// <returns>Whether this definition claimed the instance.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool ClaimSlow(uint id, object candidate)
        {
            if (!reuseIndexInitialized)
            {
                int count = _sequentialCount;
                if (count <= SequentialScanLimit && !HasOverflow)
                {
                    var entries = _sequential;
                    for (int i = 0; i < count; i++)
                        if (ReferenceEquals(entries[i].Value, candidate))
                            return false;
                    Store(id, candidate);
                    return true;
                }
                InitializeReuseIndex();
            }
            return RegisterIndexed(id, candidate, claim: true);
        }

        /// <summary>Publishes a sequential identity only after its wire identifier has been accepted.</summary>
        /// <param name="id">The new identifier.</param>
        /// <param name="value">The instance being registered.</param>
        /// <param name="claim">Whether the caller needs an unclaimed instance.</param>
        /// <returns>False for an already claimed candidate.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool RegisterIndexed(uint id, object value, bool claim)
        {
            if (HasOverflow)
                return RegisterMapped(id, value, claim);

            var slots = _reuseSlots!;
            int count = _sequentialCount;
            if (count >= slots.Length >> 1)
                slots = BuildSequentialIndex();
            var entries = _sequential;
            int slot = FindIdentity(slots, entries, value);
            if (claim && slot < 0)
                return false;

            Store(id, value);
            if (slot >= 0 && !HasOverflow)
                slots[slot] = count + 1;
            return true;
        }

        /// <summary>Registers an identity when ids no longer identify dense array positions.</summary>
        /// <param name="id">The new identifier.</param>
        /// <param name="value">The instance being registered.</param>
        /// <param name="claim">Whether to reject a second claim on the same instance.</param>
        /// <returns>Whether the instance was registered.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool RegisterMapped(uint id, object value, bool claim)
        {
            var reused = reusedObjectToRef!;
            int index = reused.PrepareSlot(value, out bool exists);
            if (claim && exists)
                return false;
            StoreSlow(id, value);
            if (!exists)
                reused.AddKey(index, value);
            return true;
        }

        /// <summary>Probes by identity using one-based sequential positions, with zero marking an empty slot.</summary>
        /// <param name="slots">The power-of-two identity index.</param>
        /// <param name="entries">The registered objects in wire order.</param>
        /// <param name="value">The identity to find.</param>
        /// <returns>The first free slot, or minus one for an existing identity.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int FindIdentity(int[] slots, ReferenceSlot[] entries, object value)
        {
            int mask = slots.Length - 1;
            int slot = LuminIdentityMap.Slot(value, mask);
            while (true)
            {
                int position = slots[slot];
                if (position == 0)
                    return slot;
                if (ReferenceEquals(entries[position - 1].Value, value))
                    return -1;
                slot = (slot + 1) & mask;
            }
        }

        /// <summary>Indexes the registered prefix and leaves room for the next identifier at half load.</summary>
        /// <returns>The initialized identity index for the current sequential table.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int[] BuildSequentialIndex()
        {
            int count = _sequentialCount;
            var slots = _reuseSlots;
            if (slots is null || count >= slots.Length >> 1)
            {
                uint capacity = LuminPackMarshal.RoundUpToPowerOf2((uint)count + 1);
                _reuseSlots = slots = new int[checked((int)capacity * 2)];
            }
            else
                Array.Clear(slots, 0, slots.Length);
            var entries = _sequential;
            for (int i = 0; i < count; i++)
            {
                int slot = FindIdentity(slots, entries, entries[i].Value!);
                if (slot >= 0)
                    slots[slot] = i + 1;
            }
            return slots;
        }

        /// <summary>Stores a registered object under its identifier.</summary>
        /// <param name="id">The id used by this operation.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Store(uint id, object value)
        {
            if (id == (uint)_sequentialCount && id < (uint)_sequential.Length && !HasOverflow)
            {
                _sequential[id].Value = value;
                _sequentialCount++;
                return;
            }
            StoreSlow(id, value);
        }

        /// <summary>Grows the sequential table or registers an identifier that arrives out of order.</summary>
        /// <param name="id">The id used by this operation.</param>
        /// <param name="value">The value consumed or produced by this operation.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void StoreSlow(uint id, object value)
        {
            if (id == (uint)_sequentialCount && !HasOverflow && id < int.MaxValue / 2)
            {
                Array.Resize(ref _sequential, Math.Max(16, _sequential.Length * 2));
                _sequential[id].Value = value;
                _sequentialCount++;
            }
            else
            {
                if (id < (uint)_sequentialCount || !(refToObject ??= new LuminCircleReferenceMap<uint, object>()).TryAdd(id, value))
                    LuminPackExceptionHelper.ThrowMessage("Object is already added, id:" + id);
                // The first sparse id invalidates the positional index. Rebuild from both tables on demand.
                if (!HasOverflow)
                    reuseIndexInitialized = false;
                _populatedTables |= PopulatedTable.Overflow;
            }
        }

        /// <summary>Indexes every registered object by identity once reuse checks outgrow the sequential scan.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void InitializeReuseIndex()
        {
            if (!HasOverflow)
            {
                BuildSequentialIndex();
                reuseIndexInitialized = true;
                return;
            }
            reusedObjectToRef ??= new LuminIdentityMap(Math.Min(_sequentialCount, SequentialScanLimit + 1), storeIds: false);
            for (int i = 0; i < _sequentialCount; i++)
                reusedObjectToRef.TryAddKey(_sequential[i].Value!);
            foreach (var entry in refToObject!)
                reusedObjectToRef.TryAddKey(entry.Value);
            reuseIndexInitialized = true;
        }

        /// <summary>Checks whether an existing instance already represents another record in this read scope.</summary>
        /// <param name="value">The candidate instance for a new reference identifier.</param>
        /// <returns>Whether the instance has already been registered by identity.</returns>
        public bool IsObjectReferenceRegistered(object value)
        {
            if (_sequentialCount == 0 && !HasOverflow)
                return false;
            // A few sequential references are scanned without building the identity index.
            if (!reuseIndexInitialized && _sequentialCount <= SequentialScanLimit && !HasOverflow)
            {
                var sequential = _sequential;
                for (int i = 0; i < sequential.Length && i < _sequentialCount; i++)
                    if (ReferenceEquals(sequential[i].Value, value))
                        return true;
                return false;
            }
            if (!reuseIndexInitialized)
                InitializeReuseIndex();
            if (!HasOverflow)
                return FindIdentity(_reuseSlots!, _sequential, value) < 0;
            return reusedObjectToRef!.Contains(value);
        }

        /// <summary>Releases the resources or pooled state owned by this instance.</summary>
        void IDisposable.Dispose()
        {

        }
    }


}
